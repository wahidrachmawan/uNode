using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace MaxyGames.UNode.Editors {
	/// <summary>
	/// This is base class for convert a graph into other graph type
	/// </summary>
	public abstract class GraphConverter {
		public virtual int order => 0;
		public abstract bool IsValid(IGraph graph);
		public abstract string GetMenuName(IGraph graph);
		public abstract void Convert(IGraph graph);

		protected void ValidateGraph(
			IGraph graph,
			bool supportAttribute = true,
			bool supportGeneric = true,
			bool supportModifier = true,
			bool supportConstructor = true) {
			if(!supportAttribute) {
				if(graph is IGraphWithAttributes AS && AS.Attributes?.Count > 0) {
					Debug.LogWarning("The target graph contains 'Attributes' which is not supported, the converted graph will not include it.");
					AS.Attributes.Clear();
				}
			}
			if(!supportGeneric) {
				GraphEditorUtility.ConvertGenericParametersToConstraints(graph);
				if(graph is IGenericParameterSystem GPS && GPS.GenericParameters?.Count > 0) {
					Debug.LogWarning("The target graph contains 'GenericParameter' which is not supported, the converted graph will not include it.");
					GPS.GenericParameters = new GenericParameterData[0];
				}
			}
			if(!supportModifier) {
				if(graph is IClassModifier clsModifier) {
					var modifier = clsModifier.GetModifier();
					if(ClassDefinitionConverter.HasUnsupportedModifier(modifier)) {
						Debug.LogWarning("The target graph contains unsupported class modifier, the converted graph will ignore it.");
						modifier.Static = false;
						modifier.Abstract = false;
						modifier.Partial = false;
						modifier.Sealed = false;
						modifier.ReadOnly = false;
					}
				}
			}
			if(graph is IGraphWithVariables variableSystem) {
				var variables = variableSystem.GetVariables();
				if(variables != null) {
					foreach(var v in variables) {
						if(!supportAttribute && v.attributes?.Count > 0) {
							Debug.LogWarning("The target graph contains variable 'Attributes' which is not supported, the converted graph will not include it.");
							v.attributes.Clear();
						}
						if(!supportModifier && ClassDefinitionConverter.HasUnsupportedModifier(v.modifier)) {
							Debug.LogWarning("The target graph contains unsupported variable modifier, the converted graph will ignore it.");
							v.modifier.Static = false;
							v.modifier.ReadOnly = false;
							v.modifier.Const = false;
							v.modifier.Event = false;
						}
					}
				}
			}
			if(graph is IGraphWithFunctions functionSystem) {
				var functions = functionSystem.GetFunctions();
				if(functions != null) {
					foreach(var f in functions) {
						if(!supportAttribute) {
							if(f.attributes?.Count > 0) {
								Debug.LogWarning("The target graph contains function 'Attributes' which is not supported, the converted graph will not include it.");
								f.attributes.Clear();
							}
						}
						if(!supportGeneric) {
							if(f.GenericParameters?.Count > 0) {
								Debug.LogWarning("The target graph contains function generic parameter which is not supported, the converted graph will not include it.");
								f.GenericParameters = new GenericParameterData[0];
							}
						}
						if(!supportModifier && ClassDefinitionConverter.HasUnsupportedModifier(f.modifier)) {
							Debug.LogWarning("The target graph contains unsupported function modifier, the converted graph will ignore it.");
							f.modifier = new FunctionModifier() {
								Public = f.modifier.isPublic,
								Private = !f.modifier.isPublic
							};
						}
					}
				}
			}
			if(graph is IGraphWithProperties propertySystem) {
				var properties = propertySystem.GetProperties();
				if(properties != null) {
					foreach(var f in properties) {
						if(!supportAttribute) {
							if(f.attributes?.Count > 0) {
								Debug.LogWarning("The target graph contains property 'Attributes' which is not supported, the converted graph will not include it.");
								f.attributes.Clear();
							}
						}
						if(!supportModifier && ClassDefinitionConverter.HasUnsupportedModifier(f.modifier)) {
							Debug.LogWarning("The target graph contains unsupported property modifier, the converted graph will ignore it.");
							f.modifier = new PropertyModifier() {
								Public = f.modifier.isPublic,
								Private = !f.modifier.isPublic
							};
						}
					}
				}
			}
			if(!supportConstructor) {
				if(graph is IGraphWithConstructors CS) {
					var ctors = CS.GetConstructors().ToArray();
					if(ctors?.Length > 0) {
						Debug.LogWarning("The target graph contains constructor which is not supported, the converted graph will not include it.");
						for(int i = 0; i < ctors.Length; i++) {
							if(ctors[i] != null) {
								ctors[i].Destroy();
							}
						}
					}
				}
			}
		}

		protected void ValidateForClassDefinition(IGraph graph) {
			ValidateGraph(
				graph,
				supportAttribute: ClassDefinitionConverter.SupportAttribute,
				supportGeneric: ClassDefinitionConverter.SupportGeneric,
				supportModifier: ClassDefinitionConverter.SupportModifier,
				supportConstructor: ClassDefinitionConverter.SupportConstructor);
		}
	}

	/// <summary>
	/// Validates and converts a parsed <see cref="ScriptGraph"/> into a single <see cref="ClassDefinition"/>.
	/// Nothing is modified or saved here, so callers can fall back to the C# graph when validation fails.
	/// </summary>
	public static class ClassDefinitionConverter {
		// Single source of support rules. ValidateForClassDefinition and GetUnsupportedReasons both use these flags.
		public const bool SupportAttribute = false;
		public const bool SupportGeneric = false;
		public const bool SupportModifier = false;
		public const bool SupportConstructor = false;

		public static bool IsSupportedInheritType(ClassScript classScript) {
			if(classScript == null)
				return false;
			return classScript.inheritType == typeof(MonoBehaviour) || classScript.inheritType == typeof(ScriptableObject) || classScript.inheritType == typeof(object);
		}

		public static bool HasUnsupportedModifier(ClassModifier modifier) {
			return modifier != null && (modifier.Static || modifier.Abstract || modifier.Sealed || modifier.Partial || modifier.ReadOnly);
		}

		public static bool HasUnsupportedModifier(FieldModifier modifier) {
			return modifier != null && (modifier.Static || modifier.ReadOnly || modifier.Const || modifier.Event);
		}

		public static bool HasUnsupportedModifier(PropertyModifier modifier) {
			return modifier != null && (modifier.Abstract || modifier.Static || modifier.Virtual || modifier.Override);
		}

		public static bool HasUnsupportedModifier(FunctionModifier modifier) {
			return modifier != null && (modifier.Abstract || modifier.Async || modifier.Extern || modifier.New || modifier.Override || modifier.Partial || modifier.Sealed || modifier.Static || modifier.Unsafe || modifier.Virtual);
		}

		static string GetModifierNames(ClassModifier modifier) {
			var modifiers = new List<string>();
			if(modifier.Static) modifiers.Add("static");
			if(modifier.Abstract) modifiers.Add("abstract");
			if(modifier.Sealed) modifiers.Add("sealed");
			if(modifier.Partial) modifiers.Add("partial");
			if(modifier.ReadOnly) modifiers.Add("readonly");
			return string.Join("', '", modifiers);
		}

		static string GetModifierNames(FieldModifier modifier) {
			var modifiers = new List<string>();
			if(modifier.Static) modifiers.Add("static");
			if(modifier.ReadOnly) modifiers.Add("readonly");
			if(modifier.Const) modifiers.Add("const");
			if(modifier.Event) modifiers.Add("event");
			return string.Join("', '", modifiers);
		}

		static string GetModifierNames(PropertyModifier modifier) {
			var modifiers = new List<string>();
			if(modifier.Abstract) modifiers.Add("abstract");
			if(modifier.Static) modifiers.Add("static");
			if(modifier.Virtual) modifiers.Add("virtual");
			if(modifier.Override) modifiers.Add("override");
			return string.Join("', '", modifiers);
		}

		static string GetModifierNames(FunctionModifier modifier) {
			var modifiers = new List<string>();
			if(modifier.Abstract) modifiers.Add("abstract");
			if(modifier.Async) modifiers.Add("async");
			if(modifier.Extern) modifiers.Add("extern");
			if(modifier.New) modifiers.Add("new");
			if(modifier.Override) modifiers.Add("override");
			if(modifier.Partial) modifiers.Add("partial");
			if(modifier.Sealed) modifiers.Add("sealed");
			if(modifier.Static) modifiers.Add("static");
			if(modifier.Unsafe) modifiers.Add("unsafe");
			if(modifier.Virtual) modifiers.Add("virtual");
			return string.Join("', '", modifiers);
		}

		/// <summary>
		/// Get the reasons why a parsed script cannot become a Class Definition without losing data.
		/// An empty list means the script is supported.
		/// </summary>
		public static List<string> GetUnsupportedReasons(ScriptGraph scriptGraph) {
			var reasons = new List<string>();
			if(scriptGraph == null) {
				reasons.Add("The parsed graph is null.");
				return reasons;
			}
			var types = scriptGraph.TypeList.GetTypes().ToList();
			if(types.Count == 0) {
				reasons.Add("The script has no class that can be converted.");
				return reasons;
			}
			if(types.Count > 1) {
				reasons.Add("The script contains " + types.Count + " types. A Class Definition can contain only one class.");
				return reasons;
			}
			if(!(types[0] is ClassScript sourceGraph)) {
				string kind = types[0] is InterfaceScript ? "an interface" : types[0] is EnumScript ? "an enum" : "a " + types[0].GetType().Name;
				reasons.Add("The script declares " + kind + ". A Class Definition supports only a class.");
				return reasons;
			}
			return GetUnsupportedReasons(sourceGraph);
		}

		/// <summary>
		/// Get the reasons why a single parsed class cannot become a Class Definition without losing data.
		/// This is also used by the graph converter so the parser and converter use the same rules.
		/// </summary>
		public static List<string> GetUnsupportedReasons(ClassScript sourceGraph) {
			var reasons = new List<string>();
			if(sourceGraph == null) {
				reasons.Add("The parsed class is null.");
				return reasons;
			}
			var inheritType = sourceGraph.inheritType?.type;
			if(!IsSupportedInheritType(sourceGraph)) {
				reasons.Add("The base type '" + (inheritType != null ? inheritType.Name : "unknown") + "' is not supported. A Class Definition supports MonoBehaviour, ScriptableObject, or object.");
			}
			if(!SupportAttribute && sourceGraph is IGraphWithAttributes attributeSystem && attributeSystem.Attributes?.Count > 0) {
				reasons.Add("Class attributes are not supported by Class Definition.");
			}
			if(!SupportGeneric && sourceGraph is IGenericParameterSystem genericSystem && genericSystem.GenericParameters?.Count > 0) {
				reasons.Add("Generic class parameters are not supported by Class Definition.");
			}
			if(!SupportModifier && HasUnsupportedModifier(sourceGraph.modifier)) {
				reasons.Add("Class modifier '" + GetModifierNames(sourceGraph.modifier) + "' is not supported by Class Definition.");
			}
			foreach(var variable in sourceGraph.GetVariables()) {
				if(variable == null)
					continue;
				if(!SupportAttribute && variable.attributes != null && variable.attributes.Count > 0) {
					reasons.Add("Attribute on field '" + variable.name + "' is not supported by Class Definition.");
				}
				if(!SupportModifier && HasUnsupportedModifier(variable.modifier)) {
					reasons.Add("Field '" + variable.name + "' uses modifier '" + GetModifierNames(variable.modifier) + "' which is not supported by Class Definition.");
				}
			}
			foreach(var property in sourceGraph.GetProperties()) {
				if(property == null)
					continue;
				if(!SupportAttribute && property.attributes != null && property.attributes.Count > 0) {
					reasons.Add("Attribute on property '" + property.name + "' is not supported by Class Definition.");
				}
				if(!SupportModifier && HasUnsupportedModifier(property.modifier)) {
					reasons.Add("Property '" + property.name + "' uses modifier '" + GetModifierNames(property.modifier) + "' which is not supported by Class Definition.");
				}
			}
			foreach(var function in sourceGraph.GetFunctions()) {
				if(function == null)
					continue;
				if(!SupportAttribute && function.attributes != null && function.attributes.Count > 0) {
					reasons.Add("Attribute on function '" + function.name + "' is not supported by Class Definition.");
				}
				if(!SupportGeneric && function.genericParameters != null && function.genericParameters.Length > 0) {
					reasons.Add("Generic function '" + function.name + "' is not supported by Class Definition.");
				}
				if(!SupportModifier && HasUnsupportedModifier(function.modifier)) {
					reasons.Add("Function '" + function.name + "' uses modifier '" + GetModifierNames(function.modifier) + "' which is not supported by Class Definition.");
				}
			}
			if(!SupportConstructor && sourceGraph.GetConstructors().Any()) {
				reasons.Add("Constructors are not supported by Class Definition.");
			}
			return reasons;
		}

		/// <summary>
		/// Create a Class Definition in memory from a supported <see cref="ClassScript"/>.
		/// </summary>
		public static ClassDefinition CreateClassDefinition(ClassScript sourceGraph) {
			if(sourceGraph == null)
				throw new ArgumentNullException(nameof(sourceGraph));
			var graphAsset = ScriptGraph.CreateInstance<ClassDefinition>();
			graphAsset.name = sourceGraph.GetGraphName();
			if(sourceGraph.inheritType == typeof(MonoBehaviour)) {
				graphAsset.model = new ClassComponentModel();
			}
			else if(sourceGraph.inheritType == typeof(ScriptableObject)) {
				graphAsset.model = new ClassAssetModel();
			}
			else {
				graphAsset.model = new ClassObjectModel();
			}
			graphAsset.@namespace = sourceGraph.GetGraphNamespace();
			graphAsset.usingNamespaces = new List<string>(sourceGraph.GetUsingNamespaces());
			if(sourceGraph.interfaces != null && sourceGraph.interfaces.Count > 0) {
				graphAsset.interfaces = sourceGraph.interfaces.Where(item => item != null).Select(item => new SerializedType(item)).ToList();
			}
			SerializedGraph.Copy(sourceGraph.serializedGraph, graphAsset.serializedGraph, sourceGraph, graphAsset);
			return graphAsset;
		}

		/// <summary>
		/// Validate and create a Class Definition in memory. On failure, <paramref name="definition"/> is null and <paramref name="reasons"/> explains why.
		/// </summary>
		public static bool TryCreateClassDefinition(ScriptGraph scriptGraph, out ClassDefinition definition, out List<string> reasons) {
			reasons = GetUnsupportedReasons(scriptGraph);
			if(reasons.Count > 0) {
				definition = null;
				return false;
			}
			try {
				var sourceGraph = scriptGraph.TypeList.GetTypes().OfType<ClassScript>().First();
				definition = CreateClassDefinition(sourceGraph);
				return true;
			}
			catch(Exception ex) {
				definition = null;
				reasons.Add("Conversion failed: " + ex.Message);
				return false;
			}
		}
	}
}

