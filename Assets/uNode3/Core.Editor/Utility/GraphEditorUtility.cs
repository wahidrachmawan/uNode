using UnityEngine;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System;
using Object = UnityEngine.Object;
using System.Collections;
using System.IO.Compression;
using System.IO;

#if UNITY_6000_2_OR_NEWER
using TView = UnityEditor.IMGUI.Controls.TreeView<int>;
using TViewItem = UnityEditor.IMGUI.Controls.TreeViewItem<int>;
using TViewState = UnityEditor.IMGUI.Controls.TreeViewState<int>;
#else
using TView = UnityEditor.IMGUI.Controls.TreeView;
using TViewItem = UnityEditor.IMGUI.Controls.TreeViewItem;
using TViewState = UnityEditor.IMGUI.Controls.TreeViewState;
#endif

namespace MaxyGames.UNode.Editors {
	public static class GraphEditorUtility {
		#region Copy & Paste
		public static class CopyPaste {
			class CopiedData {
				public SerializedGraph serializedGraph;
				public HashSet<int> IDs;
				public bool isAllNodes;
			}

			class CopiedFunctionData {
				public string name;
				public FunctionModifier modifier;
				public SerializedType returnType;
				public List<ParameterData> parameters;
				public GenericParameterData[] genericParameters;
				public List<AttributeData> attributes;
				public Function source;
			}

			class CopiedVariableData {
				public string name;
				public SerializedValue serializedValue;
				public FieldModifier modifier;
				public List<AttributeData> attributes;
				public bool alwaysOverride;
			}

			class CopiedPropertyData {
				public string name;
				public SerializedType type;
				public PropertyModifier modifier;
				public FunctionModifier getterModifier;
				public FunctionModifier setterModifier;
				public PropertyAccessorKind accessor;
				public List<AttributeData> attributes;
				public List<AttributeData> fieldAttributes;
				public List<AttributeData> getterAttributes;
				public List<AttributeData> setterAttributes;
				public CopiedFunctionData getter;
				public CopiedFunctionData setter;
			}

			class CopiedConstructorData {
				public string name;
				public List<ParameterData> parameters;
				public ConstructorModifier modifier;
				public ConstructorInitializer initializerType;
			}

			class CopiedNodeContainerData {
				public Type containerType;
				public string name;
			}

			public enum ClipboardKind {
				None,
				Variable,
				Property,
				Function,
				Constructor,
				NodeContainer,
				Attribute,
				Namespace,
				ScriptType,
			}

			struct PasteOption {
				public bool removeOtherConnections;
			}

			private static CopiedData data;
			private static ClipboardKind copiedKind = ClipboardKind.None;
			private static object copiedPayload;

			public static bool HasCopiedData => data != null;
			public static bool IsCopiedNodes => data != null && data.isAllNodes;
			public static ClipboardKind CopiedKind => copiedKind;
			public static bool HasCopiedFunction => copiedKind == ClipboardKind.Function && copiedPayload is CopiedFunctionData;

			internal static void SetExternalClipboard(ClipboardKind kind) {
				copiedKind = kind;
				copiedPayload = null;
			}

			/// <summary>
			/// Copy the signature of a function (name, modifier, return type, parameters, generic parameters and attributes) without its node contents.
			/// </summary>
			public static void CopyFunction(Function function) {
				if(function == null)
					throw new ArgumentNullException(nameof(function));
				copiedPayload = CaptureFunction(function);
				copiedKind = ClipboardKind.Function;
			}

			/// <summary>
			/// Paste the copied function signature into a function container.
			/// The new function contains only its entry node, any node contents must be built manually.
			/// </summary>
			public static Function PasteFunction(FunctionContainer container, Action<Function> postAction = null) {
				if(container == null)
					throw new ArgumentNullException(nameof(container));
				if(copiedKind != ClipboardKind.Function || copiedPayload is not CopiedFunctionData copied)
					throw new Exception("There's no copied function to paste.");
				string name = string.IsNullOrEmpty(copied.name) ? "NewFunction" : copied.name;
				name = uNodeUtility.AutoCorrectName(name);
				var graphContainer = container.graphContainer;
				if(graphContainer != null && HasFunctionConflict(graphContainer, name, copied.parameters, copied.genericParameters)) {
					string baseName = name;
					int index = 1;
					while(HasFunctionConflict(graphContainer, name = baseName + index, copied.parameters, copied.genericParameters)) {
						index++;
					}
				}
				var returnType = copied.returnType != null ? new SerializedType(copied.returnType) : new SerializedType(typeof(void));
				var parameters = DuplicateFunctionParameters(copied.parameters);
				var genericParameters = DuplicateGenericParameters(copied.genericParameters);
				var attributes = SerializerUtility.Duplicate(copied.attributes) ?? new List<AttributeData>();
				var modifier = CopyFunctionModifier(copied.modifier);
				uNodeEditorUtility.RegisterUndo(graphContainer, "Paste Function: " + name);
				Function function = null;
				NodeEditorUtility.AddNewFunction(container, name, returnType.type ?? typeof(void), parameters, null, f => {
					function = f;
					f.returnType = returnType;
					f.modifier = modifier;
					f.genericParameters = genericParameters;
					f.EnsureGenericParameterOwners();
					f.attributes = attributes;
					postAction?.Invoke(f);
				});
				function.Entry.EnsureRegistered();
				RemapGenericParameterReferences(function, copied.source, function);
				return function;
			}

			private static FunctionModifier CopyFunctionModifier(FunctionModifier source) {
				if(source == null)
					return new FunctionModifier();
				return SerializerUtility.Duplicate(source) ?? new FunctionModifier();
			}

			private static List<ParameterData> DuplicateFunctionParameters(List<ParameterData> source) {
				if(source == null || source.Count == 0)
					return new List<ParameterData>();
				return SerializerUtility.Duplicate(source) ?? new List<ParameterData>();
			}

			private static GenericParameterData[] DuplicateGenericParameters(GenericParameterData[] source) {
				if(source == null || source.Length == 0)
					return new GenericParameterData[0];
				return SerializerUtility.Duplicate(source) ?? new GenericParameterData[0];
			}

			private static bool HasFunctionConflict(IGraph graph, string name, List<ParameterData> parameters, GenericParameterData[] genericParameters) {
				Type[] parameterTypes = parameters != null && parameters.Count > 0 ?
					parameters.Select(p => p != null && p.Type != null ? (p.isByRef ? p.Type.MakeByRefType() : p.Type) : typeof(object)).ToArray() :
					Type.EmptyTypes;
				int genericCount = genericParameters != null ? genericParameters.Length : 0;
				return graph.GetFunction(name, genericCount, parameterTypes) != null;
			}

			private static CopiedFunctionData CaptureFunction(Function function) {
				if(function == null)
					return null;
				return new CopiedFunctionData() {
					name = function.name,
					modifier = CopyFunctionModifier(function.modifier),
					returnType = function.returnType != null ? new SerializedType(function.returnType) : new SerializedType(typeof(void)),
					parameters = DuplicateFunctionParameters(function.parameters),
					genericParameters = DuplicateGenericParameters(function.genericParameters),
					attributes = DuplicateAttributeList(function.attributes),
					source = function,
				};
			}

			private static List<AttributeData> DuplicateAttributeList(List<AttributeData> source) {
				if(source == null || source.Count == 0)
					return new List<AttributeData>();
				return SerializerUtility.Duplicate(source) ?? new List<AttributeData>();
			}

			private static Type[] GetParameterTypes(List<ParameterData> parameters) {
				if(parameters == null || parameters.Count == 0)
					return Type.EmptyTypes;
				return parameters.Select(p => p == null || p.Type == null ? typeof(object) : (p.isByRef ? p.Type.MakeByRefType() : p.Type)).ToArray();
			}

			/// <summary>
			/// Copy all data of a variable without its references.
			/// </summary>
			public static void CopyVariable(Variable variable) {
				if(variable == null)
					throw new ArgumentNullException(nameof(variable));
				copiedPayload = new CopiedVariableData() {
					name = variable.name,
					serializedValue = SerializerUtility.Duplicate(variable.serializedValue),
					modifier = variable.modifier != null ? SerializerUtility.Duplicate(variable.modifier) : new FieldModifier(),
					attributes = DuplicateAttributeList(variable.attributes),
					alwaysOverride = variable.alwaysOverride,
				};
				copiedKind = ClipboardKind.Variable;
			}

			/// <summary>
			/// Paste the copied variable into a variable container. Local containers get local variable settings, graph containers get class variable settings.
			/// </summary>
			public static Variable PasteVariable(VariableContainer container, Action<Variable> postAction = null) {
				if(container == null)
					throw new ArgumentNullException(nameof(container));
				if(copiedKind != ClipboardKind.Variable || copiedPayload is not CopiedVariableData copied)
					throw new Exception("There's no copied variable to paste.");
				var graphContainer = container.graphContainer;
				if(graphContainer is not IGraphWithVariables)
					return null;
				var graph = graphContainer.GraphData;
				if(graph == null || !graph.CanAddVariable())
					return null;
				string name = string.IsNullOrEmpty(copied.name) ? "newVariable" : copied.name;
				name = GraphEditorUtility.GetUniqueName(name, graph);
				uNodeEditorUtility.RegisterUndo(graphContainer, "Paste Variable: " + name);
				var variable = new Variable() {
					name = name,
					serializedValue = copied.serializedValue != null ? SerializerUtility.Duplicate(copied.serializedValue) : new SerializedValue(),
					modifier = copied.modifier != null ? SerializerUtility.Duplicate(copied.modifier) : new FieldModifier(),
					attributes = DuplicateAttributeList(copied.attributes),
					alwaysOverride = copied.alwaysOverride,
					resetOnEnter = container != graph.variableContainer,
				};
				container.AddChild(variable);
				EditorReflectionUtility.UpdateRuntimeType(container.graphContainer);
				postAction?.Invoke(variable);
				return variable;
			}

			/// <summary>
			/// Copy all data of a property without its accessor node contents.
			/// </summary>
			public static void CopyProperty(Property property) {
				if(property == null)
					throw new ArgumentNullException(nameof(property));
				copiedPayload = new CopiedPropertyData() {
					name = property.name,
					type = property.type != null ? new SerializedType(property.type) : new SerializedType(typeof(object)),
					modifier = property.modifier != null ? SerializerUtility.Duplicate(property.modifier) : new PropertyModifier(),
					getterModifier = CopyFunctionModifier(property.getterModifier),
					setterModifier = CopyFunctionModifier(property.setterModifier),
					accessor = property.accessor,
					attributes = DuplicateAttributeList(property.attributes),
					fieldAttributes = DuplicateAttributeList(property.fieldAttributes),
					getterAttributes = DuplicateAttributeList(property.getterAttributes),
					setterAttributes = DuplicateAttributeList(property.setterAttributes),
					getter = CaptureFunction(property.getRoot),
					setter = CaptureFunction(property.setRoot),
				};
				copiedKind = ClipboardKind.Property;
			}

			/// <summary>
			/// Paste the copied property into a property container. Custom getter and setter functions keep only their signature and entry node.
			/// </summary>
			public static Property PasteProperty(PropertyContainer container, Action<Property> postAction = null) {
				if(container == null)
					throw new ArgumentNullException(nameof(container));
				if(copiedKind != ClipboardKind.Property || copiedPayload is not CopiedPropertyData copied)
					throw new Exception("There's no copied property to paste.");
				var graphContainer = container.graphContainer;
				if(graphContainer is not IGraphWithProperties)
					return null;
				var graph = graphContainer.GraphData;
				if(graph == null || !graph.CanAddProperty())
					return null;
				string name = string.IsNullOrEmpty(copied.name) ? "newProperty" : copied.name;
				name = GraphEditorUtility.GetUniqueName(name, graph);
				uNodeEditorUtility.RegisterUndo(graphContainer, "Paste Property: " + name);
				var property = new Property() {
					name = name,
					type = copied.type != null ? new SerializedType(copied.type) : new SerializedType(typeof(object)),
					modifier = copied.modifier != null ? SerializerUtility.Duplicate(copied.modifier) : new PropertyModifier(),
					getterModifier = CopyFunctionModifier(copied.getterModifier),
					setterModifier = CopyFunctionModifier(copied.setterModifier),
					accessor = copied.accessor,
					attributes = DuplicateAttributeList(copied.attributes),
					fieldAttributes = DuplicateAttributeList(copied.fieldAttributes),
					getterAttributes = DuplicateAttributeList(copied.getterAttributes),
					setterAttributes = DuplicateAttributeList(copied.setterAttributes),
				};
				container.AddChild(property);
				if(copied.getter != null) {
					property.getRoot = CreatePropertyAccessor(property, copied.getter);
				}
				if(copied.setter != null) {
					property.setRoot = CreatePropertyAccessor(property, copied.setter);
				}
				EditorReflectionUtility.UpdateRuntimeType(container.graphContainer);
				postAction?.Invoke(property);
				return property;
			}

			private static Function CreatePropertyAccessor(Property property, CopiedFunctionData copied) {
				var function = new Function();
				function.name = string.IsNullOrEmpty(copied.name) ? "Getter" : copied.name;
				function.returnType = copied.returnType != null ? new SerializedType(copied.returnType) : new SerializedType(typeof(void));
				function.modifier = CopyFunctionModifier(copied.modifier);
				function.parameters = DuplicateFunctionParameters(copied.parameters);
				function.genericParameters = DuplicateGenericParameters(copied.genericParameters);
				function.EnsureGenericParameterOwners();
				function.attributes = DuplicateAttributeList(copied.attributes);
				property.AddChild(function);
				function.Entry.EnsureRegistered();
				RemapGenericParameterReferences(function, copied.source, function);
				return function;
			}

