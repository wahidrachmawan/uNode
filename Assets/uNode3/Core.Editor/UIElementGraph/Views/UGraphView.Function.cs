using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEditor.UIElements;
using UnityEditor.Experimental.GraphView;
using NodeView = UnityEditor.Experimental.GraphView.Node;
using Object = UnityEngine.Object;

namespace MaxyGames.UNode.Editors {
	public partial class UGraphView {
		private class AsyncLoadingData {
			public System.Diagnostics.Stopwatch watch;
			public int maxMilis = 5;
			public Action<string, string, float> displayProgressCallback;
			public bool isStopped { get; private set; }

			public void DisplayProgress(string title, string info, float progress) {
				displayProgressCallback?.Invoke(title, info, progress);
			}

			public bool needWait => isStopped || watch.ElapsedMilliseconds > maxMilis;

			public void Stop() {
				isStopped = true;
			}
		}

		public void Initialize(UIElementGraph graph) {
			this.graphEditor = graph;

			ToggleMinimap(UIElementUtility.Theme.enableMinimap);
			ToogleGrid(uNodePreference.GetPreference().showGrid);
			UpdatePosition();
			MarkRepaint(false);
			hasInitialize = true;
		}

		IEnumerator InitializeNodeViews(AsyncLoadingData data, bool reloadExistingNodes) {
			//graph.RefreshEventNodes();
			// if(!reloadExistingNodes && _needReloadedViews.Count > 0) {
			// 	reloadExistingNodes = true;
			// }

			void RecursiveAddBlockNodes(INodeBlock nodeBlock) {
				foreach(var view in nodeBlock.blockViews) {
					if(!nodeViewsPerNode.ContainsKey(view.nodeObject)) {
						nodeViews.Add(view);
						nodeViewsPerNode[view.nodeObject] = view;
						cachedNodeMap[view.nodeObject] = view;
					}
					if(view is INodeBlock nestedBlock) {
						RecursiveAddBlockNodes(nestedBlock);
					}
				}
			}

			var nodes = graphEditor.graphData.nodes.ToArray();
			float count = nodes.Length;
			float currentCount = 0;
			foreach(var node in nodes) {
				if(node != null) {
					if(ShouldDeferNode(node)) {
						_deferredNodeObjects.Add(node);
						currentCount++;
						continue;
					}
					try {
						var view = RepaintNode(node, reloadExistingNodes);
						if(view is INodeBlock) {
							RecursiveAddBlockNodes(view as INodeBlock);
						}
					}
					catch(Exception ex) {
						if(ex is GraphException) {
							Debug.LogException(ex);
						}
						else {
							Debug.LogException(new GraphException(ex, node));
						}
					}
					if(data.needWait) {
						data.DisplayProgress("Loading graph", "Initialize Node", currentCount / count);
						data.watch.Restart();
						yield return null;
					}
					currentCount++;
				}
			}
			//if(graph.regions != null) {
			//	foreach(var region in graph.regions.ToArray()) {
			//		if(region != null) {
			//			try {
			//				RepaintNode(data, region, reloadExistingNodes);
			//			}
			//			catch(Exception ex) {
			//				Debug.LogException(ex, region.owner);
			//				uNodeDebug.LogException(ex, region);
			//			}
			//			if(data.needWait) {
			//				data.DisplayProgress("Loading graph", "Initialize Node", 1);
			//				data.watch.Restart();
			//				yield return null;
			//			}
			//		}
			//	}
			//}
			_needReloadedViews.Clear();
		}

		private bool HasExistingEdgeView(EdgeView edgeView) {
			for(int i = 0; i < edgeViews.Count; i++) {
				var existing = edgeViews[i];
				if(existing == null || existing == edgeView)
					continue;
				if(existing.GetType() == edgeView.GetType() &&
					ReferenceEquals(existing.input, edgeView.input) &&
					ReferenceEquals(existing.output, edgeView.output)) {
					return true;
				}
			}
			return false;
		}

