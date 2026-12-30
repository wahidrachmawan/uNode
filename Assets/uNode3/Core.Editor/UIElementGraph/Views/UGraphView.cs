using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEditor.UIElements;
using UnityEditor.Experimental.GraphView;
using NodeView = UnityEditor.Experimental.GraphView.Node;
using GPort = UnityEditor.Experimental.GraphView.Port;
using Object = UnityEngine.Object;
using MaxyGames.UNode.Nodes;

namespace MaxyGames.UNode.Editors {
	public partial class UGraphView : GraphView {
		#region Fields
		public UIElementGraph graphEditor;
		public MinimapView miniMap;

		public List<UNodeView> nodeViews = new List<UNodeView>();
		public Dictionary<NodeObject, UNodeView> nodeViewsPerNode = new();
		public List<EdgeView> edgeViews = new List<EdgeView>();

		public Dictionary<NodeObject, UNodeView> cachedNodeMap = new();

		/// <summary>
		/// The editor data of the graph
		/// </summary>
		public GraphEditorData graphData => graphEditor.graphData;
		/// <summary>
		/// The graph layout
		/// </summary>
		public GraphLayout graphLayout { get; private set; }
		/// <summary>
		/// The editor window
		/// </summary>
		public uNodeEditor window => graphEditor.window;
		/// <summary>
		/// The current zoom scale
		/// </summary>
		public float zoomScale => graphEditor.zoomScale;
		/// <summary>
		/// True if the graph is currently reloading.
		/// </summary>
		public bool isLoading { get; private set; }

		public bool isNativeGraph => graphData.graph.IsNativeGraph();

		private GraphDragger graphDragger = new GraphDragger();
		private GridBackground gridBackground;
		private bool autoHideNodes = true, hasInitialize;
		private Data m_Data = new Data();
		#endregion

		class Data {
			public bool needRefreshDimStatus;
			public List<UNodeView> dimmedNodes = new();
		}

		#region Properties
		private static List<UIGraphProcessor> _Processor;
		/// <summary>
		/// The list of available Graph Processor
		/// </summary>
		public static List<UIGraphProcessor> GraphProcessor {
			get {
				if(_Processor == null) {
					_Processor = EditorReflectionUtility.GetListOfType<UIGraphProcessor>();
					_Processor.Sort((x, y) => {
						return CompareUtility.Compare(x.order, y.order);
					});
				}
				return _Processor;
			}
		}
		#endregion

		#region Initialization
		public UGraphView() {
			//Add(new MiniMap());
			graphViewChanged = OnGraphViewChanged;
			viewTransformChanged = OnViewTransformChanged;
			elementResized = OnElementResized;
			//unserializeAndPaste += (op, data) => {
			//	if(op == "Paste") {
			//		graph.Repaint();
			//		var clickedPos = GetMousePosition(graph.topMousePos);
			//		graph.PasteNode(clickedPos);
			//		graph.Refresh();
			//	}
			//};

			InitializeManipulators();
			RegisterCallback<KeyDownEvent>(OnKeyDown);
			RegisterCallback<DragUpdatedEvent>(OnDragUpdatedEvent);
			RegisterCallback<DragPerformEvent>(OnDragPerformEvent);
			this.RegisterRepaintAction(() => {
				if(autoHideNodes && _viewPosition != contentViewContainer.resolvedStyle.translate && uNodeThreadUtility.frame % 2 == 0) {
					_viewPosition = contentViewContainer.resolvedStyle.translate;
					AutoHideGraphElement.UpdateVisibility(this);
				}
			});

			SetupZoom(0.05f, 4f);
			this.StretchToParentSize();
		}

		protected virtual void InitializeManipulators() {
			if(uNodeUtility.isOSXPlatform) {
				this.AddManipulator(new ContentDragger());
			}
			else {
				this.AddManipulator(graphDragger);
			}
			// this.AddManipulator(new ClickSelector());
			this.AddManipulator(new SelectionDragger());
			this.AddManipulator(new RectangleSelector());
			this.AddManipulator(new FreehandSelector());
			InitializeEmptyStateOverlay();
			this.schedule.Execute(() => {
				UpdateEmptyStateOverlay();
			}).Every(400);
			this.schedule.Execute(() => {
				if(m_Data.needRefreshDimStatus && requiredReload == false) {
					m_Data.needRefreshDimStatus = false;

					var dimmedNodes = m_Data.dimmedNodes;
					foreach(var view in dimmedNodes) {
						view.RemoveFromClassList(UNodeView.ussClassDimmedNode);
					}
					dimmedNodes.Clear();

					if(uNodePreference.preferenceData.dimUnusedNodes == false) return;

					var hash = StaticHashPool.Allocate<UNodeView>();
					try {
						void FindConnections(UNodeView view) {
							if(hash.Add(view)) {
								// Follow every connection (flow and value, input and output) so anything
								// connected to an entry node is considered used.
								foreach(var port in view.inputPorts) {
									foreach(var other in port.GetConnectedNodes()) {
										FindConnections(other);
									}
								}
								foreach(var port in view.outputPorts) {
									foreach(var other in port.GetConnectedNodes()) {
										FindConnections(other);
									}
								}
								if(view is BlockNodeView block) {
									foreach(var v in block.blockViews) {
										FindConnections(v);
									}
								}
							}
						}
						foreach(var entry in graphData.GetEntryNodes()) {
							var view = GetNodeView(entry);
							if(view == null) continue;
							FindConnections(view);
						}
						foreach(var view in nodeViews) {
							if(hash.Contains(view) == false) {
								view.AddToClassList(UNodeView.ussClassDimmedNode);
								dimmedNodes.Add(view);
							}
						}
					}
					finally {
						StaticHashPool.Free(hash);
					}
				}
			}).Every(500);
		}

		private VisualElement emptyStateOverlay;

		private void InitializeEmptyStateOverlay() {
			if(emptyStateOverlay != null)
				return;
			emptyStateOverlay = new VisualElement() {
				name = "empty-graph-overlay",
				pickingMode = PickingMode.Ignore,
			};
			emptyStateOverlay.StretchToParentSize();
			emptyStateOverlay.style.alignItems = Align.Center;
			emptyStateOverlay.style.justifyContent = Justify.Center;
			emptyStateOverlay.style.display = DisplayStyle.None;

			var panel = new VisualElement() {
				name = "empty-graph-panel",
			};
			panel.style.backgroundColor = new Color(0.13f, 0.13f, 0.13f, 0.95f);
			panel.style.borderTopLeftRadius = 6;
			panel.style.borderTopRightRadius = 6;
			panel.style.borderBottomLeftRadius = 6;
			panel.style.borderBottomRightRadius = 6;
			panel.style.paddingTop = 18;
			panel.style.paddingBottom = 18;
			panel.style.paddingLeft = 24;
			panel.style.paddingRight = 24;
			panel.style.alignItems = Align.Center;
			panel.style.maxWidth = 380;
			panel.style.borderTopWidth = 1;
			panel.style.borderBottomWidth = 1;
			panel.style.borderLeftWidth = 1;
			panel.style.borderRightWidth = 1;
			panel.style.borderTopColor = new Color(1, 1, 1, 0.12f);
			panel.style.borderBottomColor = new Color(1, 1, 1, 0.12f);
			panel.style.borderLeftColor = new Color(1, 1, 1, 0.12f);
			panel.style.borderRightColor = new Color(1, 1, 1, 0.12f);

			var title = new Label("This graph is empty");
			title.style.fontSize = 16;
			title.style.unityFontStyleAndWeight = FontStyle.Bold;
			title.style.marginBottom = 6;
			panel.Add(title);

			var desc = new Label("Add your first node to get started. Drag from a flow port (▶) to connect the next node.");
			desc.style.whiteSpace = WhiteSpace.Normal;
			desc.style.unityTextAlign = TextAnchor.MiddleCenter;
			desc.style.marginBottom = 12;
			panel.Add(desc);

			var addButton = new Button(() => {
				if(graphEditor != null) {
					graphEditor.ShowNodeMenu(new Vector2(100, 100));
				}
			}) {
				text = "Add Your First Node (Space)",
			};
			addButton.style.marginBottom = 6;
			panel.Add(addButton);

			var hint = new Label("Or right-click anywhere on the canvas to open the node menu.");
			hint.style.fontSize = 11;
			hint.style.opacity = 0.7f;
			hint.style.marginTop = 4;
			panel.Add(hint);

			emptyStateOverlay.Add(panel);
			Add(emptyStateOverlay);
		}

		private void UpdateEmptyStateOverlay() {
			if(emptyStateOverlay == null)
				return;
			bool show = hasInitialize && graphData != null && graphData.CanAddNode && nodeViews.Count == 0 && !isLoading;
			emptyStateOverlay.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
		}
		#endregion

		#region Drag & Drop
		private void OnDragUpdatedEvent(DragUpdatedEvent evt) {
			if(evt.currentTarget == null) {
				return;
			}
			if(DragAndDrop.GetGenericData("uNode") != null ||
				DragAndDrop.visualMode == DragAndDropVisualMode.None &&
				DragAndDrop.objectReferences.Length > 0) {

				if(!uNodeEditorUtility.IsSceneObject(graphData.owner)) {
					if(DragAndDrop.GetGenericData("uNode") != null) {
						var generic = DragAndDrop.GetGenericData("uNode");
						if(generic is IDragableGraphHandler dragable) {
							var mousePosition = GetMousePosition(evt, out var screenPosition);
							if(!dragable.CanAcceptDrag(new GraphDraggedData() {
								graphData = graphData,
								graphView = this,
								mousePositionOnScreen = screenPosition,
								mousePositionOnCanvas = mousePosition,
							})) {
								return;
							}
						}
						//if(generic is UnityEngine.Object && uNodeEditorUtility.IsSceneObject(generic as UnityEngine.Object)) {
						//	DragAndDrop.visualMode = DragAndDropVisualMode.None;
						//	return;
						//}
					}
					//else if(DragAndDrop.objectReferences.Length > 0) {
					//	if(uNodeEditorUtility.IsSceneObject(DragAndDrop.objectReferences[0])) {
					//		DragAndDrop.visualMode = DragAndDropVisualMode.None;
					//		return;
					//	}
					//}
				}
				DragAndDrop.visualMode = DragAndDropVisualMode.Generic;
			}
		}

		#region Drag Handler
		private NodeObject GetNodeObjectAt(Vector2 screenPosition) {
			if(panel == null) return null;
			var picked = new List<VisualElement>();
			panel.PickAll(screenPosition, picked);
			foreach(var element in picked) {
				var view = element.GetFirstAncestorOfType<UNodeView>();
				if(view != null && view.nodeObject != null) {
					return view.nodeObject;
				}
			}
			return null;
		}

		private void DragHandleObject(Object obj, Vector2 position, Vector2 menuPosition) {
			if(obj is GraphAsset graphAsset) {
				//Create Liked macro from dragable macros.
				if(graphAsset is MacroGraph) {
					var macro = graphAsset as MacroGraph;
					graphEditor.CreateLinkedMacro(macro, position);
					return;
				}
				if(graphAsset is IReflectionType) {
					DragHandleMember(ReflectionUtils.GetRuntimeType(graphAsset), position, menuPosition);
					return;
				}
			}
			GenericMenu menu = new GenericMenu();

			var dragData = new DragHandlerDataForGraphElement() {
				draggedValue = obj,
				droppedTarget = graphData.currentCanvas,
				graphEditor = graphEditor,
				mousePositionOnCanvas = position,
				mousePositionOnScreen = menuPosition,
			};
			DragHandlerMenu.Instances.ForEach(handler => {
				if(handler.IsValid(dragData)) {
					menu.AppendMenu(handler.GetMenuItems(dragData));
				}
			});

			if(menu.GetItemCount() == 0) {
				if(!(graphData.graph is IIndependentGraph)) {
					EditorUtility.DisplayDialog("Error", "The c# graph cannot reference project and scene object.", "Ok");
					return;
				}
				else if(!EditorUtility.IsPersistent(obj) && !uNodeEditorUtility.IsSceneObject(graphData.owner)) {
					EditorUtility.DisplayDialog("Error", "The project graph cannot reference scene object.", "Ok");
					return;
				}
				else if(graphData.graph.GetGraphType().IsSubclassOf(typeof(UnityEngine.Object)) == false) {
					EditorUtility.DisplayDialog("Error", "The graph that's not inherited from UnityEngine.Object cannot reference project and scene object.", "Ok");
					return;
				}
			}

			menu.ShowAsContext();
		}

		private bool TryShowDragHandlerMenu(object draggedValue, Vector2 position, Vector2 menuPosition) {
			var dragData = new DragHandlerDataForGraphElement() {
				draggedValue = draggedValue,
				droppedTarget = GetNodeObjectAt(menuPosition) ?? graphData.currentCanvas,
				graphEditor = graphEditor,
				mousePositionOnCanvas = position,
				mousePositionOnScreen = menuPosition,
			};
			GenericMenu menu = new GenericMenu();
			DragHandlerMenu.Instances.ForEach(handler => {
				if(handler.IsValid(dragData)) {
					menu.AppendMenu(handler.GetMenuItems(dragData));
				}
			});
			if(menu.GetItemCount() == 0) {
				return false;
			}
			menu.ShowAsContext();
			return true;
		}

		private void DragHandleMember(FieldInfo member, Vector2 position) {
			if(member.IsPrivate) {
				if(!EditorUtility.DisplayDialog("Variable is Private", "The variable you're drop is private, it may give error on compile to script.\n\nDo you want to continue?", "Continue", "Cancel")) {
					return;
				}
			}
			GenericMenu menu = new GenericMenu();
			menu.AddItem(new GUIContent("Get"), false, (() => {
				NodeEditorUtility.AddNewNode(graphData, member.Name, null, position, delegate (MultipurposeNode n) {
					var mData = new MemberData(member);
					n.target = new MemberData(member);
				});
				graphEditor.Refresh();
			}));
			menu.AddItem(new GUIContent("Set"), false, (() => {
				NodeEditorUtility.AddNewNode(graphData, member.Name, null, position, delegate (MultipurposeNode n) {
					var mData = new MemberData(member);
					n.target = new MemberData(member);
					n.Register();
					NodeEditorUtility.AddNewNode(graphData, "Set", null, position, delegate (Nodes.NodeSetValue setNode) {
						setNode.Register();
						setNode.target.ConnectTo(n.output);
						if(mData.type != null) {
							setNode.value.AssignToDefault(MemberData.Default(member.FieldType));
						}
					});
				});
				graphEditor.Refresh();
			}));
			menu.ShowAsContext();
		}

		private void DragHandleMember(PropertyInfo member, Vector2 position) {
			bool nonPublic = false;
			if(member.GetGetMethod(false) == null && member.GetSetMethod(false) == null) {
				if(!EditorUtility.DisplayDialog("Property is Private", "The property you're drop is private, it may give error on compile to script.\n\nDo you want to continue?", "Continue", "Cancel")) {
					return;
				}
				nonPublic = true;
			}
			GenericMenu menu = new GenericMenu();
			if(member.GetGetMethod(nonPublic) != null) {
				menu.AddItem(new GUIContent("Get"), false, (() => {
					NodeEditorUtility.AddNewNode(graphData, member.Name, null, position, delegate (MultipurposeNode n) {
						var mData = new MemberData(member);
						n.target = new MemberData(member);
						n.Register();
					});
					graphEditor.Refresh();
				}));
			}
			if(member.GetSetMethod(nonPublic) != null) {
				menu.AddItem(new GUIContent("Set"), false, (() => {
					NodeEditorUtility.AddNewNode(graphData, member.Name, null, position, delegate (MultipurposeNode n) {
						var mData = new MemberData(member);
						n.target = new MemberData(member);
						n.Register();
						NodeEditorUtility.AddNewNode(graphData, "Set", null, position, delegate (Nodes.NodeSetValue setNode) {
							setNode.Register();
							setNode.target.ConnectTo(n.output);
							if(mData.type != null) {
								setNode.value.AssignToDefault(MemberData.Default(member.PropertyType));
							}
						});
					});
					graphEditor.Refresh();
				}));
			}
			menu.ShowAsContext();
		}