			/// <summary>
			/// Copy a constructor signature without its node contents.
			/// </summary>
			public static void CopyConstructor(Constructor constructor) {
				if(constructor == null)
					throw new ArgumentNullException(nameof(constructor));
				copiedPayload = new CopiedConstructorData() {
					name = constructor.name,
					parameters = DuplicateFunctionParameters(constructor.parameters),
					modifier = constructor.modifier != null ? SerializerUtility.Duplicate(constructor.modifier) : new ConstructorModifier(),
					initializerType = constructor.InitializerType,
				};
				copiedKind = ClipboardKind.Constructor;
			}

			/// <summary>
			/// Paste the copied constructor into a constructor container. The new constructor contains only its entry node.
			/// </summary>
			public static Constructor PasteConstructor(ConstructorContainer container, Action<Constructor> postAction = null) {
				if(container == null)
					throw new ArgumentNullException(nameof(container));
				if(copiedKind != ClipboardKind.Constructor || copiedPayload is not CopiedConstructorData copied)
					throw new Exception("There's no copied constructor to paste.");
				var graphContainer = container.graphContainer;
				if(graphContainer is not IGraphWithConstructors)
					return null;
				var graph = graphContainer.GraphData;
				if(graph == null || !graph.CanAddConstructor())
					return null;
				var copiedTypes = GetParameterTypes(copied.parameters);
				foreach(var existing in container.collections) {
					if(existing == null || existing.parameters == null || existing.parameters.Count != copiedTypes.Length)
						continue;
					bool same = true;
					for(int i = 0; i < copiedTypes.Length; i++) {
						var existingType = existing.parameters[i] != null && existing.parameters[i].Type != null ? existing.parameters[i].Type : typeof(object);
						if(!ReflectionUtils.IsTypeEqual(existingType, copiedTypes[i])) {
							same = false;
							break;
						}
					}
					if(same) {
						EditorUtility.DisplayDialog("Paste Constructor", "A constructor with the same parameters already exists.", "OK");
						return null;
					}
				}
				string name = string.IsNullOrEmpty(copied.name) ? "NewConstructor" : copied.name;
				uNodeEditorUtility.RegisterUndo(graphContainer, "Paste Constructor: " + name);
				Constructor ctor = null;
				NodeEditorUtility.AddNewConstructor(container, name, c => {
					ctor = c;
					c.parameters = DuplicateFunctionParameters(copied.parameters);
					c.modifier = copied.modifier != null ? SerializerUtility.Duplicate(copied.modifier) : new ConstructorModifier();
					c.InitializerType = copied.initializerType;
					postAction?.Invoke(c);
				});
				ctor.Entry.EnsureRegistered();
				return ctor;
			}

			/// <summary>
			/// Copy an event graph container. Only its type and name are copied.
			/// </summary>
			public static void CopyNodeContainer(NodeContainer container) {
				if(container == null)
					throw new ArgumentNullException(nameof(container));
				if(container is MainGraphContainer)
					throw new Exception("Can't copy the main graph container.");
				copiedPayload = new CopiedNodeContainerData() {
					containerType = container.GetType(),
					name = container.name,
				};
				copiedKind = ClipboardKind.NodeContainer;
			}

			/// <summary>
			/// Paste an event graph container with an entry node only.
			/// </summary>
			public static NodeContainer PasteNodeContainer(UGraphElement parent, Action<NodeContainer> postAction = null) {
				if(parent == null)
					throw new ArgumentNullException(nameof(parent));
				if(copiedKind != ClipboardKind.NodeContainer || copiedPayload is not CopiedNodeContainerData copied)
					throw new Exception("There's no copied event graph to paste.");
				var graphContainer = parent.graphContainer;
				if(graphContainer is not IGraphWithEventGraph)
					return null;
				var graph = graphContainer.GraphData;
				if(graph == null)
					return null;
				if(copied.containerType == null ||
					copied.containerType == typeof(MainGraphContainer) ||
					!typeof(NodeContainer).IsAssignableFrom(copied.containerType))
					return null;
				NodeContainer container;
				try {
					container = ReflectionUtils.CreateInstance(copied.containerType) as NodeContainer;
				}
				catch {
					container = null;
				}
				if(container == null)
					return null;
				string baseName = uNodeUtility.AutoCorrectName(string.IsNullOrEmpty(copied.name) ? "NewEventGraph" : copied.name);
				string name = baseName;
				int index = 0;
				var existing = graph.eventGraphContainer.GetObjectsInChildren<NodeContainer>(true);
				while(existing.Any(c => c != null && c.name == name)) {
					name = baseName + (++index);
				}
				uNodeEditorUtility.RegisterUndo(graphContainer, "Paste Event Graph: " + name);
				container.name = name;
				parent.AddChild(container);
				if(container is NodeContainerWithEntry containerWithEntry) {
					var entry = containerWithEntry.Entry;
					if(entry != null && entry.nodeObject != null) {
						entry.nodeObject.EnsureRegistered();
					}
				}
				EditorReflectionUtility.UpdateRuntimeType(parent);
				postAction?.Invoke(container);
				return container;
			}

			/// <summary>
			/// Copy a single attribute data.
			/// </summary>
			public static void CopyAttribute(AttributeData attribute) {
				if(attribute == null)
					throw new ArgumentNullException(nameof(attribute));
				copiedPayload = SerializerUtility.Duplicate(attribute);
				copiedKind = ClipboardKind.Attribute;
			}

			/// <summary>
			/// Paste the copied attribute at the end of the target list.
			/// </summary>
			public static bool PasteAttribute(List<AttributeData> target, UnityEngine.Object undoObject = null) {
				if(target == null)
					return false;
				if(copiedKind != ClipboardKind.Attribute || copiedPayload is not AttributeData copied)
					return false;
				var attribute = SerializerUtility.Duplicate(copied);
				if(attribute == null)
					return false;
				uNodeEditorUtility.RegisterUndo(undoObject, "Paste Attribute");
				target.Add(attribute);
				return true;
			}

			/// <summary>
			/// Copy a using namespace string.
			/// </summary>
			public static void CopyNamespace(string name) {
				if(string.IsNullOrEmpty(name))
					return;
				copiedPayload = name;
				copiedKind = ClipboardKind.Namespace;
			}

			/// <summary>
			/// Paste the copied using namespace into the target list. Duplicates are skipped.
			/// </summary>
			public static bool PasteNamespace(IList<string> target, UnityEngine.Object undoObject = null) {
				if(target == null)
					return false;
				if(copiedKind != ClipboardKind.Namespace || copiedPayload is not string name)
					return false;
				if(string.IsNullOrEmpty(name) || target.Contains(name))
					return false;
				uNodeEditorUtility.RegisterUndo(undoObject, "Paste Namespace: " + name);
				target.Add(name);
				return true;
			}

			public static AttributeData GetCopiedAttribute() {
				if(copiedKind == ClipboardKind.Attribute && copiedPayload is AttributeData copied)
					return SerializerUtility.Duplicate(copied);
				return null;
			}

			public static string GetCopiedNamespace() {
				if(copiedKind == ClipboardKind.Namespace && copiedPayload is string name)
					return name;
				return null;
			}

			public static void Duplicate(UGraphElement element) {
				var data = DoCopy(element);
				Paste(element.parent, data, new PasteOption() { removeOtherConnections = false });
			}

			public static void Clear() => data = null;

			public static void Copy(params UGraphElement[] elements) {
				data = DoCopy(elements);
			}

			public static UGraphElement[] Paste(UGraphElement parent, bool removeOtherConnections = false) {
				return Paste(parent, data, new PasteOption() {
					removeOtherConnections = removeOtherConnections,
				});
			}

			private static CopiedData DoCopy(params UGraphElement[] elements) {
				if(elements.Length == 0)
					throw new Exception("Must specify the element to copy");
				var elementList = new List<UGraphElement>(elements);
				for(int i = 0; i < elements.Length; i++) {
					var p = elements[i].parent;
					while(p != null) {
						if(elements.Contains(p)) {
							elementList.Remove(elements[i]);
							break;
						}
						p = p.parent;
					}
				}
				var parent = elementList[0].parent;
				for(int i = 0; i < elementList.Count; i++) {
					if(elementList[i].parent != parent) {
						throw new Exception("The copied element must have same parent");
					}
				}
				var data = new CopiedData() {
					serializedGraph = new SerializedGraph(SerializedGraph.MakeCopy(parent.graph)),
					IDs = elementList.Select(e => e.id).ToHashSet(),
					isAllNodes = elementList.All(e => e is NodeObject),
				};
				data.serializedGraph.SerializeGraph();
				return data;
			}

			private static UGraphElement[] Paste(UGraphElement parent, CopiedData data, PasteOption option = default) {
				if(data == null)
					throw new Exception("There's no data to paste.");
				var guids = data.IDs;
				var graph = SerializedGraph.MakeCopy(data.serializedGraph.Graph);
				graph.owner = parent.graphContainer;
				var elements = graph.GetObjectsInChildren<UGraphElement>(e => guids.Any(guid => e.id == guid), true).ToArray();

				//var parentOfNode = elements.FirstOrDefault();
				//foreach(var element in parentOfNode) {
				//	if(element is NodeObject node) {
				//		node.EnsureRegistered();
				//	}
				//}

				//Do paste
				var result = DoPaste(parent, elements, option);
				graph.owner = null;
				//Clean-up data.
				graph.Destroy();
				//Return the result
				return result;
			}

