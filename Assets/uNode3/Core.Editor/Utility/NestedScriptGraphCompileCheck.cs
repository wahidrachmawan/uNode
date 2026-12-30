#if UNODE_DEV
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MaxyGames.UNode.Editors {
	/// <summary>
	/// Compile-time check for nested ScriptGraph type naming.
	/// Generates code for Outer -> Inner and for a second ScriptGraph that references Inner, then compiles both.
	/// </summary>
	public static class NestedScriptGraphCompileCheck {
		const string TempFolder = "Assets/uNodeNestedTypeCheckTemp";
		const string SourceNamespace = "NestedCheck.Ns";
		const string ConsumerNamespace = "NestedCheck.Consumer";

		[MenuItem("Tools/uNode/Run Nested Type Compile Check")]
		public static void RunFromMenu() {
			var report = Run(out bool passed);
			if(passed) {
				Debug.Log(report);
			}
			else {
				Debug.LogError(report);
			}
		}

		public static void RunBatch() {
			var report = Run(out bool passed);
			Debug.Log(report);
			if(!passed) {
				Debug.LogError("Nested ScriptGraph compile check failed.");
				EditorApplication.Exit(1);
			}
		}

		public static string Run(out bool passed) {
			var failures = new List<string>();
			var report = new StringBuilder();
			report.AppendLine("Nested ScriptGraph compile check");
			var preference = uNodePreference.preferenceData.generatorData;
			var oldGenerationMode = preference.generationMode;
			preference.generationMode = GenerationKind.Default;
			try {
				if(AssetDatabase.IsValidFolder(TempFolder)) {
					AssetDatabase.DeleteAsset(TempFolder);
				}
				AssetDatabase.CreateFolder("Assets", "uNodeNestedTypeCheckTemp");

				// Source graph: Outer -> Inner, with one member inside Inner.
				var sourceGraph = ScriptableObject.CreateInstance<ScriptGraph>();
				sourceGraph.name = "NestedSource";
				sourceGraph.Namespace = SourceNamespace;
				AssetDatabase.CreateAsset(sourceGraph, TempFolder + "/NestedSource.asset");
				var outer = CreateClass(sourceGraph, "Outer", null);
				var inner = CreateClass(sourceGraph, "Inner", outer);
				inner.GraphData.variableContainer.AddChild(new Variable() { name = "value", type = typeof(int) });
				var deep = CreateClass(sourceGraph, "Deep", inner);
				var nestedStruct = CreateType<ClassScript>(sourceGraph, "Data", outer);
				nestedStruct.inheritType = typeof(ValueType);
				nestedStruct.modifier.Public = true;
				var nestedInterface = CreateType<InterfaceScript>(sourceGraph, "IState", outer);
				nestedInterface.modifier.Public = true;
				var nestedEnum = CreateType<EnumScript>(sourceGraph, "Mode", outer);
				nestedEnum.modifier.Public = true;
				nestedEnum.enumerators.Add(new EnumScript.Enumerator() { name = "Idle" });
				nestedEnum.enumerators.Add(new EnumScript.Enumerator() { name = "Run" });
				AssetDatabase.SaveAssets();

				// Consumer graph: Derived inherits Inner and has fields of types Inner and Deep.
				var consumerGraph = ScriptableObject.CreateInstance<ScriptGraph>();
				consumerGraph.name = "NestedConsumer";
				consumerGraph.Namespace = ConsumerNamespace;
				AssetDatabase.CreateAsset(consumerGraph, TempFolder + "/NestedConsumer.asset");
				var derived = CreateClass(consumerGraph, "Derived", null);
				var innerType = ((IReflectionType)inner).ReflectionType;
				derived.inheritType = new SerializedType((Type)innerType);
				derived.GraphData.variableContainer.AddChild(new Variable() { name = "innerValue", type = innerType });
				derived.GraphData.variableContainer.AddChild(new Variable() { name = "deepValue", type = (Type)((IReflectionType)deep).ReflectionType });
				AssetDatabase.SaveAssets();

				CheckName(failures, "Inner full type name", inner.GetFullTypeName(), SourceNamespace + ".Outer.Inner");
				CheckName(failures, "Inner reflection type name", inner.GetReflectionFullName(), SourceNamespace + ".Outer+Inner");
				CheckName(failures, "Deep reflection type name", deep.GetReflectionFullName(), SourceNamespace + ".Outer+Inner+Deep");

				// Validation: a nested type name colliding with an outer field, and an invalid identifier.
				outer.GraphData.variableContainer.AddChild(new Variable() { name = "Clash", type = typeof(int) });
				var clashType = CreateType<ClassScript>(sourceGraph, "Clash", outer);
				var clashError = clashType.GetValidationError();
				if(string.IsNullOrEmpty(clashError) || !clashError.Contains("field"))
					failures.Add("Nested type named like an outer field was not rejected with a field collision message.");
				sourceGraph.TypeList.RemoveType(clashType);
				UnityEngine.Object.DestroyImmediate(clashType);
				var invalidNameType = CreateType<ClassScript>(sourceGraph, "class", outer);
				var invalidNameError = invalidNameType.GetValidationError();
				if(string.IsNullOrEmpty(invalidNameError) || !invalidNameError.Contains("valid C# identifier"))
					failures.Add("Nested type with an invalid identifier was not rejected.");
				sourceGraph.TypeList.RemoveType(invalidNameType);
				UnityEngine.Object.DestroyImmediate(invalidNameType);

				// Candidate-name validation and rename metadata.
				var renameType = CreateType<ClassScript>(sourceGraph, "RenameTarget", outer);
				if(string.IsNullOrEmpty(renameType.GetValidationError("Outer")))
					failures.Add("Rename validation did not reject the parent name.");
				if(string.IsNullOrEmpty(renameType.GetValidationError("class")))
					failures.Add("Rename validation did not reject an invalid identifier.");
				if(string.IsNullOrEmpty(renameType.GetValidationError("Clash")))
					failures.Add("Rename validation did not reject an outer field collision.");
				if(!string.IsNullOrEmpty(renameType.GetValidationError("RenamedTarget")))
					failures.Add("Rename validation rejected a valid name: " + renameType.GetValidationError("RenamedTarget"));
				if(!ScriptGraphEditorUtility.TryRenameScriptType(sourceGraph, renameType, "RenamedTarget", out var renameError, out var externalReferences)) {
					failures.Add("Valid rename failed: " + renameError);
				}
				else {
					CheckName(failures, "Renamed type name", ((IScriptGraphType)renameType).ScriptName, "RenamedTarget");
					if(externalReferences != null && externalReferences.Count > 0)
						failures.Add("Rename unexpectedly reported external compiled references.");
				}
				sourceGraph.TypeList.RemoveType(renameType);
				UnityEngine.Object.DestroyImmediate(renameType);

				// Delete reference detection.
				var references = ScriptGraphEditorUtility.FindScriptTypeReferences(sourceGraph, inner);
				if(references.Count == 0) {
					failures.Add("Delete reference check did not find the consumer graph references.");
				}
				if(ScriptGraphEditorUtility.RemoveScriptType(sourceGraph, inner, false)) {
					failures.Add("RemoveScriptType removed a referenced type without force.");
				}
				if(!sourceGraph.TypeList.GetTypes().Contains(inner)) {
					failures.Add("RemoveScriptType removed a referenced type from the type list.");
				}

				var sourceCode = Generate(sourceGraph, "NestedSource", failures);
				var consumerCode = Generate(consumerGraph, "NestedConsumer", failures);
				if(sourceCode != null) {
					if(!sourceCode.Contains("class Outer"))
						failures.Add("NestedSource: generated code does not contain class Outer.");
					if(!sourceCode.Contains("class Inner"))
						failures.Add("NestedSource: generated code does not contain class Inner.");
					if(!sourceCode.Contains("class Deep"))
						failures.Add("NestedSource: generated code does not contain class Deep.");
					if(!sourceCode.Contains("struct Data"))
						failures.Add("NestedSource: generated code does not contain struct Data.");
					if(!sourceCode.Contains("interface IState"))
						failures.Add("NestedSource: generated code does not contain interface IState.");
					if(!sourceCode.Contains("enum Mode"))
						failures.Add("NestedSource: generated code does not contain enum Mode.");
					if(sourceCode.Contains("Outer+Inner"))
						failures.Add("NestedSource: generated code contains reflection separator '+'.");
					Compile("NestedSource alone", new[] { sourceCode }, failures);
				}
				if(sourceCode != null && consumerCode != null) {
					if(!consumerCode.Contains("Outer.Inner"))
						failures.Add("NestedConsumer: generated code does not contain Outer.Inner.");
					if(!consumerCode.Contains("Outer.Inner.Deep"))
						failures.Add("NestedConsumer: generated code does not contain Outer.Inner.Deep.");
					if(consumerCode.Contains("Outer+Inner"))
						failures.Add("NestedConsumer: generated code contains reflection separator '+'.");
					Compile("NestedSource + NestedConsumer", new[] { sourceCode, consumerCode }, failures);
				}
			}
			catch(Exception ex) {
				failures.Add("Exception: " + ex);
			}
			finally {
				preference.generationMode = oldGenerationMode;
				if(AssetDatabase.IsValidFolder(TempFolder)) {
					AssetDatabase.DeleteAsset(TempFolder);
				}
				uNodeDatabase.ClearCache();
				AssetDatabase.Refresh();
			}
			passed = failures.Count == 0;
			if(passed) {
				report.AppendLine("PASS");
			}
			else {
				report.AppendLine("FAIL");
				foreach(var failure in failures) {
					report.AppendLine("  - " + failure);
				}
			}
			return report.ToString();
		}

		static ClassScript CreateClass(ScriptGraph scriptGraph, string name, ClassScript parent) {
			var type = CreateType<ClassScript>(scriptGraph, name, parent);
			type.modifier.Public = true;
			return type;
		}

		static T CreateType<T>(ScriptGraph scriptGraph, string name, IScriptGraphType parent) where T : ScriptableObject, IScriptGraphType {
			var type = ScriptableObject.CreateInstance<T>();
			type.name = name;
			scriptGraph.TypeList.AddType(type, scriptGraph, parent);
			AssetDatabase.AddObjectToAsset(type, scriptGraph);
			return type;
		}

		static void CheckName(List<string> failures, string label, string actual, string expected) {
			if(actual != expected) {
				failures.Add(label + ": expected '" + expected + "', got '" + actual + "'.");
			}
		}

		static string Generate(ScriptGraph scriptGraph, string label, List<string> failures) {
			var generated = GenerationUtility.GenerateCSharpScript(scriptGraph);
			if(generated == null) {
				failures.Add(label + ": generation returned null.");
				return null;
			}
			if(generated.errors != null && generated.errors.Count > 0) {
				foreach(var error in generated.errors) {
					failures.Add(label + ": generation error: " + error.Message);
				}
				return null;
			}
			var code = generated.ToScript();
			if(string.IsNullOrEmpty(code)) {
				failures.Add(label + ": generated script is empty.");
				return null;
			}
			return code;
		}

		static void Compile(string label, string[] sources, List<string> failures) {
			var result = GenerationUtility.CompileScript(sources);
			if(result == null) {
				failures.Add(label + ": compile returned null.");
				return;
			}
			var errors = result.errors == null
				? new List<CompileResult.CompileError>()
				: result.errors.Where(e => e != null && !e.isWarning).ToList();
			if(errors.Count > 0 || !result.isSuccess) {
				var message = new StringBuilder();
				message.Append(label + ": generated code does not compile.");
				foreach(var error in errors) {
					message.Append("\n    (" + error.errorNumber + ") " + error.errorText + " at line " + error.errorLine);
				}
				failures.Add(message.ToString());
			}
		}
	}
}
#endif
