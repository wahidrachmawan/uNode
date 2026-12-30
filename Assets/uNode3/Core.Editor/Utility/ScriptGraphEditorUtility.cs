using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MaxyGames.UNode.Editors {
	/// <summary>
	/// A graph element that references a script type, used for rename and delete checks.
	/// </summary>
	public sealed class ScriptTypeReference {
		public Object asset;
		public UGraphElement element;
		public string description;

		public override string ToString() {
			return description ?? string.Empty;
		}
	}

	/// <summary>
	/// Editor operations for ScriptGraph types, including nested types.
	/// </summary>
	public static class ScriptGraphEditorUtility {
		/// <summary>
		/// Create a new script type in a ScriptGraph. When parent is set, the type is nested in that parent.
		/// </summary>
		public static IScriptGraphType CreateScriptType(IScriptGraph scriptGraph, Type type, IScriptGraphType parent = null, string baseName = null, bool isStruct = false) {
			if(scriptGraph == null)
				throw new ArgumentNullException(nameof(scriptGraph));
			if(type == null)
				throw new ArgumentNullException(nameof(type));
			var scriptGraphObject = scriptGraph as Object;
			if(scriptGraphObject == null)
				throw new InvalidOperationException("ScriptGraph must be a UnityEngine.Object.");
			if(parent != null) {
				if(!parent.CanHaveNestedTypes())
					throw new InvalidOperationException($"Type '{parent.ScriptName}' cannot contain nested types.");
				if(!ReferenceEquals(parent.ScriptTypeData?.scriptGraph, scriptGraph))
					throw new InvalidOperationException("Parent type must be in the same ScriptGraph.");
			}
			bool structType = isStruct || (type == typeof(ClassScript) && baseName != null && baseName.IndexOf("struct", StringComparison.OrdinalIgnoreCase) >= 0);
			var newAsset = ScriptableObject.CreateInstance(type) as IScriptGraphType;
			var newAssetObject = newAsset as Object;
			if(newAsset == null || newAssetObject == null || newAsset.ScriptTypeData == null) {
				if(newAssetObject != null)
					Object.DestroyImmediate(newAssetObject);
				throw new InvalidOperationException($"Cannot create script type: {type}");
			}
			if(structType && newAsset is ClassScript classScript) {
				classScript.inheritType = typeof(ValueType);
			}
			bool keepDefaultName = parent == null && scriptGraph.TypeList.references.Count == 0 && string.IsNullOrEmpty(baseName);
			if(!keepDefaultName) {
				if(string.IsNullOrEmpty(baseName)) {
					if(type == typeof(ClassScript))
						baseName = structType ? "newStruct" : "newClass";
					else if(type == typeof(InterfaceScript))
						baseName = "newInterface";
					else if(type == typeof(EnumScript))
						baseName = "newEnum";
					else
						baseName = "newType";
				}
				newAssetObject.name = GetUniqueName(scriptGraph, parent, baseName);
			}
			var validationError = newAsset.GetValidationError();
			if(!string.IsNullOrEmpty(validationError)) {
				Object.DestroyImmediate(newAssetObject);
				throw new InvalidOperationException(validationError);
			}
			uNodeEditorUtility.RegisterUndo(scriptGraphObject, "Create Script Type");
			Undo.RegisterCreatedObjectUndo(newAssetObject, "Create Script Type");
			AssetDatabase.AddObjectToAsset(newAssetObject, scriptGraphObject);
			scriptGraph.TypeList.AddType(newAsset, scriptGraph, parent);
			AssetDatabase.SaveAssetIfDirty(scriptGraphObject);
			return newAsset;
		}

		/// <summary>
		/// Rename a script type and keep its generated metadata and same-graph native references in sync.
		/// Returns false with an error message when the candidate name is invalid.
		/// </summary>
		public static bool TryRenameScriptType(IScriptGraph scriptGraph, IScriptGraphType type, string newName, out string error, out List<ScriptTypeReference> externalCompiledReferences) {
			error = null;
			externalCompiledReferences = new List<ScriptTypeReference>();
			if(scriptGraph == null) {
				error = "ScriptGraph is null.";
				return false;
			}
			if(type == null) {
				error = "Script type is null.";
				return false;
			}
			var scriptGraphObject = scriptGraph as Object;
			var typeObject = type as Object;
			if(scriptGraphObject == null || typeObject == null) {
				error = "Script type must be a UnityEngine.Object.";
				return false;
			}
			if(!ReferenceEquals(type.ScriptTypeData?.scriptGraph, scriptGraph)) {
				error = "Script type must belong to the ScriptGraph.";
				return false;
			}
			var oldName = type.ScriptName;
			if(string.IsNullOrEmpty(newName)) {
				error = "Type name cannot be empty.";
				return false;
			}
			if(newName == oldName) {
				error = "The new name is the same as the current name.";
				return false;
			}
			error = type.GetValidationError(newName);
			if(!string.IsNullOrEmpty(error))
				return false;

			var subtree = CollectSubtree(type);
			var items = new List<(IScriptGraphType item, string oldReflection, string oldFull)>(subtree.Count);
			var oldNames = new HashSet<string>();
			foreach(var item in subtree) {
				var oldReflection = item.GetReflectionFullName();
				var oldFull = item.GetFullTypeName();
				items.Add((item, oldReflection, oldFull));
				oldNames.Add(oldReflection);
				oldNames.Add(oldFull);
			}
			externalCompiledReferences = FindNativeTypeReferences(scriptGraph, oldNames, includeSameGraph: false);

			Undo.IncrementCurrentGroup();
			int group = Undo.GetCurrentGroup();
			Undo.SetCurrentGroupName("Rename Script Type: " + oldName);
			uNodeEditorUtility.RegisterUndo(scriptGraphObject, "Rename Script Type: " + oldName);
			foreach(var item in subtree) {
				if(item is Object itemObject)
					uNodeEditorUtility.RegisterUndo(itemObject, "Rename Script Type: " + oldName);
			}

			typeObject.name = newName;
			if(type is IGraph graph && graph.GraphData != null) {
				graph.GraphData.name = newName;
			}

			foreach(var entry in items) {
				var newReflection = entry.item.GetReflectionFullName();
				var newFull = entry.item.GetFullTypeName();
				if(entry.item is ITypeWithScriptData typeWithData && typeWithData.ScriptData != null) {
					var selfData = typeWithData.ScriptData.selfTypeData;
					if(selfData != null && selfData.typeName == entry.oldReflection) {
						selfData.typeName = newReflection;
					}
				}
				if(entry.item.ScriptTypeData != null && !string.IsNullOrEmpty(entry.item.ScriptTypeData.typeName)) {
					if(entry.item.ScriptTypeData.typeName == entry.oldReflection) {
						entry.item.ScriptTypeData.typeName = newReflection;
					}
					else if(entry.item.ScriptTypeData.typeName == entry.oldFull) {
						entry.item.ScriptTypeData.typeName = newFull;
					}
				}
				if(entry.item is Object itemObject)
					uNodeEditorUtility.MarkDirty(itemObject);
			}
			uNodeEditorUtility.MarkDirty(scriptGraphObject);
			Undo.CollapseUndoOperations(group);
			AssetDatabase.SaveAssetIfDirty(scriptGraphObject);
			return true;
		}

		/// <summary>
		/// Find graph elements that reference a script type or any of its nested descendants.
		/// </summary>
		public static List<ScriptTypeReference> FindScriptTypeReferences(IScriptGraph scriptGraph, IScriptGraphType type) {
			var result = new List<ScriptTypeReference>();
			if(type == null)
				return result;
			var subtree = CollectSubtree(type);
			var subtreeObjects = new HashSet<Object>();
			var typeNames = new HashSet<string>();
			foreach(var item in subtree) {
				if(item is Object itemObject)
					subtreeObjects.Add(itemObject);
				typeNames.Add(item.GetReflectionFullName());
				typeNames.Add(item.GetFullTypeName());
			}
			var seen = new HashSet<string>();
			void ScanGraph(IGraph graph) {
				if(graph == null)
					return;
				if(graph is Object owner && subtreeObjects.Contains(owner))
					return;
				var graphData = graph.GraphData;
				if(graphData == null)
					return;
				graphData.ForeachInChildrens(element => {
					if(element == null)
						return;
					GraphEditorUtility.Analizer.AnalizeObject(element, obj => {
						if(obj is Object unityObject && subtreeObjects.Contains(unityObject)) {
							AddReference(result, seen, element, "references " + (unityObject as IScriptGraphType)?.GetDisplayTypeName());
						}
						else if(obj is SerializedType serializedType && serializedType.typeKind == SerializedTypeKind.Native && typeNames.Contains(serializedType.typeName)) {
							AddReference(result, seen, element, "uses compiled type " + serializedType.typeName);
						}
						return false;
					});
				}, true);
			}
			foreach(var asset in GraphEditorUtility.FindAllGraphAssets()) {
				if(asset is IScriptGraph sg) {
					foreach(var scriptType in sg.TypeList) {
						if(scriptType is IGraph graph) {
							try {
								ScanGraph(graph);
							}
							catch(Exception ex) {
								Debug.LogException(ex, scriptType as Object);
							}
						}
					}
				}
				else if(asset is IGraph graph) {
					try {
						ScanGraph(graph);
					}
					catch(Exception ex) {
						Debug.LogException(ex, asset);
					}
				}
			}
			return result;
		}

		/// <summary>
		/// Format references for a confirmation dialog or log message.
		/// </summary>
		public static string FormatReferenceList(List<ScriptTypeReference> references, int max = 10) {
			if(references == null || references.Count == 0)
				return string.Empty;
			var lines = new List<string>();
			for(int i = 0; i < references.Count && i < max; i++) {
				lines.Add("- " + references[i].description);
			}
			if(references.Count > max) {
				lines.Add($"- ... and {references.Count - max} more");
			}
			return string.Join("\n", lines);
		}

		static List<ScriptTypeReference> FindNativeTypeReferences(IScriptGraph scriptGraph, HashSet<string> typeNames, bool includeSameGraph) {
			var result = new List<ScriptTypeReference>();
			if(typeNames == null || typeNames.Count == 0)
				return result;
			var seen = new HashSet<string>();
			void ScanGraph(IGraph graph, IScriptGraph ownerScriptGraph) {
				if(graph == null)
					return;
				if(!includeSameGraph && ownerScriptGraph != null && ReferenceEquals(ownerScriptGraph, scriptGraph))
					return;
				var graphData = graph.GraphData;
				if(graphData == null)
					return;
				graphData.ForeachInChildrens(element => {
					if(element == null)
						return;
					GraphEditorUtility.Analizer.AnalizeObject(element, obj => {
						if(obj is SerializedType serializedType && serializedType.typeKind == SerializedTypeKind.Native && typeNames.Contains(serializedType.typeName)) {
							AddReference(result, seen, element, "uses compiled type " + serializedType.typeName);
						}
						return false;
					});
				}, true);
			}
			foreach(var asset in GraphEditorUtility.FindAllGraphAssets()) {
				if(asset is IScriptGraph sg) {
					foreach(var scriptType in sg.TypeList) {
						if(scriptType is IGraph graph) {
							try {
								ScanGraph(graph, sg);
							}
							catch(Exception ex) {
								Debug.LogException(ex, scriptType as Object);
							}
						}
					}
				}
				else if(asset is IGraph graph) {
					try {
						ScanGraph(graph, null);
					}
					catch(Exception ex) {
						Debug.LogException(ex, asset);
					}
				}
			}
			return result;
		}

		static void AddReference(List<ScriptTypeReference> result, HashSet<string> seen, UGraphElement element, string detail) {
			string key = element.GetHashCode() + "|" + detail;
			if(!seen.Add(key))
				return;
			result.Add(new ScriptTypeReference() {
				asset = GetMainAsset(element),
				element = element,
				description = DescribeReference(element, detail)
			});
		}

		static Object GetMainAsset(UGraphElement element) {
			var graph = element?.graphContainer as Object;
			if(graph == null)
				return null;
			var path = AssetDatabase.GetAssetPath(graph);
			if(string.IsNullOrEmpty(path))
				return graph;
			return AssetDatabase.LoadMainAssetAtPath(path) ?? graph;
		}

		static string DescribeReference(UGraphElement element, string detail) {
			var graph = element?.graphContainer;
			string assetName = "Unknown asset";
			var mainAsset = GetMainAsset(element);
			if(mainAsset != null) {
				assetName = mainAsset.name;
			}
			else if(graph is Object graphObject && !string.IsNullOrEmpty(graphObject.name)) {
				assetName = graphObject.name;
			}
			string graphName = graph is IScriptGraphType scriptType
				? scriptType.GetDisplayTypeName()
				: graph != null ? graph.GetGraphName() : "Unknown graph";
			string path = GetElementPath(element);
			string suffix = string.IsNullOrEmpty(detail) ? string.Empty : " (" + detail + ")";
			return $"{assetName} > {graphName} > {path}{suffix}";
		}

		static string GetElementPath(UGraphElement element) {
			var names = new List<string>();
			var current = element;
			int guard = 0;
			while(current != null && guard++ < 32) {
				string name = current is IPrettyName prettyName ? prettyName.GetPrettyName() : current.name;
				if(!string.IsNullOrEmpty(name))
					names.Add(name);
				current = current.parent;
			}
			names.Reverse();
			return names.Count > 0 ? string.Join(" > ", names) : "(unknown)";
		}

		/// <summary>
		/// Remove a script type and all of its nested types.
		/// When force is false, removal is refused if any graph element references the type or its descendants.
		/// </summary>
		public static bool RemoveScriptType(IScriptGraph scriptGraph, IScriptGraphType type, bool force = false) {
			if(scriptGraph == null || type == null)
				return false;
			var scriptGraphObject = scriptGraph as Object;
			if(scriptGraphObject == null)
				return false;
			if(!force) {
				var references = FindScriptTypeReferences(scriptGraph, type);
				if(references.Count > 0) {
					Debug.LogWarning($"Cannot remove script type '{type.ScriptName}' because it is referenced by:\n" + FormatReferenceList(references));
					return false;
				}
			}
			var toRemove = new List<IScriptGraphType>();
			CollectWithDescendants(type, toRemove);
			Undo.IncrementCurrentGroup();
			int group = Undo.GetCurrentGroup();
			Undo.SetCurrentGroupName("Remove Script Type: " + type.ScriptName);
			Undo.RegisterFullObjectHierarchyUndo(scriptGraphObject, "Remove Script Type");
			foreach(var item in toRemove) {
				if(item is Object itemObject && itemObject != null) {
					Undo.RegisterCompleteObjectUndo(itemObject, "Remove Script Type");
					scriptGraph.TypeList.RemoveType(item);
					Undo.DestroyObjectImmediate(itemObject);
				}
				else {
					scriptGraph.TypeList.RemoveType(item);
				}
			}
			Undo.CollapseUndoOperations(group);
			AssetDatabase.SaveAssetIfDirty(scriptGraphObject);
			uNodeEditorUtility.MarkDirty(scriptGraphObject);
			return true;
		}

		internal static List<IScriptGraphType> CollectSubtree(IScriptGraphType type) {
			var result = new List<IScriptGraphType>();
			CollectWithDescendants(type, result);
			return result;
		}

		static void CollectWithDescendants(IScriptGraphType type, List<IScriptGraphType> result) {
			if(type == null)
				return;
			foreach(var existing in result) {
				if(ReferenceEquals(existing, type))
					return;
			}
			result.Add(type);
			foreach(var child in type.GetNestedTypes()) {
				CollectWithDescendants(child, result);
			}
		}

		/// <summary>
		/// Duplicate a script type and its nested type subtree. A nested type stays nested under the same parent.
		/// </summary>
		public static IScriptGraphType DuplicateScriptType(IScriptGraph scriptGraph, IScriptGraphType source) {
			if(scriptGraph == null || source == null)
				return null;
			var scriptGraphObject = scriptGraph as Object;
			var sourceObject = source as Object;
			if(scriptGraphObject == null || sourceObject == null)
				return null;
			if(!ReferenceEquals(source.ScriptTypeData?.scriptGraph, scriptGraph))
				return null;
			var parent = source.GetParentType();
			var sources = new List<IScriptGraphType>();
			CollectWithDescendants(source, sources);
			if(!TryCloneTypeObjects(sources, out var clones, out var map, out var error)) {
				Debug.LogWarning(error);
				return null;
			}
			foreach(var clone in clones) {
				RedirectTypeReferences(clone, map);
			}
			ApplyCloneHierarchy(sources, clones, map, scriptGraph, parent, GetUniqueName(scriptGraph, parent, sourceObject.name + "_clone"));
			if(!ValidateClones(clones)) {
				return null;
			}
			uNodeEditorUtility.RegisterUndo(scriptGraphObject, "Duplicate Script Type");
			for(int i = 0; i < clones.Count; i++) {
				var clone = clones[i];
				var cloneObject = (Object)clone;
				Undo.RegisterCreatedObjectUndo(cloneObject, "Duplicate Script Type");
				AssetDatabase.AddObjectToAsset(cloneObject, scriptGraphObject);
				scriptGraph.TypeList.AddType(clone, scriptGraph, clone.ScriptTypeData.parentType);
			}
			AssetDatabase.SaveAssetIfDirty(scriptGraphObject);
			return clones[0];
		}

		/// <summary>
		/// Move a script type to a new parent and position. Null newParentObj means top level.
		/// Null beforeSiblingObj means put the type at the end of the new parent's children.
		/// </summary>
		public static bool MoveScriptType(IScriptGraph scriptGraph, Object sourceObj, Object newParentObj, Object beforeSiblingObj) {
			if(scriptGraph == null || sourceObj == null)
				return false;
			var scriptGraphObject = scriptGraph as Object;
			var source = sourceObj as IScriptGraphType;
			if(scriptGraphObject == null || source == null || source.ScriptTypeData == null)
				return false;
			if(!ReferenceEquals(source.ScriptTypeData.scriptGraph, scriptGraph))
				return false;
			IScriptGraphType newParent = null;
			if(newParentObj != null) {
				newParent = newParentObj as IScriptGraphType;
				if(newParent == null || newParent.ScriptTypeData == null)
					return false;
				if(!ReferenceEquals(newParent.ScriptTypeData.scriptGraph, scriptGraph))
					return false;
				if(!newParent.CanHaveNestedTypes())
					return false;
				int guard = 0;
				var current = newParent;
				while(current != null && guard++ < 64) {
					if(ReferenceEquals(current, source))
						return false;
					current = current.GetParentType();
				}
			}
			IScriptGraphType beforeSibling = null;
			if(beforeSiblingObj != null) {
				var before = beforeSiblingObj as IScriptGraphType;
				if(before != null && !ReferenceEquals(before, source) && ReferenceEquals(before.GetParentType(), newParent))
					beforeSibling = before;
			}
			var oldParent = source.GetParentType();
			Undo.RegisterCompleteObjectUndo(scriptGraphObject, "Move Script Type");
			Undo.RegisterCompleteObjectUndo(sourceObj, "Move Script Type");
			source.ScriptTypeData.parentType = newParent;
			var error = source.GetValidationError();
			if(!string.IsNullOrEmpty(error)) {
				source.ScriptTypeData.parentType = oldParent;
				return false;
			}
			var references = scriptGraph.TypeList.references;
			references.Remove(sourceObj);
			if(beforeSibling != null) {
				int index = beforeSibling is Object beforeObj ? references.IndexOf(beforeObj) : -1;
				if(index >= 0)
					references.Insert(index, sourceObj);
				else
					references.Add(sourceObj);
			}
			else if(newParent != null) {
				int insertAfter = -1;
				foreach(var child in newParent.GetNestedTypes()) {
					if(child is Object childObj && childObj != sourceObj) {
						int childIndex = references.IndexOf(childObj);
						if(childIndex > insertAfter)
							insertAfter = childIndex;
					}
				}
				if(insertAfter < 0 && newParent is Object parentObj) {
					insertAfter = references.IndexOf(parentObj);
				}
				if(insertAfter >= 0)
					references.Insert(insertAfter + 1, sourceObj);
				else
					references.Add(sourceObj);
			}
			else {
				references.Add(sourceObj);
			}
			uNodeEditorUtility.MarkDirty(scriptGraphObject);
			return true;
		}

		/// <summary>
		/// Instantiate detached copies of type objects. The returned list matches the input order.
		/// </summary>
		internal static bool TryCloneTypeObjects(List<IScriptGraphType> sources, out List<IScriptGraphType> clones, out Dictionary<Object, Object> map, out string error) {
			clones = new List<IScriptGraphType>(sources.Count);
			map = new Dictionary<Object, Object>(sources.Count);
			error = null;
			foreach(var source in sources) {
				if(source is not Object sourceObject) {
					return FailClone(clones, map, out error, "Cannot clone a script type that is not a UnityEngine.Object.");
				}
				var cloneObject = Object.Instantiate(sourceObject);
				var clone = cloneObject as IScriptGraphType;
				if(clone == null || clone.ScriptTypeData == null) {
					if(cloneObject != null)
						Object.DestroyImmediate(cloneObject);
					return FailClone(clones, map, out error, "Cannot clone script type: " + source.ScriptName);
				}
				map[sourceObject] = cloneObject;
				clones.Add(clone);
			}
			return true;
		}

		static bool FailClone(List<IScriptGraphType> clones, Dictionary<Object, Object> map, out string error, string message) {
			error = message;
			DestroyClones(clones);
			clones.Clear();
			map.Clear();
			return false;
		}

		internal static void DestroyClones(List<IScriptGraphType> clones) {
			for(int i = 0; i < clones.Count; i++) {
				if(clones[i] is Object cloneObject && cloneObject != null)
					Object.DestroyImmediate(cloneObject);
			}
		}

		internal static void ApplyCloneHierarchy(List<IScriptGraphType> sources, List<IScriptGraphType> clones, Dictionary<Object, Object> map, IScriptGraph scriptGraph, IScriptGraphType rootParent, string rootName) {
			for(int i = 0; i < clones.Count; i++) {
				var clone = clones[i];
				if(i == 0) {
					((Object)clone).name = rootName;
					clone.ScriptTypeData.parentType = rootParent;
				}
				else {
					((Object)clone).name = ((Object)sources[i]).name;
					var sourceParent = sources[i].GetParentType() as Object;
					clone.ScriptTypeData.parentType = sourceParent != null && map.TryGetValue(sourceParent, out var mappedParent)
						? mappedParent as IScriptGraphType
						: sources[i].GetParentType();
				}
				clone.ScriptTypeData.scriptGraph = scriptGraph;
			}
		}

		internal static bool ValidateClones(List<IScriptGraphType> clones) {
			foreach(var clone in clones) {
				var validationError = clone.GetValidationError();
				if(!string.IsNullOrEmpty(validationError)) {
					Debug.LogWarning(validationError);
					DestroyClones(clones);
					return false;
				}
			}
			return true;
		}

		/// <summary>
		/// Redirect references pointing to cloned source types to their matching cloned objects.
		/// </summary>
		internal static void RedirectTypeReferences(object root, Dictionary<Object, Object> map) {
			var visited = new HashSet<object>();
			const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.FlattenHierarchy;
			bool Redirect(object obj) {
				if(obj == null || !visited.Add(obj))
					return false;
				if(obj is IList list) {
					bool listChanged = false;
					for(int i = 0; i < list.Count; i++) {
						var value = list[i];
						if(value == null)
							continue;
						if(value is Object unityObject) {
							if(map.TryGetValue(unityObject, out var mapped)) {
								list[i] = mapped;
								listChanged = true;
							}
							continue;
						}
						if(Redirect(value))
							listChanged = true;
					}
					return listChanged;
				}
				var fields = EditorReflectionUtility.GetFields(obj.GetType(), flags);
				bool changed = false;
				foreach(var field in fields) {
					if(field.IsInitOnly)
						continue;
					if(field.IsNotSerialized)
						continue;
					if(field.IsPrivate && !field.IsDefined(typeof(SerializeField)) && !field.IsDefined(typeof(SerializeReference)))
						continue;
					var fieldValue = field.GetValue(obj);
					if(fieldValue == null)
						continue;
					if(fieldValue is Object unityFieldValue) {
						if(map.TryGetValue(unityFieldValue, out var mapped))
							field.SetValue(obj, mapped);
						continue;
					}
					if(Redirect(fieldValue)) {
						if(fieldValue is ValueType)
							field.SetValue(obj, fieldValue);
						changed = true;
					}
				}
				return changed;
			}
			Redirect(root);
		}

		internal static string GetUniqueName(IScriptGraph scriptGraph, IScriptGraphType parent, string baseName) {
			var used = new HashSet<string>();
			IEnumerable<IScriptGraphType> siblings = parent != null
				? parent.GetNestedTypes()
				: scriptGraph.TypeList.GetTypes().Where(t => t.GetParentType() == null);
			foreach(var sibling in siblings) {
				if(sibling is Object siblingObject && siblingObject != null)
					used.Add(siblingObject.name);
			}
			string forbidden = parent != null ? parent.ScriptName : null;
			if(!used.Contains(baseName) && baseName != forbidden)
				return baseName;
			int index = 0;
			string candidate;
			do {
				candidate = baseName + (++index);
			} while(used.Contains(candidate) || candidate == forbidden);
			return candidate;
		}
	}
}
