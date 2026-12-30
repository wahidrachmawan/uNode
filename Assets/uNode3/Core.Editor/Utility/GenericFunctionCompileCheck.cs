#if UNODE_DEV
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using MaxyGames.UNode.Nodes;

namespace MaxyGames.UNode.Editors {
	/// <summary>
	/// Compile and runtime check for generic ScriptGraph functions.
	/// Generates a ScriptGraph with generic functions, compiles the generated C# and runs interpreted calls.
	/// </summary>
	public static class GenericFunctionCompileCheck {
		const string TempFolder = "Assets/uNodeGenericCheckTemp";
		const string SourceNamespace = "GenericCheck.Ns";

		private class GenericOverrideBase {
			public virtual T Echo<T>(T value) => value;
		}

		private class OverrideTestRuntimeType : RuntimeType {
			public override string Name => "OverrideTestRuntimeType";
			public override Type BaseType => typeof(GenericOverrideBase);
			public override MethodInfo[] GetMethods(BindingFlags bindingAttr) => Array.Empty<MethodInfo>();
			public override FieldInfo GetField(string name, BindingFlags bindingAttr) => null;
			public override FieldInfo[] GetFields(BindingFlags bindingAttr) => Array.Empty<FieldInfo>();
			public override PropertyInfo[] GetProperties(BindingFlags bindingAttr) => Array.Empty<PropertyInfo>();
			protected override TypeAttributes GetAttributeFlagsImpl() => TypeAttributes.Public;
		}

		private class FakeRuntimeFunction : IRuntimeFunction {
			public object InvokeFunction(string name, object[] values) => null;
			public object InvokeFunction(string name, Type[] parameters, object[] values) => null;
		}

		private static void ConstraintSource<T, U, V, W>()
			where T : class, IDisposable
			where U : struct, IComparable
			where V : new()
			where W : IComparable<W> { }

		private static T[] ArrayOf<T>(List<T> list, T value) => null;

		[NodeMenu("Test", "Generic Yield", IsCoroutine = true, hasFlowInput = true, hasFlowOutput = true)]
		private class TestYieldNode : CoroutineNode {
			[NonSerialized]
			public ValueInput value;

			public TestYieldNode() { }

			protected override void OnRegister() {
				base.OnRegister();
				value = ValueInput(nameof(value), () => typeof(object), MemberData.Null);
			}

			protected override IEnumerator OnExecutedCoroutine(Flow flow) {
				yield return value.GetValue(flow);
			}

			public override void OnGeneratorInitialize() {
				CG.RegisterPort(enter, () => {
					if(!value.isAssigned) throw new Exception("Unassigned value");
					return CG.Flow(
						CG.YieldReturn(CG.Value(value)),
						CG.FlowFinish(enter, exit)
					);
				});
			}
		}

