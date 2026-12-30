using System;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using Object = UnityEngine.Object;
using System.Collections;
using MaxyGames.UNode.Nodes;

namespace MaxyGames.UNode.Editors.Analyzer {
	class DefaultGraphAnalyzer : GraphAnalyzer {
		public override int order => int.MinValue;

		public override bool IsValidAnalyzerForGraph(Type graphType) => true;

		public override bool IsValidAnalyzerForNode(Type nodeType) => true;

		public override bool IsValidAnalyzerForElement(Type elementType) => true;

		public override void CheckGraphErrors(ErrorAnalyzer analyzer, IGraph graph) {
			var graphData = graph.GraphData;
			if(graphData == null) return;
			if(graph is IUsingNamespace) {
				var namespaces = EditorReflectionUtility.GetNamespaces();
				var graphNamespace = string.Empty;
				if(graph is INamespace nsGraph) {
					graphNamespace = nsGraph.Namespace;
				}
				foreach(var ns in graph.GetUsingNamespaces()) {
					if(!namespaces.Contains(ns)) {
						if(graphNamespace != ns && graphNamespace.Add(".").StartsWith(ns) == false) {
							analyzer.RegisterError(graphData, $@"Using Namespace: '{ns}' was not found.");
						}
					}
				}
			}
			else if(graph is IScriptGraphType scriptGraphType) {
				var namespaces = EditorReflectionUtility.GetNamespaces();
				var graphNamespace = scriptGraphType.ScriptTypeData.scriptGraph.Namespace;
				foreach(var ns in graph.GetUsingNamespaces()) {
					if(!namespaces.Contains(ns)) {
						if(graphNamespace != ns && graphNamespace.Add(".").StartsWith(ns) == false) {
							analyzer.RegisterError(graphData, $@"Using Namespace: '{ns}' was not found.");
						}
					}
				}
			}
			var inheritType = graph.GetGraphInheritType();
			if(graph is IClassModifier) {
				var modifier = (graph as IClassModifier).GetModifier();
				if(modifier.ReadOnly) {
					if(graph is IClassGraph classGraph) {
						if(classGraph.IsStruct == false) {
							analyzer.RegisterError(graphData, $@"Readonly modifier is only supported for struct.");
						}
						else {
							foreach(var variable in classGraph.GetVariables()) {
								if(variable.modifier.ReadOnly == false) {
									analyzer.RegisterError(variable, $@"Variable from readonly struct must be readonly.");
								}
							}
						}
					}

				}
				if(modifier.Static) {
					//Analize for static graph
					if(graph is IClassGraph classGraph) {
						if(classGraph.InheritType != null && classGraph.InheritType != typeof(object)) {
							analyzer.RegisterError(graphData, "Static modifier cannot use inheritance or must inherit from System.Object");
						}
					}
					if(graph is IGraphWithVariables) {
						var variables = graph.GetVariables();
						foreach(var element in variables) {
							if(element.modifier.Static == false) {
								analyzer.RegisterError(element, "Static graph cannot have instance variables");
							}
						}
					}
					if(graph is IGraphWithProperties) {
						var functions = graph.GetProperties();
						foreach(var element in functions) {
							if(element.modifier.Static == false) {
								analyzer.RegisterError(element, "Static graph cannot have instance properties");
							}
						}
					}
					if(graph is IGraphWithFunctions) {
						var functions = graph.GetFunctions();
						foreach(var element in functions) {
							if(element.modifier.Static == false) {
								analyzer.RegisterError(element, "Static graph cannot have instance functions");
							}
						}
					}
					if(graph is IGraphWithConstructors) {
						var ctors = graph.GetConstructors();
						foreach(var element in ctors) {
							if(element.modifier.Static == false) {
								analyzer.RegisterError(element, "Static graph cannot have instance constructors");
							}
							if(element.parameters.Count > 0) {
								analyzer.RegisterError(element, "Static constructor cannot have parameters");
							}
						}
					}
				}
			}
			if(graph is IGraphWithVariables) {
				var variables = graph.GetVariables();
				foreach(var element in variables) {
					if(element.attributes != null) {
						foreach(var att in element.attributes) {
							var usage = ReflectionUtils.GetAttributeUsage(att.type);
							if(usage != null && usage.AllowMultiple == false) {
								if(element.attributes.Count(a => a.type == att.type) > 1) {
									analyzer.RegisterError(element, $"Duplicate '{att.type}' attribute");
									break;
								}
							}
						}
					}
					var type = element.type;
					if(type == null) {
						analyzer.RegisterError(element, $"Null or missing type: {element.serializedValue.typeName}");
						break;
					}
					if(type.IsGenericType && type.IsConstructedGenericType == false) {
						analyzer.RegisterError(element, $"Type is open generic type, please assign the generic parameter type");
						break;
					}
				}
			}
			if(inheritType != null && graph is IGraphWithFunctions) {
				var functions = graph.GetFunctions();
				foreach(var function in functions) {
					try {
						if(function.genericParameters != null && function.genericParameters.Length > 0) {
							var genericNames = new HashSet<string>();
							foreach(var gp in function.genericParameters) {
								if(gp == null)
									continue;
								if(string.IsNullOrWhiteSpace(gp.name) || uNodeUtility.AutoCorrectName(gp.name) != gp.name) {
									analyzer.RegisterError(function, $"Generic parameter name '{gp.name}' is not a valid C# identifier.");
								}
								else if(!genericNames.Add(gp.name)) {
									analyzer.RegisterError(function, $"Duplicate generic parameter name: '{gp.name}'.");
								}
								if(gp.classConstraint && gp.structConstraint) {
									analyzer.RegisterError(function, $"Generic parameter '{gp.name}' cannot have both class and struct constraints.");
								}
								if(gp.structConstraint && gp.newConstraint) {
									analyzer.RegisterError(function, $"Generic parameter '{gp.name}' cannot have both struct and new() constraints.");
								}
								if(gp.typeConstraint != null && gp.typeConstraint.isAssigned) {
									var constraint = gp.typeConstraint.type;
									if(constraint != null && constraint != typeof(object)) {
										if(constraint.IsGenericParameter || constraint.ContainsGenericParameters) {
											analyzer.RegisterError(function, $"Generic parameter '{gp.name}' constraint cannot reference a generic parameter: '{constraint.PrettyName()}'.");
										}
										else if(gp.structConstraint && !constraint.IsInterface) {
											analyzer.RegisterError(function, $"Generic parameter '{gp.name}' with struct constraint cannot have base type constraint '{constraint.PrettyName()}'.");
										}
										else if(constraint.IsSealed) {
											analyzer.RegisterError(function, $"Generic parameter '{gp.name}' cannot use sealed type '{constraint.PrettyName()}' as constraint.");
										}
										else if(constraint.IsValueType && !gp.structConstraint) {
											analyzer.RegisterError(function, $"Generic parameter '{gp.name}' cannot use value type '{constraint.PrettyName()}' as constraint.");
										}
									}
								}
							}
							if(function.parent is Property) {
								analyzer.RegisterError(function, "Property accessor functions cannot be generic.");
							}
							if(GraphEditorUtility.IsUnityMessageFunction(function)) {
								analyzer.RegisterError(function, $"Unity message function '{function.name}' cannot be generic.");
							}
						}
						var returnType = function.ReturnType();
						if(returnType != typeof(void)) {
							bool isCoroutine = returnType.IsCastableTo(typeof(IEnumerable)) || returnType.IsCastableTo(typeof(IEnumerator));
							bool hasReturn = false;
							bool isAsync = function.modifier.Async;

							var nodes = CG.Nodes.FindAllConnections(function.Entry, includeFlowOutput: true);
							foreach(var node in nodes) {
								if(isAsync) {
									if(node.node is AwaitNode) {
										hasReturn = true;
										break;
									}
								}
								else if(node.node is NodeReturn) {
									hasReturn = true;
									break;
								}
								else if(isCoroutine) {
									foreach(var port in node.FlowInputs) {
										if(port.IsCoroutine()) {
											hasReturn = true;
											break;
										}
									}
									if(hasReturn) break;
								}
							}
							if(hasReturn == false) {
								if(isAsync) {
									analyzer.RegisterError(function.Entry, $@"Function: {function.name} need to have await node.");
								}
								else if(isCoroutine) {
									analyzer.RegisterError(function.Entry, $@"Function: {function.name} need to have return or yield return node.");
								}
								else {
									analyzer.RegisterError(function.Entry, $@"Function: {function.name} need to have return node.");
								}
							}
						}
						if(function.modifier.Static) {
							//Analizer for static function
							if(function.attributes.Any(a => a.attributeType == typeof(System.Runtime.CompilerServices.ExtensionAttribute))) {
								if(function.parameters.Count == 0) {
									analyzer.RegisterError(function, $@"Function: {function.name} need at least one parameter to mark as extension.");
								}
							}
						}
						else {
							var baseMember = ReflectionUtils.FindBaseMethod(inheritType, function);
							if(function.modifier.Override) {
								if(baseMember == null) {
									analyzer.RegisterError(function, $@"Function: {function.name} has no suitable function found to override.");
								}
								else if(baseMember.IsVirtual == false && baseMember.IsAbstract == false) {
									analyzer.RegisterError(function, $@"Function: {function.name} is unable to overriden because the base function is not virtual/abstract.");
								}
							}
							else {
								if(baseMember != null && (baseMember.IsVirtual || baseMember.IsAbstract)) {
									analyzer.RegisterError(function, $@"Function: {function.name} is virtual/overridable but this function is not use override modifier this lead to incorrect behavior please use override modifier or rename this function.", () => {
										function.modifier.SetOverride();
									});
								}
							}
						}
						if(function.attributes != null) {
							foreach(var att in function.attributes) {
								var usage = ReflectionUtils.GetAttributeUsage(att.type);
								if(usage != null && usage.AllowMultiple == false) {
									if(function.attributes.Count(a => a.type == att.type) > 1) {
										analyzer.RegisterError(function, $"Duplicate '{att.type}' attribute");
										break;
									}
								}
							}
						}
					}
					catch(Exception ex) {
						analyzer.RegisterError(function, ex.ToString());
					}
				}
			}
			if(graph is IGraphWithProperties) {
				var properties = graph.GetProperties();
				foreach(var element in properties) {
					try {
						if(inheritType != null && element.modifier.Override) {
							var member = inheritType.GetProperty(element.name, MemberData.flags);
							if(member == null) {
								analyzer.RegisterError(element, $@"Property: {element.name} has no suitable property found to override.");
							}
							else {
								//TODO: check for property error because of override
							}
						}
						if(element.attributes != null) {
							foreach(var att in element.attributes) {
								var usage = ReflectionUtils.GetAttributeUsage(att.type);
								if(usage != null && usage.AllowMultiple == false) {
									if(element.attributes.Count(a => a.type == att.type) > 1) {
										analyzer.RegisterError(element, $"Duplicate '{att.type}' attribute");
										break;
									}
								}
							}
						}
						var type = element.ReturnType();
						if(type == null) {
							analyzer.RegisterError(element, $"Null or missing type: {element.type.typeName}");
							break;
						}
						if(type.IsGenericType && type.IsConstructedGenericType == false) {
							analyzer.RegisterError(element, $"Type is open generic type, please assign the generic parameter type");
							break;
						}
					}
					catch(Exception ex) {
						analyzer.RegisterError(element, ex.ToString());
					}
				}
			}
			if(graph is IInterfaceSystem) {
				var ifaceSystem = graph as IInterfaceSystem;
				var ifaces = ifaceSystem.Interfaces;
				if(ifaces != null) {
					foreach(var iface in ifaces) {
						if(!iface.isAssigned)
							continue;
						var type = iface.type;
						if(type == null)
							continue;
						var methods = type.GetMethods();
						for(int i = 0; i < methods.Length; i++) {
							var member = methods[i];
							if(member.Name.StartsWith("get_", StringComparison.Ordinal) || member.Name.StartsWith("set_", StringComparison.Ordinal)) {
								continue;
							}
							if(member.IsAbstract) {
								var genericArguments = member.GetGenericArguments();
								var function = graph.GetFunction(
									member.Name,
									genericArguments.Length,
									member.GetParameters().Select(item => item.ParameterType).ToArray());
								if(function == null) {
									string unsupportedConstraint = null;
									for(int g = 0; g < genericArguments.Length; g++) {
										var message = GenericParameterData.GetUnsupportedConstraintMessage(genericArguments[g]);
										if(message != null) {
											unsupportedConstraint = $"Generic parameter '{genericArguments[g].Name}': {message}.";
											break;
										}
									}
									if(unsupportedConstraint != null) {
										analyzer.RegisterError(graphData,
											$@"The graph does not implement interface method: '{type.PrettyName()}' type: '{EditorReflectionUtility.GetPrettyMethodName(member)}' ({unsupportedConstraint})");
									}
									else {
										analyzer.RegisterError(graphData,
											$@"The graph does not implement interface method: '{type.PrettyName()}' type: '{EditorReflectionUtility.GetPrettyMethodName(member)}'",
											() => {
												uNodeEditorUtility.RegisterUndo(graph);
												var container = graph.GraphData.functionContainer;
												var groupName = type.PrettyName();
												NodeEditorUtility.AddNewFunction(container, member.Name, member.ReturnType,
													member.GetParameters().Select(item => new ParameterData(item)).ToArray(),
													genericArguments.Select(item => item.Name).ToArray(), func => {
														var genericTypes = GraphEditorUtility.CopyGenericParametersFromMethod(func, member);
														GraphEditorUtility.SubstituteMethodSignature(func, member, genericTypes);
														var group = container.GetObjectInChildren<UGroupElement>(e => e.name == groupName, findInsideGroup: true);
														if(group == null) {
															NodeEditorUtility.AddNewObject<UGroupElement>(groupName, container, g => group = g);
														}
														func.SetParent(group);
													});
												uNodeGUIUtility.GUIChanged(graph, UIChangeType.Important);
											});
									}
								}
								else if(genericArguments.Length > 0) {
									ValidateInterfaceGenericConstraints(analyzer, type, member, function);
								}
							}
						}
						var properties = type.GetProperties();
						for(int i = 0; i < properties.Length; i++) {
							var member = properties[i];
							if(!graph.GetProperty(member.Name)) {
								analyzer.RegisterError(graphData,
									$@"The graph does not implement interface property: '{type.PrettyName()}' type: '{member.PropertyType.PrettyName()}'",
									() => {
										uNodeEditorUtility.RegisterUndo(graph);
										var container = graph.GraphData.propertyContainer;
										var groupName = type.PrettyName();
										NodeEditorUtility.AddNewProperty(graph.GraphData.propertyContainer, member.Name, member.PropertyType, prop => {
											var group = container.GetObjectInChildren<UGroupElement>(e => e.name == groupName, findInsideGroup: true);
											if(group == null) {
												NodeEditorUtility.AddNewObject<UGroupElement>(groupName, container, g => group = g);
											}
											prop.SetParent(group);
										});
										uNodeGUIUtility.GUIChanged(graph, UIChangeType.Important);
									});
							}
						}
					}
				}
			}
		}

