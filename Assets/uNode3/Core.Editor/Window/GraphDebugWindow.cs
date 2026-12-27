using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEditor;
using Object = UnityEngine.Object;

namespace MaxyGames.UNode.Editors {
	/// <summary>
	/// Lightweight debugger surface for uNode: breakpoint list, play/pause controls and
	/// the last known runtime values collected by GraphDebug.
	/// </summary>
	public class GraphDebugWindow : EditorWindow {
		private static GraphDebugWindow window;
		private Vector2 breakpointsScroll;
		private Vector2 valuesScroll;
		private static UGraphElement lastHitElement;
		private static double lastHitTime;

		[MenuItem("Tools/uNode/Debugger", false, 100)]
		public static void ShowWindow() {
			window = GetWindow<GraphDebugWindow>();
			window.titleContent = new GUIContent("uNode Debugger");
			window.minSize = new Vector2(320, 360);
			window.Show();
		}

		public static void NotifyBreakpointHit(UGraphElement element) {
			lastHitElement = element;
			lastHitTime = EditorApplication.timeSinceStartup;
			if(window == null) {
				ShowWindow();
			}
			window?.Repaint();
		}

		private void OnInspectorUpdate() {
			Repaint();
		}

		private void OnGUI() {
			DrawToolbar();
			EditorGUILayout.Space(2);
			DrawLastHit();
			EditorGUILayout.Space(4);

			EditorGUILayout.LabelField("Breakpoints", EditorStyles.boldLabel);
			var breakpoints = GraphDebug.Breakpoint.Get;
			if(breakpoints == null || breakpoints.Count == 0) {
				EditorGUILayout.HelpBox("No breakpoints. Select a node in the graph and press Ctrl+F9 or use the node context menu.", MessageType.Info);
			}
			else {
				breakpointsScroll = EditorGUILayout.BeginScrollView(breakpointsScroll, GUILayout.MinHeight(80), GUILayout.MaxHeight(180));
				// Snapshot to avoid modifying the dictionary while iterating.
				var snapshot = breakpoints.SelectMany(pair => pair.Value.Select(nodeId => (graphId: pair.Key, nodeId: nodeId))).ToList();
				UGraphElement elementToRemove = null;
				int removeGraphId = 0, removeNodeId = 0;
				foreach(var item in snapshot) {
					var element = ResolveElement(item.graphId, item.nodeId);
					string graphName = GetGraphName(element, item.graphId);
					string nodeName = GetElementTitle(element, item.nodeId);
					using(new EditorGUILayout.HorizontalScope()) {
						if(GUILayout.Button($"{graphName}  >  {nodeName}", EditorStyles.label)) {
							if(element != null) {
								uNodeEditor.Highlight(element);
							}
						}
						if(GUILayout.Button("Remove", GUILayout.Width(65))) {
							elementToRemove = element;
							removeGraphId = item.graphId;
							removeNodeId = item.nodeId;
						}
					}
				}
				EditorGUILayout.EndScrollView();
				if(elementToRemove != null || removeGraphId != 0) {
					GraphDebug.Breakpoint.RemoveBreakpoint(removeGraphId, removeNodeId);
					uNodeGUIUtility.GUIChanged(elementToRemove);
				}
			}

			EditorGUILayout.Space(4);
			EditorGUILayout.LabelField("Last Observed Values", EditorStyles.boldLabel);
			DrawDebugValues();
		}

		private void DrawToolbar() {
			using(new EditorGUILayout.HorizontalScope(EditorStyles.toolbar)) {
				string state;
				if(!Application.isPlaying) {
					state = "Not in Play Mode";
				}
				else if(EditorApplication.isPaused) {
					state = "Paused";
				}
				else {
					state = "Running";
				}
				GUILayout.Label(state, EditorStyles.boldLabel);
				GUILayout.FlexibleSpace();
				using(new EditorGUI.DisabledScope(!Application.isPlaying)) {
					if(GUILayout.Button("Continue", EditorStyles.toolbarButton)) {
						EditorApplication.isPaused = false;
					}
					if(GUILayout.Button("Pause", EditorStyles.toolbarButton)) {
						EditorApplication.isPaused = true;
					}
					if(GUILayout.Button("Stop", EditorStyles.toolbarButton)) {
						EditorApplication.isPlaying = false;
					}
				}
				if(GUILayout.Button("Clear All", EditorStyles.toolbarButton)) {
					GraphDebug.Breakpoint.ClearBreakpoints();
					uNodeEditor.RefreshEditor(true);
				}
			}
		}

		private void DrawLastHit() {
			if(lastHitElement != null) {
				var element = lastHitElement;
				string title = GetElementTitle(element, element.id);
				string graphName = GetGraphName(element, 0);
				double elapsed = EditorApplication.timeSinceStartup - lastHitTime;
				EditorGUILayout.HelpBox($"Last breakpoint hit: {graphName} > {title} ({elapsed:0.0}s ago)", MessageType.Warning);
				if(GUILayout.Button("Go to Node")) {
					uNodeEditor.Highlight(element);
				}
			}
			else {
				EditorGUILayout.HelpBox("No breakpoint hit yet. Add a breakpoint and enter Play Mode.", MessageType.None);
			}
		}