		private void DragHandleMember(MethodInfo member, Vector2 position, Vector2 screenPosition = default(Vector2)) {
			if(member.IsPrivate) {
				if(!EditorUtility.DisplayDialog("Function is Private", "The function you're drop is private, it may give error on compile to script.\n\nDo you want to continue?", "Continue", "Cancel")) {
					return;
				}
			}
			if(member.ContainsGenericParameters) {
				var args = member.GetGenericArguments();
				TypeItem[] typeItems = new TypeItem[args.Length];
				for(int i = 0; i < args.Length; i++) {
					var fil = new FilterAttribute(args[i].BaseType) { OnlyGetType = true };
					fil.ToFilterGenericConstraints(args[i]);
					typeItems[i] = new TypeItem(args[i].BaseType, fil);
				}
				if(args.Length == 1) {
					ItemSelector w = null;
					Action<MemberData> action = delegate (MemberData m) {
						if(w != null) {
							w.Close();
						}
						member = ReflectionUtils.MakeGenericMethod(member, m.startType);
						DragHandleMember(member, position, screenPosition);
					};
					w = ItemSelector.ShowAsNew(graphData.currentCanvas, typeItems[0].filter, action).ChangePosition(screenPosition.ToScreenPoint());
				}
				else {
					TypeBuilderWindow.Show(screenPosition, graphData.currentCanvas, new FilterAttribute() { OnlyGetType = true }, (members) => {
						member = ReflectionUtils.MakeGenericMethod(member, members.Select(item => item.startType).ToArray());
						DragHandleMember(member, position, screenPosition);
					}, typeItems);
				}
			}
			else {
				NodeEditorUtility.AddNewNode(graphData, member.Name, null, position, delegate (MultipurposeNode n) {
					n.target = new MemberData(member);
					n.Register();
					graphEditor.Refresh();
				});
			}
			DragAndDrop.SetGenericData("uNode", null);
		}

		private void DragHandleMember(ConstructorInfo ctor, Vector2 position) {
			if(ctor.IsPrivate) {
				if(!EditorUtility.DisplayDialog("Constructor is Private", "The constructor you're drop is private, it may give error on compile to script.\n\nDo you want to continue?", "Continue", "Cancel")) {
					return;
				}
			}
			NodeEditorUtility.AddNewNode(graphData, ctor.Name, null, position, delegate (MultipurposeNode n) {
				n.target = new MemberData(ctor);
				n.Register();
				graphEditor.Refresh();
			});
			DragAndDrop.SetGenericData("uNode", null);
		}

		private void DragHandleMember(Type type, Vector2 position, Vector2 menuPositionn) {
			if(type is not RuntimeType && type.IsNotPublic) {
				if(!EditorUtility.DisplayDialog("Type is Private", "The type you're drop is private, it may give error on compile to script.\n\nDo you want to continue?", "Continue", "Cancel")) {
					return;
				}
			}
			FilterAttribute filter = new FilterAttribute();
			filter.MaxMethodParam = int.MaxValue;
			filter.VoidType = true;
			filter.Public = true;
			filter.Instance = true;
			filter.Static = false;
			filter.DisplayDefaultStaticType = false;
			string category = type.PrettyName();
			var customItems = ItemSelector.MakeCustomItems(type, filter, category, ItemSelector.CategoryInherited);
			if(customItems != null) {
				ItemSelector w = ItemSelector.ShowWindow(null, filter, delegate (MemberData value) {
					NodeEditorUtility.AddNewNode(graphData, null, null, position, delegate (MultipurposeNode n) {
						n.target = value;
						n.Register();
					});
					graphEditor.Refresh();
				}, customItems).ChangePosition(menuPositionn);
				w.displayDefaultItem = false;
			}
			DragAndDrop.SetGenericData("uNode", null);
		}

		private void DragHandleMember(NodeMenu menu, Vector2 position) {
			NodeEditorUtility.AddNewNode(graphData, menu.nodeName, menu.type, position, (Node node) => {
				graphEditor.Refresh();
			});
			DragAndDrop.SetGenericData("uNode", null);
		}

		private void DragHandleMember(INodeItemCommand command, Vector2 position) {
			command.graph = graphEditor;
			command.filter = null;
			command.nodeFilter = NodeFilter.None;
			command.Setup(position);
			DragAndDrop.SetGenericData("uNode", null);
		}
		#endregion

		private void OnDragPerformEvent(DragPerformEvent evt) {
			if(graphData.CanAddNode == false) {
				return;
			}
			Vector2 mPos = GetMousePosition(evt, out var topMPos);
			var iPOS = graphEditor.window.GetMousePositionForMenu(topMPos);
			if(DragAndDrop.GetGenericData("uNode") != null) {
				var generic = DragAndDrop.GetGenericData("uNode");

				if(generic is IDragableGraphHandler dragable) {
					var mousePosition = GetMousePosition(evt, out var screenPosition);
					var data = new GraphDraggedData() {
						graphData = graphData,
						graphView = this,
						mousePositionOnScreen = screenPosition,
						mousePositionOnCanvas = mousePosition,
					};
					if(dragable.CanAcceptDrag(data)) {
						dragable.AcceptDrag(data);
						return;
					}
				}

				#region Element
				if(generic is Node) {
					generic = (generic as Node).nodeObject;
				}
				if(generic is UGraphElement) {
					var element = generic as UGraphElement;
					if(element.graphContainer != graphData.graph) {
						EditorUtility.DisplayDialog("Error", $"The graph of the {element.GetType()} must same with the current graph", "Ok");
						return;
					}
					GenericMenu menu = new GenericMenu();
					var dragData = new DragHandlerDataForGraphElement() {
						draggedValue = element,
						droppedTarget = GetNodeObjectAt(iPOS) ?? graphData.currentCanvas,
						graphEditor = graphEditor,
						mousePositionOnCanvas = mPos,
						mousePositionOnScreen = iPOS,
					};
					DragHandlerMenu.Instances.ForEach(handler => {
						if(handler.IsValid(dragData)) {
							menu.AppendMenu(handler.GetMenuItems(dragData));
						}
					});
					menu.ShowAsContext();
					DragAndDrop.SetGenericData("uNode", null);
				}
				else
				#endregion

					#region Visual Element
					if(generic is VisualElement) {
						//#region Variable
						//if(generic is TreeViews.VariableView) {
						//	var view = generic as TreeViews.VariableView;
						//	var variable = view.variable;
						//	var root = view.owner as uNodeRoot;
						//	if(root != editorData.graph) {
						//		if(uNodeEditorUtility.IsPrefab(root)) {
						//			root = GraphUtility.GetTempGraphObject(root);
						//			if(root == editorData.graph) {
						//				variable = root.GetVariableData(variable.Name);
						//			} else {
						//				if(view.owner is IClassIdentifier) {
						//					var runtimeType = ReflectionUtils.GetRuntimeType(view.owner as uNodeRoot);
						//					var field = runtimeType.GetField(variable.Name);
						//					if(field != null) {
						//						DragHandleMember(field, mPos);
						//					} else {
						//						uNodeEditorUtility.DisplayErrorMessage();
						//					}
						//					return;
						//				}
						//				var type = uNodeEditorUtility.GetFullScriptName(view.owner as uNodeRoot).ToType(false);
						//				if(type != null) {
						//					var field = type.GetField(variable.Name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic);
						//					if(field != null) {
						//						if(field.IsPublic) {
						//							DragHandleMember(field, mPos);
						//						} else {
						//							EditorUtility.DisplayDialog("Variable is Private", "Can't access the variable because the variable is not public.", "OK");
						//						}
						//						return;
						//					}
						//				}
						//				EditorUtility.DisplayDialog("Type not found", "You need to compile graph to script in order to use it on another graph.", "OK");
						//				return;
						//			}
						//		} else
						//			return;
						//	}
						//	if(variable != null && root != null) {
						//		DragHandleVariable(root, variable, mPos);
						//	}
						//} else
						//#endregion

						//#region Property
						//if(generic is TreeViews.PropertyView) {
						//	var view = generic as TreeViews.PropertyView;
						//	var property = view.property;
						//	var root = property.owner as uNodeRoot;
						//	if(root != editorData.graph) {
						//		if(uNodeEditorUtility.IsPrefab(root)) {
						//			root = GraphUtility.GetTempGraphObject(root);
						//			if(root == editorData.graph) {
						//				property = root.GetPropertyData(property.Name);
						//			} else {
						//				if(property.owner is IClassIdentifier) {
						//					var runtimeType = ReflectionUtils.GetRuntimeType(property.owner as uNodeRoot);
						//					var member = runtimeType.GetProperty(property.Name);
						//					if(member != null) {
						//						DragHandleMember(member, mPos);
						//					} else {
						//						uNodeEditorUtility.DisplayErrorMessage();
						//					}
						//					return;
						//				}
						//				var type = uNodeEditorUtility.GetFullScriptName(property.owner).ToType(false);
						//				if(type != null) {
						//					var member = type.GetProperty(property.Name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic);
						//					if(member != null) {
						//						DragHandleMember(member, mPos);
						//						return;
						//					}
						//				}
						//				EditorUtility.DisplayDialog("Type not found", "You need to compile graph to script in order to use it on another graph.", "OK");
						//				return;
						//			}
						//		} else
						//			return;
						//	}
						//	if(property != null && root != null) {
						//		DragHandleProperty(property, mPos);
						//	}
						//} else
						//#endregion

						//#region Function
						//if(generic is TreeViews.FunctionView) {
						//	var view = generic as TreeViews.FunctionView;
						//	var function = view.function;
						//	var root = function.owner as uNodeRoot;
						//	if(root != editorData.graph) {
						//		if(uNodeEditorUtility.IsPrefab(root)) {
						//			root = GraphUtility.GetTempGraphObject(root);
						//			if(root == editorData.graph) {
						//				function = root.GetFunction(function.Name, function.GenericParameters.Count, function.Parameters.Select(p => p.Type).ToArray());
						//			} else {
						//				if(function.owner is IClassIdentifier) {
						//					var runtimeType = ReflectionUtils.GetRuntimeType(function.owner as uNodeRoot);
						//					var member = runtimeType.GetMethod(function.Name, function.Parameters.Select(p => p.Type).ToArray());
						//					if(member != null) {
						//						DragHandleMember(member, mPos);
						//					} else {
						//						uNodeEditorUtility.DisplayErrorMessage();
						//					}
						//					return;
						//				}
						//				var type = uNodeEditorUtility.GetFullScriptName(function.owner).ToType(false);
						//				if(type != null) {
						//					var member = type.GetMethod(function.Name, function.Parameters.Select(p => p.Type).ToArray());
						//					if(member != null) {
						//						if(member.IsPublic) {
						//							DragHandleMember(member, mPos, topMPos);
						//						} else {
						//							EditorUtility.DisplayDialog("Function is Private", "Can't access the function because the function is not public.", "OK");
						//						}
						//						return;
						//					}
						//				}
						//				EditorUtility.DisplayDialog("Type not found", "You need to compile graph to script in order to use it on another graph.", "OK");
						//				return;
						//			}
						//		} else
						//			return;
						//	}
						//	if(function != null && root != null) {
						//		DragHandleFunction(function, mPos);
						//	}
						//} else
						//#endregion

						//#region Graph & Macro
						//if(generic is TreeViews.GraphTreeView) {
						//	var view = generic as TreeViews.GraphTreeView;
						//	var root = view.root;
						//	if(root != editorData.graph) {
						//		if(uNodeEditorUtility.IsPrefab(root)) {
						//			if(root is uNodeMacro) {
						//				CreateLinkedMacro(root as uNodeMacro, mPos);
						//				return;
						//			}
						//			root = GraphUtility.GetTempGraphObject(root);
						//			if(root == editorData.graph) {
						//				NodeEditorUtility.AddNewNode(editorData, "this", null, mPos, delegate (MultipurposeNode n) {
						//					n.target.target = new MemberData(root, MemberData.TargetType.SelfTarget);
						//					MemberDataUtility.UpdateMultipurposeMember(n.target);
						//				});
						//				graph.Refresh();
						//			} else {
						//				if(root is IClassIdentifier) {
						//					EditorUtility.DisplayDialog("Error", "Unsupported graph type.", "OK");
						//					return;
						//				}
						//				var type = uNodeEditorUtility.GetFullScriptName(root).ToType(false);
						//				if(type != null) {
						//					DragHandleMember(type, mPos);
						//				} else {
						//					EditorUtility.DisplayDialog("Type not found", "You need to compile graph to script in order to use it on another graph.", "OK");
						//				}
						//				return;
						//			}
						//		} else
						//			return;
						//	}
						//}
						//#endregion
					}
					else
					#endregion

						#region MemberInfo
						if(generic is MemberInfo) {
							if(generic is Type) {
								if(TryShowDragHandlerMenu(generic, mPos, iPOS)) {
									DragAndDrop.SetGenericData("uNode", null);
									return;
								}
								DragHandleMember(generic as Type, mPos, topMPos);
							}
							else if(generic is FieldInfo) {
								DragHandleMember(generic as FieldInfo, mPos);
							}
							else if(generic is PropertyInfo) {
								DragHandleMember(generic as PropertyInfo, mPos);
							}
							else if(generic is MethodInfo) {
								DragHandleMember(generic as MethodInfo, mPos, topMPos);
							}
							else if(generic is ConstructorInfo) {
								DragHandleMember(generic as ConstructorInfo, mPos);
							}
						}
						#endregion

				#region Menu
				if(generic is NodeMenu) {
					DragHandleMember(generic as NodeMenu, mPos);
				}
				else if(generic is INodeItemCommand) {
					DragHandleMember(generic as INodeItemCommand, mPos);
				}
				#endregion
			}
			else if(DragAndDrop.objectReferences.Length == 1) {//Dragging UnityObject
				var dragObject = DragAndDrop.objectReferences[0];
				DragHandleObject(dragObject, mPos, iPOS);
			}
			else if(DragAndDrop.objectReferences.Length > 1) {
				GenericMenu menu = new GenericMenu();
				foreach(var o in DragAndDrop.objectReferences) {
					menu.AddItem(new GUIContent("Get/" + o.name), false, (dOBJ) => {
						FilterAttribute filter = new FilterAttribute();
						filter.MaxMethodParam = int.MaxValue;
						filter.VoidType = true;
						filter.Public = true;
						filter.Instance = true;
						filter.Static = false;
						filter.DisplayDefaultStaticType = false;
						string category = dOBJ.GetType().PrettyName();
						var customItems = ItemSelector.MakeCustomItems(dOBJ.GetType(), filter, category, ItemSelector.CategoryInherited);
						if(customItems != null) {
							customItems.Insert(0, ItemSelector.CustomItem.Create("this", () => {
								var value = new MemberData(dOBJ, MemberData.TargetType.Values);
								NodeEditorUtility.AddNewNode<MultipurposeNode>(graphData, null, null, mPos, delegate (MultipurposeNode n) {
									n.target = value;
								});
								graphEditor.Refresh();
							}, category));
							ItemSelector w = ItemSelector.ShowWindow(/*editorData.selectedGroup ?? editorData.selectedRoot as UnityEngine.Object ?? editorData.graph*/ null, filter, delegate (MemberData value) {
								value.instance = new MemberData(dOBJ, MemberData.TargetType.Values);
								NodeEditorUtility.AddNewNode<MultipurposeNode>(graphData, null, null, mPos, delegate (MultipurposeNode n) {
									n.target = value;
								});
								graphEditor.Refresh();
							}, customItems).ChangePosition(iPOS);
							w.displayDefaultItem = false;
						}
					}, o);
					menu.AddItem(new GUIContent("Set/" + o.name), false, (dOBJ) => {
						FilterAttribute filter = new FilterAttribute();
						filter.SetMember = true;
						filter.MaxMethodParam = int.MaxValue;
						//filter.VoidType = true;
						filter.Public = true;
						filter.Instance = true;
						filter.Static = false;
						filter.DisplayDefaultStaticType = false;
						var customItems = ItemSelector.MakeCustomItems(dOBJ.GetType(), filter, dOBJ.GetType().PrettyName(), ItemSelector.CategoryInherited);
						if(customItems != null) {
							ItemSelector w = ItemSelector.ShowWindow(dOBJ as UnityEngine.Object, filter, delegate (MemberData value) {
								value.instance = dOBJ;
								NodeEditorUtility.AddNewNode<Nodes.NodeSetValue>(graphData, null, null, mPos, delegate (Nodes.NodeSetValue n) {
									n.target.AssignToDefault(value);
								});
								graphEditor.Refresh();
							}, customItems).ChangePosition(iPOS);
							w.displayDefaultItem = false;
						}
					}, o);
				}
				menu.ShowAsContext();
			}
		}
		#endregion