namespace MaxyGames.UNode.Editors.Converter {
	class ConverterToClassScript : GraphConverter {
		public override void Convert(IGraph graph) {
			if(graph is GraphComponent) {
				var sourceGraph = graph as GraphComponent;

				var scriptGraph = ScriptableObject.CreateInstance<ScriptGraph>();
				scriptGraph.name = graph.GetGraphName();
				var graphAsset = ScriptGraph.CreateInstance<ClassScript>();
				graphAsset.inheritType = typeof(MonoBehaviour);
				SerializedGraph.Copy(sourceGraph.serializedGraph, graphAsset.serializedGraph, sourceGraph, graphAsset);
				scriptGraph.TypeList.AddType(graphAsset, scriptGraph);
				var path = EditorUtility.SaveFilePanelInProject("Save graph", graph.GetGraphName(), "asset", "");
				if(string.IsNullOrEmpty(path) == false) {
					AssetDatabase.CreateAsset(scriptGraph, path);
					AssetDatabase.AddObjectToAsset(graphAsset, scriptGraph);
					ValidateGraph(graphAsset);
					AssetDatabase.SaveAssets();
					EditorGUIUtility.PingObject(scriptGraph);
				}
			}
			else if(graph is ClassDefinition) {
				var sourceGraph = graph as ClassDefinition;

				var scriptGraph = ScriptableObject.CreateInstance<ScriptGraph>();
				scriptGraph.name = graph.GetGraphName();
				var graphAsset = ScriptGraph.CreateInstance<ClassScript>();
				graphAsset.inheritType = sourceGraph.model.InheritType;
				SerializedGraph.Copy(sourceGraph.serializedGraph, graphAsset.serializedGraph, sourceGraph, graphAsset);
				scriptGraph.TypeList.AddType(graphAsset, scriptGraph);
				var path = EditorUtility.SaveFilePanelInProject("Save graph", graph.GetGraphName(), "asset", "", System.IO.Path.GetDirectoryName(AssetDatabase.GetAssetPath(sourceGraph)));
				if(string.IsNullOrEmpty(path) == false) {
					AssetDatabase.CreateAsset(scriptGraph, path);
					AssetDatabase.AddObjectToAsset(graphAsset, scriptGraph);
					ValidateGraph(graphAsset);
					AssetDatabase.SaveAssets();
					EditorGUIUtility.PingObject(scriptGraph);
				}
			}
		}