		[MenuItem("Tools/uNode/Run Generic Function Compile Check")]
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
				Debug.LogError("Generic function compile check failed.");
				EditorApplication.Exit(1);
			}
		}

		public static string Run(out bool passed) {
			var failures = new List<string>();
			var report = new StringBuilder();
			report.AppendLine("Generic function compile check");
			var preference = uNodePreference.preferenceData.generatorData;
			var oldGenerationMode = preference.generationMode;
			preference.generationMode = GenerationKind.Default;
			try {
				if(AssetDatabase.IsValidFolder(TempFolder)) {
					AssetDatabase.DeleteAsset(TempFolder);
				}
				AssetDatabase.CreateFolder("Assets", "uNodeGenericCheckTemp");

				var graph = ScriptableObject.CreateInstance<ScriptGraph>();
				graph.name = "GenericSource";
				graph.Namespace = SourceNamespace;
				AssetDatabase.CreateAsset(graph, TempFolder + "/GenericSource.asset");
				var type = ScriptableObject.CreateInstance<ClassScript>();
				type.name = "GenericClass";
				type.modifier.Public = true;
				graph.TypeList.AddType(type, graph, null);
				AssetDatabase.AddObjectToAsset(type, graph);
				var container = type.GraphData.functionContainer;

				// T Identity<T>(T value) { return value; }
				Function identity = null;
				NodeEditorUtility.AddNewFunction(container, "Identity", typeof(void), new List<ParameterData>(), new[] { "T" }, func => {
					identity = func;
					func.modifier.Public = true;
					func.modifier.Static = true;
					func.EnsureGenericParameterOwners();
					var gp = func.genericParameters[0];
					func.returnType = gp.genericType;
					var p = new ParameterData("value", gp.genericType);
					func.parameters.Add(p);
					func.Entry.EnsureRegistered();
					NodeEditorUtility.AddNewNode<NodeReturn>(func, "Return", new Vector2(0, 100), node => {
						node.EnsureRegistered();
						func.Entry.exit.ConnectTo(node.enter);
						node.value.AssignToDefault(MemberData.CreateFromValue(new ParameterRef(func, p)));
					});
				});

				// T Max<T>(T a, T b) where T : IComparable { return a; }
				Function max = null;
				NodeEditorUtility.AddNewFunction(container, "Max", typeof(void), new List<ParameterData>(), new[] { "T" }, func => {
					max = func;
					func.modifier.Public = true;
					func.modifier.Static = true;
					func.EnsureGenericParameterOwners();
					var gp = func.genericParameters[0];
					gp.typeConstraint = typeof(IComparable);
					func.returnType = gp.genericType;
					var pa = new ParameterData("a", gp.genericType);
					var pb = new ParameterData("b", gp.genericType);
					func.parameters.Add(pa);
					func.parameters.Add(pb);
					func.Entry.EnsureRegistered();
					NodeEditorUtility.AddNewNode<NodeReturn>(func, "Return", new Vector2(0, 100), node => {
						node.EnsureRegistered();
						func.Entry.exit.ConnectTo(node.enter);
						node.value.AssignToDefault(MemberData.CreateFromValue(new ParameterRef(func, pa)));
					});
				});

				// int Caller() { return Identity<int>(5); }
				Function caller = null;
				NodeEditorUtility.AddNewFunction(container, "Caller", typeof(int), new List<ParameterData>(), null, func => {
					caller = func;
					func.modifier.Public = true;
					func.modifier.Static = true;
					func.Entry.EnsureRegistered();
					MultipurposeNode callNode = null;
					NodeEditorUtility.AddNewNode<MultipurposeNode>(func, "Call Identity", new Vector2(0, 0), node => {
						callNode = node;
						node.target = MemberData.CreateFromValue(identity, new[] { typeof(int) });
						node.Register();
						node.parameters[0].input.AssignToDefault(MemberData.CreateFromValue(5));
					});
					NodeEditorUtility.AddNewNode<NodeReturn>(func, "Return", new Vector2(0, 100), node => {
						node.EnsureRegistered();
						func.Entry.exit.ConnectTo(callNode.enter);
						callNode.exit.ConnectTo(node.enter);
						node.value.ConnectTo(callNode.output);
					});
				});

				// U CallerGeneric<U>(U value) { return Identity<U>(value); }
				Function callerGeneric = null;
				NodeEditorUtility.AddNewFunction(container, "CallerGeneric", typeof(void), new List<ParameterData>(), new[] { "U" }, func => {
					callerGeneric = func;
					func.modifier.Public = true;
					func.modifier.Static = true;
					func.EnsureGenericParameterOwners();
					var gp = func.genericParameters[0];
					func.returnType = gp.genericType;
					var p = new ParameterData("value", gp.genericType);
					func.parameters.Add(p);
					func.Entry.EnsureRegistered();
					var paramPort = func.Entry.nodeObject.ValueOutputs.FirstOrDefault(port => port.id == p.id);
					MultipurposeNode callNode = null;
					NodeEditorUtility.AddNewNode<MultipurposeNode>(func, "Call Identity", new Vector2(0, 0), node => {
						callNode = node;
						node.target = MemberData.CreateFromValue(identity, new[] { gp.genericType });
						node.Register();
						node.parameters[0].input.ConnectTo(paramPort);
					});
					NodeEditorUtility.AddNewNode<NodeReturn>(func, "Return", new Vector2(0, 100), node => {
						node.EnsureRegistered();
						func.Entry.exit.ConnectTo(callNode.enter);
						callNode.exit.ConnectTo(node.enter);
						node.value.ConnectTo(callNode.output);
					});
				});

				// Type TypeOf<T>() { return typeof(T); }
				Function typeOf = null;
				NodeEditorUtility.AddNewFunction(container, "TypeOf", typeof(void), new List<ParameterData>(), new[] { "T" }, func => {
					typeOf = func;
					func.modifier.Public = true;
					func.modifier.Static = true;
					func.EnsureGenericParameterOwners();
					var gp = func.genericParameters[0];
					func.returnType = typeof(Type);
					func.Entry.EnsureRegistered();
					NodeEditorUtility.AddNewNode<NodeReturn>(func, "Return", new Vector2(0, 100), node => {
						node.EnsureRegistered();
						func.Entry.exit.ConnectTo(node.enter);
						node.value.AssignToDefault(MemberData.CreateFromType(gp.genericType));
					});
				});

				// T[] Array<T>(T[] values) { return values; }
				Function arrayFunc = null;
				NodeEditorUtility.AddNewFunction(container, "Array", typeof(void), new List<ParameterData>(), new[] { "T" }, func => {
					arrayFunc = func;
					func.modifier.Public = true;
					func.modifier.Static = true;
					func.EnsureGenericParameterOwners();
					var gp = func.genericParameters[0];
					var arrayType = gp.genericType.MakeArrayType();
					func.returnType = arrayType;
					var p = new ParameterData("values", arrayType);
					func.parameters.Add(p);
					func.Entry.EnsureRegistered();
					NodeEditorUtility.AddNewNode<NodeReturn>(func, "Return", new Vector2(0, 100), node => {
						node.EnsureRegistered();
						func.Entry.exit.ConnectTo(node.enter);
						node.value.AssignToDefault(MemberData.CreateFromValue(new ParameterRef(func, p)));
					});
				});

				// void UseList<T>(List<T> list) { }
				Function useList = null;
				NodeEditorUtility.AddNewFunction(container, "UseList", typeof(void), new List<ParameterData>(), new[] { "T" }, func => {
					useList = func;
					func.modifier.Public = true;
					func.modifier.Static = true;
					func.EnsureGenericParameterOwners();
					var gp = func.genericParameters[0];
					var listType = ReflectionFaker.FakeGenericType(typeof(List<>), new[] { gp.genericType });
					func.parameters.Add(new ParameterData("list", listType));
					func.Entry.EnsureRegistered();
				});

				// void NewConstraint<T>() where T : new() { }
				Function newConstraint = null;
				NodeEditorUtility.AddNewFunction(container, "NewConstraint", typeof(void), new List<ParameterData>(), new[] { "T" }, func => {
					newConstraint = func;
					func.modifier.Public = true;
					func.modifier.Static = true;
					func.EnsureGenericParameterOwners();
					func.genericParameters[0].newConstraint = true;
					func.Entry.EnsureRegistered();
				});

				// void ClassConstraint<T>() where T : class { }
				Function classConstraint = null;
				NodeEditorUtility.AddNewFunction(container, "ClassConstraint", typeof(void), new List<ParameterData>(), new[] { "T" }, func => {
					classConstraint = func;
					func.modifier.Public = true;
					func.modifier.Static = true;
					func.EnsureGenericParameterOwners();
					func.genericParameters[0].classConstraint = true;
					func.Entry.EnsureRegistered();
				});

				// void StructConstraint<T>() where T : struct { }
				Function structConstraint = null;
				NodeEditorUtility.AddNewFunction(container, "StructConstraint", typeof(void), new List<ParameterData>(), new[] { "T" }, func => {
					structConstraint = func;
					func.modifier.Public = true;
					func.modifier.Static = true;
					func.EnsureGenericParameterOwners();
					func.genericParameters[0].structConstraint = true;
					func.Entry.EnsureRegistered();
				});

				// Nested ScriptGraph type with a generic function: NestedGeneric.NestedIdentity<T>(T value).
				var nestedType = ScriptableObject.CreateInstance<ClassScript>();
				nestedType.name = "NestedGeneric";
				nestedType.modifier.Public = true;
				graph.TypeList.AddType(nestedType, graph, type);
				AssetDatabase.AddObjectToAsset(nestedType, graph);
				Function nestedIdentity = null;
				NodeEditorUtility.AddNewFunction(nestedType.GraphData.functionContainer, "NestedIdentity", typeof(void), new List<ParameterData>(), new[] { "T" }, func => {
					nestedIdentity = func;
					func.modifier.Public = true;
					func.modifier.Static = true;
					func.EnsureGenericParameterOwners();
					var gp = func.genericParameters[0];
					func.returnType = gp.genericType;
					var p = new ParameterData("value", gp.genericType);
					func.parameters.Add(p);
					func.Entry.EnsureRegistered();
					NodeEditorUtility.AddNewNode<NodeReturn>(func, "Return", new Vector2(0, 100), node => {
						node.EnsureRegistered();
						func.Entry.exit.ConnectTo(node.enter);
						node.value.AssignToDefault(MemberData.CreateFromValue(new ParameterRef(func, p)));
					});
				});

				// IEnumerator<T> YieldOne<T>(T value) { yield return value; }
				Function yieldOne = null;
				NodeEditorUtility.AddNewFunction(container, "YieldOne", typeof(void), new List<ParameterData>(), new[] { "T" }, func => {
					yieldOne = func;
					func.modifier.Public = true;
					func.modifier.Static = true;
					func.EnsureGenericParameterOwners();
					var gp = func.genericParameters[0];
					func.returnType = ReflectionFaker.FakeGenericType(typeof(IEnumerator<>), new[] { gp.genericType });
					var p = new ParameterData("value", gp.genericType);
					func.parameters.Add(p);
					func.Entry.EnsureRegistered();
					var paramPort = func.Entry.nodeObject.ValueOutputs.FirstOrDefault(port => port.id == p.id);
					NodeEditorUtility.AddNewNode<TestYieldNode>(func, "Yield", new Vector2(0, 100), node => {
						node.EnsureRegistered();
						func.Entry.exit.ConnectTo(node.enter);
						node.value.ConnectTo(paramPort);
					});
				});

				// IEnumerable<T> EnumerableOne<T>(T value) { yield return value; }
				Function enumerableOne = null;
				NodeEditorUtility.AddNewFunction(container, "EnumerableOne", typeof(void), new List<ParameterData>(), new[] { "T" }, func => {
					enumerableOne = func;
					func.modifier.Public = true;
					func.modifier.Static = true;
					func.EnsureGenericParameterOwners();
					var gp = func.genericParameters[0];
					func.returnType = ReflectionFaker.FakeGenericType(typeof(IEnumerable<>), new[] { gp.genericType });
					var p = new ParameterData("value", gp.genericType);
					func.parameters.Add(p);
					func.Entry.EnsureRegistered();
					var paramPort = func.Entry.nodeObject.ValueOutputs.FirstOrDefault(port => port.id == p.id);
					NodeEditorUtility.AddNewNode<TestYieldNode>(func, "Yield", new Vector2(0, 100), node => {
						node.EnsureRegistered();
						func.Entry.exit.ConnectTo(node.enter);
						node.value.ConnectTo(paramPort);
					});
				});

				AssetDatabase.SaveAssets();

				var generated = GenerationUtility.GenerateCSharpScript(graph);
				if(generated == null) {
					failures.Add("Generation returned null.");
				}
				else {
					if(generated.errors != null && generated.errors.Count > 0) {
						foreach(var error in generated.errors) {
							failures.Add("Generation error: " + error.Message);
						}
					}
					var code = generated.ToScript();
					if(string.IsNullOrEmpty(code)) {
						failures.Add("Generated script is empty.");
					}
					else {
						CheckContains(failures, code, "T Identity<T>(T value)");
						CheckContains(failures, code, "T Max<T>(T a, T b) where T : System.IComparable");
						CheckContains(failures, code, "Identity<int>(5)");
						CheckContains(failures, code, "Identity<U>(value)");
						CheckContains(failures, code, "typeof(T)");
						CheckContains(failures, code, "T[] Array<T>(T[] values)");
						CheckContains(failures, code, "List<T> list");
						CheckContains(failures, code, "where T : new()");
						CheckContains(failures, code, "where T : class");
						CheckContains(failures, code, "where T : struct");
						CheckContains(failures, code, "class NestedGeneric");
						CheckContains(failures, code, "T NestedIdentity<T>(T value)");
						CheckContains(failures, code, "YieldOne<T>(T value)");
						CheckContains(failures, code, "EnumerableOne<T>(T value)");
						CheckContains(failures, code, "yield return value;");
						var compiled = GenerationUtility.CompileScript(code);
						if(compiled == null) {
							failures.Add("Compile returned null.");
						}
						else {
							var errors = compiled.errors == null ? new List<CompileResult.CompileError>() : compiled.errors.Where(e => e != null && !e.isWarning).ToList();
							if(errors.Count > 0 || !compiled.isSuccess) {
								var message = new StringBuilder("Generated code does not compile.");
								foreach(var error in errors) {
									message.Append("\n    (" + error.errorNumber + ") " + error.errorText + " at line " + error.errorLine);
								}
								failures.Add(message.ToString());
							}
						}
					}
				}

				// Copy/paste remap check.
				try {
					GraphEditorUtility.CopyPaste.CopyFunction(identity);
					var pasted = GraphEditorUtility.CopyPaste.PasteFunction(container);
					if(pasted == null) {
						failures.Add("PasteFunction returned null.");
					}
					else {
						if(pasted.genericParameters == null || pasted.genericParameters.Length != 1) {
							failures.Add("Pasted function did not keep its generic parameter.");
						}
						else {
							var pastedGp = pasted.genericParameters[0];
							if(pastedGp == null || pastedGp.owner != pasted) {
								failures.Add("Pasted generic parameter owner was not remapped to the pasted function.");
							}
							if(ReferenceEquals(pastedGp, identity.genericParameters[0])) {
								failures.Add("Pasted generic parameter was not duplicated.");
							}
							if(pasted.returnType == null || !(pasted.returnType.type is GenericParameterType returnGp) || returnGp.owner != pasted || returnGp.parameter != pastedGp) {
								failures.Add("Pasted return type generic parameter reference was not remapped.");
							}
							if(pasted.parameters.Count != 1 || !(pasted.parameters[0].Type is GenericParameterType paramGp) || paramGp.owner != pasted || paramGp.parameter != pastedGp) {
								failures.Add("Pasted parameter generic parameter reference was not remapped.");
							}
							if(pasted.Entry == null || pasted.Entry.GetTitle() != pasted.GetDisplayNameWithGenericParameters()) {
								failures.Add("Pasted function entry title does not include generic parameters.");
							}
						}
					}
				}
				catch(Exception ex) {
					failures.Add("Copy/paste remap check exception: " + ex);
				}

				// Interpreted runtime checks.
				try {
					var instance = RuntimeGraphUtility.InitializeObjectGraph(type, null);
					var identityResult = identity.Invoke(instance, new[] { typeof(int) }, new object[] { 5 });
					if(!object.Equals(identityResult, 5)) {
						failures.Add("Identity<int>(5) returned " + (identityResult ?? "null") + " instead of 5.");
					}
					var callerResult = caller.Invoke(instance);
					if(!object.Equals(callerResult, 5)) {
						failures.Add("Caller() returned " + (callerResult ?? "null") + " instead of 5.");
					}
					var callerGenericResult = callerGeneric.Invoke(instance, new[] { typeof(int) }, new object[] { 7 });
					if(!object.Equals(callerGenericResult, 7)) {
						failures.Add("CallerGeneric<int>(7) returned " + (callerGenericResult ?? "null") + " instead of 7.");
					}
					var typeOfResult = typeOf.Invoke(instance, new[] { typeof(int) }, null);
					if(!object.Equals(typeOfResult, typeof(int))) {
						failures.Add("TypeOf<int>() returned " + (typeOfResult ?? "null") + " instead of System.Int32.");
					}
					var arrayResult = arrayFunc.Invoke(instance, new[] { typeof(int) }, new object[] { new int[] { 1, 2 } });
					if(!(arrayResult is int[] array) || array.Length != 2 || array[0] != 1 || array[1] != 2) {
						failures.Add("Array<int>(...) did not return the input array.");
					}
					if(type.GetFunction("Identity", 1, typeof(int)) != identity) {
						failures.Add("Extensions.GetFunction did not match the generic function by generic arity.");
					}
					if(type.GetFunction("Identity", 0, typeof(int)) != null) {
						failures.Add("Extensions.GetFunction matched a generic function with the wrong generic arity.");
					}
					var maxResult = max.Invoke(instance, new[] { typeof(int) }, new object[] { 3, 4 });
					if(!object.Equals(maxResult, 3)) {
						failures.Add("Max<int>(3, 4) returned " + (maxResult ?? "null") + " instead of 3.");
					}
					var nestedInstance = RuntimeGraphUtility.InitializeObjectGraph(nestedType, null);
					var nestedResult = nestedIdentity.Invoke(nestedInstance, new[] { typeof(int) }, new object[] { 9 });
					if(!object.Equals(nestedResult, 9)) {
						failures.Add("NestedIdentity<int>(9) returned " + (nestedResult ?? "null") + " instead of 9.");
					}
					var yieldEnumerator = yieldOne.Invoke(instance, new[] { typeof(int) }, new object[] { 42 }) as IEnumerator<int>;
					if(yieldEnumerator == null) {
						failures.Add("YieldOne<int>(42) did not return IEnumerator<int>.");
					}
					else if(!yieldEnumerator.MoveNext() || !object.Equals(yieldEnumerator.Current, 42) || yieldEnumerator.MoveNext()) {
						failures.Add("YieldOne<int>(42) did not yield 42 exactly once.");
					}
					var enumerableResult = enumerableOne.Invoke(instance, new[] { typeof(int) }, new object[] { 7 }) as IEnumerable<int>;
					if(enumerableResult == null) {
						failures.Add("EnumerableOne<int>(7) did not return IEnumerable<int>.");
					}
					else {
						var values = enumerableResult.ToList();
						if(values.Count != 1 || values[0] != 7) {
							failures.Add("EnumerableOne<int>(7) did not enumerate 7 exactly once.");
						}
					}
				}
				catch(Exception ex) {
					failures.Add("Runtime check exception: " + ex);
				}

				// RuntimeGraphMethod generic metadata checks.
				try {
					var runtimeType = new RuntimeGraphType(type);
					var runtimeMethod = runtimeType.GetMethod("Identity", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static) as RuntimeGraphMethod;
					if(runtimeMethod == null) {
						failures.Add("RuntimeGraphType.GetMethod did not return the generic method definition.");
					}
					else {
						if(!runtimeMethod.IsGenericMethod || !runtimeMethod.IsGenericMethodDefinition || !runtimeMethod.ContainsGenericParameters || runtimeMethod.IsConstructedGenericMethod) {
							failures.Add("RuntimeGraphMethod did not report generic definition flags.");
						}
						if(runtimeMethod.ReturnType is not GenericParameterType || runtimeMethod.GetParameters().Length != 1 || runtimeMethod.GetParameters()[0].ParameterType is not GenericParameterType) {
							failures.Add("RuntimeGraphMethod definition did not expose generic parameter types.");
						}
						var definitionParameters = runtimeMethod.GetParameters();
						if(definitionParameters.Length == 1 && (definitionParameters[0].Member != runtimeMethod || definitionParameters[0].Position != 0)) {
							failures.Add("RuntimeGraphMethod definition parameter Member/Position was not set.");
						}
						if(runtimeMethod.ReturnParameter == null || runtimeMethod.ReturnParameter.Member != runtimeMethod || runtimeMethod.ReturnParameter.Position != -1 || runtimeMethod.ReturnParameter.ParameterType is not GenericParameterType) {
							failures.Add("RuntimeGraphMethod definition ReturnParameter metadata was not set.");
						}
						if(runtimeType.GetMethod("Identity", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static, null, new[] { typeof(int) }, null) != null) {
							failures.Add("RuntimeGraphType.GetMethod matched a generic definition with a concrete parameter type.");
						}
						var ownGenericParameter = runtimeMethod.GetGenericArguments()[0];
						if(runtimeType.GetMethod("Identity", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static, null, new[] { ownGenericParameter }, null) != runtimeMethod) {
							failures.Add("RuntimeGraphType.GetMethod did not match the generic definition with its own generic parameter type.");
						}
						if(!ReferenceEquals(runtimeMethod.MakeGenericMethod(ownGenericParameter), runtimeMethod)) {
							failures.Add("RuntimeGraphMethod.MakeGenericMethod with its own generic parameter did not return the definition.");
						}
						var boundMethod = runtimeMethod.MakeGenericMethod(typeof(int));
						if(boundMethod.IsGenericMethodDefinition || !boundMethod.IsConstructedGenericMethod || boundMethod.ContainsGenericParameters) {
							failures.Add("RuntimeGraphMethod.MakeGenericMethod returned incorrect constructed flags.");
						}
						if(boundMethod.ReturnType != typeof(int)) {
							failures.Add("RuntimeGraphMethod.MakeGenericMethod(typeof(int)).ReturnType was " + boundMethod.ReturnType + " instead of System.Int32.");
						}
						var boundParameters = boundMethod.GetParameters();
						if(boundParameters.Length != 1 || boundParameters[0].ParameterType != typeof(int) || boundParameters[0].Member != boundMethod || boundParameters[0].Position != 0) {
							failures.Add("RuntimeGraphMethod.MakeGenericMethod(typeof(int)) parameters were not substituted.");
						}
						if(boundMethod.ReturnParameter == null || boundMethod.ReturnParameter.ParameterType != typeof(int) || boundMethod.ReturnParameter.Member != boundMethod) {
							failures.Add("RuntimeGraphMethod.MakeGenericMethod(typeof(int)) ReturnParameter was not substituted.");
						}
						if(boundMethod.GetGenericMethodDefinition() != runtimeMethod) {
							failures.Add("RuntimeGraphMethod.GetGenericMethodDefinition did not return the definition.");
						}
						if(!boundMethod.ToString().Contains("Int32 Identity[Int32](Int32)")) {
							failures.Add("RuntimeGraphMethod.ToString did not match real reflection format: " + boundMethod);
						}
						var invokeResult = boundMethod.Invoke(null, new object[] { 5 });
						if(!object.Equals(invokeResult, 5)) {
							failures.Add("RuntimeGraphMethod.MakeGenericMethod(typeof(int)).Invoke returned " + (invokeResult ?? "null") + " instead of 5.");
						}
						var nonGenericMethod = runtimeType.GetMethod("Caller", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static) as RuntimeGraphMethod;
						if(nonGenericMethod == null || nonGenericMethod.IsGenericMethod || nonGenericMethod.ContainsGenericParameters) {
							failures.Add("RuntimeGraphType.GetMethod did not return the non-generic method.");
						}
						else {
							bool threw = false;
							try { nonGenericMethod.GetGenericMethodDefinition(); } catch(InvalidOperationException) { threw = true; }
							if(!threw) {
								failures.Add("RuntimeGraphMethod.GetGenericMethodDefinition did not throw for a non-generic method.");
							}
							threw = false;
							try { nonGenericMethod.MakeGenericMethod(typeof(int)); } catch(InvalidOperationException) { threw = true; }
							if(!threw) {
								failures.Add("RuntimeGraphMethod.MakeGenericMethod did not throw for a non-generic method.");
							}
						}
					}
				}
				catch(Exception ex) {
					failures.Add("RuntimeGraphMethod check exception: " + ex);
				}

				// Generic parameter constraint copying and native generic parameter substitution checks.
				try {
					var constraintMethod = typeof(GenericFunctionCompileCheck).GetMethod(nameof(ConstraintSource), BindingFlags.NonPublic | BindingFlags.Static);
					var constraintArgs = constraintMethod.GetGenericArguments();
					var classGp = GenericParameterData.CreateFrom(constraintArgs[0]);
					if(!classGp.classConstraint || classGp.structConstraint || classGp.newConstraint || classGp.typeConstraint == null || classGp.typeConstraint.type != typeof(IDisposable)) {
						failures.Add("CreateFrom did not copy class + interface constraints.");
					}
					var structGp = GenericParameterData.CreateFrom(constraintArgs[1]);
					if(!structGp.structConstraint || structGp.classConstraint || structGp.newConstraint || structGp.typeConstraint == null || structGp.typeConstraint.type != typeof(IComparable)) {
						failures.Add("CreateFrom did not copy struct + interface constraints.");
					}
					var newGp = GenericParameterData.CreateFrom(constraintArgs[2]);
					if(!newGp.newConstraint || newGp.classConstraint || newGp.structConstraint || (newGp.typeConstraint != null && newGp.typeConstraint.isAssigned)) {
						failures.Add("CreateFrom did not copy new() constraint.");
					}
					if(GenericParameterData.GetUnsupportedConstraintMessage(constraintArgs[3]) == null) {
						failures.Add("GetUnsupportedConstraintMessage did not reject generic constraint referencing a generic parameter.");
					}
					var arrayOfMethod = typeof(GenericFunctionCompileCheck).GetMethod(nameof(ArrayOf), BindingFlags.NonPublic | BindingFlags.Static);
					var arrayOfArgs = arrayOfMethod.GetGenericArguments();
					var arrayGp = GenericParameterData.CreateFrom(arrayOfArgs[0]);
					var substitutedReturn = GenericParameterData.SubstituteGenericParameters(arrayOfMethod.ReturnType, arrayOfArgs, new[] { (Type)arrayGp.genericType });
					if(!substitutedReturn.IsArray || substitutedReturn.GetElementType() != arrayGp.genericType) {
						failures.Add("SubstituteGenericParameters did not substitute T[] return type.");
					}
					var listParam = arrayOfMethod.GetParameters()[0].ParameterType;
					var substitutedList = GenericParameterData.SubstituteGenericParameters(listParam, arrayOfArgs, new[] { (Type)arrayGp.genericType });
					if(!substitutedList.IsGenericType || substitutedList.GetGenericTypeDefinition() != typeof(List<>) || substitutedList.GetGenericArguments()[0] != arrayGp.genericType) {
						failures.Add("SubstituteGenericParameters did not substitute List<T> parameter type.");
					}
					var substitutedValue = GenericParameterData.SubstituteGenericParameters(arrayOfMethod.GetParameters()[1].ParameterType, arrayOfArgs, new[] { (Type)arrayGp.genericType });
					if(substitutedValue != arrayGp.genericType) {
						failures.Add("SubstituteGenericParameters did not substitute T parameter type.");
					}
					var serializedSubstituted = new SerializedType(substitutedReturn);
					if(!serializedSubstituted.HasGenericParameterReference()) {
						failures.Add("Substituted T[] did not serialize as a generic parameter reference.");
					}
				}
				catch(Exception ex) {
					failures.Add("Generic parameter helper check exception: " + ex);
				}

				// Generic override GetBaseDefinition checks.
				try {
					var overrideFunction = new Function("Echo", typeof(void));
					overrideFunction.modifier.SetOverride();
					var overrideGp = new GenericParameterData("T") { owner = overrideFunction };
					overrideFunction.genericParameters = new[] { overrideGp };
					overrideFunction.returnType = overrideGp.genericType;
					overrideFunction.parameters = new List<ParameterData> { new ParameterData("value", overrideGp.genericType) };
					var overrideMethod = new RuntimeGraphMethod(new OverrideTestRuntimeType(), new FunctionRef(overrideFunction));
					var baseDefinition = typeof(GenericOverrideBase).GetMethod("Echo");
					if(overrideMethod.GetBaseDefinition() != baseDefinition) {
						failures.Add("RuntimeGraphMethod.GetBaseDefinition did not find the generic base definition.");
					}
					var constructedOverride = overrideMethod.MakeGenericMethod(typeof(int));
					if(constructedOverride.GetBaseDefinition() != baseDefinition) {
						failures.Add("Constructed RuntimeGraphMethod.GetBaseDefinition did not return the generic base definition.");
					}
				}
				catch(Exception ex) {
					failures.Add("Generic override GetBaseDefinition check exception: " + ex);
				}

				// Runtime limitation check: generic calls on IRuntimeFunction are rejected with a clear error.
				try {
					var runtimeFunction = new Function("RuntimeGeneric", typeof(void));
					var runtimeGp = new GenericParameterData("T") { owner = runtimeFunction };
					runtimeFunction.genericParameters = new[] { runtimeGp };
					runtimeFunction.returnType = runtimeGp.genericType;
					runtimeFunction.parameters = new List<ParameterData> { new ParameterData("value", runtimeGp.genericType) };
					var runtimeGenericMethod = new RuntimeGraphMethod(null, new FunctionRef(runtimeFunction)).MakeGenericMethod(typeof(int));
					bool runtimeThrew = false;
					try {
						runtimeGenericMethod.Invoke(new FakeRuntimeFunction(), new object[] { 5 });
					}
					catch(NotSupportedException) {
						runtimeThrew = true;
					}
					if(!runtimeThrew) {
						failures.Add("RuntimeGraphMethod.Invoke did not reject generic calls on IRuntimeFunction.");
					}
				}
				catch(Exception ex) {
					failures.Add("Runtime limitation check exception: " + ex);
				}

				// Serialization round-trip and generic conversion checks.
				try {
					AssetDatabase.SaveAssets();
					var assetPath = TempFolder + "/GenericSource.asset";
					AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
					var reloaded = AssetDatabase.LoadAssetAtPath<ScriptGraph>(assetPath);
					if(reloaded == null) {
						failures.Add("Reloaded graph asset was null.");
					}
					else {
						var reloadedType = reloaded.TypeList.GetTypes().OfType<ClassScript>().FirstOrDefault(t => t.name == "GenericClass");
						var reloadedIdentity = reloadedType?.GraphData?.functionContainer?.GetObjects()?.FirstOrDefault(f => f.name == "Identity");
						if(reloadedType == null) {
							failures.Add("Reloaded graph did not contain GenericClass.");
						}
						else if(reloadedIdentity == null) {
							failures.Add("Reloaded graph did not contain Identity.");
						}
						else {
							if(reloadedIdentity.genericParameters == null || reloadedIdentity.genericParameters.Length != 1) {
								failures.Add("Reloaded Identity did not keep its generic parameter.");
							}
							else {
								var gp = reloadedIdentity.genericParameters[0];
								if(gp.owner != reloadedIdentity) {
									failures.Add("Reloaded generic parameter owner was not restored.");
								}
								if(!(reloadedIdentity.returnType.type is GenericParameterType returnGp) || returnGp.parameter != gp) {
									failures.Add("Reloaded return type generic parameter reference was not restored.");
								}
								if(reloadedIdentity.parameters.Count != 1 || !(reloadedIdentity.parameters[0].Type is GenericParameterType paramGp) || paramGp.parameter != gp) {
									failures.Add("Reloaded parameter generic parameter reference was not restored.");
								}
							}
							GraphEditorUtility.ConvertGenericParametersToConstraints(reloadedType);
							if(reloadedIdentity.returnType.type != typeof(object)) {
								failures.Add("ConvertGenericParametersToConstraints did not convert the return type to object.");
							}
							if(reloadedIdentity.parameters.Count != 1 || reloadedIdentity.parameters[0].Type != typeof(object)) {
								failures.Add("ConvertGenericParametersToConstraints did not convert the parameter type to object.");
							}
						}
					}
				}
				catch(Exception ex) {
					failures.Add("Serialization/conversion check exception: " + ex);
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

		static void CheckContains(List<string> failures, string code, string expected) {
			if(!code.Contains(expected)) {
				failures.Add("Generated code does not contain: " + expected);
			}
		}
	}
}
#endif