			private static UGraphElement[] DoPaste(UGraphElement parent, UGraphElement[] elements, PasteOption option = default, Dictionary<UGraphElement, UGraphElement> targetParents = null, IGraph targetGraph = null) {
				var targetContainer = targetGraph ?? parent.graphContainer;
				//The all copied element including the childrens
				var allElements = new HashSet<UGraphElement>(elements);
				//The all of old guids of object to paste
				var oldGuids = new HashSet<int>();
				//The key map of all guids for mapping the object
				var elementsMap = new Dictionary<int, UGraphElement>();
				for(int i = 0; i < elements.Length; i++) {
					var element = elements[i];

					oldGuids.Add(element.id);
					elementsMap.Add(element.id, element);

					if(element.childCount > 0) {
						//Include the childrens
						foreach(var e in element.GetObjectsInChildren(true)) {
							oldGuids.Add(e.id);
							allElements.Add(e);
							elementsMap.Add(e.id, e);
						}

					}
				}

				bool ValidateReference(UGraphElement graphElement, out UGraphElement validElement) {
					if(graphElement != null) {
						if(elementsMap.TryGetValue(graphElement.id, out var tElement) && tElement != null && tElement.GetType() == graphElement.GetType()) {
							validElement = tElement;
							return true;
						}
						else {
							var matchedElement = parent.GetObjectInChildren<UGraphElement>(e => e.id == graphElement.id);
							if(matchedElement != null && matchedElement.GetType() == graphElement.GetType()) {
								validElement = matchedElement;
								return true;
							}
						}
					}
					validElement = null;
					return false;
				}

				Action postAction = null;

				foreach(var element in allElements) {
					if(element is NodeObject nodeObject) {
						var invalidConnections = new HashSet<Connection>();
						var needUpdateConnections = new HashSet<Connection>();
						foreach(var con in nodeObject.Connections) {
							if(con.Input == null || con.Output == null || con.Input.node == null || con.Output.node == null) {
								invalidConnections.Add(con);
								continue;
							}
							if(!oldGuids.Contains(con.Input.node.id) || !oldGuids.Contains(con.Output.node.id)) {
								if(con is ValueConnection) {
									if(con.Input.node == nodeObject) {
										needUpdateConnections.Add(con);
										continue;
									}
								}
								else if(con is FlowConnection) {
									if(con.Output.node == nodeObject) {
										needUpdateConnections.Add(con);
										continue;
									}
								}
								invalidConnections.Add(con);
							}
						}
						foreach(var con in needUpdateConnections) {
							if(con is ValueConnection) {
								var tGuid = con.Output.node.id;
								NodeObject tNode;
								if(elementsMap.TryGetValue(tGuid, out var tElement) && tElement is NodeObject) {
									tNode = tElement as NodeObject;
								}
								else {
									tNode = parent.GetObjectInChildren<NodeObject>(e => e.id == tGuid);
								}
								if(tNode != null) {
									var tPort = tNode.ValueOutputs.FirstOrDefault(p => p.id == con.Output.id);
									if(tPort != null) {
										con.Output = tPort;
										continue;
									}
								}
							}
							else if(con is FlowConnection) {
								var tGuid = con.Input.node.id;
								NodeObject tNode;
								if(elementsMap.TryGetValue(tGuid, out var tElement) && tElement is NodeObject) {
									tNode = tElement as NodeObject;
								}
								else {
									tNode = parent.GetObjectInChildren<NodeObject>(e => e.id == tGuid);
								}
								if(tNode != null) {
									var tPort = tNode.FlowInputs.FirstOrDefault(p => p.id == con.Input.id);
									if(tPort != null) {
										con.Input = tPort;
										continue;
									}
								}
							}
							//In case the connection cannot be updated then we remove it instead.
							con.Disconnect();
						}
						foreach(var con in invalidConnections) {
							con.Disconnect();
						}

						if(nodeObject.node is Nodes.MacroNode) {
							foreach(var port in nodeObject.Ports) {
								if(int.TryParse(port.id, out var id)) {
									if(elementsMap.TryGetValue(id, out var tElement) && tElement is NodeObject) {
										var p = port;
										postAction += () => {
											//Make sure we set the id after the id is updated to newers id
											p.id = tElement.id.ToString();
										};
									}
								}
							}
						}

						//Pre validate references
						bool referenceChanged = false;
						var references = nodeObject.serializedData.References;
						for(int i = 0; i < references.Count; i++) {
							if(references[i] is UGraphElement graphElement) {
								if(!oldGuids.Contains(graphElement.id) && ValidateReference(graphElement, out var validElement)) {
									references[i] = validElement;
									referenceChanged = true;
								}
							}
							else if(references[i] is UReference uref) {
								graphElement = uref.GetGraphElement();
								if(!oldGuids.Contains(graphElement.id) && ValidateReference(graphElement, out var validElement)) {
									uref.SetGraphElement(validElement);
									referenceChanged = true;
								}
							}
						}

						if(referenceChanged) {
							nodeObject.node = null;
							(nodeObject as ISerializationCallbackReceiver).OnAfterDeserialize();
						}
					}

					Analizer.AnalizeObject(element, obj => {
						if(obj is MemberData mData) {
							if(mData.IsTargetingUNode) {
								for(int i = 0; i < mData.Items.Length; i++) {
									var item = mData.Items[i];
									if(item != null && item.reference != null) {
										var refVal = item.GetReferenceValue();
										if(refVal is UGraphElement graphElement) {
											if(ValidateReference(graphElement, out var validElement)) {
												postAction += () => {
													var reference = item.reference;
													if(reference is UReference) {
														(reference as UReference).SetGraphElement(validElement);
													}
													else {
														item.reference = BaseReference.FromValue(validElement);
													}
												};
											}
										}
										else if(item.reference is UReference) {
											var uref = item.reference as UReference;
											if(ValidateReference(uref.GetGraphElement(), out var validElement)) {
												postAction += () => {
													uref.SetGraphElement(validElement);
												};
											}
										}
									}
								}
							}
							else if(mData.targetType == MemberData.TargetType.Self && targetContainer != null) {
								var self = mData.Get(null);
								if(self != targetContainer) {
									mData.CopyFrom(MemberData.This(targetContainer));
								}
							}
						}
						else if(obj is UReference) {
							var uref = obj as UReference;
							if(ValidateReference(uref.GetGraphElement(), out var validElement)) {
								postAction += () => {
									uref.SetGraphElement(validElement);
								};
							}
						}
						return false;
					});
				}

				if(elements.Length > 0) {
					elements[0].graph.owner = null;
				}
				//We just need to set the parent of all root of the copied elements.
				for(int i = 0; i < elements.Length; i++) {
					UGraphElement targetParent = parent;
					if(targetParents != null && targetParents.TryGetValue(elements[i], out var mappedParent) && mappedParent != null) {
						targetParent = mappedParent;
					}
					elements[i].SetParent(targetParent);
				}

				postAction?.Invoke();
				//Post validate references
				foreach(var element in allElements) {
					if(element is NodeObject nodeObject) {
						bool referenceChanged = false;
						var references = nodeObject.serializedData.References;
						for(int i = 0; i < references.Count; i++) {
							if(references[i] is MemberData mData) {
								if(mData.Items != null) {
									foreach(var item in mData.Items) {
										if(item.reference?.ReferenceValue is UGraphElement referenceElement) {
											if(ValidateReference(referenceElement, out var validReference)) {
												var reference = item.reference;
												if(reference is UReference) {
													(reference as UReference).SetGraphElement(validReference);
												}
												else {
													item.reference = BaseReference.FromValue(validReference);
												}
												referenceChanged = true;
											}
										}
									}
								}
							}
						}
						if(referenceChanged) {
							nodeObject.node = null;
							(nodeObject as ISerializationCallbackReceiver).OnAfterDeserialize();
						}
					}
				}

				if(option.removeOtherConnections) {
					foreach(var element in allElements) {
						if(element is NodeObject nodeObject) {
							//Skip removing other connections when node is reroute
							if(nodeObject.node is IRerouteNode) continue;
							//Try remove other connections
							foreach(var con in nodeObject.Connections.ToArray()) {
								//Skip proxy connection
								if(con.isProxy) continue;
								if(!allElements.Contains(con.Input.node) || !allElements.Contains(con.Output.node)) {
									con.Disconnect();
								}
							}
						}
					}
				}

				//Return the result
				return elements;
			}

			/// <summary>
			/// Paste the contents of a saved graph template into a newly created graph.
			/// Every element (nodes, variables, properties, functions, constructors, event graphs)
			/// is copied with new IDs and all internal references are remapped.
			/// </summary>
			public static void PasteTemplate(Graph templateGraph, IGraph target) {
				if(templateGraph == null)
					throw new ArgumentNullException(nameof(templateGraph));
				if(target == null)
					throw new ArgumentNullException(nameof(target));
				var targetGraph = target.GraphData;
				if(targetGraph == null)
					throw new Exception("Target graph data is null.");
				var targetContainer = target;
				var source = SerializedGraph.MakeCopy(templateGraph);
				var parentMap = new Dictionary<UGraphElement, UGraphElement>();
				var roots = new List<UGraphElement>();

				void AddChildren(UGraphElement sourceContainer, UGraphElement targetParent) {
					if(sourceContainer == null || targetParent == null)
						return;
					foreach(var child in sourceContainer) {
						if(child == null) continue;
						parentMap[child] = targetParent;
						roots.Add(child);
					}
				}

				// The template replaces the new graph contents, so remove any starter elements
				// the graph creator added (e.g. default Start/Update events).
				void ClearChildren(UGraphElement container, params Type[] keepTypes) {
					if(container == null)
						return;
					var existing = new List<UGraphElement>();
					foreach(var child in container) {
						if(child != null) existing.Add(child);
					}
					foreach(var child in existing) {
						if(keepTypes != null && keepTypes.Any(t => t.IsInstanceOfType(child)))
							continue;
						child.Destroy();
					}
				}
				ClearChildren(targetGraph.mainGraphContainer);
				ClearChildren(targetGraph.variableContainer);
				ClearChildren(targetGraph.propertyContainer);
				ClearChildren(targetGraph.functionContainer);
				ClearChildren(targetGraph.constructorContainer);
				ClearChildren(targetGraph.eventGraphContainer, typeof(MainGraphContainer));

				// Main graph nodes (and regions/notes/state machines)
				AddChildren(source.mainGraphContainer, targetGraph.mainGraphContainer);
				// Variables
				AddChildren(source.variableContainer, targetGraph.variableContainer);
				// Properties
				AddChildren(source.propertyContainer, targetGraph.propertyContainer);
				// Functions (their entry node and child nodes travel with them)
				AddChildren(source.functionContainer, targetGraph.functionContainer);
				// Constructors
				AddChildren(source.constructorContainer, targetGraph.constructorContainer);
				// Event graph containers (except the main graph container which we already handled)
				if(source.eventGraphContainer != null) {
					foreach(var child in source.eventGraphContainer) {
						if(child == null || child is MainGraphContainer) continue;
						parentMap[child] = targetGraph.eventGraphContainer;
						roots.Add(child);
					}
				}
				// Any other direct children of the graph (custom containers etc.)
				foreach(var child in source) {
					if(child == null) continue;
					if(child is MainGraphContainer || child is VariableContainer || child is PropertyContainer ||
						child is FunctionContainer || child is ConstructorContainer || child is EventGraphContainer) {
						continue;
					}
					parentMap[child] = targetGraph;
					roots.Add(child);
				}

				try {
					if(targetGraph.graphLayout != templateGraph.graphLayout) {
						targetGraph.graphLayout = templateGraph.graphLayout;
					}
					if(roots.Count > 0) {
						DoPaste(targetGraph, roots.ToArray(), new PasteOption() { removeOtherConnections = false }, parentMap, targetContainer);
					}
					try {
						targetGraph.InitializeElement();
					}
					catch(Exception ex) {
						Debug.LogWarning("Template: failed to initialize pasted graph: " + ex.Message);
					}
				}
				finally {
					source.owner = null;
					source.Destroy();
				}
			}
		}
		#endregion

		#region Error Checks
		public static class ErrorChecker {
			internal static GraphErrorChecker defaultAnalizer = new GraphErrorChecker();

			internal class GraphErrorChecker : ErrorAnalyzer {
				internal Dictionary<IGraph, Dictionary<UGraphElement, uNodeUtility.GraphErrorData>> graphErrors = new Dictionary<IGraph, Dictionary<UGraphElement, uNodeUtility.GraphErrorData>>();

				public override void ClearErrors(UGraphElement element) {
					if(element == null)
						return;
					var graph = element.graphContainer;
					if(graph == null)
						return;
					if(graphErrors.TryGetValue(graph, out var map)) {
						if(map.TryGetValue(element, out var errorData)) {
							errorData.ClearErrors();
						}
					}
				}

				public override void ClearErrors(IGraph graph) {
					if(graph == null)
						return;
					if(graphErrors.TryGetValue(graph, out var map)) {
						map.Clear();
					}
				}

				public override void ClearErrors() {
					graphErrors.Clear();
				}

				public override void CheckErrors(IGraph graph) {
					CheckGraphErrors(graph, this);
				}

				public override void RegisterError(UGraphElement element, ErrorMessage error) {
					if(element == null)
						throw new ArgumentNullException(nameof(element));
					var graph = element.graphContainer;
					if(graph == null)
						throw new Exception("The container graph is null");
					if(!graphErrors.TryGetValue(graph, out var map)) {
						map = new Dictionary<UGraphElement, uNodeUtility.GraphErrorData>();
						graphErrors[graph] = map;
					}
					if(!map.TryGetValue(element, out var errorData)) {
						errorData = new uNodeUtility.GraphErrorData() {
							element = new UGraphElementRef(element),
						};
						map[element] = errorData;
					}
					errorData.AddError(error);
				}
			}

			public static void DrawErrorMessages(UGraphElement element) {
				var errors = ErrorChecker.GetErrorMessages(element);
				{
					EditorGUILayout.Space();
					foreach(var e in errors) {
						var errorRect = EditorGUILayout.BeginVertical();
						var message = e.niceMessage;
						if(e.autoFix != null) {
							message += "\n[Click to fix]";
						}
						EditorGUILayout.HelpBox(message, (MessageType)e.type);
						EditorGUILayout.EndVertical();
						if(e.autoFix != null && Event.current.button == 0 && Event.current.clickCount == 1 && Event.current.type == EventType.MouseDown && errorRect.Contains(Event.current.mousePosition)) {
							ErrorChecker.ClearErrorMessages(element);
							uNodeEditorUtility.RegisterUndo(element);
							e.autoFix(Event.current.mousePosition);
							uNodeGUIUtility.GUIChanged(element, UIChangeType.Important);
							break;
						}
					}
				}
			}

			public static IEnumerable<ErrorMessage> GetErrorMessages(UGraphElement element, InfoType type) {
				if(element == null)
					return Enumerable.Empty<ErrorMessage>();
				var graph = element.graphContainer;
				if(graph == null)
					return null;
				IEnumerable<ErrorMessage> result = Enumerable.Empty<ErrorMessage>();
				if(defaultAnalizer.graphErrors.TryGetValue(graph, out var map)) {
					if(map.TryGetValue(element, out var graphError)) {
						result = graphError.GetErrors(type);
					}

				}
				return result.Concat(CompileErrorUtility.GetErrors(element).Where(e => e.type == type));
			}

			public static IEnumerable<ErrorMessage> GetErrorMessages(UGraphElement element) {
				if(element == null)
					return Enumerable.Empty<ErrorMessage>();
				var graph = element.graphContainer;
				if(graph == null)
					return null;
				IEnumerable<ErrorMessage> result = Enumerable.Empty<ErrorMessage>();
				if(defaultAnalizer.graphErrors.TryGetValue(graph, out var map)) {
					if(map.TryGetValue(element, out var graphError)) {
						result = graphError.GetErrors();
					}

				}
				return result.Concat(CompileErrorUtility.GetErrors(element));
			}

			public static void RegisterErrorMessage(UGraphElement element, ErrorMessage error) {
				defaultAnalizer.RegisterError(element, error);
			}

			public static void ClearErrorMessages() {
				defaultAnalizer.ClearErrors();
			}

			public static void ClearErrorMessages(IGraph graph) {
				defaultAnalizer.ClearErrors(graph);
			}

			public static void ClearErrorMessages(UGraphElement element) {
				defaultAnalizer.ClearErrors(element);
			}