		#region Callbacks
		protected override bool canPaste => GraphEditorUtility.CopyPaste.IsCopiedNodes;

		public override EventPropagation DeleteSelection() {
			uNodeEditorUtility.RegisterUndo(graphData.owner, "Delete selected elements");
			return DeleteSelection(selection);
		}

		private EventPropagation DeleteSelection(List<ISelectable> selection) {
			MarkUIChange();
			m_Data.needRefreshDimStatus = true;

			var processor = GraphProcessor;
			var list = new List<ISelectable>();
			list.AddRange(selection.Distinct());
			foreach(var p in processor) {
				if(p.Delete(list)) {
					selection.Clear();
					graphEditor.Refresh();
					return EventPropagation.Stop;
				}
			}
			edges.ForEach(edge => {
				if(edge != null && edge is ConversionEdgeView conversionEdge && conversionEdge.isValid && conversionEdge.node != null) {
					if(list.Contains(edge.input.node)) {
						list.Add(edge);
					}
					else if(list.Contains(edge.output.node)) {
						list.Add(edge);
					}
				}
			});
			var nodeToRemove = new List<NodeObject>();
			Action postAction = null;
			foreach(var s in list) {
				if(s is UNodeView) {
					UNodeView view = s as UNodeView;
					if(view.nodeObject != null) {
						nodeToRemove.Add(view.nodeObject);
						postAction += () => {
							OnNodeRemoved(view);
						};
					}
				}
				else if(s is EdgeView) {
					EdgeView view = s as EdgeView;
					if(!view.isValid)
						continue;
					postAction += () => {
						var inPort = view.input as PortView;
						var outPort = view.output as PortView;
						view.Disconnect();
						MarkRepaint(inPort?.owner, outPort?.owner);
					};
				}
			}
			selection.Clear();
			if(postAction != null || nodeToRemove.Count > 0) {
				if(nodeToRemove.Count > 0) {
					foreach(var node in nodeToRemove) {
						node.Destroy();
					}
				}
				postAction?.Invoke();

				foreach(var p in processor) {
					if(p.PostDelete(list)) {
						break;
					}
				}

				if(graphData.graph != null) {
					uNodeGUIUtility.GUIChanged(graphData.graph);
				}
				//graph.Refresh();
				return EventPropagation.Stop;
			}
			return EventPropagation.Continue;
		}

		public void CutSelectedNodes() {
			var nodes = new HashSet<UGraphElement>();
			foreach(var item in selection) {
				if(item is UNodeView) {
					var view = item as UNodeView;
					nodes.Add(view.nodeObject);
				}
			}
			foreach(var item in selection) {
				if(item is UNodeView) {
					var view = item as UNodeView;
					foreach(var p in view.inputPorts) {
						var edges = p.GetValidEdges();
						foreach(var e in edges) {
							if(e is EdgeViewWithNode) {
								var edge = e as EdgeViewWithNode;
								if(edge.Output != null) {
									var other = edge.Output.GetNodeObject();
									if(nodes.Contains(other)) {
										nodes.Add(edge.nodeObject);
									}
								}
							}
						}
					}
					//foreach(var p in view.outputPorts) {
					//	var edges = p.GetValidEdges();
					//	foreach(var e in edges) {
					//		if(e is ConversionEdgeView) {
					//			var ce = e as ConversionEdgeView;
					//			nodes.Add(ce.node);
					//		}
					//	}
					//}
				}
			}
			if(nodes.Count > 0) {
				GraphEditorUtility.CopyPaste.Copy(nodes.ToArray());
				DeleteSelection();
			}
		}

		public void CopySelectedNodes() {
			var nodes = new HashSet<UGraphElement>();
			foreach(var n in graphData.selecteds) {
				if(n is not NodeObject node || node.node is TransitionEvent)
					continue;
				nodes.Add(node);
			}
			foreach(var n in nodes.ToArray()) {
				if(n is NodeObject node) {
					var view = GetNodeView(node);
					if(view != null) {
						foreach(var p in view.inputPorts) {
							var edges = p.GetValidEdges();
							foreach(var e in edges) {
								if(e is EdgeViewWithNode) {
									var edge = e as EdgeViewWithNode;
									if(edge.Output != null) {
										var other = edge.Output.GetNodeObject();
										if(nodes.Contains(other)) {
											nodes.Add(edge.nodeObject);
										}
									}
								}
							}
						}
						//foreach(var p in view.outputPorts) {
						//	var edges = p.GetValidEdges();
						//	foreach(var e in edges) {
						//		if(e is ConversionEdgeView) {
						//			var ce = e as ConversionEdgeView;
						//			nodes.Add(ce.node);
						//		}
						//	}
						//}
					}
				}
			}
			if(nodes.Count > 0) {
				GraphEditorUtility.CopyPaste.Copy(nodes.ToArray());
			}
		}

		public void AddToSelection(IEnumerable<ISelectable> selectables) {
			if(selectables.Any(s => s is BaseNodeView)) {
				foreach(var selected in selectables) {
					if(selected is BaseNodeView) {
						AddToSelection(selected);
					}
				}
			}
			else {
				foreach(var selected in selectables) {
					if(selected != null) {
						AddToSelection(selected);
						break;
					}
				}
			}
		}

		public override void AddToSelection(ISelectable selectable) {
			base.AddToSelection(selectable);
			uNodeThreadUtility.ExecuteOnce(() => {
				bool onlyNodes = this.selection.Count > 1 && this.selection.Any(s => s is BaseNodeView);
				graphEditor.ClearSelection();
				foreach(var selectable in this.selection.ToArray()) {
					if(onlyNodes) {
						if(selectable is not UNodeView) {
							base.RemoveFromSelection(selectable);
							continue;
						}
					}
					if(selectable is BaseNodeView) {
						graphEditor.SelectNode((selectable as BaseNodeView).nodeObject, false);
						AutoHideGraphElement.RegisterViewToIgnore(selectable as NodeView);
					}
					else if(selectable is EdgeView) {
						var edge = (selectable as EdgeView);
						if(graphData.selectedNodes.Any() == false) {
							if(edge.isFlow) {
								if(edge.Output != null) {
									graphEditor.Select(new UPortRef(edge.Output.GetPortValue()));
									return;
								}
							}
							else {
								if(edge.Input != null) {
									graphEditor.Select(new UPortRef(edge.Input.GetPortValue()));
								}
							}
							graphEditor.Select(new UPortRef(edge.Input?.GetPortValue() ?? edge.Output?.GetPortValue()));
						}
					}
					else if(selectable is UNodeView) {
						var element = (selectable as UNodeView).GetSelectableObject();
						if(element is NodeObject) {
							graphEditor.SelectNode(element as NodeObject, false);
						}
						else {
							graphEditor.Select(element);
						}
						AutoHideGraphElement.RegisterViewToIgnore(selectable as NodeView);
					}
				}
			}, "[GRAPH_ADD_SELECTIONS]:" + GetHashCode());
		}

		public override void RemoveFromSelection(ISelectable selectable) {
			base.RemoveFromSelection(selectable);
			if(selectable is BaseNodeView) {
				graphEditor.Unselect((selectable as BaseNodeView).nodeObject);
				AutoHideGraphElement.UnregisterViewToIgnore(selectable as NodeView);
			}
		}

		public override void ClearSelection() {
			base.ClearSelection();
			graphEditor.ClearSelection();
		}

		GraphViewChange OnGraphViewChanged(GraphViewChange changes) {
			if(changes.elementsToRemove != null) {

				//Handle ourselves the edge and node remove
				changes.elementsToRemove.RemoveAll(e => {
					var edge = e as EdgeView;
					var node = e as BaseNodeView;

					if(edge != null) {
						Disconnect(edge);
						return true;
					}
					else if(node != null) {
						RemoveElement(node);
						return true;
					}
					return false;
				});
			}

			return changes;
		}

		private float lastZoomLevel = 1f;
		void OnViewTransformChanged(GraphView view) {
			gridBackground?.MarkDirtyRepaint();
			if(graphEditor != null && hasInitialize) {
				graphData.GetCurrentCanvasData().zoomScale = scale;
				graphData.position = -contentViewContainer.resolvedStyle.translate / scale;
			}
			if(Mathf.Abs(scale - lastZoomLevel) > 0.01f) {
				foreach(var node in nodeViews) {
					if(node == null || node.isHidden) continue;
					node.OnZoomUpdated(scale);
				}
				lastZoomLevel = scale;
			}
			MarkUIChange();
		}

		internal void MarkUIChange() {
			miniMap?.SetDirty();
		}

		void OnElementResized(VisualElement elem) {

		}

		public new IEnumerable<PortView> ports {
			get {
				foreach(var view in nodeViews) {
					foreach(var port in view.inputPorts) {
						yield return port;
					}
					foreach(var port in view.outputPorts) {
						yield return port;
					}
				}
			}
		}

		public override List<GPort> GetCompatiblePorts(GPort startPort, NodeAdapter nodeAdapter) {
			var compatiblePorts = new List<GPort>();
			var startPortView = startPort as PortView;

			compatiblePorts.AddRange(ports.Select(p => p).Where(p => {
				if(p == null || !p.enabledSelf || p.direction == startPort.direction || p.isFlow != startPortView.isFlow /*|| !startPortView.IsValidTarget(p)*/)
					return false;
				return startPortView.CanConnect(p);
			}));

			return compatiblePorts;
		}

		public List<PortView> GetCompatiblePorts(PortView startPort, NodeAdapter nodeAdapter) {
			var compatiblePorts = new List<PortView>();

			compatiblePorts.AddRange(ports.Select(p => p).Where(p => {
				if(p == null || !p.enabledSelf || p.direction == startPort.direction || p.isFlow != startPort.isFlow /*|| !startPortView.IsValidTarget(p)*/)
					return false;
				return startPort.CanConnect(p);
			}));

			return compatiblePorts;
		}