		IEnumerator InitializeEdgeViews(AsyncLoadingData data, ICollection<NodeObject> filterNodes = null) {
			HashSet<Connection> connections = new HashSet<Connection>();
			foreach(var nodeView in nodeViews) {
				if(filterNodes != null && !filterNodes.Contains(nodeView.nodeObject) && nodeView.nodeObject.node is not INodeAsEdge) {
					continue;
				}
				foreach(var port in nodeView.nodeObject.FlowOutputs) {
					foreach(var c in port.connections) {
						connections.Add(c);
					}
				}
				foreach(var port in nodeView.nodeObject.ValueInputs) {
					foreach(var c in port.connections) {
						connections.Add(c);
					}
				}
				if(filterNodes != null) {
					foreach(var port in nodeView.nodeObject.FlowInputs) {
						foreach(var c in port.connections) {
							connections.Add(c);
						}
					}
					foreach(var port in nodeView.nodeObject.ValueOutputs) {
						foreach(var c in port.connections) {
							connections.Add(c);
						}
					}
				}
			}
			foreach(var connection in connections) {
				if(connection.Input?.node is NodeObject inputNode && inputNode.node is Nodes.NodeValueConverter &&
					!nodeViewsPerNode.ContainsKey(inputNode)) {
					AddNodeView(inputNode);
				}
				if(connection.Output?.node is NodeObject outputNode && outputNode.node is Nodes.NodeValueConverter &&
					!nodeViewsPerNode.ContainsKey(outputNode)) {
					AddNodeView(outputNode);
				}
			}
			var portViews = new Dictionary<UPort, PortView>(connections.Count * 2);
			foreach(var nodeView in nodeViews) {
				foreach(var port in nodeView.inputPorts) {
					portViews[port.GetPortValue()] = port;
				}
				foreach(var port in nodeView.outputPorts) {
					portViews[port.GetPortValue()] = port;
				}
			}
			float count = connections.Count;
			float currentCount = 0;
			foreach(var connection in connections) {
				if(connection.Input == null || connection.Output == null)
					continue;
				if(!portViews.TryGetValue(connection.Input, out var input)) {
					input = PortUtility.GetPort(connection.Input, this);
				}
				if(!portViews.TryGetValue(connection.Output, out var output)) {
					output = PortUtility.GetPort(connection.Output, this);
				}
				if(input == null || output == null)
					continue;
				var edgeData = new EdgeData(connection, input, output);
				EdgeView edgeView = null;
				foreach(var p in GraphProcessor) {
					edgeView = p.InitializeEdge(this, edgeData);
					if(edgeView != null) {
						if(edgeView.input != null && edgeView.output != null &&
							!HasExistingEdgeView(edgeView)) {
							Connect(edgeView, false);
						}
						break;
					}
				}
				if(data != null && data.needWait) {
					data.DisplayProgress("Loading graph", "Initialize Edges", currentCount / count);
					data.watch.Restart();
					yield return null;
				}
				currentCount++;
			}
			foreach(var nodeView in nodeViews) {
				nodeView.InitializeEdge();
			}
			//foreach(var nodeView in nodeViews) {
			//	if(nodeView.ShowExpandButton()) {
			//		nodeView.expanded = nodeView.nodeObject.nodeExpanded;
			//	}
			//}
		}

		#region Repaint
		UNodeView RepaintNode(NodeObject node, bool fullReload) {
			if(cachedNodeMap.TryGetValue(node, out var view) && view != null && view.owner == this) {
				try {
					if(!nodeViewsPerNode.ContainsKey(node)) {
						//Ensure to add element when the node is not in the current scope
						AddElement(view);
						nodeViews.Add(view);
						nodeViewsPerNode[node] = view;
					}
					foreach(var p in GraphProcessor) {
						if(p.RepaintNode(this, view, node, fullReload)) {
							return view;
						}
					}
					if(view is IRefreshable) {
						(view as IRefreshable).Refresh();
					}
					if(fullReload || _needReloadedViews.Contains(view) || view.autoReload) {
						view.ReloadView();
						view.MarkDirtyRepaint();
					} else {
						view.expanded = view.nodeObject.nodeExpanded;
					}
					return view;
				} catch(Exception ex) {
					Debug.LogException(ex);
					if(!nodeViewsPerNode.ContainsKey(node)) {
						//Add a view using default settings
						return AddNodeView(node);
					}
				}
			} else {
				return AddNodeView(node);
			}
			return null;
		}