			public static void CheckGraphErrors(IList<Object> graphs = null, bool checkProjectGraphs = true) {
				HashSet<Object> allGraphs = new HashSet<Object>();
				if(graphs != null) {
					foreach(var g in graphs) {
						allGraphs.Add(g);
					}
				}
				if(checkProjectGraphs) {
					var graphAssets = GraphEditorUtility.FindAllGraphAssets();
					foreach(var asset in graphAssets) {
						if(asset != null && (asset is IGraph || asset is IScriptGraph)) {
							allGraphs.Add(asset);
						}
					}
				}
				if(allGraphs.Count > 0) {
					var analizer = defaultAnalizer;
					ClearErrorMessages();
					foreach(var g in allGraphs) {
						if(g is IGraph graph) {
							CheckGraphErrors(graph, analizer);
						}
						else if(g is IScriptGraph scriptGraph) {
							foreach(var type in scriptGraph.TypeList.references) {
								if(type is IGraph gr) {
									CheckGraphErrors(gr, analizer);
								}
							}
						}
					}
					if(analizer.graphErrors != null && analizer.graphErrors.Count > 0) {
						ErrorCheckWindow.ShowWindow();
						ErrorCheckWindow.UpdateErrorMessages();
						return;
					}
				}
				uNodeEditorUtility.DisplayMessage("", "No error found.");
			}

			private static List<UGraphElement> _cachedErrorChecks = new List<UGraphElement>(32);
			private static void CheckGraphErrors(IGraph graph, ErrorAnalyzer errorAnalizer) {
				if(graph == null) return;
				var graphData = graph.GraphData;
				if(graphData != null) {
					{
						var analizers = NodeEditorUtility.GetGraphAnalizers(graph.GetType());
						foreach(var analizer in analizers) {
							try {
								analizer.CheckGraphErrors(errorAnalizer, graph);
							}
							catch(Exception ex) {
								errorAnalizer.RegisterError(graphData, "Internal analyzer error: " + ex.Message);
							}
						}
					}
					_cachedErrorChecks.Clear();
					var elements = _cachedErrorChecks;
					graphData.ForeachInChildrens((element) => {
						elements.Add(element);
					}, true);
					foreach(var e in elements) {
						var elementAnalizers = NodeEditorUtility.GetGraphElementAnalizers(e.GetType());
						foreach(var analizer in elementAnalizers) {
							try {
								analizer.CheckElementErrors(errorAnalizer, e);
							}
							catch(Exception ex) {
								errorAnalizer.RegisterError(e, "Internal analyzer error: " + ex.Message);
							}
						}
						if(e is NodeObject nodeObject && nodeObject.node != null) {
							var nodeAnalizers = NodeEditorUtility.GetNodeAnalizers(nodeObject.node.GetType());
							foreach(var analizer in nodeAnalizers) {
								try {
									analizer.CheckNodeErrors(errorAnalizer, nodeObject.node);
								}
								catch(Exception ex) {
									errorAnalizer.RegisterError(e, "Internal analyzer error: " + ex.Message);
								}
							}
						}
					}
				}
			}
		}
		#endregion

		#region Analizer
		public static class Analizer {
			/// <summary>
			/// Perform field reflection in obj.
			/// </summary>
			/// <param name="obj">The object to analize</param>
			/// <param name="validation">The analize validation, should return true when condition is meet or you change something.</param>
			/// <param name="doAction">The action to perform when the validation is true</param>
			/// <returns>True when validation is valid</returns>
			public static bool AnalizeObject(object obj, Func<object, bool> validation, Action<object> doAction = null) {
				if(object.ReferenceEquals(obj, null) || validation == null)
					return false;
				if(!(obj is UnityEngine.Object) && validation(obj)) {
					if(doAction != null)
						doAction(obj);
					if(obj is MemberData) {
						var mInstane = (obj as MemberData).instance;
						if(mInstane != null && !(mInstane is Object)) {
							if(AnalizeObject(mInstane, validation, doAction)) {
								//This make sure to serialize the data.
								(obj as MemberData).instance = mInstane;
							}
						}
					}
					return true;
				}
				if(obj is MemberData) {
					MemberData mData = obj as MemberData;
					bool flag = false;
					if(mData != null && mData.instance != null && !(mData.instance is UnityEngine.Object)) {
						flag = AnalizeObject(mData.instance, validation, doAction);
						if(flag) {
							//This make sure to serialize the data.
							mData.instance = mData.instance;
						}
					}
					flag |= AnalizeObject(mData.StartSerializedType, validation, doAction);
					flag |= AnalizeObject(mData.TargetSerializedType, validation, doAction);
					flag |= AnalizeObject(mData.Items, validation, doAction);
					if(mData.serializedInstance != null) {
						flag |= AnalizeObject(mData.serializedInstance.serializedType, validation, doAction);
					}
					if(flag) {
						mData.ResetCache();
					}
					return flag;
				}
				bool changed = false;
				bool ValidateReference(object reference) {
					if(reference is UnityEngine.Object || reference is IGraphElement) {
						if(validation(reference)) {
							if(doAction != null)
								doAction(reference);
							changed = true;
						}
						return true;
					}
					return false;
				}
				if(obj is IGraph) {
					var graphData = (obj as IGraph).GraphData;
					foreach(var element in graphData.GetObjectsInChildren(true)) {
						changed = AnalizeObject(element, validation, doAction) || changed;
					}
				}
				else if(obj is NodeObject) {
					var nodeObject = obj as NodeObject;
					var references = nodeObject.serializedData.References;
					if(references != null) {
						foreach(var reference in references) {
							if(ValidateReference(reference))
								continue;
							changed = AnalizeObject(reference, validation, doAction) || changed;
						}
					}
					foreach(var port in nodeObject.ValueInputs) {
						if(port != null && port.UseDefaultValue) {
							if(ValidateReference(port.DefaultValue))
								continue;
							changed = AnalizeObject(port.DefaultValue, validation, doAction) || changed;
						}
					}
				}
				if(obj is IList) {
					IList list = obj as IList;
					for(int i = 0; i < list.Count; i++) {
						object element = list[i];
						if(element == null)
							continue;
						if(ValidateReference(element)) {
							continue;
						}
						changed = AnalizeObject(element, validation, doAction) || changed;
					}
					return changed;
				}
				FieldInfo[] fieldInfo = ReflectionUtils.GetFieldsCached(obj.GetType());
				foreach(FieldInfo field in fieldInfo) {
					Type fieldType = field.FieldType;
					if(!fieldType.IsClass)
						continue;
					if(!IsValidField(field))
						continue;
					object value = field.GetValueOptimized(obj);
					if(object.ReferenceEquals(value, null))
						continue;
					if(ValidateReference(value)) {
						continue;
					}
					changed = AnalizeObject(value, validation, doAction) || changed;
				}
				return changed;
			}

			public static bool AnalizeObjectIncludingNode(object obj, Func<object, bool> validation, Action<object> doAction = null) {
				return AnalizeObject(obj, obj => {
					if(obj is NodeObject node && node.node != null) {
						AnalizeObject(node.node, validation, doAction);
					}
					return validation(obj);
				}, doAction);
			}

			private static bool IsValidField(FieldInfo field) {
				if(field.IsPublic) {
					return !field.IsNotSerialized;
				}
				if(field.IsDefined(typeof(SerializeField)) || field.IsDefined(typeof(SerializeReference))) {
					return true;
				}
				return false;
			}
		}

		public static List<object> SearchReferences(Func<UGraphElement, bool> searchValidation) {
			List<object> references = new List<object>();
			var assets = GraphEditorUtility.FindAllGraphAssets();

			void Validate(IGraph graph) {
				var graphData = graph.GraphData;
				graphData.ForeachInChildrens(element => {
					if(searchValidation(element)) {
						references.Add(element);
					}
				}, true);
			}

			foreach(var asset in assets) {
				if(asset is IScriptGraph scriptGraph) {
					foreach(var scriptType in scriptGraph.TypeList) {
						if(scriptType is IGraph graph) {
							try {
								Validate(graph);
							}
							catch(System.Exception ex) {
								Debug.LogException(ex, scriptType);
							}
						}
					}
				}
				else if(asset is IGraph graph) {
					try {
						Validate(graph);
					}
					catch(System.Exception ex) {
						Debug.LogException(ex, asset);
					}
				}
			}
			references = references.Distinct().ToList();
			return references;
		}

		/// <summary>
		/// Find references of MemberInfo from all graphs in the project.
		/// </summary>
		/// <param name="memberInfo"></param>
		/// <returns></returns>
		public static List<object> FindReferences(MemberInfo memberInfo) {
			List<object> references = new List<object>();
			var assets = GraphEditorUtility.FindAllGraphAssets();

			void Validate(IGraph graph) {
				var graphData = graph.GraphData;
				graphData.ForeachInChildrens(element => {
					if(Analizer.AnalizeObject(element, ValidateValue)) {
						references.Add(element);
					}
				}, true);
			}

			bool ValidateValue(object obj) {
				MemberData member = obj as MemberData;
				if(member != null) {
					if(memberInfo is Type) {
						if(member.startType == memberInfo || member.type == memberInfo) {
							return true;
						}
					}
					var members = member.GetMembers(false);
					if(members != null) {
						for(int i = 0; i < members.Length; i++) {
							var m = members[i];
							if(members.Length == i + 1) {
								if(m == memberInfo) {
									return true;
								}
							}
						}
					}
				}
				return false;
			};

			foreach(var asset in assets) {
				if(asset is IScriptGraph scriptGraph) {
					foreach(var scriptType in scriptGraph.TypeList) {
						if(scriptType is IGraph graph) {
							try {
								Validate(graph);
							}
							catch(System.Exception ex) {
								Debug.LogException(ex, scriptType);
							}
						}
					}
				}
				else if(asset is IGraph graph) {
					try {
						Validate(graph);
					}
					catch(System.Exception ex) {
						Debug.LogException(ex, asset);
					}
				}
			}
			references = references.Distinct().ToList();

			if(memberInfo is INativeMember) {
				var nativeMember = (memberInfo as INativeMember).GetNativeMember();
				if(nativeMember != null) {
					references.AddRange(FindReferences(nativeMember));
				}
			}

			return references;
		}

		public static List<object> FindReferences(UnityEngine.Object value) {
			List<object> references = new List<object>();
			var assets = GraphEditorUtility.FindAllGraphAssets();

			void Validate(IGraph graph) {
				var graphData = graph.GraphData;
				graphData.ForeachInChildrens(element => {
					if(Analizer.AnalizeObject(element, ValidateValue)) {
						references.Add(element);
					}
				}, true);
			}

			bool ValidateValue(object obj) {
				return obj == value as object;
			};

			foreach(var asset in assets) {
				if(asset is IScriptGraph scriptGraph) {
					foreach(var scriptType in scriptGraph.TypeList) {
						if(scriptType is IGraph graph) {
							try {
								Validate(graph);
							}
							catch(System.Exception ex) {
								Debug.LogException(ex, scriptType);
							}
						}
					}
				}
				else if(asset is IGraph graph) {
					try {
						Validate(graph);
					}
					catch(System.Exception ex) {
						Debug.LogException(ex, asset);
					}
				}
			}
			references = references.Distinct().ToList();
			return references;
		}

		public static List<object> FindVariableUsages(Variable variable, bool allGraphs = true) {
			if(variable == null)
				throw new ArgumentNullException(nameof(variable));
			var references = new List<object>();
			var graph = variable.graphContainer;
			if(graph == null)
				return references;

			bool Validate(object obj) {
				MemberData member = obj as MemberData;
				if(member != null && member.targetType == MemberData.TargetType.uNodeVariable) {
					if(member.startItem.GetReference<UReference>()?.GetGraphElement() == variable) {
						return true;
					}
				}
				return false;
			};

			var graphData = graph.GraphData;
			graphData.ForeachInChildrens(element => {
				if(Analizer.AnalizeObject(element, Validate)) {
					references.Add(element);
				}
			}, true);
			if(allGraphs) {
				var runtimeInfo = ReflectionUtils.GetRuntimeType(graph)?.GetField(variable.name);
				if(runtimeInfo != null) {
					references.AddRange(FindReferences(runtimeInfo));
				}
			}
			references = references.Distinct().ToList();
			return references;
		}

		public static List<object> FindPropertyUsages(Property property, bool allGraphs = true) {
			if(property == null)
				throw new ArgumentNullException(nameof(property));
			var references = new List<object>();
			var graph = property.graphContainer;
			if(graph == null)
				return references;
			bool Validate(object obj) {
				MemberData member = obj as MemberData;
				if(member != null && member.targetType == MemberData.TargetType.uNodeProperty) {
					if(member.startItem.GetReference<UReference>()?.GetGraphElement() == property) {
						return true;
					}
				}
				return false;
			};

			var graphData = graph.GraphData;
			graphData.ForeachInChildrens(element => {
				if(Analizer.AnalizeObject(element, Validate)) {
					references.Add(element);
				}
			}, true);
			if(allGraphs) {
				var runtimeInfo = ReflectionUtils.GetRuntimeType(graph)?.GetProperty(property.name);
				if(runtimeInfo != null) {
					references.AddRange(FindReferences(runtimeInfo));
				}
			}
			references = references.Distinct().ToList();
			return references;
		}

		public static List<object> FindFunctionUsages(Function function, bool allGraphs = true) {
			if(function == null)
				throw new ArgumentNullException(nameof(function));
			var references = new List<object>();
			var graph = function.graphContainer;
			if(graph == null)
				return references;
			bool Validate(object obj) {
				MemberData member = obj as MemberData;
				if(member != null && member.targetType == MemberData.TargetType.uNodeFunction) {
					if(member.startItem.GetReference<UReference>()?.GetGraphElement() == function) {
						return true;
					}
				}
				return false;
			};

			var graphData = graph.GraphData;
			graphData.ForeachInChildrens(element => {
				if(Analizer.AnalizeObject(element, Validate)) {
					references.Add(element);
				}
			}, true);
			if(allGraphs) {
				var runtimeInfo = ReflectionUtils.GetRuntimeType(graph)?.GetMethod(function.name, function.parameters.Select(p => p.Type).ToArray());
				if(runtimeInfo != null) {
					references.AddRange(FindReferences(runtimeInfo));
				}
			}
			references = references.Distinct().ToList();
			return references;
		}