		private void DrawDebugValues() {
			IGraph graph = null;
			if(lastHitElement != null && lastHitElement.graphContainer != null) {
				graph = lastHitElement.graphContainer;
			}
			else if(uNodeEditor.window?.graphData?.graph != null) {
				graph = uNodeEditor.window.graphData.graph;
			}
			if(graph == null) {
				EditorGUILayout.HelpBox("Open a graph to inspect its runtime values.", MessageType.Info);
				return;
			}
			if(!Application.isPlaying) {
				EditorGUILayout.HelpBox("Enter Play Mode to collect runtime values (GraphDebug.useDebug must be enabled).", MessageType.Info);
				return;
			}
			int graphID = 0;
			try {
				graphID = graph.GetGraphID();
			}
			catch { }
			if(graphID == 0 || !GraphDebug.debugData.TryGetValue(graphID, out var debugMap)) {
				EditorGUILayout.HelpBox("No debug data recorded for this graph yet.", MessageType.Info);
				return;
			}
			GraphDebug.DebugData data = null;
			foreach(var pair in debugMap) {
				if(pair.Key != null) {
					data = pair.Value;
					break;
				}
			}
			if(data == null) {
				EditorGUILayout.HelpBox("No debug data recorded for this graph yet.", MessageType.Info);
				return;
			}
			valuesScroll = EditorGUILayout.BeginScrollView(valuesScroll);
			var nodes = new List<NodeObject>();
			try {
				graph.GraphData.ForeachInChildrens(element => {
					if(element is NodeObject nodeObject) {
						nodes.Add(nodeObject);
					}
				}, true);
			}
			catch { }
			foreach(var nodeObject in nodes) {
				if(nodeObject == null || nodeObject.node == null)
					continue;
				Node node = nodeObject.node;
				string stateText = string.Empty;
				if(data.nodeDebug.TryGetValue(node.id, out var flow) && flow != null && flow.isValid) {
					float age = GraphDebug.debugTime - flow.time;
					if(age < 3f) {
						stateText = $" [{flow.nodeState}]";
					}
				}
				var values = new List<string>();
				try {
					foreach(var port in nodeObject.ValueInputs) {
						var debugValue = data.GetDebugValue(port);
						if(debugValue.isValid) {
							float age = GraphDebug.debugTime - debugValue.time;
							if(age < 3f) {
								string val = debugValue.value == null ? "null" : debugValue.value.ToString();
								if(val.Length > 80) val = val.Substring(0, 80) + "...";
								values.Add($"{port.name} = {val}");
							}
						}
					}
				}
				catch { }
				if(string.IsNullOrEmpty(stateText) && values.Count == 0)
					continue;
				string title = GetElementTitle(nodeObject, nodeObject.id);
				EditorGUILayout.LabelField(title + stateText, EditorStyles.boldLabel);
				EditorGUI.indentLevel++;
				foreach(var value in values) {
					EditorGUILayout.LabelField(value);
				}
				EditorGUI.indentLevel--;
			}
			EditorGUILayout.EndScrollView();
		}

		private static UGraphElement ResolveElement(int graphId, int nodeId) {
			if(lastHitElement != null && lastHitElement.graphContainer != null &&
				lastHitElement.graphContainer.GetGraphID() == graphId) {
				var element = lastHitElement.graphContainer.GraphData.GetElementByID(nodeId);
				if(element != null) return element;
			}
			if(uNodeEditor.window?.graphData?.graph != null) {
				var current = uNodeEditor.window.graphData.graph;
				try {
					if(current.GetGraphID() == graphId) {
						var element = current.GraphData.GetElementByID(nodeId);
						if(element != null) return element;
					}
				}
				catch { }
			}
			foreach(var asset in GraphEditorUtility.FindAllGraphAssets()) {
				if(asset is IGraph graph) {
					try {
						if(graph.GetGraphID() == graphId) {
							var element = graph.GraphData.GetElementByID(nodeId);
							if(element != null) return element;
						}
					}
					catch { }
				}
			}
			return null;
		}

		private static string GetGraphName(UGraphElement element, int graphId) {
			if(element != null && element.graphContainer is Object obj && obj != null) {
				return obj.name;
			}
			if(graphId != 0) {
				foreach(var asset in GraphEditorUtility.FindAllGraphAssets()) {
					if(asset is IGraph graph) {
						try {
							if(graph.GetGraphID() == graphId) {
								return asset.name;
							}
						}
						catch { }
					}
				}
			}
			return "Graph";
		}

		private static string GetElementTitle(UGraphElement element, int nodeId) {
			if(element == null)
				return "#" + nodeId;
			if(element is IPrettyName pretty) {
				return pretty.GetPrettyName();
			}
			return string.IsNullOrEmpty(element.name) ? "#" + nodeId : element.name;
		}
	}
}