		public bool requiredReload { get; private set; }
		private bool isReloadInProgress;
		protected bool _fullReload = true;
		protected UGraphElement _reloadedGraphScope;
		protected Action executeAfterReload;
		protected uNodeAsyncOperation repaintProgress;
		private int reloadID;

		public void MarkRepaint() {
			MarkRepaint(false);
		}

		public void FullReload() {
			MarkRepaint(true);
		}

		public void MarkRepaint(bool fullReload) {
			if(fullReload) {
				_fullReload = true;
			}
			if(!requiredReload) {
				requiredReload = true;
				repaintProgress?.Stop();

				foreach(var key in cachedNodeMap.Keys.ToList()) {
					if(key.IsValid == false) {
						cachedNodeMap.Remove(key);
					}
				}

				var isUndoRedo = uNodeUtility.undoRedoPerformed;
				uNodeThreadUtility.ExecuteOnce(() => {
					int currID = ++reloadID;
					requiredReload = false;
					isReloadInProgress = true;
					autoHideNodes = false;
					AutoHideGraphElement.ResetVisibility(this);
					float currentZoom = graphEditor.zoomScale;
					SetZoomScale(1, true);
					contentViewContainer.SetOpacity(0);
					DisplayProgressBar("Loading graph", "", 0);

					var watch = new System.Diagnostics.Stopwatch();
					watch.Start();
					var data = new AsyncLoadingData() {
						watch = watch,
						maxMilis = uNodePreference.preferenceData.maxReloadMilis,
						displayProgressCallback = DisplayProgressBar,
					};
					if(uNodeUtility.isPlaying) {
						data.maxMilis = Mathf.Max(data.maxMilis, 150);
					}
					var taskProgress = uNodeThreadUtility.Task(ReloadView(data), 
						onFinished: () => {
							isLoading = true;
							watch.Stop();
							MarkUIChange();
							SetZoomScale(currentZoom, false);
							contentViewContainer.SetOpacity(1);
							ClearProgressBar();
							uNodeThreadUtility.ExecuteAfter(1, () => {
								isReloadInProgress = false;
								executeAfterReload?.Invoke();
								executeAfterReload = null;
								uNodeThreadUtility.ExecuteAfter(1, () => {
									if(isUndoRedo && Selection.activeObject is CustomInspector customInspector) {
										var nodes = customInspector.editorData.selectedNodes.ToArray();
										if(nodes.Length > 0) {
											foreach(var node in nodes) {
												var view = GetNodeView(node);
												if(view != null) {
													base.AddToSelection(view);
												}
											}
										}
									}
									autoHideNodes = true;
									AutoHideGraphElement.UpdateVisibility(this);
									if(reloadID == currID)
										isLoading = false;
									OnAfterRepaint();
								});
							});
						}, 
						onStopped: () => {
							reloadID++;
							isReloadInProgress = false;
							data.Stop();
						});
					repaintProgress = taskProgress;
				}, "UNODE_GRAPHVIEW_RELOAD:" + GetHashCode());
			}
		}

		protected bool needReloadNodes;
		protected HashSet<UNodeView> _needReloadedViews = new HashSet<UNodeView>();
		private readonly HashSet<NodeObject> _deferredNodeObjects = new HashSet<NodeObject>();

		internal HashSet<NodeObject> DeferredNodeObjects => _deferredNodeObjects;

		private bool ShouldDeferNode(NodeObject node) {
			if(node == null || nodeViewsPerNode.ContainsKey(node))
				return false;
			if(node.node is INodeAsEdge)
				return false;
			if(graphData != null && graphData.selectedNodes.Contains(node))
				return false;
			return !IsNodeNearViewport(node);
		}

		private bool IsNodeNearViewport(NodeObject node) {
			if(node == null)
				return true;
			var viewport = layout;
			if(viewport.width <= 0 || viewport.height <= 0) {
				viewport = new Rect(0, 0, 1200, 800);
			}
			var rect = contentViewContainer.ChangeCoordinatesTo(this, node.position);
			rect.x -= 200;
			rect.y -= 100;
			rect.width += 400;
			rect.height += 200;
			return rect.Overlaps(viewport);
		}