		public override string GetMenuName(IGraph graph) {
			return "Convert to C# Class";
		}

		public override bool IsValid(IGraph graph) {
			if(graph is ClassDefinition definition) {
				return ReflectionUtils.IsNativeType(definition.InheritType);
			}
			if(graph is GraphComponent) {
				return true;
			}
			return false;
		}
	}


	class ConverterToClassDefinition : GraphConverter {
		public override void Convert(IGraph graph) {
			if(graph is GraphComponent) {
				var sourceGraph = graph as GraphComponent;

				var graphAsset = ScriptGraph.CreateInstance<ClassDefinition>();
				graphAsset.name = graph.GetGraphName();
				graphAsset.model = new ClassComponentModel();
				graphAsset.@namespace = sourceGraph.GetGraphNamespace();
				graphAsset.usingNamespaces = new List<string>(sourceGraph.GetUsingNamespaces());

				SerializedGraph.Copy(sourceGraph.serializedGraph, graphAsset.serializedGraph, sourceGraph, graphAsset);
				var path = EditorUtility.SaveFilePanelInProject("Save graph", graph.GetGraphName(), "asset", "");
				if(string.IsNullOrEmpty(path) == false) {
					AssetDatabase.CreateAsset(graphAsset, path);
					ValidateForClassDefinition(graphAsset);
					AssetDatabase.SaveAssets();
					EditorGUIUtility.PingObject(graphAsset);
				}
			}
			else if(graph is ClassScript) {
				var sourceGraph = graph as ClassScript;

				var graphAsset = ClassDefinitionConverter.CreateClassDefinition(sourceGraph);
				var path = EditorUtility.SaveFilePanelInProject("Save graph", graph.GetGraphName(), "asset", "", System.IO.Path.GetDirectoryName(AssetDatabase.GetAssetPath(sourceGraph)));
				if(string.IsNullOrEmpty(path) == false) {
					AssetDatabase.CreateAsset(graphAsset, path);
					ValidateForClassDefinition(graphAsset);
					AssetDatabase.SaveAssets();
					EditorGUIUtility.PingObject(graphAsset);
				}
				else {
					UnityEngine.Object.DestroyImmediate(graphAsset);
				}
			}
		}