		public static List<object> FindLocalVariableUsages(Variable variable) {
			if(variable == null)
				throw new ArgumentNullException(nameof(variable));
			var references = new List<object>();
			var graph = variable.graphContainer;
			if(graph == null)
				return references;

			bool Validate(object obj) {
				MemberData member = obj as MemberData;
				if(member != null && (member.targetType == MemberData.TargetType.uNodeLocalVariable)) {
					if(member.startItem.GetReference<UReference>()?.GetGraphElement() == variable) {
						return true;
					}
				}
				return false;
			};

			var graphData = graph.GraphData;
			graphData.ForeachInChildrens(element => {
				if(Analizer.AnalizeObject(element, Validate)) {
					references.Add(element);
				}
			}, true);
			references = references.Distinct().ToList();
			return references;
		}



		public static List<object> FindNodeUsages(Func<Node, bool> validation) {
			var references = new List<object>();
			var assets = GraphEditorUtility.FindAllGraphAssets();

			void Validate(IGraph graph) {
				var graphData = graph.GraphData;
				graphData.ForeachInChildrens(element => {
					if(element is NodeObject nodeObject && nodeObject.node != null) {
						if(validation(nodeObject.node)) {
							references.Add(element);
						}
					}
				}, true);
			}

			foreach(var asset in assets) {
				if(asset is IScriptGraph scriptGraph) {
					foreach(var scriptType in scriptGraph.TypeList) {
						if(scriptType is IGraph graph) {
							Validate(graph);
						}
					}
				}
				else if(asset is IGraph graph) {
					Validate(graph);
				}
			}
			return references;
		}

		public static List<object> FindNodeUsages(Type type) {
			var references = new List<object>();
			var assets = GraphEditorUtility.FindAllGraphAssets();

			void Validate(IGraph graph) {
				var graphData = graph.GraphData;
				graphData.ForeachInChildrens(element => {
					if(element is NodeObject nodeObject && nodeObject.node != null) {
						if(nodeObject.node.GetType() == type) {
							references.Add(element);
						}
						else if(nodeObject.node is IHighLevelNodeDefinition hlNode && hlNode.NodeType == type) {
							references.Add(element);
						}
					}
				}, true);
			}

			foreach(var asset in assets) {
				if(asset is IScriptGraph scriptGraph) {
					foreach(var scriptType in scriptGraph.TypeList) {
						if(scriptType is IGraph graph) {
							Validate(graph);
						}
					}
				}
				else if(asset is IGraph graph) {
					Validate(graph);
				}
			}
			return references;
		}

		/// <summary>
		/// Show specific variable usage in window
		/// </summary>
		/// <param name="graph"></param>
		/// <param name="name"></param>
		/// <param name="allGraphs"></param>
		public static void ShowVariableUsages(Variable variable, bool allGraphs = true) {
			if(variable == null)
				throw new ArgumentNullException(nameof(variable));
			var references = FindVariableUsages(variable, allGraphs);
			ShowReferencesInWindow(references);
		}

		/// <summary>
		/// Show node usages
		/// </summary>
		/// <param name="validation"></param>
		public static void ShowGraphUsages(Func<Object, bool> validation) {
			ShowReferencesInWindow(new(FindAllGraphAssets().Where(validation)));
		}

		/// <summary>
		/// Show node usages
		/// </summary>
		/// <param name="validation"></param>
		public static void ShowNodeUsages(Func<Node, bool> validation) {
			var references = FindNodeUsages(validation);
			ShowReferencesInWindow(references);
		}

		/// <summary>
		/// Show specific node usage in window
		/// </summary>
		/// <param name="type"></param>
		public static void ShowNodeUsages(Type type) {
			var references = FindNodeUsages(type);
			ShowReferencesInWindow(references);
		}

		/// <summary>
		/// Show inheritance heirarchy for graphs
		/// </summary>
		/// <param name="graph"></param>
		/// <exception cref="ArgumentNullException"></exception>
		public static void ShowGraphInheritanceHeirarchy(IGraph graph) {
			if(graph is null) {
				throw new ArgumentNullException(nameof(graph));
			}
			if(uNodeEditorUtility.DisplayRequiredProVersion()) {
				return;
			}
			List<object> references = new List<object>();
			{
				var type = graph.GetGraphType();
				if(type != null && type != graph.GetGraphInheritType()) {
					List<Type> list = new List<Type>();
					Type inheritType = type.BaseType;
					while(inheritType != null) {
						list.Insert(0, inheritType);
						inheritType = inheritType.BaseType;
					}
					list.Add(graph.GetGraphType());

					var assets = GraphEditorUtility.FindAllGraphAssets();
					foreach(var asset in assets) {
						if(asset is IScriptGraph scriptGraph) {
							foreach(var scriptType in scriptGraph.TypeList) {
								if(scriptType is IGraph g) {
									var graphType = g.GetGraphType();
									if(graphType != null && graphType.IsSubclassOf(type)) {
										list.Add(graphType);
									}
								}
							}
						}
						else if(asset is IGraph g) {
							var graphType = g.GetGraphType();
							if(graphType != null && graphType.IsSubclassOf(type)) {
								list.Add(graphType);
							}
						}
					}
					var hierarchy = new ReferenceTree.TypeHierarchy();
					hierarchy.type = list[0];
					list.RemoveAt(0);

					bool Recursive(ReferenceTree.TypeHierarchy hierarchy, Type type) {
						if(hierarchy.type == type.BaseType) {
							hierarchy.nestedTypes.Add(new ReferenceTree.TypeHierarchy() { type = type });
							return true;
						}
						else {
							foreach(var nested in hierarchy.nestedTypes) {
								if(Recursive(nested, type)) {
									return true;
								}
							}
						}
						return false;
					}

					while(list.Count > 0) {
						for(int i = 0; i < list.Count; i++) {
							if(Recursive(hierarchy, list[i])) {
								list.RemoveAt(i);
								i--;
							}
						}
					}

					references.Add(hierarchy);
				}
			}
			if(references.Count > 0) {
				GUIStyle selectedStyle = new GUIStyle(EditorStyles.label);
				selectedStyle.normal.textColor = Color.white;
				var tree = new ReferenceTree(references);
				var win = ActionWindow.Show(() => {
					tree.OnGUI(GUILayoutUtility.GetRect(0, 100000, 0, 100000));
				});
				win.titleContent = new GUIContent("Found: " + references.Count + " references");
			}
			else {
				uNodeEditorUtility.DisplayMessage("", "No references found.");
			}
		}

		/// <summary>
		/// Show specific property usage in window
		/// </summary>
		/// <param name="graph"></param>
		/// <param name="name"></param>
		/// <param name="allGraphs"></param>
		public static void ShowPropertyUsages(Property property, bool allGraphs = true) {
			if(property is null) {
				throw new ArgumentNullException(nameof(property));
			}

			var references = FindPropertyUsages(property, allGraphs);
			ShowReferencesInWindow(references);
		}

		/// <summary>
		/// Show specific function usage in window
		/// </summary>
		/// <param name="graph"></param>
		/// <param name="name"></param>
		/// <param name="allGraphs"></param>
		public static void ShowFunctionUsages(Function function, bool allGraphs = true) {
			if(function is null) {
				throw new ArgumentNullException(nameof(function));
			}

			var references = FindFunctionUsages(function, allGraphs);
			ShowReferencesInWindow(references);
		}

		/// <summary>
		/// Show specific local variable usage in window
		/// </summary>
		/// <param name="root"></param>
		/// <param name="name"></param>
		public static void ShowLocalVariableUsages(Variable variable) {
			if(variable is null) {
				throw new ArgumentNullException(nameof(variable));
			}

			var references = FindLocalVariableUsages(variable);
			ShowReferencesInWindow(references);
		}

		public static void GoToDefinition(MemberInfo info, string path = null) {
			if(info is IRuntimeMember) {
				var reference = info as IRuntimeMemberWithRef;
				if(reference == null) {
					RuntimeType runtimeType = info as RuntimeType;
					if(info is RuntimeField) {
						runtimeType = (info as RuntimeField).owner;
					}
					else if(info is RuntimeProperty) {
						runtimeType = (info as RuntimeProperty).owner;
					}
					else if(info is RuntimeMethod) {
						runtimeType = (info as RuntimeMethod).owner;
					}
					else if(info is RuntimeConstructor) {
						runtimeType = (info as RuntimeConstructor).owner;
					}
					if(runtimeType is IRuntimeMemberWithRef) {
						reference = runtimeType as IRuntimeMemberWithRef;
					}
					else {
						uNodeEditorUtility.DisplayErrorMessage("Un-implemented go to definition for runtime type: " + runtimeType.GetType());
					}
				}
				if(reference != null) {
					var obj = reference.GetReference().ReferenceValue;
					if(obj != null) {
						if(obj is IGraph) {
							uNodeEditor.Open(obj as IGraph);
						}
						else if(obj is IScriptGraph) {
							uNodeEditor.Open(obj as IScriptGraph);
						}
						else if(obj is IScriptGraphType) {
							uNodeEditor.Open(obj as IScriptGraphType);
						}
						else if(obj is UGraphElement element) {
							uNodeEditor.Open(element.graphContainer, element);
						}
						else {
							throw null;
						}
					}
					else {
						throw null;
					}
				}
			}
			else {
				var type = info as Type ?? info.DeclaringType;


				var runtimeTypes = EditorReflectionUtility.GetRuntimeTypes();
				foreach(var t in runtimeTypes) {
					if(t is INativeType nativeType && nativeType.GetNativeType() == type) {
						if(info is Type) {
							GoToDefinition(t, path);
							return;
						}
						var members = t.GetMember(info.Name);
						if(members.Length == 1) {
							GoToDefinition(members[0], path);
						}
						else {
							foreach(var m in members) {
								if(m is INativeMember member) {
									var nativeMember = member.GetNativeMember();
									if(nativeMember == info) {
										GoToDefinition(m, path);
										return;
									}
								}
							}
						}
						return;
					}
				}

				if(!string.IsNullOrEmpty(path) && File.Exists(path)) {
					int line = 0;
					try {
						line = RoslynUtility.GetLineForMember(info, path);
					}
					catch { }
					if(line >= 0) {
						UnityEditorInternal.InternalEditorUtility.OpenFileAtLineExternal(path, line);
					}
					return;
				}
				MonoScript mono = uNodeEditorUtility.GetMonoScript(type);
				if(mono != null) {
					//AssetDatabase.OpenAsset(mono);
					var line = RoslynUtility.GetLineForMember(info, AssetDatabase.GetAssetPath(mono));
					if(line >= 0) {
						AssetDatabase.OpenAsset(mono, line);
					}
					else {

					}
				}
				else {
					uNodeEditorUtility.OpenILSpy(info);
				}
			}
		}

		private static bool ForEachGenericParameterTarget(object target, Func<SerializedType, bool> onSerializedType, Func<MemberData, bool> onMemberData) {
			if(target == null)
				return false;
			return Analizer.AnalizeObjectIncludingNode(target, obj => {
				if(obj is SerializedType serializedType) {
					return onSerializedType(serializedType);
				}
				if(obj is MemberData memberData) {
					return onMemberData(memberData);
				}
				return false;
			});
		}

		/// <summary>
		/// Remap generic parameter references from one function to another inside the given element (used when duplicating/pasting).
		/// </summary>
		public static void RemapGenericParameterReferences(UGraphElement element, Function sourceFunction, Function targetFunction) {
			if(element == null || sourceFunction == null || targetFunction == null || ReferenceEquals(sourceFunction, targetFunction))
				return;
			ForEachGenericParameterTarget(element,
				serializedType => serializedType.RemapTypeDataReference(reference => reference is FunctionRef functionRef && functionRef.reference == sourceFunction ? new FunctionRef(targetFunction) : null),
				memberData => memberData.RemapGenericParameterReference(sourceFunction, targetFunction));
		}

		/// <summary>
		/// Rename a generic parameter of a function and rewrite all references in its graph.
		/// </summary>
		public static void RenameGenericParameter(Function function, string oldName, string newName) {
			if(function == null || string.IsNullOrEmpty(oldName) || string.IsNullOrEmpty(newName) || oldName == newName)
				return;
			var graph = function.graphContainer;
			if(graph == null)
				return;
			ForEachGenericParameterTarget(graph,
				serializedType => serializedType.RenameGenericParameterReference(function, oldName, newName),
				memberData => memberData.RenameGenericParameterReference(function, oldName, newName));
		}