		public void HydrateDeferredNodesInViewport() {
			if(_deferredNodeObjects.Count == 0 || layout.width <= 0 || layout.height <= 0)
				return;
			HashSet<NodeObject> hydrated = null;
			var pending = _deferredNodeObjects.ToArray();
			for(int i = 0; i < pending.Length; i++) {
				var node = pending[i];
				if(node == null || node.IsValid == false || nodeViewsPerNode.ContainsKey(node)) {
					_deferredNodeObjects.Remove(node);
					continue;
				}
				if(!IsNodeNearViewport(node))
					continue;
				_deferredNodeObjects.Remove(node);
				try {
					var view = RepaintNode(node, false);
					if(view != null) {
						if(hydrated == null) hydrated = new HashSet<NodeObject>();
						hydrated.Add(node);
						if(view is INodeBlock block) {
							foreach(var blockView in block.blockViews) {
								if(blockView != null && blockView.nodeObject != null) {
									hydrated.Add(blockView.nodeObject);
								}
							}
						}
					}
				}
				catch(Exception ex) {
					Debug.LogException(ex);
				}
			}
			if(hydrated != null) {
				InitializeEdgeViews(null, hydrated).MoveNext();
				miniMap?.SetDirty();
			}
		}

		public UNodeView EnsureNodeView(NodeObject node) {
			if(node == null)
				return null;
			if(nodeViewsPerNode.TryGetValue(node, out var view) && view != null)
				return view;
			if(!_deferredNodeObjects.Remove(node))
				return null;
			try {
				view = RepaintNode(node, false);
				if(view != null) {
					InitializeEdgeViews(null, new HashSet<NodeObject>() { node }).MoveNext();
					miniMap?.SetDirty();
				}
				return view;
			}
			catch(Exception ex) {
				Debug.LogException(ex);
				return null;
			}
		}

		public void MarkRepaint(IEnumerable<UNodeView> views) {
			if(views == null)
				return;
			if(requiredReload) {
				needReloadNodes = false;
				// _needReloadedViews.Clear();
				foreach(var v in views) {
					if(v == null) continue;
					_needReloadedViews.Add(v);
				}
				return;
			}
			if(!needReloadNodes) {
				needReloadNodes = true;
				uNodeThreadUtility.Queue(() => {
					if(needReloadNodes && !requiredReload) {
						Repaint(_needReloadedViews.ToArray());
						_needReloadedViews.Clear();
					}
					needReloadNodes = false;
					OnAfterRepaint();
				});
			}
			foreach(var v in views) {
				if(v == null) continue;
				_needReloadedViews.Add(v);
			}
		}

		public void MarkRepaint(params UNodeView[] views) {
			MarkRepaint(views as IEnumerable<UNodeView>);
		}

		public void MarkRepaint(NodeObject node) {
			if(node == null)
				return;
			UNodeView view;
			if(nodeViewsPerNode.TryGetValue(node, out view)) {
				MarkRepaint(view);
			}
		}

		public void SyncPortsToOtherWindows(params PortView[] ports) {
			if(ports == null || ports.Length == 0)
				return;
			var nodes = new HashSet<NodeObject>();
			foreach(var port in ports) {
				if(port == null)
					continue;
				if(port.owner?.nodeObject != null) {
					nodes.Add(port.owner.nodeObject);
				}
				foreach(var edge in port.GetEdges()) {
					var connection = edge?.connection;
					if(connection == null || !connection.isValid)
						continue;
					if(connection.Input?.node != null) nodes.Add(connection.Input.node);
					if(connection.Output?.node != null) nodes.Add(connection.Output.node);
				}
			}
			SyncNodesToOtherWindows(nodes);
		}

