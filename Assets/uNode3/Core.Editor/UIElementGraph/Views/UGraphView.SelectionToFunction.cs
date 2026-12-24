using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using MaxyGames.UNode.Nodes;

namespace MaxyGames.UNode.Editors {
	public partial class UGraphView {
		private sealed class FlowBoundary {
			public FlowOutput externalOutput;
			public FlowInput externalInput;
			public FlowInput selectedInput;
			public FlowOutput selectedOutput;
			public Connection connection;
		}

		private sealed class ValueBoundary {
			public ValueOutput selectedOrExternalOutput;
			public List<ValueInput> inputs = new List<ValueInput>();
			public List<Connection> connections = new List<Connection>();
		}

		private void SelectionToFunction(Vector2 mousePosition) {
			var editorData = graphEditor.graphData;
			if(editorData == null || editorData.graphData == null || editorData.graph == null ||
				editorData.IsInMainGraph == false || editorData.graphData.CanAddFunction() == false) {
				return;
			}

			// Collect selected node objects; skip block views.
			var selectedNodes = new List<NodeObject>();
			foreach(var n in editorData.selectedNodes) {
				var view = GetNodeView(n);
				if(view == null || view.isBlock)
					continue;
				selectedNodes.Add(n);
			}
			if(selectedNodes.Count == 0)
				return;

			foreach(var n in selectedNodes) {
				if(n.node is BaseEntryNode || n.node is BaseEventNode) {
					EditorUtility.DisplayDialog("Selection to Function",
						"The selection cannot contain entry or event nodes.", "OK");
					return;
				}
			}
			var selectedSet = new HashSet<NodeObject>(selectedNodes);

			// Collect flow connections that cross the selection boundary.
			var incomingFlows = new List<FlowBoundary>();
			var outgoingFlows = new List<FlowBoundary>();
			foreach(var nodeObject in selectedNodes) {
				foreach(var input in nodeObject.FlowInputs) {
					foreach(var c in input.connections.ToArray()) {
						if(!c.isValid || selectedSet.Contains(c.output.node))
							continue;
						incomingFlows.Add(new FlowBoundary {
							externalOutput = c.output,
							selectedInput = input,
							connection = c,
						});
					}
				}
				foreach(var output in nodeObject.FlowOutputs) {
					foreach(var c in output.connections.ToArray()) {
						if(!c.isValid || selectedSet.Contains(c.input.node))
							continue;
						outgoingFlows.Add(new FlowBoundary {
							selectedOutput = output,
							externalInput = c.input,
							connection = c,
						});
					}
				}
			}

			if(incomingFlows.Count > 1 || outgoingFlows.Count > 1) {
				EditorUtility.DisplayDialog("Selection to Function",
					"The selection has more than one flow connection to the outside.\n" +
					"Use Selection to macro for this selection.", "OK");
				return;
			}

			// Collect value connections that cross the selection boundary.
			var incomingValues = new List<ValueBoundary>(); // external output -> selected inputs
			var outgoingValues = new List<ValueBoundary>(); // selected output -> external inputs
			foreach(var nodeObject in selectedNodes) {
				foreach(var input in nodeObject.ValueInputs) {
					foreach(var c in input.connections.ToArray()) {
						if(!c.isValid || selectedSet.Contains(c.output.node))
							continue;
						var boundary = incomingValues.FirstOrDefault(b => b.selectedOrExternalOutput == c.output);
						if(boundary == null) {
							boundary = new ValueBoundary { selectedOrExternalOutput = c.output };
							incomingValues.Add(boundary);
						}
						if(!boundary.inputs.Contains(input)) {
							boundary.inputs.Add(input);
							boundary.connections.Add(c);
						}
					}
				}
				foreach(var output in nodeObject.ValueOutputs) {
					foreach(var c in output.connections.ToArray()) {
						if(!c.isValid || selectedSet.Contains(c.input.node))
							continue;
						var boundary = outgoingValues.FirstOrDefault(b => b.selectedOrExternalOutput == output);
						if(boundary == null) {
							boundary = new ValueBoundary { selectedOrExternalOutput = output };
							outgoingValues.Add(boundary);
						}
						if(!boundary.inputs.Contains(c.input)) {
							boundary.inputs.Add(c.input);
							boundary.connections.Add(c);
						}
					}
				}
			}

			bool hasFlowNodes = selectedNodes.Any(n => n.FlowInputs.Count > 0 || n.FlowOutputs.Count > 0);
			bool hasFlowBoundary = incomingFlows.Count > 0 || outgoingFlows.Count > 0;
			if(!hasFlowNodes && outgoingValues.Count > 1) {
				EditorUtility.DisplayDialog("Selection to Function",
					"A value-only selection can have only one output value.", "OK");
				return;
			}
			if(hasFlowNodes && outgoingValues.Count > 0 && hasFlowBoundary == false) {
				EditorUtility.DisplayDialog("Selection to Function",
					"The selection needs a flow connection to the outside to return an out value.", "OK");
				return;
			}
			bool returnsValue = !hasFlowNodes && outgoingValues.Count == 1;

			// Build function parameters.
			var parameterOrder = new List<ParameterData>();
			var inParameters = new List<KeyValuePair<ParameterData, ValueBoundary>>();
			var outParameters = new List<KeyValuePair<ParameterData, ValueBoundary>>();
			var usedNames = new HashSet<string>();
			string UniqueParameterName(string baseName, string fallback) {
				string name = uNodeUtility.AutoCorrectName(baseName);
				if(string.IsNullOrEmpty(name)) {
					name = fallback;
				}
				string candidate = name;
				int index = 1;
				while(!usedNames.Add(candidate)) {
					candidate = name + index;
					index++;
				}
				return candidate;
			}
			foreach(var boundary in incomingValues) {
				var param = new ParameterData(
					UniqueParameterName(boundary.selectedOrExternalOutput.GetPrettyName(), "input"),
					boundary.selectedOrExternalOutput.type ?? typeof(object));
				parameterOrder.Add(param);
				inParameters.Add(new KeyValuePair<ParameterData, ValueBoundary>(param, boundary));
			}
			if(hasFlowNodes) {
				foreach(var boundary in outgoingValues) {
					var param = new ParameterData(
						UniqueParameterName(boundary.selectedOrExternalOutput.GetPrettyName(), "output"),
						boundary.selectedOrExternalOutput.type ?? typeof(object)) {
						refKind = RefKind.Out,
					};
					parameterOrder.Add(param);
					outParameters.Add(new KeyValuePair<ParameterData, ValueBoundary>(param, boundary));
				}
			}
			Type returnType = returnsValue ? (outgoingValues[0].selectedOrExternalOutput.type ?? typeof(object)) : typeof(void);

			uNodeEditorUtility.RegisterUndo(editorData.owner, "Selection to Function");

			// Create the function and its entry.
			var function = CreateSelectionFunction(parameterOrder, returnType);

			// Disconnect old boundary connections before moving nodes.
			foreach(var pair in inParameters) {
				pair.Value.connections.ForEach(c => c.Disconnect());
			}
			foreach(var boundary in outgoingValues) {
				boundary.connections.ForEach(c => c.Disconnect());
			}
			if(incomingFlows.Count == 1) {
				incomingFlows[0].connection.Disconnect();
			}
			if(outgoingFlows.Count == 1) {
				outgoingFlows[0].connection.Disconnect();
			}

			// Move selected nodes into the function.
			var rects = selectedNodes.ToDictionary(n => n, n => n.position);
			float minX = rects.Values.Min(r => r.x);
			float minY = rects.Values.Min(r => r.y);
			float maxY = 0;
			function.Entry.nodeObject.position = new Rect(0, 0, 170, 100);
			foreach(var nodeObject in selectedNodes) {
				nodeObject.SetParent(function);
				var r = rects[nodeObject];
				var newPosition = new Rect(r.x - minX + 300, r.y - minY, r.width, r.height);
				nodeObject.position = newPosition;
				if(newPosition.yMax > maxY) {
					maxY = newPosition.yMax;
				}
			}

			// Create the call node in the current canvas.
			MultipurposeNode callNode = null;
			NodeEditorUtility.AddNewNode<MultipurposeNode>(editorData, "Call " + function.name, mousePosition, n => {
				callNode = n;
				n.target = MemberData.CreateFromValue(function);
			});
			callNode.EnsureRegistered();

			// Wire flow boundaries.
			if(incomingFlows.Count == 1) {
				incomingFlows[0].selectedInput.ConnectTo(function.Entry.exit);
				callNode.enter.ConnectTo(incomingFlows[0].externalOutput);
			}
			if(outgoingFlows.Count == 1) {
				outgoingFlows[0].externalInput.ConnectTo(callNode.exit);
			}

			// Wire in parameters.
			foreach(var pair in inParameters) {
				var param = pair.Key;
				var boundary = pair.Value;
				var entryOutput = function.Entry.nodeObject.ValueOutputs.First(p => p.id == param.id);
				foreach(var input in boundary.inputs) {
					input.ConnectTo(entryOutput);
				}
				int paramIndex = function.parameters.IndexOf(param);
				callNode.parameters[paramIndex].input.ConnectTo(boundary.selectedOrExternalOutput);
			}

			// Wire out parameters.
			foreach(var pair in outParameters) {
				int paramIndex = function.parameters.IndexOf(pair.Key);
				foreach(var input in pair.Value.inputs) {
					input.ConnectTo(callNode.parameters[paramIndex].output);
				}
			}

			// Value-only selection: return the selected value.
			if(returnsValue) {
				foreach(var input in outgoingValues[0].inputs) {
					input.ConnectTo(callNode.output);
				}
				var returnNode = function.AddChildNode(new NodeReturn());
				returnNode.EnsureRegistered();
				returnNode.value.ConnectTo(outgoingValues[0].selectedOrExternalOutput);
				function.Entry.exit.ConnectTo(returnNode.enter);
				returnNode.nodeObject.position = new Rect(300, maxY + 150, 170, 100);
			}

			// Flow selection: assign out parameters at the end of each flow path.
			if(outParameters.Count > 0) {
				var terminalOutputs = selectedNodes
					.SelectMany(n => n.FlowOutputs)
					.Where(p => !p.hasValidConnections)
					.ToList();
				foreach(var terminal in terminalOutputs) {
					FlowOutput flow = terminal;
					float x = terminal.node.position.xMax + 250;
					float y = terminal.node.position.y;
					foreach(var pair in outParameters) {
						NodeSetValue setNode = function.AddChildNode(new NodeSetValue());
						setNode.EnsureRegistered();
						setNode.target.AssignToDefault(MemberData.CreateFromValue(new ParameterRef(function, pair.Key)));
						setNode.value.ConnectTo(pair.Value.selectedOrExternalOutput);
						setNode.enter.ConnectTo(flow);
						setNode.nodeObject.position = new Rect(x, y, 170, 100);
						x += 220;
						flow = setNode.exit;
					}
				}
			}

			Undo.SetCurrentGroupName("Selection to Function");
			graphEditor.ClearSelection();
			editorData.ClearSelection();
			editorData.AddToSelection(callNode.nodeObject);
			graphEditor.SelectionChanged();
			uNodeEditorUtility.MarkDirty(editorData.owner);
			uNodeGUIUtility.GUIChanged(editorData.graph, UIChangeType.Important);
			MarkRepaint(true);
			graphEditor.Refresh();
		}

		private Function CreateSelectionFunction(List<ParameterData> parameters, Type returnType) {
			var graph = graphEditor.graphData.graph;
			string functionName = "NewFunction";
			{
				var existing = new HashSet<string>(graph.GetFunctions().Where(f => f != null).Select(f => f.name));
				int index = 1;
				while(existing.Contains(functionName)) {
					functionName = "NewFunction" + index;
					index++;
				}
			}
			Function function = null;
			NodeEditorUtility.AddNewFunction(
				graph.GraphData.functionContainer,
				functionName,
				returnType ?? typeof(void),
				f => {
					function = f;
					if(uNodePreference.preferenceData.newFunctionAccessor == uNodePreference.DefaultAccessor.Private) {
						f.modifier.SetPrivate();
					}
					foreach(var p in parameters) {
						f.parameters.Add(p);
					}
				});
			function.Entry.EnsureRegistered();
			return function;
		}
	}
}
