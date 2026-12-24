using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MaxyGames.UNode.Editors {
	/// <summary>
	/// Copy and paste for script graph types (class, interface, enum) between script graphs.
	/// The clipboard stores a detached template instance, never a live asset reference.
	/// </summary>
	public static class ScriptTypeClipboardUtility {
		static Object template;

		public static bool HasCopied => template != null;

		public static bool Copy(IScriptGraphType source) {
			if(source == null || source is not Object sourceObject)
				return false;
			Clear();
			template = Object.Instantiate(sourceObject);
			template.name = sourceObject.name + "_clipboard";
			if(sourceObject is GraphAsset sourceGraphAsset && template is GraphAsset templateGraphAsset) {
				bool rebound = false;
				try {
					RebindSerializedGraph(sourceGraphAsset, templateGraphAsset);
					rebound = templateGraphAsset.GraphData != null;
				}
				catch(Exception ex) {
					Debug.LogException(ex);
				}
				if(!rebound) {
					Debug.LogWarning("Copied script type graph data could not be re-bound; kept signature-only data.");
					CreateSignatureOnlyGraph(sourceGraphAsset, templateGraphAsset);
				}
			}
			GraphEditorUtility.CopyPaste.SetExternalClipboard(GraphEditorUtility.CopyPaste.ClipboardKind.ScriptType);
			return true;
		}

		public static bool CanPaste(IScriptGraph target) {
			return template != null &&
				target != null &&
				GraphEditorUtility.CopyPaste.CopiedKind == GraphEditorUtility.CopyPaste.ClipboardKind.ScriptType;
		}

		public static IScriptGraphType Paste(IScriptGraph target) {
			if(!CanPaste(target))
				return null;
			var targetObject = target as Object;
			if(targetObject == null || target.TypeList == null)
				return null;
			var source = template;
			var clone = Object.Instantiate(source);
			var cloneType = clone as IScriptGraphType;
			if(cloneType == null) {
				Object.DestroyImmediate(clone);
				return null;
			}
			if(source is GraphAsset sourceGraphAsset && clone is GraphAsset cloneGraphAsset) {
				bool rebound = false;
				Exception rebindError = null;
				try {
					RebindSerializedGraph(sourceGraphAsset, cloneGraphAsset);
					rebound = cloneGraphAsset.GraphData != null;
				}
				catch(Exception ex) {
					rebindError = ex;
					Debug.LogException(ex);
				}
				if(!rebound) {
					if(rebindError != null) {
						Debug.LogWarning("Pasted script type graph data could not be re-bound; kept signature-only data. " + rebindError.Message);
					}
					else {
						Debug.LogWarning("Pasted script type graph data could not be re-bound; kept signature-only data.");
					}
					CreateSignatureOnlyGraph(sourceGraphAsset, cloneGraphAsset);
				}
			}
			string baseName = source.name;
			if(baseName.EndsWith("_clipboard")) {
				baseName = baseName.Substring(0, baseName.Length - "_clipboard".Length);
			}
			string candidate = baseName + "_clone";
			int index = 1;
			var existing = new HashSet<string>();
			foreach(var type in target.TypeList.GetTypes()) {
				if(type is Object obj && obj != null) {
					existing.Add(obj.name);
				}
			}
			while(existing.Contains(candidate)) {
				candidate = baseName + "_clone" + (++index);
			}
			clone.name = candidate;
			if(cloneType.ScriptTypeData != null) {
				cloneType.ScriptTypeData.scriptGraph = target;
			}
			uNodeEditorUtility.RegisterUndo(targetObject, "Paste Script Type");
			target.TypeList.AddType(cloneType, target);
			Undo.RegisterCreatedObjectUndo(clone, "Paste Script Type");
			AssetDatabase.AddObjectToAsset(clone, targetObject);
			AssetDatabase.SaveAssetIfDirty(targetObject);
			return cloneType;
		}

		public static void Clear() {
			if(template != null) {
				Object.DestroyImmediate(template);
				template = null;
			}
		}

		static void RebindSerializedGraph(GraphAsset source, GraphAsset destination) {
			var field = typeof(GraphAsset).GetField("m_serializedGraph", BindingFlags.Instance | BindingFlags.NonPublic);
			if(field == null)
				throw new MissingFieldException(typeof(GraphAsset).FullName, "m_serializedGraph");
			field.SetValue(destination, new SerializedGraph());
			SerializedGraph.Copy(source.serializedGraph, destination.serializedGraph, source, destination);
		}

		/// <summary>
		/// Rebuild an empty graph with the same member signatures as the source graph.
		/// Used when the copied serialized graph data cannot be re-bound to the new asset.
		/// </summary>
		static void CreateSignatureOnlyGraph(GraphAsset source, GraphAsset destination) {
			var field = typeof(GraphAsset).GetField("m_serializedGraph", BindingFlags.Instance | BindingFlags.NonPublic);
			if(field == null)
				return;
			field.SetValue(destination, new SerializedGraph());
			Graph sourceGraph = null;
			try {
				sourceGraph = source != null ? source.GraphData : null;
			}
			catch(Exception ex) {
				Debug.LogException(ex);
			}
			Graph targetGraph;
			try {
				targetGraph = destination.GraphData;
			}
			catch(Exception ex) {
				Debug.LogException(ex);
				return;
			}
			if(targetGraph == null)
				return;
			if(sourceGraph == null)
				return;
			targetGraph.name = sourceGraph.name;
			targetGraph.attributes = DuplicateAttributes(sourceGraph.attributes);

			var sourceVariables = sourceGraph.GetObjectInChildren<VariableContainer>();
			if(sourceVariables != null) {
				var targetContainer = targetGraph.variableContainer;
				foreach(var variable in sourceVariables.GetObjects(true)) {
					if(variable == null)
						continue;
					targetContainer.AddChild(new Variable() {
						name = variable.name,
						comment = variable.comment,
						serializedValue = variable.serializedValue != null ? SerializerUtility.Duplicate(variable.serializedValue) : new SerializedValue(),
						modifier = variable.modifier != null ? SerializerUtility.Duplicate(variable.modifier) : new FieldModifier(),
						attributes = DuplicateAttributes(variable.attributes),
						alwaysOverride = variable.alwaysOverride,
						resetOnEnter = variable.resetOnEnter,
					});
				}
			}

			var sourceProperties = sourceGraph.GetObjectInChildren<PropertyContainer>();
			if(sourceProperties != null) {
				var targetContainer = targetGraph.propertyContainer;
				foreach(var property in sourceProperties.GetObjects(true)) {
					if(property == null)
						continue;
					var newProperty = new Property() {
						name = property.name,
						comment = property.comment,
						type = property.type != null ? new SerializedType(property.type) : new SerializedType(typeof(object)),
						modifier = property.modifier != null ? SerializerUtility.Duplicate(property.modifier) : new PropertyModifier(),
						getterModifier = property.getterModifier != null ? SerializerUtility.Duplicate(property.getterModifier) : new FunctionModifier(),
						setterModifier = property.setterModifier != null ? SerializerUtility.Duplicate(property.setterModifier) : new FunctionModifier(),
						accessor = property.accessor,
						attributes = DuplicateAttributes(property.attributes),
						fieldAttributes = DuplicateAttributes(property.fieldAttributes),
						getterAttributes = DuplicateAttributes(property.getterAttributes),
						setterAttributes = DuplicateAttributes(property.setterAttributes),
					};
					targetContainer.AddChild(newProperty);
					if(property.getRoot != null) {
						newProperty.getRoot = CloneFunctionSignature(property.getRoot, newProperty);
					}
					if(property.setRoot != null) {
						newProperty.setRoot = CloneFunctionSignature(property.setRoot, newProperty);
					}
				}
			}

			var sourceFunctions = sourceGraph.GetObjectInChildren<FunctionContainer>();
			if(sourceFunctions != null) {
				var targetContainer = targetGraph.functionContainer;
				foreach(var function in sourceFunctions.GetObjects(true)) {
					if(function == null)
						continue;
					CloneFunctionSignature(function, targetContainer);
				}
			}

			var sourceConstructors = sourceGraph.GetObjectInChildren<ConstructorContainer>();
			if(sourceConstructors != null) {
				var targetContainer = targetGraph.constructorContainer;
				foreach(var constructor in sourceConstructors.GetObjects(true)) {
					if(constructor == null)
						continue;
					var newConstructor = new Constructor() {
						name = constructor.name,
						comment = constructor.comment,
						parameters = DuplicateParameters(constructor.parameters),
						modifier = constructor.modifier != null ? SerializerUtility.Duplicate(constructor.modifier) : new ConstructorModifier(),
						InitializerType = constructor.InitializerType,
					};
					targetContainer.AddChild(newConstructor);
					newConstructor.Entry.EnsureRegistered();
				}
			}

			var sourceMain = sourceGraph.GetObjectInChildren<MainGraphContainer>();
			var targetMain = targetGraph.mainGraphContainer;
			if(sourceMain != null && targetMain != null) {
				targetMain.name = sourceMain.name;
				targetMain.comment = sourceMain.comment;
			}

			var sourceEventGraphs = sourceGraph.GetObjectInChildren<EventGraphContainer>();
			if(sourceEventGraphs != null) {
				var targetContainer = targetGraph.eventGraphContainer;
				foreach(var sourceContainer in sourceEventGraphs.GetObjects(false)) {
					if(sourceContainer == null || sourceContainer is MainGraphContainer)
						continue;
					NodeContainer newContainer;
					try {
						newContainer = ReflectionUtils.CreateInstance(sourceContainer.GetType()) as NodeContainer;
					}
					catch(Exception ex) {
						Debug.LogException(ex);
						newContainer = null;
					}
					if(newContainer == null)
						continue;
					newContainer.name = sourceContainer.name;
					newContainer.comment = sourceContainer.comment;
					targetContainer.AddChild(newContainer);
					if(newContainer is NodeContainerWithEntry containerWithEntry) {
						var entry = containerWithEntry.Entry;
						if(entry != null && entry.nodeObject != null) {
							entry.nodeObject.EnsureRegistered();
						}
					}
				}
			}
		}

		static Function CloneFunctionSignature(Function source, UGraphElement parent) {
			var function = new Function() {
				name = source.name,
				comment = source.comment,
				modifier = source.modifier != null ? SerializerUtility.Duplicate(source.modifier) : new FunctionModifier(),
				returnType = source.returnType != null ? new SerializedType(source.returnType) : new SerializedType(typeof(void)),
				parameters = DuplicateParameters(source.parameters),
				genericParameters = DuplicateGenericParameters(source.genericParameters),
				attributes = DuplicateAttributes(source.attributes),
			};
			parent.AddChild(function);
			function.Entry.EnsureRegistered();
			return function;
		}

		static List<ParameterData> DuplicateParameters(List<ParameterData> source) {
			if(source == null || source.Count == 0)
				return new List<ParameterData>();
			return SerializerUtility.Duplicate(source) ?? new List<ParameterData>();
		}

		static GenericParameterData[] DuplicateGenericParameters(GenericParameterData[] source) {
			if(source == null || source.Length == 0)
				return new GenericParameterData[0];
			return SerializerUtility.Duplicate(source) ?? new GenericParameterData[0];
		}

		static List<AttributeData> DuplicateAttributes(List<AttributeData> source) {
			if(source == null || source.Count == 0)
				return new List<AttributeData>();
			return SerializerUtility.Duplicate(source) ?? new List<AttributeData>();
		}
	}
}