		/// <summary>
		/// Unity message function names that cannot be generic.
		/// </summary>
		private static readonly HashSet<string> unityMessageNames = new HashSet<string> {
			"Awake", "Start", "Update", "FixedUpdate", "LateUpdate",
			"OnEnable", "OnDisable", "OnDestroy", "OnValidate", "Reset",
			"OnTriggerEnter", "OnTriggerExit", "OnTriggerStay",
			"OnCollisionEnter", "OnCollisionExit", "OnCollisionStay",
			"OnControllerColliderHit", "OnGUI",
			"OnApplicationQuit", "OnApplicationPause", "OnApplicationFocus",
			"OnBecameVisible", "OnBecameInvisible",
			"OnDrawGizmos", "OnDrawGizmosSelected",
			"OnAnimatorMove", "OnAnimatorIK",
			"OnMouseDown", "OnMouseUp", "OnMouseEnter", "OnMouseExit", "OnMouseOver", "OnMouseDrag", "OnMouseUpAsButton",
			"OnParticleCollision", "OnPreRender", "OnPostRender", "OnRenderObject", "OnWillRenderObject",
			"OnTransformChildrenChanged", "OnTransformParentChanged", "OnRectTransformDimensionsChange",
		};

		/// <summary>
		/// Returns true when the function is a Unity message (e.g. Start, Update) on a MonoBehaviour graph.
		/// </summary>
		public static bool IsUnityMessageFunction(Function function) {
			if(function == null || string.IsNullOrEmpty(function.name) || !unityMessageNames.Contains(function.name))
				return false;
			var graph = function.graphContainer;
			if(graph == null)
				return false;
			var inheritType = graph.GetGraphInheritType();
			return inheritType != null && typeof(UnityEngine.MonoBehaviour).IsAssignableFrom(inheritType);
		}

		public static bool HasGenericParameterReferences(Function function, string name) {
			if(function == null || string.IsNullOrEmpty(name))
				return false;
			var graph = function.graphContainer;
			if(graph == null)
				return false;
			return ForEachGenericParameterTarget(graph,
				serializedType => serializedType.HasGenericParameterReference(function, name),
				memberData => memberData.HasGenericParameterReference(function, name));
		}

		/// <summary>
		/// Replace generic parameter references in a graph with their constraint type (or object).
		/// Used when converting to a graph type that does not support generic functions.
		/// </summary>
		public static void ConvertGenericParametersToConstraints(IGraph graph) {
			if(graph == null)
				return;
			ForEachGenericParameterTarget(graph,
				serializedType => serializedType.ResolveGenericParameterToConstraint(),
				memberData => {
					bool changed = memberData.ResolveGenericParameterToConstraint();
					changed |= memberData.StartSerializedType.ResolveGenericParameterToConstraint();
					changed |= memberData.TargetSerializedType.ResolveGenericParameterToConstraint();
					return changed;
				});
		}

		/// <summary>
		/// Copy generic parameters and constraints from a native method to the function.
		/// Returns the generic parameter types used for signature substitution.
		/// </summary>
		public static Type[] CopyGenericParametersFromMethod(Function function, MethodInfo method) {
			var genericArguments = method.GetGenericArguments();
			var genericParameters = new GenericParameterData[genericArguments.Length];
			var genericTypes = new Type[genericArguments.Length];
			for(int i = 0; i < genericArguments.Length; i++) {
				genericParameters[i] = GenericParameterData.CreateFrom(genericArguments[i]);
				genericParameters[i].owner = function;
				genericTypes[i] = genericParameters[i].genericType;
				var unsupported = GenericParameterData.GetUnsupportedConstraintMessage(genericArguments[i]);
				if(unsupported != null) {
					Debug.LogWarning($"Generic parameter '{genericArguments[i].Name}' on method '{method.Name}' has constraints that cannot be fully represented: {unsupported}.");
				}
			}
			function.genericParameters = genericParameters;
			return genericTypes;
		}

		/// <summary>
		/// Substitute native generic parameters in the method return and parameter types with the function generic parameters.
		/// </summary>
		public static void SubstituteMethodSignature(Function function, MethodInfo method, Type[] genericTypes) {
			var genericArguments = method.GetGenericArguments();
			function.returnType = GenericParameterData.SubstituteGenericParameters(method.ReturnType, genericArguments, genericTypes);
			var parameters = method.GetParameters();
			if(function.parameters == null) {
				function.parameters = new List<ParameterData>();
			}
			for(int i = 0; i < parameters.Length; i++) {
				var parameter = parameters[i];
				var parameterType = parameter.ParameterType.IsByRef ? parameter.ParameterType.GetElementType() : parameter.ParameterType;
				var type = GenericParameterData.SubstituteGenericParameters(parameterType, genericArguments, genericTypes);
				if(i < function.parameters.Count) {
					function.parameters[i].type = type;
				}
				else {
					var parameterData = new ParameterData(parameter) { defaultValue = parameter.DefaultValue };
					parameterData.type = type;
					function.parameters.Add(parameterData);
				}
			}
		}

		/// <summary>
		/// Validate a generic parameter name for the given function.
		/// </summary>
		public static bool ValidateGenericParameterName(Function function, GenericParameterData parameter, string name, out string error) {
			error = null;
			if(string.IsNullOrWhiteSpace(name)) {
				error = "Generic parameter name cannot be empty.";
				return false;
			}
			if(uNodeUtility.AutoCorrectName(name) != name) {
				error = $"'{name}' is not a valid C# identifier.";
				return false;
			}
			if(function != null && function.genericParameters != null) {
				for(int i = 0; i < function.genericParameters.Length; i++) {
					var other = function.genericParameters[i];
					if(other != null && !ReferenceEquals(other, parameter) && other.name == name) {
						error = $"Duplicate generic parameter name: '{name}'.";
						return false;
					}
				}
			}
			return true;
		}

		//TODO: fix me
#if false
		/// <summary>
		/// Show specific parameter usage in window
		/// </summary>
		/// <param name="root"></param>
		/// <param name="name"></param>
		public static void ShowParameterUsages(RootObject root, string name) {
			if(root == null)
				return;
			var references = new List<Object>();
			var scripts = root.GetComponentsInChildren<MonoBehaviour>(true);
			Func<object, bool> scriptValidation = (obj) => {
				MemberData member = obj as MemberData;
				if(member != null) {
					if(member.targetType == MemberData.TargetType.uNodeParameter && member.startName == name) {
						return true;
					}
				}
				return false;
			};
			Array.ForEach(scripts, script => {
				bool flag = AnalizerUtility.AnalizeObject(script, scriptValidation);
				if(flag) {
					references.Add(script);
				}
			});
			ShowReferencesInWindow(references);
		}

		/// <summary>
		/// Show specific generic parameter usage in window
		/// </summary>
		/// <param name="root"></param>
		/// <param name="name"></param>
		public static void ShowGenericParameterUsages(RootObject root, string name) {
			if(root == null)
				return;
			var references = new List<Object>();
			var scripts = root.GetComponentsInChildren<MonoBehaviour>(true);
			Func<object, bool> scriptValidation = (obj) => {
				MemberData member = obj as MemberData;
				if(member != null) {
					if(member.targetType == MemberData.TargetType.uNodeGenericParameter && member.startName == name) {
						return true;
					}
				}
				return false;
			};
			Array.ForEach(scripts, script => {
				bool flag = AnalizerUtility.AnalizeObject(script, scriptValidation);
				if(flag) {
					references.Add(script);
				}
			});
			ShowReferencesInWindow(references);
		}
#endif


		/// <summary>
		/// Find references of MemberInfo from all graphs in the project and show it in window.
		/// </summary>
		/// <param name="info"></param>
		public static void ShowMemberUsages(MemberInfo info) {
			var references = FindReferences(info);
			ShowReferencesInWindow(references);
		}

		/// <summary>
		/// Find references of UnityEngine.Object from all graphs in the project and show it in window.
		/// </summary>
		/// <param name="obj"></param>
		public static void ShowUnityReferenceUsages(UnityEngine.Object obj) {
			var references = FindReferences(obj);
			ShowReferencesInWindow(references);
		}

		internal class ReferenceTree : TView {
			private List<object> m_references;
			public List<object> references {
				get => m_references;
				set {
					m_references = value;
					for(int i = 0; i < m_references.Count; i++) {
						if(m_references[i] is UGraphElement element) {
							m_references[i] = new UGraphElementRef(element);
						}
					}
					Reload();
				}
			}
			public Dictionary<IGraph, Dictionary<UGraphElement, uNodeUtility.GraphErrorData>> errors;

			class ReferenceTreeView : TViewItem {
				public UGraphElement reference;
				public List<(string, Texture)> paths;

#if UNITY_6000_4_OR_NEWER
				public ReferenceTreeView(UGraphElement reference) : base(uNodeEditorUtility.GetUIDFromString("R:" + (reference.graphContainer as Object).GetHashCode() + "-" + reference.id), -1, reference.name) {
#else
				public ReferenceTreeView(UGraphElement reference) : base(uNodeEditorUtility.GetUIDFromString("R:" + (reference.graphContainer as Object).GetInstanceID() + "-" + reference.id), -1, reference.name) {
#endif
					this.reference = reference;
					paths = ErrorCheckWindow.GetElementPathWithIcon(reference, richText: true);
				}
			}

			class UReferenceTreeView : TViewItem {
				public Object reference;

#if UNITY_6000_4_OR_NEWER
				public UReferenceTreeView(Object reference) : base(reference.GetHashCode(), -1, uNodeUtility.GetObjectName(reference)) {
#else
				public UReferenceTreeView(Object reference) : base(reference.GetInstanceID(), -1, uNodeUtility.GetObjectName(reference)) {
#endif
					this.reference = reference;
				}
			}

			public class TypeHierarchy {
				public Type type;
				public List<TypeHierarchy> nestedTypes = new List<TypeHierarchy>();
			}

			class ErrorTreeView : TViewItem {
				public ErrorMessage error;

				public ErrorTreeView(ErrorMessage error) : base(error.GetHashCode(), -1, error.message) {
					this.error = error;
				}
			}

			public ReferenceTree(List<object> references) : base(new TViewState()) {
				showBorder = true;
				showAlternatingRowBackgrounds = true;
				this.references = new List<object>(references);
			}

			public ReferenceTree(Dictionary<IGraph, Dictionary<UGraphElement, uNodeUtility.GraphErrorData>> errors) : base(new TViewState()) {
				this.errors = errors;
				showBorder = true;
				showAlternatingRowBackgrounds = true;
				Reload();
			}

			protected override TViewItem BuildRoot() {
				var root = new TViewItem { id = 0, depth = -1 };
				if(references != null) {
					var map = new Dictionary<Object, HashSet<object>>();
					foreach(var r in references) {
						if(r == null)
							continue;
						if(r is Object unityObject) {
							if(unityObject == null)
								continue;
							if(!map.TryGetValue(unityObject, out var list)) {
								list = new HashSet<object>();
								map[unityObject] = list;
							}
							list.Add(unityObject);
						}
						else if(r is UReference uReference) {
							var element = uReference.GetGraphElement();
							if(element == null)
								continue;
							var owner = element.graphContainer as Object;
							if(owner == null)
								continue;
							if(!map.TryGetValue(owner, out var list)) {
								list = new HashSet<object>();
								map[owner] = list;
							}
							list.Add(r);
						}
						else {
							if(r is Object) {
								var value = r as Object;
								root.AddChild(new UReferenceTreeView(value) {
									icon = uNodeEditorUtility.GetTypeIcon(value) as Texture2D
								});
							}
							else if(r is Type) {
								var value = r as Type;
								root.AddChild(new TypeTreeView(value) {
									displayName = value.FullName,
									icon = uNodeEditorUtility.GetTypeIcon(value) as Texture2D
								});
							}
							else if(r is TypeHierarchy hierarchy) {
								void Recursive(TypeHierarchy hierarchy, TViewItem tree) {
									var value = hierarchy.type;
									var parent = new TypeTreeView(value) {
										displayName = value.FullName,
										icon = uNodeEditorUtility.GetTypeIcon(value) as Texture2D
									};
									tree.AddChild(parent);
									SetExpanded(parent.id, true);
									foreach(var nested in hierarchy.nestedTypes) {
										Recursive(nested, parent);
									}
								}
								Recursive(hierarchy, root);
							}
						}
					}
					foreach(var pair in map) {
						if(pair.Value.Count > 0) {
							if(pair.Value.Count == 1 && pair.Value.Contains(pair.Key)) {
								//TODO: fix me
								var tree = new UReferenceTreeView(pair.Key) {
									icon = uNodeEditorUtility.GetTypeIcon(pair.Key) as Texture2D
								};
								root.AddChild(tree);
							}
							else {
								var tree = new UReferenceTreeView(pair.Key) {
									icon = uNodeEditorUtility.GetTypeIcon(pair.Key) as Texture2D
								};
								foreach(var val in pair.Value) {
									if(val is UReference reference && reference.GetGraphElement() is UGraphElement element) {
										tree.AddChild(new ReferenceTreeView(element));
									}
								}
								root.AddChild(tree);
								SetExpanded(tree.id, true);
							}
						}
					}
				}
				else if(errors != null) {
					foreach(var pair in errors) {
						if(pair.Key == null)
							continue;
						if(pair.Key is Object obj && pair.Value.Count > 0) {
							var tree = new TViewItem(obj.GetHashCode(), -1, pair.Key.GetGraphName()) {
								icon = uNodeEditorUtility.GetTypeIcon(pair.Key) as Texture2D
							};
							foreach(var (element, errorData) in pair.Value) {
								var reference = new ReferenceTreeView(element);
								foreach(var error in errorData.GetErrors(InfoType.Error)) {
									reference.AddChild(new ErrorTreeView(error));
								}
								tree.AddChild(reference);
								SetExpanded(reference.id, true);
							}
							root.AddChild(tree);
							SetExpanded(tree.id, true);
						}
					}
				}
				if(root.children != null) {
					root.children.Sort((x, y) => string.Compare(x.displayName, y.displayName));
				}
				else {
					root.children = new List<TViewItem>();
				}
				SetupDepthsFromParentsAndChildren(root);
				return root;
			}