		public override void CheckElementErrors(ErrorAnalyzer analizer, UGraphElement element) {
			if(element is IErrorCheck errorCheck) {
				try {
					errorCheck.CheckError(analizer);
				}
				catch(Exception exception) {
					analizer.RegisterError(element, exception.Message);
				}
			}
			if(element is NodeContainer container) {
				var nodes = container.GetObjectsInChildren<NodeObject>(true);
				foreach(var node in nodes) {
					if(node.FlowInputs.Any(item => item.isConnected) && node.FlowOutputs.Any(item => item.isConnected)) {
						if(CG.Nodes.IsStackOverflow(node)) {
							analizer.RegisterError(node, "This node has circular reference flows which is not valid in current context");
						}
					}
					if(node.ValueInputs.Any(item => item.isConnected) && node.ValueInputs.Any(item => item.isConnected)) {
						if(IsValueRecusive(node)) {
							analizer.RegisterError(node, "This node has circular reference values which will cause stack overflow");
						}
					}
				}
			}
		}

		private static bool IsValueRecusive(NodeObject original, NodeObject current = null, HashSet<NodeObject> prevs = null) {
			if(current == null)
				current = original;
			if(prevs == null)
				prevs = new HashSet<NodeObject>();
			if(prevs.Contains(current)) {
				return false;
			}
			prevs.Add(current);
			for(int i = 0; i < current.ValueInputs.Count; i++) {
				if(current.ValueInputs[i].isConnected) {
					var tPort = current.ValueInputs[i].GetTargetPort();
					if(tPort.isVariable == false) {
						var tNode = tPort.node;
						if(tNode == original || IsValueRecusive(original, tNode, prevs)) {
							return true;
						}
					}
				}
			}
			return false;
		}