		/// <summary>
		/// Repaint only the matching node views in other windows that show the same graph.
		/// </summary>
		public void SyncNodesToOtherWindows(IEnumerable<NodeObject> nodes) {
			if(nodes == null)
				return;
			var affectedNodes = new HashSet<NodeObject>();
			foreach(var node in nodes) {
				if(node != null)
					affectedNodes.Add(node);
			}
			if(affectedNodes.Count == 0)
				return;
			var graph = graphData?.graphData;
			if(graph == null)
				return;
			var sourceWindow = window;
			foreach(var w in uNodeEditor.openWindows) {
				if(w == null || w == sourceWindow)
					continue;
				if(w.graphEditor is not UIElementGraph editor || editor.graphView == null)
					continue;
				if(editor.graphData == null || !ReferenceEquals(editor.graphData.graphData, graph))
					continue;
				foreach(var node in affectedNodes) {
					if(editor.graphView.nodeViewsPerNode.TryGetValue(node, out var view) && view != null) {
						editor.graphView.MarkRepaint(view);
					}
					else {
						editor.graphView.InvalidateCachedNodeView(node);
					}
				}
			}
		}

		public void InvalidateCachedNodeView(NodeObject node) {
			if(node == null || !cachedNodeMap.TryGetValue(node, out var cachedView))
				return;
			cachedNodeMap.Remove(node);
			if(cachedView != null) {
				nodeViews.Remove(cachedView);
				_needReloadedViews.Remove(cachedView);
			}
		}

		public void MarkRepaint(IEnumerable<NodeObject> nodes) {
			if(nodes == null)
				return;
			MarkRepaint(nodes.Select(n => nodeViewsPerNode.TryGetValue(n, out var view) ? view : null));
		}

		public void MarkRepaintEdges() {
			MarkRepaint(new UNodeView[0]);
		}

		void Repaint(params UNodeView[] views) {
			RepaintViews(views);
		}

		void Repaint(params NodeObject[] nodes) {
			var views = new List<UNodeView>(nodes.Length);
			for(int i = 0; i < nodes.Length; i++) {
				if(nodeViewsPerNode.TryGetValue(nodes[i], out var view) && view != null && view.nodeObject != null) {
					views.Add(view);
				}
			}
			RepaintViews(views);
		}

		void RepaintViews(IEnumerable<UNodeView> views) {
			var affectedViews = new HashSet<UNodeView>();
			var affectedNodes = new HashSet<NodeObject>();
			foreach(var view in views) {
				if(view == null || view.nodeObject == null)
					continue;
				affectedViews.Add(view);
				affectedNodes.Add(view.nodeObject);
			}
			if(affectedViews.Count == 0) {
				//No specific views: this is an edge-only repaint.
				RemoveEdges();
				InitializeEdgeViews(null).MoveNext();
				return;
			}
			//Only rebuild edges connected to the reloaded views.
			RemoveEdgesForViews(affectedViews);
			foreach(var view in affectedViews) {
				view.ReloadView();
			}
			InitializeEdgeViews(null, affectedNodes).MoveNext();
		}

		void RemoveEdgesForViews(HashSet<UNodeView> views) {
			for(int i = edgeViews.Count - 1; i >= 0; i--) {
				var edgeView = edgeViews[i];
				if(edgeView == null) {
					edgeViews.RemoveAt(i);
					continue;
				}
				if(views.Contains(edgeView.Input?.owner) || views.Contains(edgeView.Output?.owner)) {
					RemoveElement(edgeView);
					edgeViews.RemoveAt(i);
				}
			}
		}

		//Called after success repaint graph view
		private void OnAfterRepaint() {
			m_Data.needRefreshDimStatus = true;
		}
		#endregion