			public static float DrawReferencePath(Rect position, List<(string, Texture)> paths) {
				var style = uNodeGUIStyle.itemNormal;
				bool flag = false;
				float oldX = position.x;
				foreach(var (path, icon) in paths) {
					if(flag) {
						uNodeGUIStyle.itemNext.Draw(new Rect(position.x, position.y, 13, 16), GUIContent.none, false, false, false, false);
						position.x += 13;
						position.width -= 13;
					}
					flag = true;
					if(icon != null) {
						GUI.DrawTexture(new Rect(position.x, position.y, 16, 16), icon);
						position.x += 16;
						position.width -= 16;
					}
					var content = new GUIContent(path.Replace('\n', '↵'));
					style.Draw(position, content, false, false, false, false);
					position.x += style.CalcSize(content).x;
				}
				return position.x - oldX;
			}

			protected override void RowGUI(RowGUIArgs args) {
				Event evt = Event.current;
				if(evt.type == EventType.Repaint) {
					if(args.item is ReferenceTreeView tree) {
						args.label = "";
						Rect labelRect = args.rowRect;
						labelRect.x += GetContentIndent(args.item);
						DrawReferencePath(labelRect, tree.paths);
					}
				}
				else if(evt.type == EventType.MouseDown && args.rowRect.Contains(evt.mousePosition)) {
					if(args.item is ReferenceTreeView reference) {
						if(evt.button == 1) {
							//GenericMenu menu = new GenericMenu();
							//menu.AddItem(new GUIContent("Highlight Node"), false, () => {
							//	uNodeEditor.HighlightNode(errors.Key);
							//});
							//menu.AddItem(new GUIContent("Select Node"), false, () => {
							//	uNodeEditor.ChangeSelection(errors.Key, true);
							//});
							//menu.ShowAsContext();
						}
						else if(evt.button == 0 && evt.clickCount == 2) {
							if(reference.reference is NodeObject nodeObject) {
								uNodeEditor.Highlight(nodeObject);
							}
							else if(reference.reference is Function function) {
								uNodeEditor.Highlight(function.Entry);
							}
							else if(reference.reference is UGraphElement element) {
								uNodeEditor.Open(element.graphContainer, element);
							}
							else {
								//TODO: highlight element
							}
						}
					}
					else if(args.item is UReferenceTreeView ureference) {
						if(evt.button == 0 && evt.clickCount == 2) {
							if(ureference.reference is IGraph graph) {
								uNodeEditor.Open(graph);
							}
							else if(ureference.reference is IScriptGraph scriptGraph) {
								uNodeEditor.Open(scriptGraph);
							}
							else {
								EditorGUIUtility.PingObject(ureference.reference);
							}
						}
					}
				}
				base.RowGUI(args);
			}
		}

		private static void ShowErrorsInWindow(Dictionary<IGraph, Dictionary<UGraphElement, uNodeUtility.GraphErrorData>> errors) {
			if(errors.Count > 0) {
				GUIStyle selectedStyle = new GUIStyle(EditorStyles.label);
				selectedStyle.normal.textColor = Color.white;
				var tree = new ReferenceTree(errors);
				var win = ActionWindow.Show(() => {
					tree.OnGUI(GUILayoutUtility.GetRect(0, 100000, 0, 100000));
				});
				win.titleContent = new GUIContent("Error Checkers");
			}
			else {
				uNodeEditorUtility.DisplayMessage("", "No error found.");
			}
		}

		private static void ShowReferencesInWindow(List<object> references) {
			if(uNodeEditorUtility.DisplayRequiredProVersion()) {
				return;
			}
			if(references.Count > 0) {
				GUIStyle selectedStyle = new GUIStyle(EditorStyles.label);
				selectedStyle.normal.textColor = Color.white;
				var tree = new ReferenceTree(references);
				var win = ActionWindow.Show(() => {
					tree.OnGUI(GUILayoutUtility.GetRect(0, 100000, 0, 100000));
				});
				win.titleContent = new GUIContent("Found: " + references.Count + " references");
			}
			else {
				uNodeEditorUtility.DisplayMessage("", "No references found.");
			}
		}
		#endregion

		private static List<GraphSystemAttribute> _graphSystems;
		/// <summary>
		/// Find all graph system attributes.
		/// </summary>
		/// <returns></returns>
		public static List<GraphSystemAttribute> FindGraphSystemAttributes() {
			if(_graphSystems == null) {
				_graphSystems = new List<GraphSystemAttribute>();
				foreach(var assembly in EditorReflectionUtility.GetAssemblies()) {
					try {
						foreach(System.Type type in EditorReflectionUtility.GetAssemblyTypes(assembly)) {
							if(type.IsDefined(typeof(GraphSystemAttribute), false)) {
								var menuItem = (GraphSystemAttribute)type.GetCustomAttributes(typeof(GraphSystemAttribute), false)[0];
								menuItem.type = type;
								_graphSystems.Add(menuItem);
							}
						}
					}
					catch { continue; }
				}
			}
			return _graphSystems;
		}

		private static List<GraphConverter> _graphConverters;
		/// <summary>
		/// Find all available graph converters
		/// </summary>
		/// <returns></returns>
		public static List<GraphConverter> FindGraphConverters() {
			if(_graphConverters == null) {
				_graphConverters = new List<GraphConverter>();
				foreach(var assembly in EditorReflectionUtility.GetAssemblies()) {
					try {
						foreach(System.Type type in EditorReflectionUtility.GetAssemblyTypes(assembly)) {
							if(!type.IsAbstract && type.IsSubclassOf(typeof(GraphConverter))) {
								var converter = System.Activator.CreateInstance(type, true);
								_graphConverters.Add(converter as GraphConverter);
							}
						}
					}
					catch { continue; }
				}
				_graphConverters.Sort((x, y) => Comparer<int>.Default.Compare(x.order, y.order));
			}
			return _graphConverters;
		}

		/// <summary>
		/// Get the graph from <paramref name="obj"/>
		/// </summary>
		/// <param name="obj"></param>
		/// <returns></returns>
		public static Graph GetGraphData(object obj) {
			if(obj is IGraph) {
				return (obj as IGraph).GraphData;
			}
			if(obj is UGraphElement) {
				return (obj as UGraphElement).graph;
			}
			return null;
		}

		/// <summary>
		/// Get a graph system from a type
		/// </summary>
		/// <param name="type"></param>
		/// <returns></returns>
		public static GraphSystemAttribute GetGraphSystem(UnityEngine.Object unityObject) {
			if(unityObject == null)
				return null;
			return GetGraphSystem(unityObject.GetType());
		}

		/// <summary>
		/// Get a graph system from a type
		/// </summary>
		/// <param name="type"></param>
		/// <returns></returns>
		public static GraphSystemAttribute GetGraphSystem(Type type) {
			var graphs = FindGraphSystemAttributes();
			return graphs.FirstOrDefault((g) => g.type == type) ?? GraphSystemAttribute.Default;
		}

		// static bool hasCompilingInit;
		internal static void Initialize() {
			CG.OnSuccessGeneratingGraph += (generatedData, settings) => {
				if(settings.isPreview)
					return;
				foreach(var type in generatedData.types) {
					if(type is ITypeWithScriptData typeWithScriptData) {
						if(generatedData.classNames.TryGetValue(typeWithScriptData, out var className)) {
							if(typeWithScriptData is IScriptGraphType scriptType && scriptType.IsNested()) {
								typeWithScriptData.ScriptData.selfTypeData.typeName = scriptType.GetReflectionFullName(settings.nameSpace);
							}
							else {
								typeWithScriptData.ScriptData.selfTypeData.typeName = settings.nameSpace.Add(".") + className;
							}
							uNodeEditorUtility.MarkDirty(typeWithScriptData as UnityEngine.Object);//this will ensure the graph will be saved
																								   // Skip on generating in background
																								   // if (!settings.isAsync) { 
																								   // 	graph.graphData.lastCompiled = UnityEngine.Random.Range(1, int.MaxValue);
																								   // 	graph.graphData.lastSaved = graph.graphData.lastCompiled;
																								   // }
						}
					}
				}
				UpdateDatabase(new[] { generatedData });
				uNodeDatabase.ClearCache();
			};
			EditorBinding.onSceneSaving += (UnityEngine.SceneManagement.Scene scene, string path) => {
				//Save all graph.
				AutoSaveAllGraph();
			};
			EditorApplication.quitting += () => {
				SaveAllGraph();
				uNodeEditorUtility.SaveEditorData("", "EditorTabData");
			};
		}

		#region Saving
		/// <summary>
		/// Write all unsaved graph assets to disks.
		/// </summary>
		/// <param name="destroyRoot"></param>
		public static void SaveAllGraph() {
			//AssetDatabase.SaveAssets();
			var assets = FindAllGraphAssets(path => AssetDatabase.IsMainAssetAtPathLoaded(path)).ToArray();
			List<string> assetPath = new List<string>();
			foreach(var asset in assets) {
				if(EditorUtility.IsDirty(asset)) {
					assetPath.Add(AssetDatabase.GetAssetPath(asset));
					AssetDatabase.SaveAssetIfDirty(asset);
					SaveCallback?.Invoke(asset);
				}
			}
			EditorReflectionUtility.UpdateRuntimeTypes();

			//Auto backup
			if(assetPath.Count > 0 && uNodePreference.preferenceData.autoBackupOnSave) {
				CreateBackup(assetPath);
			}
		}

		/// <summary>
		/// Create a backup for all graphs
		/// </summary>
		/// <param name="directory"></param>
		internal static void CreateFullBackup(string directory = "Graphs-FullBackup") {
			CreateBackup(FindAllGraphAssets().Where(obj => AssetDatabase.IsMainAsset(obj)).Select(obj => AssetDatabase.GetAssetPath(obj)), directory, 10);
		}

		internal static void CreateBackup(IEnumerable<string> assets, string directory = "Graphs", int maxBackup = -1) {
			var dic = uNodePreference.backupPath + Path.DirectorySeparatorChar + directory;
			Directory.CreateDirectory(dic);
			string fileName = DateTime.Now.ToString("yyyy-dd-M--HH-mm-ss") + "---" + Path.GetRandomFileName() + ".zip";
			try {
				using(var zipToOpen = new FileStream(dic + Path.DirectorySeparatorChar + fileName, FileMode.OpenOrCreate)) {
					using(var archive = new ZipArchive(zipToOpen, ZipArchiveMode.Update)) {
						foreach(var path in assets.Distinct()) {
							archive.CreateEntryFromFile(path, path, System.IO.Compression.CompressionLevel.NoCompression);
						}
					}
				}
				RemoveBackup(directory, maxBackup > 0 ? maxBackup : uNodePreference.preferenceData.maxGraphBackup);
			}
			catch(Exception ex) {
				Debug.LogError("Create backup error: " + ex.ToString());
			}
		}

		internal static void RemoveBackup(string directory = "Graphs", int maxBackup = 100) {
			directory = uNodePreference.backupPath + (string.IsNullOrEmpty(directory) ? "" : Path.DirectorySeparatorChar + directory);
			var dir = Directory.CreateDirectory(directory);
			var files = dir.GetFiles();
			if(files.Length > maxBackup) {
				files = files.OrderBy(f => f.CreationTime).ToArray();
				int num = files.Length - maxBackup;
				for(int i = 0; i < num; i++) {
					files[i].Delete();
				}
			}
		}

		/// <summary>
		/// Save the graph into prefab.
		/// Note: this only work on not in play mode as it for auto save.
		/// </summary>
		/// <param name="graphAsset"></param>
		/// <param name="graph"></param>
		public static void AutoSaveGraph(GameObject graph) {
			if(Application.isPlaying)
				return;
			// EditorUtility.DisplayProgressBar("Saving", "Saving graph assets.", 1);
			SaveGraph(graph);
			// EditorUtility.ClearProgressBar();
		}

		/// <summary>
		/// Save all graphs into prefab.
		/// Note: this only work on not in play mode as it for auto save.
		/// </summary>
		/// <param name="destroyRoot"></param>
		public static void AutoSaveAllGraph() {
			if(Application.isPlaying)
				return;
			SaveAllGraph();
		}

		public static event Action<Object> SaveCallback;