		//private static bool IsRecusive(NodeObject original, bool skipCoroutine, NodeObject current = null, HashSet<NodeObject> prevs = null) {
		//	if(current == null)
		//		current = original;
		//	if(prevs == null)
		//		prevs = new HashSet<NodeObject>();
		//	if(prevs.Contains(current)) {
		//		return false;
		//	}
		//	prevs.Add(current);
		//	for(int i = 0; i < current.FlowOutputs.Count; i++) {
		//		if(current.FlowOutputs[i].isConnected) {
		//			if(skipCoroutine && current.FlowOutputs[i].IsSelfCoroutine() == true) {
		//				continue;
		//			}
		//			var flow = current.FlowOutputs[i].GetTargetNode();
		//			if(flow == original || IsRecusive(original, skipCoroutine, flow, prevs)) {
		//				return true;
		//			}
		//		}
		//	}
		//	return false;
		//}

		private static void ValidateInterfaceGenericConstraints(ErrorAnalyzer analyzer, Type interfaceType, MethodInfo member, Function function) {
			var genericArguments = member.GetGenericArguments();
			if(function.genericParameters == null || function.genericParameters.Length != genericArguments.Length) {
				return;
			}
			bool reportedUnsupported = false;
			for(int i = 0; i < genericArguments.Length; i++) {
				var source = genericArguments[i];
				var target = function.genericParameters[i];
				if(target == null) {
					continue;
				}
				var attributes = source.GenericParameterAttributes;
				bool sourceStruct = (attributes & GenericParameterAttributes.NotNullableValueTypeConstraint) != 0;
				bool sourceClass = !sourceStruct && (attributes & GenericParameterAttributes.ReferenceTypeConstraint) != 0;
				bool sourceNew = !sourceStruct && (attributes & GenericParameterAttributes.DefaultConstructorConstraint) != 0;
				bool targetStruct = target.structConstraint;
				bool targetClass = !targetStruct && target.classConstraint;
				bool targetNew = !targetStruct && target.newConstraint;
				if(sourceStruct != targetStruct || sourceClass != targetClass || sourceNew != targetNew) {
					analyzer.RegisterError(function, $"Generic parameter '{target.name}' constraints do not match interface method '{interfaceType.PrettyName()}.{member.Name}'.");
					continue;
				}
				Type sourceTypeConstraint = GenericParameterData.GetSingleTypeConstraint(source, out bool unsupported);
				if(unsupported) {
					if(!reportedUnsupported) {
						analyzer.RegisterError(function, $"Interface method '{interfaceType.PrettyName()}.{member.Name}' has generic constraints that are not supported.");
						reportedUnsupported = true;
					}
					continue;
				}
				Type targetTypeConstraint = target.typeConstraint?.type;
				if(targetTypeConstraint == typeof(object)) {
					targetTypeConstraint = null;
				}
				if(!ReflectionUtils.IsTypeEqual(sourceTypeConstraint, targetTypeConstraint)) {
					analyzer.RegisterError(function, $"Generic parameter '{target.name}' type constraint does not match interface method '{interfaceType.PrettyName()}.{member.Name}'.");
				}
			}
		}

		public override void CheckNodeErrors(ErrorAnalyzer analizer, Node node) {
			node.CheckError(analizer);
		}
	}
}