		#region ReloadView
		IEnumerator ReloadView(AsyncLoadingData data) {
			isLoading = true;
			graphLayout = graphData.graph != null ? graphData.graph.GraphData.graphLayout : GraphLayout.Vertical;
			if(graphLayout == GraphLayout.Vertical) {
				EnableInClassList("vertical-graph", true);
				EnableInClassList("horizontal-graph", false);
			} else {
				EnableInClassList("vertical-graph", false);
				EnableInClassList("horizontal-graph", true);
			}
			if(uNodePreference.GetPreference().forceReloadGraph) {
				_fullReload = true;
				cachedNodeMap.Clear();
			} else if(_reloadedGraphScope != graphData.currentCanvas) {
				_reloadedGraphScope = graphData.currentCanvas;
				if(!_fullReload) {
					//Canvas changed: clear cached views for the canvas being left so it rebuilds fresh
					//after edits made while another window was showing it.
					for(int i = nodeViews.Count - 1; i >= 0; i--) {
						var view = nodeViews[i];
						if(view != null) {
							cachedNodeMap.Remove(view.nodeObject);
						}
					}
					RemoveNodeViews(false);
					_fullReload = true;
				}
			}
			//Remove all edges
			RemoveEdges();
			if(_fullReload) {
				// Remove everything node view
				RemoveNodeViews(true);
			} else {
				for(int i = nodeViews.Count - 1; i >= 0; i--) {
					var nodeView = nodeViews[i];
					if(nodeView == null) {
						nodeViews.RemoveAt(i);
						continue;
					}
					var nodeObject = nodeView.nodeObject;
					bool isInvalid = nodeObject == null || !nodeObject.IsValid;
					if(isInvalid || nodeView.fullReload) {
						if(isInvalid) {
							try {
								nodeView.Dispose();
							}
							catch(Exception ex) {
								Debug.LogException(ex);
							}
						}
						if(!nodeView.isBlock)
							RemoveElement(nodeView);
						if(nodeObject != null) {
							cachedNodeMap.Remove(nodeObject);
							nodeViewsPerNode.Remove(nodeObject);
						}
						nodeViews.RemoveAt(i);
					}
				}
			}
			//Drop selections of nodes that no longer exist (e.g. deleted from another window).
			foreach(var selectedNode in graphData.selectedNodes.ToArray()) {
				if(selectedNode == null || !selectedNode.IsValid) {
					graphData.RemoveFromSelection(selectedNode);
				}
			}
			// re-add with new up to date datas
			var initNodes = InitializeNodeViews(data, _fullReload);
			while(initNodes.MoveNext()) {
				yield return null;
			}
			data.DisplayProgress("Loading graph", "Initialize Edges", 1);
			var initEdges = InitializeEdgeViews(data);
			while(initEdges.MoveNext()) {
				yield return null;
			}

			ToggleMinimap(UIElementUtility.Theme.enableMinimap);
			ToogleGrid(uNodePreference.GetPreference().showGrid);
			//Mark full reload to false for more faster reload after full reload
			_fullReload = false;
			//For keep the selections after refresh
			if(graphData.hasSelection) {
				foreach(var node in graphData.selectedNodes) {
					if(node == null) continue;
					if(nodeViewsPerNode.TryGetValue(node, out var view)) {
						base.AddToSelection(view);
					}
				}
			}
			yield break;
		}
		#endregion

		#region Utility
		private PropertyInfo _keepPixelCacheProperty;
		protected void SetPixelCachedOnBoundChanged(bool value) {
			if(panel != null) {
				if(_keepPixelCacheProperty == null) {
					_keepPixelCacheProperty = panel.GetType().GetProperty("keepPixelCacheOnWorldBoundChange", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
				}
				if(_keepPixelCacheProperty != null) {
					_keepPixelCacheProperty.SetValueOptimized(panel, value);
				}
			}
		}

		void RemoveNodeViews(bool includingCache) {
			_deferredNodeObjects.Clear();
			foreach(var nodeView in nodeViews) {
				if(includingCache)
					cachedNodeMap.Remove(nodeView.nodeObject);
				if(!nodeView.isBlock)
					RemoveElement(nodeView);
			}
			nodeViews.Clear();
			nodeViewsPerNode.Clear();
		}

		public void RemoveView(UNodeView view) {
			if(view == null) return;
			cachedNodeMap.Remove(view.nodeObject);
			nodeViewsPerNode.Remove(view.nodeObject);
			nodeViews.Remove(view);
			RemoveElement(view);
			m_Data.needRefreshDimStatus = true;
		}

		public void RemoveEdges() {
			foreach(var edge in edges)
				RemoveElement(edge);
			edgeViews.Clear();
		}
		#endregion
	}
}