		private Vector3 _viewPosition;
#if UNITY_2023_2_OR_NEWER
		protected override void HandleEventBubbleUp(EventBase evt) { 
#elif UNITY_2022_1_OR_NEWER
		protected override void ExecuteDefaultActionAtTarget(EventBase evt) {
#else
		public override void HandleEvent(EventBase evt) {
#endif
			//if(evt is MouseUpEvent && graphDragger.isActive) {
			//	graphDragger.OnMouseUp(evt as MouseUpEvent);
			//	this.ReleaseMouse();
			//	return;
			//}
			//else 
			if(evt is IMouseEvent) {
				GetMousePosition(evt as IMouseEvent, out var position);
				graphEditor.mousePositionInScreen = position;
			}
			if(evt is ContextualMenuPopulateEvent && graphDragger.isActive) {
				evt.StopImmediatePropagation();
				return;
			}
			//if(evt is FocusOutEvent focusOutEvent) {
			//	//For fix not focus bug ( cannot delete node, etc )
			//	if(focusOutEvent.target == this && focusOutEvent.relatedTarget == null) {
			//		uNodeThreadUtility.Queue(Focus);
			//		return;
			//	}
			//}
#if UNITY_2023_2_OR_NEWER
			base.HandleEventBubbleUp(evt);
#elif UNITY_2022_1_OR_NEWER
			base.ExecuteDefaultActionAtTarget(evt);
#else
			base.HandleEvent(evt);
#endif
		}

		public override void BuildContextualMenu(ContextualMenuPopulateEvent evt) {
			var screenRect = graphEditor.window.GetMousePositionForMenu(evt.mousePosition);
			var clickedPos = GetMousePosition(evt, out var position);
			graphEditor.mousePositionInScreen = position;

			if(evt.target is RegionNodeView) {
				evt.target = this;
			}

			#region Graph
			if(evt.target is GraphView && graphData.CanAddNode) {
				var menus = GraphManipulator.GetAllMenuForGraphCanvas(graphEditor, clickedPos);
				foreach(var m in menus) {
					evt.menu.MenuItems().Add(m.menu);
				}

				#region Graph Commands
				evt.menu.AppendSeparator("");
				var commands = NodeEditorUtility.FindGraphCommands();
				if(commands != null && commands.Count > 0) {
					bool addSeparator = false;
					foreach(var c in commands) {
						c.graphEditor = graphEditor;
						c.mousePositionOnCanvas = clickedPos;
						if(c.IsValid()) {
							if(c.name == "") {
								evt.menu.AppendSeparator("");
							}
							else {
								evt.menu.AppendAction(c.name, (e) => {
									c.OnClick(position);
								}, DropdownMenuAction.AlwaysEnabled);
							}
							addSeparator = true;
						}
					}
					if(addSeparator) {
						evt.menu.AppendSeparator("");
					}
				}
				#endregion

				#region Goto
				{//Goto
					int index = 0;
					bool hasAddSeparator = false;
					if(graphData.nodes != null && graphData.nodes.Any()) {
						foreach(var n in graphData.nodes) {
							if(n == null)
								continue;
							//if(n is ISuperNode || n is IMacro) {
							//	if(!hasAddSeparator) {
							//		evt.menu.AppendSeparator("");
							//		hasAddSeparator = true;
							//	}
							//	evt.menu.AppendAction("goto/Group/[" + index + "]" + n.gameObject.name, (e) => {
							//		Frame(new Node[] { n });
							//	}, DropdownMenuAction.AlwaysEnabled);
							//	index++;
							//}
							if(n.node is BaseEventNode eventNode) {
								if(!hasAddSeparator) {
									evt.menu.AppendSeparator("");
									hasAddSeparator = true;
								}
								evt.menu.AppendAction("goto/Group/[" + index + "]" + n.GetTitle(), (e) => {
									Frame(new NodeObject[] { n });
								}, DropdownMenuAction.AlwaysEnabled);
								index++;
							}
						}
					}
				}
				#endregion

				#region Place Fit
				if(graphEditor.canvasData.SupportPlaceFit) {
					if(graphData.selectedGroup != null) {
						//TODO: fix this
						//if(editorData.selectedGroup is ISuperNode) {
						//	ISuperNode superNode = editorData.selectedGroup as ISuperNode;
						//	foreach(var n in superNode.nestedFlowNodes) {
						//		if(n == null)
						//			continue;
						//		UNodeView view;
						//		if(nodeViewsPerNode.TryGetValue(n, out view)) {
						//			evt.menu.AppendAction("Place fit nodes", (e) => {
						//				foreach(var node in superNode.nestedFlowNodes) {
						//					if(node == null)
						//						continue;
						//					UNodeView nView;
						//					if(nodeViewsPerNode.TryGetValue(node, out nView)) {
						//						UIElementUtility.PlaceFitNodes(nView);
						//					}
						//				}
						//			}, DropdownMenuAction.AlwaysEnabled);
						//		}
						//	}
						//}
					}
					else if(graphData.currentCanvas is MainGraphContainer) {
						var events = graphEditor.nodes.Where(n => n.node is BaseEventNode);
						List<UNodeView> views = new List<UNodeView>();
						foreach(var n in events) {
							if(nodeViewsPerNode.TryGetValue(n, out var nView)) {
								views.Add(nView);
							}
						}
						if(views.Count > 0) {
							evt.menu.AppendAction("Place fit nodes", (e) => {
								for(int i = 0; i < views.Count; i++) {
									UIElementUtility.PlaceFitNodes(views[i]);
								}
							}, DropdownMenuAction.AlwaysEnabled);
						}
					}
					else if(graphData.selectedRoot is NodeContainerWithEntry nodeContainerWithEntry && nodeContainerWithEntry.Entry != null) {
						UNodeView view;
						if(nodeViewsPerNode.TryGetValue(nodeContainerWithEntry.Entry, out view)) {
							evt.menu.AppendAction("Place fit nodes", (e) => {
								UIElementUtility.PlaceFitNodes(view);
							}, DropdownMenuAction.AlwaysEnabled);
						}
					}
				}
				#endregion

				#region Align & Distribute
				if(graphData.selectedCount > 1) {
					var selectedViews = new List<UNodeView>();
					foreach(var s in graphData.selecteds) {
						if(s is NodeObject n && nodeViewsPerNode.TryGetValue(n, out var v) && v != null) {
							selectedViews.Add(v);
						}
					}
					if(selectedViews.Count > 1) {
						evt.menu.AppendAction("Place fit nodes (Selected)", (e) => {
							foreach(var v in selectedViews) {
								UIElementUtility.PlaceFitNodes(v);
							}
						}, DropdownMenuAction.AlwaysEnabled);
						evt.menu.AppendSeparator("");
						evt.menu.AppendAction("Align/Left", (e) => AlignSelectedNodes(0), DropdownMenuAction.AlwaysEnabled);
						evt.menu.AppendAction("Align/Center Horizontal", (e) => AlignSelectedNodes(1), DropdownMenuAction.AlwaysEnabled);
						evt.menu.AppendAction("Align/Right", (e) => AlignSelectedNodes(2), DropdownMenuAction.AlwaysEnabled);
						evt.menu.AppendAction("Align/Top", (e) => AlignSelectedNodes(3), DropdownMenuAction.AlwaysEnabled);
						evt.menu.AppendAction("Align/Middle Vertical", (e) => AlignSelectedNodes(4), DropdownMenuAction.AlwaysEnabled);
						evt.menu.AppendAction("Align/Bottom", (e) => AlignSelectedNodes(5), DropdownMenuAction.AlwaysEnabled);
						evt.menu.AppendAction("Distribute/Horizontally", (e) => DistributeSelectedNodes(true), DropdownMenuAction.AlwaysEnabled);
						evt.menu.AppendAction("Distribute/Vertically", (e) => DistributeSelectedNodes(false), DropdownMenuAction.AlwaysEnabled);
						evt.menu.AppendSeparator("");
					}
				}
				#endregion

				if(graphEditor.canvasData.SupportMacro && selection.Count > 0 && selection.Any(s => (s is UNodeView nodeView) && !nodeView.isBlock)) {
					evt.menu.AppendAction("Selection to macro", (e) => {
						SelectionToMacro(clickedPos);
					}, DropdownMenuAction.AlwaysEnabled);
				}

				if(graphEditor.canvasData.SupportFunction &&
					graphEditor.graphData.IsInMainGraph &&
					graphEditor.graphData.graphData.CanAddFunction() &&
					selection.Count > 0 &&
					selection.Any(s => (s is UNodeView view) && !view.isBlock)) {
					evt.menu.AppendAction("Selection to function", (e) => {
						SelectionToFunction(clickedPos);
					}, DropdownMenuAction.AlwaysEnabled);
				}

				evt.menu.AppendAction("Take Screenshot", (e) => {
					CaptureGraphScreenshot();
				}, DropdownMenuAction.AlwaysEnabled);

#if UNODE_DEV
				evt.menu.AppendAction("Export to JSON", (e) => {
					var data = SerializedGraph.Serialize(graphData.graphData, OdinSerializer.DataFormat.JSON);
					var bytes = OdinSerializer.SerializationUtility.SerializeValue(graphData.graphData, OdinSerializer.DataFormat.JSON, out _);
					Debug.Log(System.Text.Encoding.UTF8.GetString(bytes));
					uNodeEditorUtility.CopyToClipboard(System.Text.Encoding.UTF8.GetString(bytes));
				}, DropdownMenuAction.AlwaysEnabled);
#endif

				evt.menu.AppendSeparator("");
				if(graphData.selectedNodes.Any()) {
					evt.menu.AppendAction("Copy", (e) => {
						CopySelectedNodes();
					}, DropdownMenuAction.AlwaysEnabled);
				}
				else {
					evt.menu.AppendAction("Copy", null, DropdownMenuAction.AlwaysDisabled);
				}

				if(GraphEditorUtility.CopyPaste.IsCopiedNodes) {
					evt.menu.AppendAction("Paste", (e) => {
						var pastedNodes = graphEditor.PasteNode(clickedPos, true);
						ClearSelection();
						graphData.ClearSelection();
						graphData.AddToSelection(pastedNodes);
						graphEditor.SelectionChanged();
					}, DropdownMenuAction.AlwaysEnabled);
					evt.menu.AppendAction("Paste with connections", (e) => {
						var pastedNodes = graphEditor.PasteNode(clickedPos, false);
						ClearSelection();
						graphData.ClearSelection();
						graphData.AddToSelection(pastedNodes);
						graphEditor.SelectionChanged();
					}, DropdownMenuAction.AlwaysEnabled);
				}
				else {
					evt.menu.AppendAction("Paste", null, DropdownMenuAction.AlwaysDisabled);
					evt.menu.AppendAction("Paste with connections", null, DropdownMenuAction.AlwaysDisabled);
				}
				if(graphData.graphData != null) {
					switch(GraphEditorUtility.CopyPaste.CopiedKind) {
						case GraphEditorUtility.CopyPaste.ClipboardKind.Variable:
							if(graphData.graphData.CanAddVariable()) {
								evt.menu.AppendAction("Paste Variable", (e) => {
									uNodeEditorUtility.RegisterUndo(graphData.owner, "Paste Variable");
									var variable = GraphEditorUtility.CopyPaste.PasteVariable(graphData.graphData.variableContainer);
									if(variable != null) {
										uNodeGUIUtility.GUIChanged(graphData.graph, UIChangeType.Important);
										graphEditor.Refresh();
									}
								}, DropdownMenuAction.AlwaysEnabled);
							}
							break;
						case GraphEditorUtility.CopyPaste.ClipboardKind.Property:
							if(graphData.graphData.CanAddProperty()) {
								evt.menu.AppendAction("Paste Property", (e) => {
									uNodeEditorUtility.RegisterUndo(graphData.owner, "Paste Property");
									var property = GraphEditorUtility.CopyPaste.PasteProperty(graphData.graphData.propertyContainer);
									if(property != null) {
										uNodeGUIUtility.GUIChanged(graphData.graph, UIChangeType.Important);
										graphEditor.Refresh();
									}
								}, DropdownMenuAction.AlwaysEnabled);
							}
							break;
						case GraphEditorUtility.CopyPaste.ClipboardKind.Function:
							if(graphData.graphData.CanAddFunction()) {
								evt.menu.AppendAction("Paste Function", (e) => {
									uNodeEditorUtility.RegisterUndo(graphData.owner, "Paste Function");
									GraphEditorUtility.CopyPaste.PasteFunction(graphData.graphData.functionContainer);
									uNodeGUIUtility.GUIChanged(graphData.graph, UIChangeType.Important);
									graphEditor.Refresh();
								}, DropdownMenuAction.AlwaysEnabled);
							}
							break;
						case GraphEditorUtility.CopyPaste.ClipboardKind.Constructor:
							if(graphData.graphData.CanAddConstructor()) {
								evt.menu.AppendAction("Paste Constructor", (e) => {
									uNodeEditorUtility.RegisterUndo(graphData.owner, "Paste Constructor");
									var ctor = GraphEditorUtility.CopyPaste.PasteConstructor(graphData.graphData.constructorContainer);
									if(ctor != null) {
										uNodeGUIUtility.GUIChanged(graphData.graph, UIChangeType.Important);
										graphEditor.Refresh();
									}
								}, DropdownMenuAction.AlwaysEnabled);
							}
							break;
						case GraphEditorUtility.CopyPaste.ClipboardKind.NodeContainer:
							if(graphData.graphData is IGraphWithEventGraph) {
								evt.menu.AppendAction("Paste Event Graph", (e) => {
									uNodeEditorUtility.RegisterUndo(graphData.owner, "Paste Event Graph");
									var container = GraphEditorUtility.CopyPaste.PasteNodeContainer(graphData.graphData.eventGraphContainer);
									if(container != null) {
										uNodeGUIUtility.GUIChanged(graphData.graph, UIChangeType.Important);
										graphEditor.Refresh();
									}
								}, DropdownMenuAction.AlwaysEnabled);
							}
							break;
					}
				}
				if(graphData.selectedNodes.Any()) {
					evt.menu.AppendAction("Delete", (e) => {
						DeleteSelectionCallback(AskUser.DontAskUser);
					}, DropdownMenuAction.AlwaysEnabled);
				}
				else {
					evt.menu.AppendAction("Delete", null, DropdownMenuAction.AlwaysDisabled);
				}
			}
			#endregion

			#region Node
			if(evt.target is UNodeView) {
				var nodeView = evt.target as UNodeView;
				if(nodeView.targetNode != null) {
					Node node = nodeView.targetNode;
					if(node == null)
						return;

					foreach(var proc in GraphProcessor) {
						var menus = proc.ContextMenuForNode(clickedPos, nodeView);
						if(menus != null) {
							foreach(var menu in menus) {
								if(menu == null) continue;
								evt.menu.MenuItems().Add(menu);
							}
						}
					}

					var allMenu = GraphManipulator.GetAllMenuForNode(graphEditor, clickedPos, node);
					foreach(var m in allMenu) {
						evt.menu.MenuItems().Add(m.menu);
					}

					//evt.menu.AppendAction("Inspect...", (e) => {
					//	ActionPopupWindow.ShowWindow(screenRect, () => {
					//		graph.Select(node.nodeObject);
					//		CustomInspector.ShowInspector(graphData);
					//	}, 300, 400);
					//}, DropdownMenuAction.AlwaysEnabled);

					//if(nodeView is INodeBlock) {
					//	INodeBlock blockView = nodeView as INodeBlock;
					//	evt.menu.AppendSeparator("");
					//	switch(blockView.blockType) {
					//		case BlockType.Action:
					//			evt.menu.AppendAction("Add new block", (e) => {
					//				BlockUtility.ShowAddActionMenu(
					//					graph.topMousePos,
					//					(act) => {
					//						blockView.nodeView.RegisterUndo("");
					//						blockView.blocks.AddBlock(act);
					//						blockView.nodeView.MarkRepaint();
					//						uNodeGUIUtility.GUIChanged(blockView.nodeView.targetNode);
					//					},
					//					MemberData.CreateFromValue(editorData.graph));
					//			}, DropdownMenuAction.AlwaysEnabled);
					//			break;
					//		case BlockType.Condition:
					//			evt.menu.AppendAction("Add new block", (e) => {
					//				BlockUtility.ShowAddEventMenu(
					//					graph.topMousePos,
					//					MemberData.CreateFromValue(editorData.graph),
					//					(act) => {
					//						blockView.nodeView.RegisterUndo("");
					//						blockView.blocks.AddBlock(act);
					//						blockView.nodeView.MarkRepaint();
					//						uNodeGUIUtility.GUIChanged(blockView.nodeView.targetNode);
					//					});
					//			}, DropdownMenuAction.AlwaysEnabled);
					//			evt.menu.AppendAction("Add 'OR' block", (e) => {
					//				blockView.nodeView.RegisterUndo("");
					//				blockView.blocks.AddBlock(null, EventActionData.EventType.Or);
					//				blockView.nodeView.MarkRepaint();
					//				uNodeGUIUtility.GUIChanged(blockView.nodeView.targetNode);
					//			}, DropdownMenuAction.AlwaysEnabled);
					//			break;
					//		case BlockType.CoroutineAction:
					//			evt.menu.AppendAction("Add new block", (e) => {
					//				BlockUtility.ShowAddActionMenu(
					//				graph.topMousePos,
					//				(act) => {
					//					blockView.nodeView.RegisterUndo("");
					//					blockView.blocks.AddBlock(act);
					//					blockView.nodeView.MarkRepaint();
					//					uNodeGUIUtility.GUIChanged(blockView.nodeView.targetNode);
					//				},
					//				MemberData.CreateFromValue(editorData.graph),
					//				true);
					//			}, DropdownMenuAction.AlwaysEnabled);
					//			break;
					//	}
					//	evt.menu.AppendSeparator("");
					//	if(blockView.blocks != null && blockView.blocks.blocks != null && blockView.blocks.blocks.Count > 0) {
					//		evt.menu.AppendAction("Expand blocks", (e) => {
					//			blockView.nodeView.RegisterUndo("");
					//			foreach(var b in blockView.blocks.blocks) {
					//				b.expanded = true;
					//			}
					//			blockView.nodeView.MarkRepaint();
					//		}, DropdownMenuAction.AlwaysEnabled);
					//		evt.menu.AppendAction("Colapse blocks", (e) => {
					//			blockView.nodeView.RegisterUndo("");
					//			foreach(var b in blockView.blocks.blocks) {
					//				b.expanded = false;
					//			}
					//			blockView.nodeView.MarkRepaint();
					//		}, DropdownMenuAction.AlwaysEnabled);
					//	}
					//}

					#region References
					{
						if(node is MultipurposeNode) {
							var mNode = node as MultipurposeNode;
							if(mNode.target.isTargeted) {
								UIElementUtility.ShowReferenceMenu(evt, mNode.target);
								evt.menu.AppendSeparator("References/");
							}
						}
						else {
							evt.menu.AppendAction("References/Find Node Usages", (e) => {
								if(node is IHighLevelNodeDefinition highLevelNode) {
									GraphEditorUtility.ShowNodeUsages(highLevelNode.NodeType);
									return;
								}
								GraphEditorUtility.ShowNodeUsages(node.GetType());
							}, DropdownMenuAction.AlwaysEnabled);
							if(node is LinkedMacroNode) {
								var macro = (node as LinkedMacroNode).macroAsset;
								if(macro != null) {
									evt.menu.AppendAction("References/Find Macro Usages", (e) => {
										GraphEditorUtility.ShowNodeUsages(n => {
											if(n is LinkedMacroNode linked) {
												return linked.macroAsset == macro;
											}
											return false;
										});
									}, DropdownMenuAction.AlwaysEnabled);
								}
							}
							evt.menu.AppendSeparator("References/");
						}
						MonoScript ms = uNodeEditorUtility.GetMonoScript(node);
						if(ms != null) {
							evt.menu.AppendAction("References/Find Script", (e) => {
								EditorGUIUtility.PingObject(ms);
							}, DropdownMenuAction.AlwaysEnabled);
							evt.menu.AppendAction("References/Edit Script", (e) => {
								AssetDatabase.OpenAsset(ms);
							}, DropdownMenuAction.AlwaysEnabled);
						}
						if(nodeView.GetType().IsDefinedAttribute<NodeCustomEditor>()) {
							MonoScript ec = uNodeEditorUtility.GetMonoScript(nodeView);
							if(ec != null) {
								evt.menu.AppendAction("References/Edit Editor Script", (e) => {
									AssetDatabase.OpenAsset(ec);
								}, DropdownMenuAction.AlwaysEnabled);
							}
						}
					}
					#endregion

					#region Add Region
					if(selection.Count > 0 && selection.Any(s => (s is UNodeView nodeView) && !nodeView.isBlock)) {
						evt.menu.AppendAction("Add Region", (e) => {
							graphEditor.SelectionAddRegion(clickedPos);
						}, DropdownMenuAction.AlwaysEnabled);
					}
					#endregion

					#region Add Breakpoint
					if(!GraphDebug.Breakpoint.HasBreakpoint(uNodeUtility.GetObjectID(node.GetUnityObject()), node.id)) {
						evt.menu.AppendAction("Add Breakpoint", (e) => {
							GraphDebug.Breakpoint.AddBreakpoint(uNodeUtility.GetObjectID(node.GetUnityObject()), node.id);
							MarkRepaint(node);
							uNodeGUIUtility.GUIChanged(node);
						}, DropdownMenuAction.AlwaysEnabled);
					}
					else {
						evt.menu.AppendAction("Remove Breakpoint", (e) => {
							GraphDebug.Breakpoint.RemoveBreakpoint(uNodeUtility.GetObjectID(node.GetUnityObject()), node.id);
							MarkRepaint(node);
							uNodeGUIUtility.GUIChanged(node);
						}, DropdownMenuAction.AlwaysEnabled);
					}
					#endregion

					#region Node commands
					evt.menu.AppendSeparator("");
					var commands = NodeEditorUtility.FindNodeCommands();
					if(commands != null && commands.Count > 0) {
						bool addSeparator = false;
						foreach(var c in commands) {
							c.graphEditor = graphEditor;
							c.mousePositionOnCanvas = clickedPos;
							if(c.IsValidNode(node)) {
								if(c.name == "") {
									evt.menu.AppendSeparator("");
								}
								else {
									evt.menu.AppendAction(c.name, (e) => {
										c.OnClick(node, position);
									}, DropdownMenuAction.AlwaysEnabled);
								}
								addSeparator = true;
							}
						}
						if(addSeparator) {
							evt.menu.AppendSeparator("");
						}
					}
					#endregion


					evt.menu.AppendSeparator("");
					if(graphEditor.canvasData.SupportPlaceFit) {
						if(nodeView.inputPorts.Any(p => p.connected && !p.IsProxy()) || nodeView.outputPorts.Any(p => p.connected && !p.IsProxy())) {
							//Place fit selected nodes
							evt.menu.AppendAction("Place fit nodes", (e) => {
								//nodeView.RegisterUndo();
								//var nodes = NodeEditorUtility.PlaceFit.PlaceFitNodes(nodeView.nodeObject);
								//foreach(var n in nodes) {
								//	if(nodeViewsPerNode.TryGetValue(n, out var view)) {
								//		view.SetPosition(n.position.position);
								//	}
								//}
								UIElementUtility.PlaceFitNodes(nodeView);
							}, DropdownMenuAction.AlwaysEnabled);
							//if(nodeView.outputPorts.Any(p => p.connected && p.orientation == Orientation.Vertical)) {
							//	evt.menu.AppendAction("Place fit flow nodes", (e) => {
							//		UIElementUtility.PlaceFitNodes(nodeView);
							//	}, DropdownMenuAction.AlwaysEnabled);
							//}
							//if(nodeView.inputPorts.Any(p => p.connected && p.orientation == Orientation.Horizontal && !p.IsProxy()) ||
							//	nodeView.outputPorts.Any(p => p.connected && p.orientation == Orientation.Horizontal && !p.IsProxy())) {
							//	evt.menu.AppendAction("Place fit value nodes", (e) => {
							//		UIElementUtility.PlaceFitNodes(nodeView);
							//	}, DropdownMenuAction.AlwaysEnabled);
							//}
						}
					}
					if(selection.Count > 0 && selection.Any(s => (s is UNodeView nodeView) && !nodeView.isBlock)) {

						if(graphEditor.canvasData.SupportMacro) {
							evt.menu.AppendAction("Selection to macro", (e) => {
								SelectionToMacro(clickedPos);
							}, DropdownMenuAction.AlwaysEnabled);
						}

						if(graphEditor.canvasData.SupportFunction &&
							graphEditor.graphData.IsInMainGraph &&
							graphEditor.graphData.graphData.CanAddFunction()) {
							evt.menu.AppendAction("Selection to function", (e) => {
								SelectionToFunction(clickedPos);
							}, DropdownMenuAction.AlwaysEnabled);
						}

#if UNODE_DEV
						if(selection.Count == 1) {
							evt.menu.AppendAction("Export to JSON", (e) => {
								var bytes = OdinSerializer.SerializationUtility.SerializeValue(selection[0], OdinSerializer.DataFormat.JSON, out _);
								var str = System.Text.Encoding.UTF8.GetString(bytes);
								if(selection[0] is UNodeView view) {
									bytes = OdinSerializer.SerializationUtility.SerializeValue(view.targetNode, OdinSerializer.DataFormat.JSON, out _);
									str += "\n" + System.Text.Encoding.UTF8.GetString(bytes);
								}
								Debug.Log(str);
								uNodeEditorUtility.CopyToClipboard(str);
							}, DropdownMenuAction.AlwaysEnabled);
						}
#endif
					}
					//TODO: fix me
					//{
					//	bool hasConnectedNode = false;
					//	if(node as StateNode) {
					//		StateNode eventNode = node as StateNode;
					//		TransitionEvent[] TE = eventNode.GetTransitions();
					//		foreach(TransitionEvent T in TE) {
					//			if(T.GetTargetNode() != null) {
					//				hasConnectedNode = true;
					//				break;
					//			}
					//		}
					//	}
					//	if(!hasConnectedNode) {
					//		AnalizerUtility.AnalizeObject(node, delegate (object o) {
					//			if(o is MemberData) {
					//				MemberData member = o as MemberData;
					//				if(member.targetType == MemberData.TargetType.FlowNode ||
					//					member.targetType == MemberData.TargetType.ValueNode) {
					//					if(member.isAssigned && member.instance is Node) {
					//						hasConnectedNode = true;
					//						return false;
					//					}
					//				}
					//			}
					//			return false;
					//		});
					//	}
					//	if(hasConnectedNode) {
					//		evt.menu.AppendSeparator("");
					//		evt.menu.AppendAction("Select Connected Node", (e) => {
					//			graph.SelectConnectedNode(node, false, (n) => {
					//				UNodeView view;
					//				if(nodeViewsPerNode.TryGetValue(n, out view)) {
					//					base.AddToSelection(view);
					//				}
					//			});
					//		}, DropdownMenuAction.AlwaysEnabled);
					//		evt.menu.AppendAction("Select All Connected Node", (e) => {
					//			graph.SelectConnectedNode(node, true, (n) => {
					//				UNodeView view;
					//				if(nodeViewsPerNode.TryGetValue(n, out view)) {
					//					base.AddToSelection(view);
					//				}
					//			});
					//		}, DropdownMenuAction.AlwaysEnabled);
					//	}
					//}
					evt.menu.AppendSeparator("");
					evt.menu.AppendAction("Copy", (e) => {
						CopySelectedNodes();
						//GraphUtility.CopyPaste.Copy(node.nodeObject);
					}, DropdownMenuAction.AlwaysEnabled);
					evt.menu.AppendAction("Remove", (e) => {
						uNodeEditorUtility.RegisterUndo(node.GetUnityObject(), "Remove");
						OnNodeRemoved(nodeView);
						node.nodeObject.Destroy();
						graphEditor.Refresh();
					}, DropdownMenuAction.AlwaysEnabled);

				}
			}
			#endregion

			#region Block
			//if(evt.target is BlockView) {
			//	BlockView blockView = evt.target as BlockView;
			//	if(blockView.data != null && blockView.data.block != null) {
			//		evt.menu.AppendAction("Edit", (e) => {
			//			FieldsEditorWindow window = FieldsEditorWindow.ShowWindow();
			//			window.titleContent = new GUIContent(blockView.data.block.GetType().Name);
			//			window.targetField = blockView.data.block;
			//			window.targetObject = blockView.ownerNode.targetNode;
			//		}, DropdownMenuAction.AlwaysEnabled);
			//	}
			//	evt.menu.AppendSeparator("");
			//	switch(blockView.owner.blockType) {
			//		case BlockType.Action:
			//			evt.menu.AppendAction("Insert new block above", (e) => {
			//				BlockUtility.ShowAddActionMenu(
			//					graph.topMousePos,
			//					(act) => {
			//						int index = blockView.owner.blocks.blocks.IndexOf(blockView.data);
			//						blockView.RegisterUndo("");
			//						blockView.owner.blocks.InsertBlock(index, act);
			//						blockView.ownerNode.MarkRepaint();
			//						uNodeGUIUtility.GUIChanged(blockView.ownerNode.targetNode);
			//					},
			//					MemberData.CreateFromValue(editorData.graph));
			//			}, DropdownMenuAction.AlwaysEnabled);
			//			evt.menu.AppendAction("Insert new block below", (e) => {
			//				BlockUtility.ShowAddActionMenu(
			//					graph.topMousePos,
			//					(act) => {
			//						int index = blockView.owner.blocks.blocks.IndexOf(blockView.data);
			//						blockView.RegisterUndo("");
			//						blockView.owner.blocks.InsertBlock(index + 1, act);
			//						blockView.ownerNode.MarkRepaint();
			//						uNodeGUIUtility.GUIChanged(blockView.ownerNode.targetNode);
			//					},
			//					MemberData.CreateFromValue(editorData.graph));
			//			}, DropdownMenuAction.AlwaysEnabled);
			//			break;
			//		case BlockType.Condition:
			//			evt.menu.AppendAction("Insert new block above", (e) => {
			//				BlockUtility.ShowAddEventMenu(
			//					graph.topMousePos,
			//					MemberData.CreateFromValue(editorData.graph),
			//					(act) => {
			//						int index = blockView.owner.blocks.blocks.IndexOf(blockView.data);
			//						blockView.RegisterUndo("");
			//						blockView.owner.blocks.InsertBlock(index, act);
			//						blockView.ownerNode.MarkRepaint();
			//						uNodeGUIUtility.GUIChanged(blockView.ownerNode.targetNode);
			//					});
			//			}, DropdownMenuAction.AlwaysEnabled);
			//			evt.menu.AppendAction("Insert new block below", (e) => {
			//				BlockUtility.ShowAddActionMenu(
			//				graph.topMousePos,
			//				(act) => {
			//					int index = blockView.owner.blocks.blocks.IndexOf(blockView.data);
			//					blockView.RegisterUndo("");
			//					blockView.owner.blocks.InsertBlock(index + 1, act);
			//					blockView.ownerNode.MarkRepaint();
			//					uNodeGUIUtility.GUIChanged(blockView.ownerNode.targetNode);
			//				},
			//				MemberData.CreateFromValue(editorData.graph),
			//				true);
			//			}, DropdownMenuAction.AlwaysEnabled);
			//			evt.menu.AppendSeparator("");
			//			evt.menu.AppendAction("Insert 'OR' block above", (e) => {
			//				int index = blockView.owner.blocks.blocks.IndexOf(blockView.data);
			//				blockView.RegisterUndo("");
			//				blockView.owner.blocks.InsertBlock(index, null, EventActionData.EventType.Or);
			//				blockView.ownerNode.MarkRepaint();
			//				uNodeGUIUtility.GUIChanged(blockView.ownerNode.targetNode);
			//			}, DropdownMenuAction.AlwaysEnabled);
			//			evt.menu.AppendAction("Insert 'OR' block below", (e) => {
			//				int index = blockView.owner.blocks.blocks.IndexOf(blockView.data);
			//				blockView.RegisterUndo("");
			//				blockView.owner.blocks.InsertBlock(index + 1, null, EventActionData.EventType.Or);
			//				blockView.ownerNode.MarkRepaint();
			//				uNodeGUIUtility.GUIChanged(blockView.ownerNode.targetNode);
			//			}, DropdownMenuAction.AlwaysEnabled);
			//			break;
			//		case BlockType.CoroutineAction:
			//			evt.menu.AppendAction("Insert new block above", (e) => {
			//				BlockUtility.ShowAddActionMenu(
			//				graph.topMousePos,
			//				(act) => {
			//					int index = blockView.owner.blocks.blocks.IndexOf(blockView.data);
			//					blockView.RegisterUndo("");
			//					blockView.owner.blocks.InsertBlock(index, act);
			//					blockView.ownerNode.MarkRepaint();
			//					uNodeGUIUtility.GUIChanged(blockView.ownerNode.targetNode);
			//				},
			//				MemberData.CreateFromValue(editorData.graph),
			//				true);
			//			}, DropdownMenuAction.AlwaysEnabled);
			//			evt.menu.AppendAction("Insert new block below", (e) => {
			//				BlockUtility.ShowAddActionMenu(
			//				graph.topMousePos,
			//				(act) => {
			//					int index = blockView.owner.blocks.blocks.IndexOf(blockView.data);
			//					blockView.RegisterUndo("");
			//					blockView.owner.blocks.InsertBlock(index + 1, act);
			//					blockView.ownerNode.MarkRepaint();
			//					uNodeGUIUtility.GUIChanged(blockView.ownerNode.targetNode);
			//				},
			//				MemberData.CreateFromValue(editorData.graph),
			//				true);
			//			}, DropdownMenuAction.AlwaysEnabled);
			//			break;
			//	}
			//	evt.menu.AppendSeparator("");
			//	MonoScript ms = uNodeEditorUtility.GetMonoScript(blockView.data.block);
			//	if(ms != null) {
			//		evt.menu.AppendAction("Find Script", (e) => {
			//			EditorGUIUtility.PingObject(ms);
			//		}, DropdownMenuAction.AlwaysEnabled);
			//		evt.menu.AppendAction("Edit Script", (e) => {
			//			AssetDatabase.OpenAsset(ms);
			//		}, DropdownMenuAction.AlwaysEnabled);
			//	}
			//	var es = uNodeEditorUtility.GetMonoScript(blockView);
			//	if(es != null) {
			//		evt.menu.AppendAction("Edit Editor Script", (e) => {
			//			AssetDatabase.OpenAsset(es);
			//		}, DropdownMenuAction.AlwaysEnabled);
			//	}
			//	evt.menu.AppendSeparator("");
			//	evt.menu.AppendAction("Duplicate", (e) => {
			//		blockView.RegisterUndo("Duplicate");
			//		int idx = blockView.owner.blocks.blocks.IndexOf(blockView.data);
			//		var data = SerializerUtility.Duplicate(blockView.data);
			//		blockView.owner.blocks.blocks.Insert(idx, data);
			//		blockView.ownerNode.MarkRepaint();
			//		uNodeGUIUtility.GUIChanged(blockView.ownerNode.targetNode);
			//	}, DropdownMenuAction.AlwaysEnabled);
			//	evt.menu.AppendAction("Remove", (e) => {
			//		OnNodeRemoved(blockView);
			//		blockView.owner.RemoveBlock(blockView);
			//		uNodeGUIUtility.GUIChanged(blockView.ownerNode.targetNode);
			//	}, DropdownMenuAction.AlwaysEnabled);
			//}
			#endregion

			#region Edge
			if(evt.target is EdgeView) {
				EdgeView edge = evt.target as EdgeView;
				if(edge is ConversionEdgeView conversionEdgeView) {
					var node = conversionEdgeView.node;
					if(conversionEdgeView.node != null) {
						evt.menu.AppendAction("Convert to node", (e) => {
							uNodeEditorUtility.RegisterUndo(graphData.owner, "Convert to node");
							NodeEditorUtility.AddNewNode<NodeConvert>(graphData, clickedPos, nodeConvert => {
								nodeConvert.type = node.type;
								nodeConvert.Register();
								nodeConvert.target.ConnectTo(node.input.GetTargetPort());
								nodeConvert.output.ConnectTo(node.output.GetConnectedPorts().First());
								node.nodeObject.Destroy();
							});
							graphEditor.Refresh();
						}, DropdownMenuAction.AlwaysEnabled);
					}
				}
				else {
					if(edge.isProxy == false) {
						evt.menu.AppendAction("Convert to proxy", (e) => {
							uNodeEditorUtility.RegisterUndo(graphData.owner, "Convert to proxy");
							edge.connection.isProxy = true;
							graphEditor.GUIChanged();
							edge.GetSenderPort()?.owner.MarkRepaint();
							edge.GetReceiverPort()?.owner.MarkRepaint();
							SyncPortsToOtherWindows(edge.GetSenderPort(), edge.GetReceiverPort());
						}, DropdownMenuAction.AlwaysEnabled);
					}
					evt.menu.AppendAction("Reroute", (e) => {
						uNodeEditorUtility.RegisterUndo(graphData.owner, "Reroute");

						NodeEditorUtility.AddNewNode(graphData, clickedPos, (NodeReroute n) => {
							if(edge.connection == null || !edge.connection.isValid) {
								return;
							}
							if(edge.isFlow) {
								n.kind = NodeReroute.RerouteKind.Flow;
								n.Register();
								n.enter.ConnectTo(edge.connection.Output);
								n.exit.ConnectTo(edge.connection.Input);
							}
							else {
								n.kind = NodeReroute.RerouteKind.Value;
								n.Register();
								n.input.ConnectTo(edge.connection.Output);
								n.output.ConnectTo(edge.connection.Input);
								if(edge.isProxy) {
									n.input.connections[0].isProxy = true;
								}
							}
						});
						graphEditor.Refresh();

					}, DropdownMenuAction.AlwaysEnabled);
				}
				evt.menu.AppendAction("Remove", (e) => {
					uNodeEditorUtility.RegisterUndo(graphData.owner, "Remove port");
					DeleteSelection(new List<ISelectable>() { edge });
				}, DropdownMenuAction.AlwaysEnabled);
			}
			#endregion

			#region Ports
			if(evt.target is PortView) {
				PortView port = evt.target as PortView;
				if(port.isValue) {//Value port
					if(port.direction == Direction.Input) {//Input port
						var p = port.GetPortValue<ValueInput>();
						if(p.UseDefaultValue) {
							var commands = NodeEditorUtility.FindPortCommands();
							if(commands != null && commands.Count > 0) {
								PortCommandData commandData = new PortCommandData() {
									port = p,
									portName = port.GetName(),
									portType = port.GetPortType(),
									portKind = PortKind.ValueInput,
								};
								foreach(var c in commands) {
									c.graph = graphEditor;
									c.mousePositionOnCanvas = clickedPos;
									c.filter = port.portData.GetFilter();
									if(c.IsValidPort(port.owner.targetNode, commandData)) {
										evt.menu.AppendAction(c.name, (e) => {
											c.OnClick(port.owner.targetNode, commandData, position);
											MarkRepaint(port.owner.targetNode);
											// c.graph.Refresh();
										}, DropdownMenuAction.AlwaysEnabled);
									}
								}
								evt.menu.AppendSeparator();
							}
						}
						if(port.IsProxy()) {
							evt.menu.AppendAction("Unproxy", (act) => {
								Undo.SetCurrentGroupName("Unproxy");
								port.owner.RegisterUndo();
								foreach(var edge in port.GetValidEdges()) {
									if(edge.connection.isValid) {
										edge.connection.isProxy = false;
									}
								}
								graphEditor.Refresh();
							}, DropdownMenuAction.AlwaysEnabled);
						}
						if(port.GetValidEdges().Any()) {
							evt.menu.AppendAction("Reroute", (act) => {
								Undo.SetCurrentGroupName("Reroute");
								port.owner.RegisterUndo();
								var con = port.GetPortValue().ValidConnections.FirstOrDefault() as ValueConnection;
								if(con == null) return;
								NodeEditorUtility.AddNewNode(graphData, clickedPos, (NodeReroute n) => {
									n.kind = NodeReroute.RerouteKind.Value;
									n.Register();
									n.input.ConnectTo(con.output);
									n.output.ConnectTo(con.input);
									if(port.IsProxy()) {
										n.input.connections[0].isProxy = true;
									}
								});
								port.owner.MarkRepaint();
								graphEditor.Refresh();
							}, DropdownMenuAction.AlwaysEnabled);
						}
						evt.menu.AppendAction("Reset", (e) => {
							Undo.SetCurrentGroupName("Reset");
							port.owner.RegisterUndo();
							if(p.IsOptional) {
								p.AssignToDefault(MemberData.None);
							}
							else {
								var portFilter = port.GetFilter();
								var type = portFilter.Types.FirstOrDefault() ?? port.GetPortType();
								MemberData val = null;
								if(portFilter.IsValidTypeForValueConstant(type)) {
									if(type != null && ReflectionUtils.CanCreateInstance(type) && !portFilter.SetMember) {
										val = MemberData.CreateValueFromType(type);
									}
									else if(type is RuntimeType) {
										val = MemberData.CreateFromValue(null, type);
									}
								}
								if(val == null) {
									val = MemberData.None;
								}
								p.AssignToDefault(val);
							}
							MarkRepaint(port.owner);
							foreach(var edge in port.GetValidEdges()) {
								if(edge.connection.isValid) {
									MarkRepaint(edge.connection.Output.node);
								}
							}
							SyncPortsToOtherWindows(port);
						}, DropdownMenuAction.AlwaysEnabled);
					}
					else {
						//Output port
						var commands = NodeEditorUtility.FindPortCommands();
						if(commands != null && commands.Count > 0) {
							PortCommandData commandData = new PortCommandData() {
								port = port.GetPortValue(),
								portType = port.portType,
								portName = port.GetName(),
								portKind = PortKind.ValueOutput,
							};
							foreach(var c in commands) {
								c.graph = graphEditor;
								c.mousePositionOnCanvas = clickedPos;
								c.filter = port.portData.GetFilter();
								if(c.IsValidPort(port.owner.targetNode, commandData)) {
									evt.menu.AppendAction(c.name, (e) => {
										c.OnClick(port.owner.targetNode, commandData, position);
										MarkRepaint(port.owner.targetNode);
										// c.graph.Refresh();
									}, DropdownMenuAction.AlwaysEnabled);
								}
							}
						}
						bool hasConnection = false;
						bool hasProxy = false;
						bool hasUnproxy = false;
						foreach(var edge in port.GetValidEdges()) {
							if(edge.connection != null && edge.connection.isValid) {
								hasConnection = true;
								if(edge.connection.isProxy) {
									hasProxy = true;
								}
								else {
									hasUnproxy = true;
								}
							}
						}
						if(hasConnection) {
							evt.menu.AppendSeparator("");
							if(hasProxy) {
								evt.menu.AppendAction("Unproxy All", (act) => {
									Undo.SetCurrentGroupName("Unproxy All");
									port.owner.RegisterUndo();
									foreach(var edge in port.GetValidEdges()) {
										if(edge.connection != null && edge.connection.isValid) {
											edge.connection.isProxy = false;
										}
									}
									graphEditor.Refresh();
								}, DropdownMenuAction.AlwaysEnabled);
							}
							if(hasUnproxy) {
								evt.menu.AppendAction("Proxy All", (e) => {
									Undo.SetCurrentGroupName("Proxy All");
									port.owner.RegisterUndo();
									foreach(var edge in port.GetValidEdges()) {
										if(edge.connection != null && edge.connection.isValid) {
											edge.connection.isProxy = true;
											MarkRepaint(edge.connection.Input.node);
										}
									}
									MarkRepaint(port.owner);
									SyncPortsToOtherWindows(port);
								}, DropdownMenuAction.AlwaysEnabled);
							}
							evt.menu.AppendAction("Disconnect All", (e) => {
								Undo.SetCurrentGroupName("Disconnect All");
								port.owner.RegisterUndo();
								foreach(var edge in port.GetValidEdges()) {
									if(edge.connection != null && edge.connection.isValid) {
										var input = edge.connection.Input as ValueInput;
										input.AssignToDefault(MemberData.None);
										MarkRepaint(input.node);
									}
								}
								MarkRepaint(port.owner);
								SyncPortsToOtherWindows(port);
							}, DropdownMenuAction.AlwaysEnabled);
						}
					}
				}
				else {//Flow port
					if(port.direction == Direction.Output) {
						var flowOutput = port.GetPortValue<FlowOutput>();
						if(flowOutput != null) {
							Node node = port.owner.targetNode as Node;
							if(node != null) {
								var commands = NodeEditorUtility.FindPortCommands();
								if(commands != null && commands.Count > 0) {
									PortCommandData commandData = new PortCommandData() {
										portName = port.GetName(),
										port = port.GetPortValue(),
										portKind = PortKind.FlowOutput,
									};
									foreach(var c in commands) {
										c.graph = graphEditor;
										c.mousePositionOnCanvas = clickedPos;
										if(c.IsValidPort(node, commandData)) {
											evt.menu.AppendAction(c.name, (e) => {
												c.OnClick(port.owner.targetNode, commandData, position);
												MarkRepaint(port.owner.targetNode);
												// c.graph.Refresh();
											}, DropdownMenuAction.AlwaysEnabled);
										}
									}
								}
							}
						}
						evt.menu.AppendSeparator();
						if(port.IsProxy()) {
							evt.menu.AppendAction("Unproxy", (act) => {
								port.owner.RegisterUndo("Unproxy");
								foreach(var edge in port.GetEdges()) {
									if(edge.isValid && edge.connection != null && edge.connection.isValid) {
										edge.connection.isProxy = false;
									}
								}
								graphEditor.Refresh();
							}, DropdownMenuAction.AlwaysEnabled);
						}
						evt.menu.AppendAction("Reset", (e) => {
							port.owner.RegisterUndo("Reset");
							port.ResetPortValue();
							foreach(var n in port.GetConnectedNodes()) {
								n?.MarkRepaint();
							}
							SyncPortsToOtherWindows(port);
						}, DropdownMenuAction.AlwaysEnabled);
					}
					else {
						//var commands = NodeEditorUtility.FindPortCommands();
						//if(commands != null && commands.Count > 0) {
						//	PortCommandData commandData = new PortCommandData() {
						//		portType = port.portType,
						//		portName = port.GetName(),
						//		getConnection = port.portData.GetConnection,
						//		portKind = PortKind.FlowInput,
						//	};
						//	foreach(var c in commands) {
						//		c.graph = NodeGraph.openedGraph;
						//		c.mousePositionOnCanvas = clickedPos;
						//		c.filter = port.portData.GetFilter();
						//		if(c.IsValidPort(port.owner.targetNode, commandData)) {
						//			evt.menu.AppendAction(c.name, (e) => {
						//				c.OnClick(port.owner.targetNode, commandData, position);
						//				MarkRepaint(port.owner.targetNode);
						//				// c.graph.Refresh();
						//			}, DropdownMenuAction.AlwaysEnabled);
						//		}
						//	}
						//}
						var edges = port.GetEdges();
						if(edges != null && edges.Count > 0 && edges.Any(e => e.enabledSelf)) {
							evt.menu.AppendAction("Disconnect all", (e) => {
								port.owner.RegisterUndo("Disconnect all");
								foreach(var edge in edges) {
									if(!edge.isValid)
										continue;
									var inPort = edge.input as PortView;
									var outPort = edge.output as PortView;
									if(inPort != null && outPort != null) {
										inPort.ResetPortValue();
										inPort.owner.MarkRepaint();
										outPort.owner.MarkRepaint();
									}
								}
								SyncPortsToOtherWindows(port);
							}, DropdownMenuAction.AlwaysEnabled);
						}
					}
				}
			}
			#endregion
		}

		void OnKeyDown(KeyDownEvent e) {
			if(e.keyCode == KeyCode.S) {
				// e.StopPropagation();
			}
			else if(e.altKey && e.keyCode == KeyCode.Space) {
				graphEditor.window.maximized = !graphEditor.window.maximized;
			}
		}

		//This will ensure after the node removed, the conencted nodes will be refreshed.
		void OnNodeRemoved(NodeView view) {
			if(view is UNodeView) {
				var node = view as UNodeView;
				try {
					node.OnNodeRemoved();
				}
				catch(Exception ex) {
					Debug.LogException(ex);
				}
				node.Dispose();

				foreach(var p in node.inputPorts) {
					if(p == null)
						continue;
					var connections = p.GetConnectedNodes();
					MarkRepaint(connections.ToArray());
					foreach(var edge in p.GetEdges()) {
						if(edge.isValid || edge.isGhostEdge) {
							edge.Disconnect();
						}
					}
				}
				foreach(var p in node.outputPorts) {
					if(p == null)
						continue;
					var connections = p.GetConnectedNodes();
					MarkRepaint(connections.ToArray());
					foreach(var edge in p.GetEdges()) {
						if(edge.isValid || edge.isGhostEdge) {
							edge.Disconnect();
						}
					}
				}
				if(node.ownerBlock != null) {
					(node.ownerBlock as UNodeView).MarkRepaint();
				}
				node.RemoveFromHierarchy();
				if(nodeViews.Contains(node)) {
					nodeViews.Remove(node);
				}
				nodeViewsPerNode.Remove(node.nodeObject);
			}
			//else if(view is BlockView) {
			//	var block = view as BlockView;
			//	block.ownerNode.MarkRepaint();
			//	foreach(var p in block.portViews) {
			//		if(p == null)
			//			continue;
			//		var connections = p.GetConnectedNodes();
			//		if(connections.Count > 0) {
			//			MarkRepaint(connections.ToArray());
			//		}
			//	}
			//}
		}

		void OnCreateNode(Vector2 screenMousePosition) {
			graphEditor.Repaint();
			Vector2 point = graphEditor.window.rootVisualElement.ChangeCoordinatesTo(
				contentViewContainer,
				screenMousePosition);

			INodeBlock blockView = nodeViews.Select(view => view as INodeBlock).FirstOrDefault(view => view != null && view.nodeView.GetPosition().Contains(point));
			if(blockView != null) {
				switch(blockView.blockType) {
					case BlockType.Action:
					case BlockType.CoroutineAction:
						graphEditor.ShowNodeMenu(screenMousePosition, onAddNode: node => {
							node.nodeObject.SetParent(blockView.blocks);
							uNodeGUIUtility.GUIChanged(blockView.nodeView.targetNode, UIChangeType.Important);
						}, nodeFilter: NodeFilter.FlowInput);
						break;
					case BlockType.Condition:
						graphEditor.ShowNodeMenu(screenMousePosition, new FilterAttribute(typeof(object)), onAddNode: node => {
							if(node is not MultipurposeNode && node.nodeObject.ReturnType() == typeof(bool)) {
								node.nodeObject.SetParent(blockView.blocks);
							}
							else {
								var nodeType = node.nodeObject.ReturnType();
								node.position = blockView.nodeView.GetPosition();
								node.nodeObject.position.x -= 200;

								GenericMenu menu = new GenericMenu();
								menu.AddItem(new GUIContent("Is Equal"), false, () => {
									NodeEditorUtility.AddNewNode<Nodes.ComparisonNode>(blockView.blocks, Vector2.zero, nod => {
										nod.inputType = nodeType;
										nod.inputA.ConnectTo(node.nodeObject.primaryValueOutput);
										nod.inputB.AssignToDefault(MemberData.CreateFromValue(null, nod.inputType));
									});
									uNodeGUIUtility.GUIChanged(blockView.nodeView.targetNode, UIChangeType.Important);
								});
								menu.AddItem(new GUIContent("Is Not Equal"), false, () => {
									NodeEditorUtility.AddNewNode<Nodes.ComparisonNode>(blockView.blocks, Vector2.zero, nod => {
										nod.inputType = nodeType;
										nod.operatorKind = ComparisonType.NotEqual;
										nod.inputA.ConnectTo(node.nodeObject.primaryValueOutput);
										nod.inputB.AssignToDefault(MemberData.CreateFromValue(null, nod.inputType));
									});
									uNodeGUIUtility.GUIChanged(blockView.nodeView.targetNode, UIChangeType.Important);
								});
								menu.AddSeparator("");
								if(nodeType.IsCastableTo(typeof(bool))) {
									menu.AddItem(new GUIContent("Is Value True"), false, () => {
										node.nodeObject.SetParent(blockView.blocks);
										uNodeGUIUtility.GUIChanged(blockView.nodeView.targetNode, UIChangeType.Important);
									});
								}
								menu.AddItem(new GUIContent("Is Type Equal"), false, () => {
									NodeEditorUtility.AddNewNode<Nodes.ISNode>(blockView.blocks, Vector2.zero, nod => {
										nod.target.ConnectTo(node.nodeObject.primaryValueOutput);
									});
									uNodeGUIUtility.GUIChanged(blockView.nodeView.targetNode, UIChangeType.Important);
								});
								menu.AddSeparator("");
								if(uNodeEditorUtility.IsNumericType(nodeType)) {
									menu.AddItem(new GUIContent("Is Greater Than"), false, () => {
										NodeEditorUtility.AddNewNode<Nodes.ComparisonNode>(blockView.blocks, Vector2.zero, nod => {
											nod.inputType = nodeType;
											nod.operatorKind = ComparisonType.GreaterThan;
											nod.inputA.ConnectTo(node.nodeObject.primaryValueOutput);
											nod.inputB.AssignToDefault(MemberData.CreateFromValue(null, nod.inputType));
										});
										uNodeGUIUtility.GUIChanged(blockView.nodeView.targetNode, UIChangeType.Important);
									});
									menu.AddItem(new GUIContent("Is Greater Than Or Equal"), false, () => {
										NodeEditorUtility.AddNewNode<Nodes.ComparisonNode>(blockView.blocks, Vector2.zero, nod => {
											nod.inputType = nodeType;
											nod.operatorKind = ComparisonType.GreaterThanOrEqual;
											nod.inputA.ConnectTo(node.nodeObject.primaryValueOutput);
											nod.inputB.AssignToDefault(MemberData.CreateFromValue(null, nod.inputType));
										});
										uNodeGUIUtility.GUIChanged(blockView.nodeView.targetNode, UIChangeType.Important);
									});
									menu.AddItem(new GUIContent("Is Less Than"), false, () => {
										NodeEditorUtility.AddNewNode<Nodes.ComparisonNode>(blockView.blocks, Vector2.zero, nod => {
											nod.inputType = nodeType;
											nod.operatorKind = ComparisonType.LessThan;
											nod.inputA.ConnectTo(node.nodeObject.primaryValueOutput);
											nod.inputB.AssignToDefault(MemberData.CreateFromValue(null, nod.inputType));
										});
										uNodeGUIUtility.GUIChanged(blockView.nodeView.targetNode, UIChangeType.Important);
									});
									menu.AddItem(new GUIContent("Is Less Than Or Equal"), false, () => {
										NodeEditorUtility.AddNewNode<Nodes.ComparisonNode>(blockView.blocks, Vector2.zero, nod => {
											nod.inputType = nodeType;
											nod.operatorKind = ComparisonType.LessThanOrEqual;
											nod.inputA.ConnectTo(node.nodeObject.primaryValueOutput);
											nod.inputB.AssignToDefault(MemberData.CreateFromValue(null, nod.inputType));
										});
										uNodeGUIUtility.GUIChanged(blockView.nodeView.targetNode, UIChangeType.Important);
									});
								}
								menu.ShowAsContext();
							}
							uNodeGUIUtility.GUIChanged(blockView.nodeView.targetNode, UIChangeType.Important);
						}, nodeFilter: NodeFilter.ValueInput);
						break;
				}
			}
			else {
				if(GraphManipulatorUtility.HandleCommand(graphEditor, nameof(GraphManipulator.Command.OpenItemSelector))) {
					return;
				}

				var nodeView = nodeViews.Where(view => !(view is RegionNodeView)).FirstOrDefault(view => view != null && view.GetPosition().Contains(point));
				if(nodeView == null && graphData.CanAddNode) {
					graphEditor.ShowNodeMenu(point);
				}
			}
		}

		public bool HandleShortcut(GraphShortcutType type) {
			var screenMousePosition = Event.current.mousePosition;
			screenMousePosition.y -= 20;
			graphEditor.mousePositionInScreen = screenMousePosition;

			Vector2 mousePosition = graphEditor.window.rootVisualElement.ChangeCoordinatesTo(
							contentViewContainer,
							screenMousePosition);

			if(type == GraphShortcutType.AddNode) {
				if(graphData.CanAddNode) {
					if(ContainsPoint(window.rootVisualElement.ChangeCoordinatesTo(this, screenMousePosition))) {
						OnCreateNode(screenMousePosition);
					}
				}
				return true;
			}
			else if(type == GraphShortcutType.AddNodeFromFavorites) {
				if(graphData.CanAddNode) {
					if(ContainsPoint(window.rootVisualElement.ChangeCoordinatesTo(this, screenMousePosition))) {
						graphEditor.ShowFavoriteMenu(mousePosition);
					}
				}
				return true;
			}
			else if(type == GraphShortcutType.OpenCommand) {
				if(graphData.CanAddNode) {
					if(GraphManipulatorUtility.HandleCommand(graphEditor, nameof(GraphManipulator.Command.OpenCommand))) {
						return true;
					}
					if(ContainsPoint(window.rootVisualElement.ChangeCoordinatesTo(this, screenMousePosition))) {
						AutoCompleteIntegration.OpenGraphCommand(graphEditor, mousePosition);
					}
				}
				return true;
			}
			else if(type == GraphShortcutType.FrameGraph) {
				FrameSelection();
				return true;
			}
			else if(type == GraphShortcutType.CopySelectedNodes) {
				CopySelectedNodes();
				return true;
			}
			else if(type == GraphShortcutType.CutSelectedNodes) {
				CutSelectedNodes();
				return true;
			}
			else if(type == GraphShortcutType.PasteNodesClean) {
				if(GraphManipulatorUtility.HandleCommand(graphEditor, nameof(GraphManipulator.Command.Paste))) {
					return true;
				}
				if(graphData.CanAddNode) {
					uNodeEditorUtility.RegisterUndo(graphData.owner, "Paste nodes");
					var clickedPos = GetMousePosition(graphEditor.mousePositionInScreen);
					var pastedNodes = graphEditor.PasteNode(clickedPos, true);
					ClearSelection();
					graphData.ClearSelection();
					graphData.AddToSelection(pastedNodes);
					graphEditor.SelectionChanged();
				}
				return true;
			}
			else if(type == GraphShortcutType.PasteNodesWithLink) {
				if(GraphManipulatorUtility.HandleCommand(graphEditor, nameof(GraphManipulator.Command.PasteWithLink))) {
					return true;
				}
				if(graphData.CanAddNode) {
					uNodeEditorUtility.RegisterUndo(graphData.owner, "Paste nodes");
					var clickedPos = GetMousePosition(graphEditor.mousePositionInScreen);
					var pastedNodes = graphEditor.PasteNode(clickedPos, false);
					ClearSelection();
					graphData.ClearSelection();
					graphData.AddToSelection(pastedNodes);
					graphEditor.SelectionChanged();
				}
				return true;
			}
			else if(type == GraphShortcutType.DuplicateNodes) {
				if(graphData.CanAddNode) {
					uNodeEditorUtility.RegisterUndo(graphData.owner, "Duplicate nodes");
					CopySelectedNodes();
					graphEditor.Repaint();
					var clickedPos = GetMousePosition(graphEditor.mousePositionInScreen);
					var pastedNodes = graphEditor.PasteNode(clickedPos);
					graphEditor.Refresh();
					ClearSelection();
					graphData.ClearSelection();
					graphData.AddToSelection(pastedNodes);
					graphEditor.SelectionChanged();
				}
				return true;
			}
			else if(type == GraphShortcutType.DeleteSelectedNodes) {
				DeleteSelectionCallback(AskUser.DontAskUser);
				return true;
			}
			else if(type == GraphShortcutType.SelectAllNodes) {
				ClearSelection();
				AddToSelection(nodeViews.Select(view => view as ISelectable));
				return true;
			}
			else if(type == GraphShortcutType.CreateRegion) {
				if(graphData.CanAddNode) {
					graphEditor.SelectionAddRegion(mousePosition);
				}
				return true;
			}
			else if(type == GraphShortcutType.PlaceFitNodes) {
				if(graphEditor.canvasData.SupportPlaceFit) {
					if(ContainsPoint(window.rootVisualElement.ChangeCoordinatesTo(this, screenMousePosition))) {
						if(graphData.selectedCount > 0) {
							foreach(var selected in graphData.selecteds) {
								if(selected is NodeObject nodeObject) {
									if(nodeViewsPerNode.TryGetValue(nodeObject, out var view)) {
										UIElementUtility.PlaceFitNodes(view);
									}
								}
							}
						}
						return true;
					}
				}

			}
			else if(type == GraphShortcutType.Rename) {
				if(graphData.selectedCount == 1) {
					var selected = graphData.selecteds.First();
					if(selected is NodeObject nodeObject) {
						ActionPopupWindow.Show(
							nodeObject.name,
							(ref object obj) => {
								object str = EditorGUILayout.TextField(obj as string);
								if(obj != str) {
									obj = str;
									uNodeEditorUtility.RegisterUndo(graphData.owner, "Rename node");
									nodeObject.name = obj as string;
									uNodeGUIUtility.GUIChanged(nodeObject, UIChangeType.Average);
								}
							}).ChangePosition(graphEditor.GetMenuPosition()).headerName = "Rename title";
					}
				}
			}
			return false;
		}

		private List<UNodeView> GetSelectedNodeViews() {
			var result = new List<UNodeView>();
			foreach(var selected in graphData.selecteds) {
				if(selected is NodeObject nodeObject && nodeViewsPerNode.TryGetValue(nodeObject, out var view) && view != null) {
					result.Add(view);
				}
			}
			return result;
		}

		/// <summary>
		/// Align selected nodes. Modes: 0 Left, 1 CenterHorizontal, 2 Right, 3 Top, 4 MiddleVertical, 5 Bottom.
		/// </summary>
		public void AlignSelectedNodes(int mode) {
			var views = GetSelectedNodeViews();
			if(views.Count < 2)
				return;
			uNodeEditorUtility.RegisterUndo(graphData.owner, "Align nodes");
			float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
			foreach(var v in views) {
				var r = v.GetPosition();
				minX = Mathf.Min(minX, r.x);
				maxX = Mathf.Max(maxX, r.x + r.width);
				minY = Mathf.Min(minY, r.y);
				maxY = Mathf.Max(maxY, r.y + r.height);
			}
			switch(mode) {
				case 0: // Left
					foreach(var v in views) {
						var r = v.GetPosition();
						r.x = minX;
						v.Teleport(r);
					}
					break;
				case 1: // Center Horizontal
					foreach(var v in views) {
						var r = v.GetPosition();
						r.x = (minX + maxX) / 2f - r.width / 2f;
						v.Teleport(r);
					}
					break;
				case 2: // Right
					foreach(var v in views) {
						var r = v.GetPosition();
						r.x = maxX - r.width;
						v.Teleport(r);
					}
					break;
				case 3: // Top
					foreach(var v in views) {
						var r = v.GetPosition();
						r.y = minY;
						v.Teleport(r);
					}
					break;
				case 4: // Middle Vertical
					foreach(var v in views) {
						var r = v.GetPosition();
						r.y = (minY + maxY) / 2f - r.height / 2f;
						v.Teleport(r);
					}
					break;
				case 5: // Bottom
					foreach(var v in views) {
						var r = v.GetPosition();
						r.y = maxY - r.height;
						v.Teleport(r);
					}
					break;
			}
			MarkRepaint();
			AutoHideGraphElement.MarkUpdateVisibility(this);
		}

		/// <summary>
		/// Distribute selected nodes evenly by center along X or Y.
		/// </summary>
		public void DistributeSelectedNodes(bool horizontal) {
			var views = GetSelectedNodeViews();
			if(views.Count < 3)
				return;
			uNodeEditorUtility.RegisterUndo(graphData.owner, "Distribute nodes");
			views.Sort((a, b) => {
				var ra = a.GetPosition();
				var rb = b.GetPosition();
				return horizontal ? ra.center.x.CompareTo(rb.center.x) : ra.center.y.CompareTo(rb.center.y);
			});
			var first = views[0].GetPosition();
			var last = views[views.Count - 1].GetPosition();
			float start = horizontal ? first.center.x : first.center.y;
			float end = horizontal ? last.center.x : last.center.y;
			float step = (end - start) / (views.Count - 1);
			for(int i = 1; i < views.Count - 1; i++) {
				var v = views[i];
				var r = v.GetPosition();
				if(horizontal) {
					r.x = start + step * i - r.width / 2f;
				}
				else {
					r.y = start + step * i - r.height / 2f;
				}
				v.Teleport(r);
			}
			MarkRepaint();
			AutoHideGraphElement.MarkUpdateVisibility(this);
		}

		public override Rect CalculateRectToFitAll(VisualElement container) {
			Rect rectToFit = container.layout;
			bool hasRect = false;
			void Include(Rect rect) {
				if(float.IsNaN(rect.x) || float.IsNaN(rect.y) || float.IsNaN(rect.width) || float.IsNaN(rect.height))
					return;
				if(float.IsInfinity(rect.x) || float.IsInfinity(rect.y) || float.IsInfinity(rect.width) || float.IsInfinity(rect.height))
					return;
				if(rect.width <= 0) rect.width = 200;
				if(rect.height <= 0) rect.height = 100;
				if(!hasRect) {
					rectToFit = rect;
					hasRect = true;
				}
				else {
					rectToFit = RectUtils.Encompass(rectToFit, rect);
				}
			}
			foreach(var node in nodeViews) {
				if(node == null || node.nodeObject == null)
					continue;
				Include(node.nodeObject.position);
			}
			foreach(var node in _deferredNodeObjects) {
				if(node == null || !node.IsValid)
					continue;
				Include(node.position);
			}
			return hasRect ? rectToFit : container.layout;
		}

		public Rect CalculateVisibleGraphRect() {
			Rect contentRect = contentViewContainer.layout;
			bool reachedFirstChild = false;
			nodeViews.ForEach((node) => {
				Rect nodeRect = node.ChangeCoordinatesTo(contentViewContainer, new Rect(0, 0, node.layout.width, node.layout.height));
				nodeRect.xMin -= 10;
				nodeRect.xMax += 10;
				nodeRect.yMin -= 20;
				nodeRect.yMax += 20;
				if(node.inputPorts.Count > 0) {
					float inputWidth = 0;
					foreach(var p in node.inputPorts) {
						if(p != null && p.isValue && !p.connected) {
							inputWidth = Mathf.Max(p.contentContainer.layout.width, inputWidth);
							break;
						}
					}
					nodeRect.xMin -= inputWidth;
				}
				if(!reachedFirstChild) {
					contentRect = nodeRect;
					reachedFirstChild = true;
				}
				else {
					contentRect = RectUtils.Encompass(contentRect, nodeRect);
				}
			});
			return contentRect;
		}
		#endregion
	}

	#region Classes
	public struct GraphDraggedData {
		public UGraphView graphView;
		public GraphEditorData graphData;
		public Vector2 mousePositionOnCanvas;
		public Vector2 mousePositionOnScreen;
	}

	class GridBackground : VisualElement {
		static readonly CustomStyleProperty<float> k_SpacingProperty = new CustomStyleProperty<float>("--spacing");
		static readonly CustomStyleProperty<int> k_ThickLinesProperty = new CustomStyleProperty<int>("--thick-lines");
		static readonly CustomStyleProperty<Color> k_LineColorProperty = new CustomStyleProperty<Color>("--line-color");
		static readonly CustomStyleProperty<Color> k_ThickLineColorProperty = new CustomStyleProperty<Color>("--thick-line-color");
		static readonly CustomStyleProperty<Color> k_DotColorProperty = new CustomStyleProperty<Color>("--dot-color");
		static readonly CustomStyleProperty<float> k_DotSizeProperty = new CustomStyleProperty<float>("--dot-size");

		const float DefaultSpacing = 20f;
		const int DefaultThickLines = 10;
		const float DefaultDotSize = 2f;
		const float FadeStartZoom = 0.15f;
		const float FadeEndZoom = 0.4f;
		// Lines fade out smoothly when their screen spacing shrinks from LineFadeEnd to MinLineSpacing.
		const float MinLineSpacing = 6f;
		const float LineFadeEnd = 16f;
		// Dots crossfade between two spacing levels; the fine level spacing stays in (FullDotSpacing / 2 .. FullDotSpacing].
		const float MinDotSpacing = 14f;
		const float FullDotSpacing = 20f;
		const float MinDotAlpha = 0.04f;
		// 12000 dots = 48000 vertices, still below the 16-bit index limit (65535).
		const int MaxDots = 12000;

		static Color DefaultLineColor => EditorGUIUtility.isProSkin
			? new Color(1f, 1f, 1f, 0.035f)
			: new Color(0f, 0f, 0f, 0.04f);

		static Color DefaultThickLineColor => EditorGUIUtility.isProSkin
			? new Color(1f, 1f, 1f, 0.06f)
			: new Color(0f, 0f, 0f, 0.07f);

		static Color DefaultDotColor => EditorGUIUtility.isProSkin
			? new Color(1f, 1f, 1f, 0.09f)
			: new Color(0f, 0f, 0f, 0.12f);

		/// <summary>
		/// Spacing between grid lines.
		/// </summary>
		public float Spacing { get; private set; } = DefaultSpacing;

		int ThickLines { get; set; } = DefaultThickLines;

		float DotSize { get; set; } = DefaultDotSize;

		Color m_LineColor = DefaultLineColor;
		Color LineColor => m_LineColor;

		Color m_ThickLineColor = DefaultThickLineColor;
		Color ThickLineColor => m_ThickLineColor;

		Color m_DotColor = DefaultDotColor;
		Color DotColor => m_DotColor;

		VisualElement m_Container;

		bool IsLineStyle => ClassListContains("grid-lines");

		/// <summary>
		/// Initializes a new instance of the <see cref="GridBackground"/> class.
		/// </summary>
		public GridBackground() {
			pickingMode = PickingMode.Ignore;

			this.StretchToParentSize();
			generateVisualContent += GenerateVisualContent;

			RegisterCallback<CustomStyleResolvedEvent>(OnCustomStyleResolved);
			RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
		}

		void OnGeometryChanged(GeometryChangedEvent e) {
			// Redraw when the canvas is resized so the grid always covers the full view and stays aligned.
			MarkDirtyRepaint();
		}

		void OnCustomStyleResolved(CustomStyleResolvedEvent e) {
			var elementCustomStyle = e.customStyle;
			if(elementCustomStyle.TryGetValue(k_SpacingProperty, out var spacingValue))
				Spacing = Mathf.Max(1f, spacingValue);

			if(elementCustomStyle.TryGetValue(k_ThickLinesProperty, out var thicklinesValue))
				ThickLines = Mathf.Max(1, thicklinesValue);

			if(elementCustomStyle.TryGetValue(k_ThickLineColorProperty, out var thicklineColorValue))
				m_ThickLineColor = thicklineColorValue;

			if(elementCustomStyle.TryGetValue(k_LineColorProperty, out var lineColorValue))
				m_LineColor = lineColorValue;

			if(elementCustomStyle.TryGetValue(k_DotColorProperty, out var dotColorValue))
				m_DotColor = dotColorValue;

			if(elementCustomStyle.TryGetValue(k_DotSizeProperty, out var dotSizeValue))
				DotSize = Mathf.Max(0.5f, dotSizeValue);
		}

		static Color WithAlpha(Color color, float alpha) {
			color.a *= alpha;
			return color;
		}

		static float SmoothStep01(float t) {
			t = Mathf.Clamp01(t);
			return t * t * (3f - 2f * t);
		}

		static void AddQuad(MeshWriteData mesh, ref ushort index, float xMin, float yMin, float xMax, float yMax, Color color) {
			float z = Vertex.nearZ;
			mesh.SetNextVertex(new Vertex { position = new Vector3(xMin, yMin, z), tint = color });
			mesh.SetNextVertex(new Vertex { position = new Vector3(xMax, yMin, z), tint = color });
			mesh.SetNextVertex(new Vertex { position = new Vector3(xMax, yMax, z), tint = color });
			mesh.SetNextVertex(new Vertex { position = new Vector3(xMin, yMax, z), tint = color });
			mesh.SetNextIndex(index);
			mesh.SetNextIndex((ushort)(index + 1));
			mesh.SetNextIndex((ushort)(index + 2));
			mesh.SetNextIndex(index);
			mesh.SetNextIndex((ushort)(index + 2));
			mesh.SetNextIndex((ushort)(index + 3));
			index += 4;
		}

		void DrawLines(MeshGenerationContext mgc, Rect clientRect, Vector3 origin, float stepX, float stepY, Color color, float pixelsPerPoint) {
			if(color.a <= 0.001f || stepX <= 0.0001f || stepY <= 0.0001f)
				return;

			float startX = origin.x - Mathf.Floor(origin.x / stepX) * stepX;
			float startY = origin.y - Mathf.Floor(origin.y / stepY) * stepY;
			int colCount = stepX >= MinLineSpacing && startX < clientRect.width
				? Mathf.FloorToInt((clientRect.width - startX) / stepX) + 1
				: 0;
			int rowCount = stepY >= MinLineSpacing && startY < clientRect.height
				? Mathf.FloorToInt((clientRect.height - startY) / stepY) + 1
				: 0;
			if(colCount == 0 && rowCount == 0)
				return;
			int quadCount = colCount + rowCount;
			if(quadCount * 4 > ushort.MaxValue)
				return;

			float lineWidth = 1f / pixelsPerPoint;
			var mesh = mgc.Allocate(quadCount * 4, quadCount * 6);
			ushort index = 0;
			for(int i = 0; i < colCount; i++) {
				// Snap each line to a device pixel column so it is crisp and does not flicker while panning.
				float px = Mathf.Round((startX + i * stepX) * pixelsPerPoint) / pixelsPerPoint;
				AddQuad(mesh, ref index, px, clientRect.yMin, px + lineWidth, clientRect.yMax, color);
			}
			for(int i = 0; i < rowCount; i++) {
				float py = Mathf.Round((startY + i * stepY) * pixelsPerPoint) / pixelsPerPoint;
				AddQuad(mesh, ref index, clientRect.xMin, py, clientRect.xMax, py + lineWidth, color);
			}
		}

		static int CountDotsAlong(float extent, float start, float step) {
			if(step <= 0.0001f || start >= extent)
				return 0;
			return Mathf.FloorToInt((extent - start) / step) + 1;
		}

		void DrawDots(MeshGenerationContext mgc, Rect clientRect, Vector3 origin, float stepX, float stepY, float fade, float pixelsPerPoint) {
			float minStep = Mathf.Min(stepX, stepY);
			if(minStep <= 0.0001f)
				return;

			// Pick a coarse spacing level so the fine level stays in (FullDotSpacing / 2 .. FullDotSpacing].
			float levelScale = 1f;
			float lodStep = minStep;
			while(lodStep <= FullDotSpacing * 0.5f) {
				lodStep *= 2f;
				levelScale *= 2f;
			}

			// Crossfade: the fine level fades in from MinDotSpacing to FullDotSpacing while the
			// coarse (double spacing) level fades out. At the level switch both levels match in spacing.
			float fineAlpha = SmoothStep01((lodStep - MinDotSpacing) / (FullDotSpacing - MinDotSpacing));
			float coarseAlpha = 1f - fineAlpha;

			// Coarsen further when the view is too large for the dot budget.
			while(true) {
				float dotStepX = stepX * levelScale;
				float dotStepY = stepY * levelScale;
				float startX = origin.x - Mathf.Floor(origin.x / dotStepX) * dotStepX;
				float startY = origin.y - Mathf.Floor(origin.y / dotStepY) * dotStepY;
				int fineCount = CountDotsAlong(clientRect.width, startX, dotStepX) * CountDotsAlong(clientRect.height, startY, dotStepY);
				int coarseCount = CountDotsAlong(clientRect.width, startX, dotStepX * 2f) * CountDotsAlong(clientRect.height, startY, dotStepY * 2f);
				int total = (fineAlpha >= MinDotAlpha ? fineCount : 0) + (coarseAlpha >= MinDotAlpha ? coarseCount : 0);
				if(total <= MaxDots)
					break;
				levelScale *= 2f;
				lodStep *= 2f;
				fineAlpha = SmoothStep01((lodStep - MinDotSpacing) / (FullDotSpacing - MinDotSpacing));
				coarseAlpha = 1f - fineAlpha;
			}

			float fineStepX = stepX * levelScale;
			float fineStepY = stepY * levelScale;
			if(fineAlpha >= MinDotAlpha) {
				DrawDotLevel(mgc, clientRect, origin, fineStepX, fineStepY, WithAlpha(DotColor, fade * fineAlpha), pixelsPerPoint);
			}
			if(coarseAlpha >= MinDotAlpha) {
				DrawDotLevel(mgc, clientRect, origin, fineStepX * 2f, fineStepY * 2f, WithAlpha(DotColor, fade * coarseAlpha), pixelsPerPoint);
			}
		}

		void DrawDotLevel(MeshGenerationContext mgc, Rect clientRect, Vector3 origin, float stepX, float stepY, Color color, float pixelsPerPoint) {
			if(color.a <= 0.001f)
				return;
			float startX = origin.x - Mathf.Floor(origin.x / stepX) * stepX;
			float startY = origin.y - Mathf.Floor(origin.y / stepY) * stepY;
			int colCount = CountDotsAlong(clientRect.width, startX, stepX);
			int rowCount = CountDotsAlong(clientRect.height, startY, stepY);
			int dotCount = colCount * rowCount;
			if(dotCount <= 0 || dotCount > MaxDots)
				return;

			// Dots are drawn in whole device pixels so they are crisp and keep a constant size at any zoom.
			int dotPixels = Mathf.Max(1, Mathf.RoundToInt(DotSize * pixelsPerPoint));
			float halfPixels = dotPixels * 0.5f;
			var mesh = mgc.Allocate(dotCount * 4, dotCount * 6);
			ushort index = 0;
			for(int ix = 0; ix < colCount; ix++) {
				float x = (startX + ix * stepX) * pixelsPerPoint;
				float leftDev = Mathf.Round(x - halfPixels);
				float xMin = leftDev / pixelsPerPoint;
				float xMax = (leftDev + dotPixels) / pixelsPerPoint;
				for(int iy = 0; iy < rowCount; iy++) {
					float y = (startY + iy * stepY) * pixelsPerPoint;
					float topDev = Mathf.Round(y - halfPixels);
					float yMin = topDev / pixelsPerPoint;
					float yMax = (topDev + dotPixels) / pixelsPerPoint;
					AddQuad(mesh, ref index, xMin, yMin, xMax, yMax, color);
				}
			}
		}

		void GenerateVisualContent(MeshGenerationContext mgc) {
			var target = parent;

			var graphView = target as GraphView;
			if(graphView == null) {
				throw new InvalidOperationException("GridBackground can only be added to a GraphView");
			}

			m_Container = graphView.contentViewContainer;
			// Use the element's own rect so the grid starts at the canvas origin and covers the full view.
			var clientRect = contentRect;
			if(clientRect.width <= 1f || clientRect.height <= 1f)
				return;

			var containerScale = m_Container.resolvedStyle.scale.value;
			var containerTranslation = m_Container.resolvedStyle.translate;
			var containerPosition = m_Container.layout;

			float zoom = Mathf.Max(Mathf.Abs(containerScale.x), 0.0001f);
			float pixelsPerPoint = EditorGUIUtility.pixelsPerPoint;
			if(pixelsPerPoint <= 0f)
				pixelsPerPoint = 1f;

			float fade = SmoothStep01((zoom - FadeStartZoom) / (FadeEndZoom - FadeStartZoom));
			if(fade <= 0.001f)
				return;

			var tx = Matrix4x4.TRS(containerTranslation, Quaternion.identity, Vector3.one);
			var origin = tx.MultiplyPoint(Vector3.zero);
			origin.x += containerPosition.x * containerScale.x;
			origin.y += containerPosition.y * containerScale.y;

			float stepX = Spacing * Mathf.Max(containerScale.x, 0.0001f);
			float stepY = Spacing * Mathf.Max(containerScale.y, 0.0001f);

			// Fade thin and major lines out smoothly as their screen spacing gets small.
			float lineFade = SmoothStep01((Mathf.Min(stepX, stepY) - MinLineSpacing) / (LineFadeEnd - MinLineSpacing));
			float thickStepX = stepX * ThickLines;
			float thickStepY = stepY * ThickLines;
			float thickLineFade = SmoothStep01((Mathf.Min(thickStepX, thickStepY) - MinLineSpacing) / (LineFadeEnd - MinLineSpacing));

			if(IsLineStyle) {
				DrawLines(mgc, clientRect, origin, stepX, stepY, WithAlpha(LineColor, fade * lineFade), pixelsPerPoint);
				DrawLines(mgc, clientRect, origin, thickStepX, thickStepY, WithAlpha(ThickLineColor, fade * thickLineFade), pixelsPerPoint);
			}
			else {
				DrawDots(mgc, clientRect, origin, stepX, stepY, fade, pixelsPerPoint);
				DrawLines(mgc, clientRect, origin, thickStepX, thickStepY, WithAlpha(ThickLineColor, fade * thickLineFade), pixelsPerPoint);
			}
		}
	}
	#endregion
}