		public override string GetMenuName(IGraph graph) {
			return "Convert to Class Definition";
		}

		public override bool IsValid(IGraph graph) {
			if(graph is ClassScript classScript) {
				var scriptGraph = classScript.scriptTypeData?.scriptGraph as ScriptGraph;
				var reasons = scriptGraph != null
					? ClassDefinitionConverter.GetUnsupportedReasons(scriptGraph)
					: ClassDefinitionConverter.GetUnsupportedReasons(classScript);
				return reasons.Count == 0;
			}
			if(graph is GraphComponent) {
				return true;
			}
			return false;
		}
	}

	class ConverterToSingleton : GraphConverter {
		public override void Convert(IGraph graph) {
			if(graph is ClassDefinition) {
				var sourceGraph = graph as ClassDefinition;

				var graphAsset = ScriptGraph.CreateInstance<GraphSingleton>();
				graphAsset.name = graph.GetGraphName();
				graphAsset.@namespace = sourceGraph.GetGraphNamespace();
				graphAsset.usingNamespaces = new List<string>(sourceGraph.GetUsingNamespaces());

				SerializedGraph.Copy(sourceGraph.serializedGraph, graphAsset.serializedGraph, sourceGraph, graphAsset);
				var path = EditorUtility.SaveFilePanelInProject("Save graph", graph.GetGraphName(), "asset", "");
				if(string.IsNullOrEmpty(path) == false) {
					AssetDatabase.CreateAsset(graphAsset, path);
					ValidateGraph(graphAsset, supportAttribute: false, supportGeneric: false, supportModifier: false, supportConstructor: false);
					AssetDatabase.SaveAssets();
					EditorGUIUtility.PingObject(graphAsset);
				}
			}
			else if(graph is ClassScript) {
				var sourceGraph = graph as ClassScript;

				var graphAsset = ScriptGraph.CreateInstance<GraphSingleton>();
				graphAsset.name = graph.GetGraphName();
				graphAsset.@namespace = sourceGraph.GetGraphNamespace();
				graphAsset.usingNamespaces = new List<string>(sourceGraph.GetUsingNamespaces());

				SerializedGraph.Copy(sourceGraph.serializedGraph, graphAsset.serializedGraph, sourceGraph, graphAsset);
				var path = EditorUtility.SaveFilePanelInProject("Save graph", graph.GetGraphName(), "asset", "", System.IO.Path.GetDirectoryName(AssetDatabase.GetAssetPath(sourceGraph)));
				if(string.IsNullOrEmpty(path) == false) {
					AssetDatabase.CreateAsset(graphAsset, path);
					ValidateGraph(graphAsset, supportAttribute: false, supportGeneric: false, supportModifier: false, supportConstructor: false);
					AssetDatabase.SaveAssets();
					EditorGUIUtility.PingObject(graphAsset);
				}
			}
		}

		public override string GetMenuName(IGraph graph) {
			return "Convert to Singleton";
		}

		public override bool IsValid(IGraph graph) {
			if(graph is ClassScript classScript) {
				return classScript.inheritType == typeof(MonoBehaviour);
			}
			if(graph is ClassDefinition classDefinition && classDefinition.InheritType == typeof(MonoBehaviour)) {
				return true;
			}
			return false;
		}
	}
}