		public static void SaveGraph(Object graphAsset) {
			//	if(graphAsset.name != graph.name) { //Ensure the name is same.
			//		graph.name = graphAsset.name;
			//	}
			//	{//Reset cache data & update last saved data.
			//		var roots = (graphAsset as GameObject).GetComponents<uNodeRoot>();
			//		var tempRoots = (graph as GameObject).GetComponents<uNodeRoot>();
			//		//Reset cached data
			//		if(roots.Length != tempRoots.Length) {
			//			UGraphView.ClearCache();
			//		} else {
			//			for(int i = 0; i < roots.Length; i++) {
			//				if(roots[i].Name != tempRoots[i].Name) {
			//					UGraphView.ClearCache();
			//					break;
			//				}
			//			}
			//		}
			//		//Update last saved data
			//		//var dateUID = DateTime.Now.GetTimeUID();
			//		//var scriptData = GenerationUtility.persistenceData.GetGraphData(graphAsset);
			//		//scriptData.compiledHash = default;
			//	}
			if(EditorUtility.IsPersistent(graphAsset)) {
				if(graphAsset is IScriptGraph scriptGraph) {
					foreach(var r in scriptGraph.TypeList.references) {
						if(r == null) continue;
						if(EditorUtility.IsDirty(r)) {
							EditorUtility.SetDirty(graphAsset);
							break;
						}
					}
				}
				if(EditorUtility.IsDirty(graphAsset)) {
					AssetDatabase.SaveAssetIfDirty(graphAsset);
					SaveCallback?.Invoke(graphAsset);
				}
			}
			else {
				uNodeEditorUtility.MarkDirty(graphAsset);
			}
			//	//Reset the cache data
			//	foreach(var r in graphs) {
			//		if(r == null)
			//			continue;
			//		var rType = ReflectionUtils.GetRuntimeType(r);
			//		if(rType is RuntimeGraphType graphType) {
			//			graphType.RebuildMembers();
			//		}
			//	}
		}
		#endregion

		#region Utilities
		/// <summary>
		/// Accept input: <see cref="GraphAsset"/>, <see cref="IScriptGraph"/>, <see cref="UGlobalEvent"/> and <see cref="CG.GeneratedData"/>
		/// </summary>
		/// <param name="assets"></param>
		public static void UpdateDatabase(IEnumerable<object> assets) {
			var db = uNodeUtility.GetDatabase();
			foreach(var asset in assets) {
				if(asset == null) continue;
				if(asset is GraphAsset graphAsset) {
					if(EditorUtility.IsPersistent(graphAsset) == false /*|| AssetDatabase.IsMainAsset(graphAsset) == false*/) continue;
					if(db.graphDatabases.Any(g => g.asset == graphAsset)) {
						continue;
					}
					db.graphDatabases.Add(new uNodeDatabase.GraphAssetDatabase() {
						asset = graphAsset,
					});
				}
				else if(asset is IScriptGraph scriptGraph) {
					if(db.nativeGraphDatabases.Any(g => g.ScriptGraph == scriptGraph)) {
						continue;
					}
					db.nativeGraphDatabases.Add(new uNodeDatabase.NativeGraphDatabase() {
						ScriptGraph = scriptGraph,
					});
					////Also add all graph asset references
					//if(scriptGraph.TypeList != null) {
					//	foreach(var type in scriptGraph.TypeList.references) {
					//		if(type is GraphAsset graph) {
					//			if(EditorUtility.IsPersistent(graph) == false) continue;
					//			if(db.graphDatabases.Any(g => g.asset == graph)) {
					//				continue;
					//			}
					//			db.graphDatabases.Add(new uNodeDatabase.GraphAssetDatabase() {
					//				asset = graph,
					//			});
					//		}
					//	}
					//}
				}
				else if(asset is UGlobalEvent globalEvent) {
					if(EditorUtility.IsPersistent(globalEvent) == false) continue;
					if(db.globalEventDatabases.Any(g => g.asset == globalEvent)) {
						continue;
					}
					db.globalEventDatabases.Add(new uNodeDatabase.RuntimeGlobalEventDatabase() {
						asset = globalEvent,
						guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(globalEvent))
					});
				}
				else if(asset is CG.GeneratedData generatedData) {
					UpdateDatabase(generatedData.types);
					if(generatedData.graphOwner is IScriptGraph) {
						UpdateDatabase(new[] { generatedData.graphOwner });
					}
				}
				//else {
				//	throw new InvalidOperationException();
				//}
			}
			EditorUtility.SetDirty(db);
			uNodeDatabase.ClearCache();
		}

		public static void UpdateDatabase(bool canCreateDB = true) {
			var db = uNodeUtility.GetDatabase();
			if(db == null && canCreateDB && EditorUtility.DisplayDialog("No graph database", "There's no graph database found in the project, do you want to create new?", "Ok", "Cancel")) {
				while(true) {
					var path = EditorUtility.SaveFolderPanel("Select resources folder to save database to", "Assets", "").Replace('/', Path.DirectorySeparatorChar);
					if(!string.IsNullOrEmpty(path)) {
						if(path.StartsWith(Directory.GetCurrentDirectory(), StringComparison.Ordinal) && path.ToLower().EndsWith("resources")) {
							db = ScriptableObject.CreateInstance<uNodeDatabase>();
							path = path.Remove(0, Directory.GetCurrentDirectory().Length + 1) + Path.DirectorySeparatorChar + "uNodeDatabase.asset";
							AssetDatabase.CreateAsset(db, path);
						}
						else {
							uNodeEditorUtility.DisplayErrorMessage("Please select 'Resources' folder in project");
							continue;
						}
					}
					break;
				}
			}
			if(db != null) {
				UpdateDatabase(GraphEditorUtility.FindAllGraphAssets());

				var graphEvents = uNodeEditorUtility.FindAssetsByType<UGlobalEvent>();
				db.globalEventDatabases.Clear();
				UpdateDatabase(graphEvents);
			}
		}

		public static bool ReorderMoveUp<T>(UGraphElement element) where T : UGraphElement {
			var index = element.GetSiblingIndex();
			if(index == 0) {
				if(element.parent is T) {
					return false;
				}
				else {
					var parentIndex = element.parent.GetSiblingIndex();
					element.SetParent(element.parent.parent);
					element.SetSiblingIndex(parentIndex);
					return true;
				}
			}
			else {
				element.SetSiblingIndex(--index);
				return true;
			}
		}

		public static bool ReorderMoveDown<T>(UGraphElement element) where T : UGraphElement {
			var index = element.GetSiblingIndex();
			if(index + 1 >= element.parent.childCount) {
				if(element.parent is T) {
					return false;
				}
				else {
					var parentIndex = element.parent.GetSiblingIndex();
					element.SetParent(element.parent.parent);
					element.SetSiblingIndex(parentIndex + 1);
					return true;
				}
			}
			else {
				element.SetSiblingIndex(++index);
				return true;
			}
		}

		public static void RefactorElementName(Vector2 mousePosition, UGraphElement element, Action onRenamed) {
			string tempName = element.name;
			ActionPopupWindow.Show(
				() => {
					tempName = EditorGUILayout.TextField("Name", tempName);
				},
				onGUIBottom: () => {
					if(GUILayout.Button("Apply") || Event.current.keyCode == KeyCode.Return) {
						if(tempName != element.name) {
							uNodeEditorUtility.RegisterUndo(element, "Rename: " + element.name);
							element.name = GetUniqueName(tempName, element.graph);
							uNodeGUIUtility.GUIChangedMajor(element);
							onRenamed?.Invoke();
						}
						ActionPopupWindow.CloseLast();
					}
				}).ChangePosition(mousePosition).headerName = "Rename";
		}

		public static void RefactorFunctionName(Vector2 mousePosition, Function function, Action onRenamed) {
			string tempName = function.name;
			ActionPopupWindow.Show(
				() => {
					tempName = EditorGUILayout.TextField("Function Name", tempName);
				},
				onGUIBottom: () => {
					if(GUILayout.Button("Apply") || Event.current.keyCode == KeyCode.Return) {
						if(tempName != function.name) {
							uNodeEditorUtility.RegisterUndo(function, "Rename function: " + function.name);
							function.name = GetUniqueName(tempName, function.graph);
							uNodeGUIUtility.GUIChangedMajor(function);
							onRenamed?.Invoke();
						}
						ActionPopupWindow.CloseLast();
					}
				}).ChangePosition(mousePosition).headerName = "Rename Function";
		}

		public static void RefactorPropertyName(Vector2 mousePosition, Property property, Action onRenamed) {
			string tempName = property.name;
			ActionPopupWindow.Show(
				() => {
					tempName = EditorGUILayout.TextField("Property Name", tempName);
				},
				onGUIBottom: () => {
					if(GUILayout.Button("Apply") || Event.current.keyCode == KeyCode.Return) {
						if(tempName != property.name) {
							uNodeEditorUtility.RegisterUndo(property, "Rename property: " + property.name);
							property.name = GetUniqueName(tempName, property.graph);
							uNodeGUIUtility.GUIChangedMajor(property);
							onRenamed?.Invoke();
						}
						ActionPopupWindow.CloseLast();
					}
				}).ChangePosition(mousePosition).headerName = "Rename Property";
		}

		public static void RefactorVariableName(Vector2 mousePosition, Variable variable, Action onRenamed) {
			string tempName = variable.name;
			ActionPopupWindow.Show(
				() => {
					tempName = EditorGUILayout.TextField("Variable Name", tempName);
				},
				onGUIBottom: () => {
					if(GUILayout.Button("Apply") || Event.current.keyCode == KeyCode.Return) {
						if(tempName != variable.name) {
							uNodeEditorUtility.RegisterUndo(variable, "Rename variable: " + variable.name);
							variable.name = GetUniqueName(tempName, variable.graph);
							uNodeGUIUtility.GUIChangedMajor(variable);
							onRenamed?.Invoke();
						}
						ActionPopupWindow.CloseLast();
					}
				}).ChangePosition(mousePosition).headerName = "Rename Variable";
		}

		public static string GetUniqueName(string name, Graph graph) {
			name = uNodeUtility.AutoCorrectName(name);
			var index = 0;
			var fixName = name;
			var variables = graph.variableContainer.GetObjects(true);
			while(variables.Any(v => v.name == fixName)) {
				fixName = name + (++index);
			}
			var properties = graph.propertyContainer.GetObjects(true);
			while(properties.Any(v => v.name == fixName)) {
				fixName = name + (++index);
			}
			var functions = graph.functionContainer.GetObjects(true);
			while(functions.Any(v => v.name == fixName)) {
				fixName = name + (++index);
			}
			return fixName;
		}

		public static string GetUniqueName(string name, Graph graph, Func<UGraphElement, bool> exclusion) {
			name = uNodeUtility.AutoCorrectName(name);
			var index = 0;
			var fixName = name;
			var variables = graph.variableContainer.GetObjects(true);
			while(variables.Any(v => v.name == fixName && !exclusion(v))) {
				fixName = name + (++index);
			}
			var properties = graph.propertyContainer.GetObjects(true);
			while(properties.Any(v => v.name == fixName && !exclusion(v))) {
				fixName = name + (++index);
			}
			var functions = graph.functionContainer.GetObjects(true);
			while(functions.Any(v => v.name == fixName && !exclusion(v))) {
				fixName = name + (++index);
			}
			return fixName;
		}

		/// <summary>
		/// Find all graphs assets ( <see cref="IGraph"/>, <see cref="IScriptGraph"/> )
		/// </summary>
		/// <returns></returns>
		public static IEnumerable<Object> FindAllGraphAssets(Func<string, bool> validation = null) {
			var assets = uNodeEditorUtility.FindAssetsByType<ScriptableObject>(path => {
				var type = AssetDatabase.GetMainAssetTypeAtPath(path);
				return type.IsCastableTo(typeof(IGraph)) || type.IsCastableTo(typeof(IScriptGraph)) && (validation == null || validation(path));
			});
			foreach(var asset in assets) {
				yield return asset;
			}
		}

		/// <summary>
		/// Find all graphs in projects including the nested graphs.
		/// </summary>
		/// <remarks>
		/// This will including <see cref="IGraph"/>, <see cref="IScriptGraph"/> and all nested graphs.
		/// </remarks>
		/// <returns></returns>
		public static IEnumerable<UnityEngine.Object> FindAllGraphIncludingNestedGraphs(Func<string, bool> validation = null) {
			var assets = uNodeEditorUtility.FindAssetsByType<ScriptableObject>(path => {
				var type = AssetDatabase.GetMainAssetTypeAtPath(path);
				return type.IsCastableTo(typeof(IGraph)) || type.IsCastableTo(typeof(IScriptGraph)) && (validation == null || validation(path));
			});
			foreach(var asset in assets) {
				if(asset is IGraph) {
					yield return asset;
				}
				if(asset is IScriptGraph scriptGraph) {
					yield return asset;
					foreach(var t in scriptGraph.TypeList) {
						if(t is IGraph) {
							yield return t;
						}
					}
				}
			}
		}

		/// <summary>
		/// Find all graphs assets ( excluding the <see cref="IScriptGraph"/> )
		/// </summary>
		/// <typeparam name="T"></typeparam>
		/// <returns></returns>
		public static IEnumerable<T> FindGraphs<T>() where T : GraphAsset {
			return uNodeEditorUtility.FindAssetsByType<T>();
		}

		/// <summary>
		/// Find graph asset by Type
		/// </summary>
		/// <param name="type"></param>
		/// <returns></returns>
		public static IEnumerable<Object> FindGraphs(Type type) {
			return uNodeEditorUtility.FindAssetsByType(type);
		}

		/// <summary>
		/// Determines whether two functions have the same signature.
		/// </summary>
		/// <param name="a">The first function to compare.</param>
		/// <param name="b">The second function to compare.</param>
		/// <returns><see langword="true"/> if both functions have the same name and parameter types in the same order; otherwise, <see
		/// langword="false"/>.</returns>
		internal static bool AreSameSignature(Function a, Function b) {
			if(a.name == b.name) {
				if(a.parameters.Count == b.parameters.Count) {
					for(int i = 0; i < a.parameters.Count; i++) {
						if(a.parameters[i].Type != b.parameters[i].Type) {
							return false;
						}
					}
					return true;
				}
			}
			return false;
		}
		#endregion
	}
}