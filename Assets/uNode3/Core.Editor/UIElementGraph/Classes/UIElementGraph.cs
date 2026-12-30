using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEditor.UIElements;

namespace MaxyGames.UNode.Editors {
	#region Classes
	/// <summary>
	/// A dragable manipulator that uses <see cref="DragAndDrop"/> to handle dragging.
	/// </summary>
	public class DraggableElementManipulator : MouseManipulator {
		public const string s_DragDataType = "DraggableElement";

		public string dragTitle;
		public Func<Dictionary<string, object>> getGenericData;
		public Func<UnityEngine.Object[]> getObjectReferences;
		public Action onStartDragging;
		public Action onStopDragging;

		enum DragState {
			AtRest,
			Ready,
			Dragging
		}

		private DragState m_DragState = DragState.AtRest;
		private IEventHandler m_DraggedElement;

		public DraggableElementManipulator() {
			activators.Add(new ManipulatorActivationFilter { button = MouseButton.LeftMouse });
		}

		void OnMouseDownEvent(MouseDownEvent e) {
			if(e.button == 0) {
				m_DragState = DragState.Ready;
				m_DraggedElement = e.currentTarget;
			}
		}

		void OnMouseMoveEvent(MouseMoveEvent e) {
			if(m_DragState == DragState.Ready && m_DraggedElement == e.currentTarget) {
				DragAndDrop.PrepareStartDrag();
				DragAndDrop.SetGenericData(s_DragDataType, this);
				var datas = getGenericData?.Invoke();
				if(datas != null) {
					foreach(var (type, data) in datas) {
						DragAndDrop.SetGenericData(type, data);
					}
				}
				var references = getObjectReferences?.Invoke();
				if(references != null) {
					DragAndDrop.objectReferences = references;
				}
				DragAndDrop.StartDrag(dragTitle ?? "Drag uNode");
				m_DragState = DragState.Dragging;
				onStartDragging?.Invoke();
				target.ReleaseMouse();
			}
		}

		void OnMouseUpEvent(MouseUpEvent e) {
			if(m_DragState == DragState.Ready && e.button == 0) {
				m_DraggedElement = null;
				m_DragState = DragState.AtRest;
				onStopDragging?.Invoke();
				target.ReleaseMouse();
			}
		}

		protected override void RegisterCallbacksOnTarget() {
			target.RegisterCallback<MouseDownEvent>(OnMouseDownEvent, TrickleDown.TrickleDown);
			target.RegisterCallback<MouseMoveEvent>(OnMouseMoveEvent);
			target.RegisterCallback<MouseUpEvent>(OnMouseUpEvent);
		}

		protected override void UnregisterCallbacksFromTarget() {
			target.UnregisterCallback<MouseDownEvent>(OnMouseDownEvent, TrickleDown.TrickleDown);
			target.UnregisterCallback<MouseMoveEvent>(OnMouseMoveEvent);
			target.UnregisterCallback<MouseUpEvent>(OnMouseUpEvent);
		}
	}

	/// <summary>
	/// Generic dropable element manipulator that receive drag and drop events
	/// </summary>
	public class DropableElementManipulator : Manipulator {
		public Action<DragPerformEvent> onDragPerform;
		public Action<DragUpdatedEvent> onDragUpdate;
		public Action<DragEnterEvent> onDragEnter;
		public Action<DragLeaveEvent> onDragLeave;
		public Action<DragExitedEvent> onDragExited;

		private void OnDragPerformEvent(DragPerformEvent evt) {
			if(onDragPerform != null) {
				onDragPerform(evt);
				evt.StopImmediatePropagation();
			}
		}

		private void OnDragUpdatedEvent(DragUpdatedEvent evt) {
			if(onDragUpdate != null) {
				onDragUpdate(evt);
				evt.StopImmediatePropagation();
			}
		}

		private void OnDragEnterEvent(DragEnterEvent evt) {
			if(onDragEnter != null) {
				onDragEnter(evt);
				evt.StopImmediatePropagation();
			}
		}

		private void OnDragLeaveEvent(DragLeaveEvent evt) {
			if(onDragLeave != null) {
				onDragLeave(evt);
				evt.StopImmediatePropagation();
			}
		}

		private void OnDragExitedEvent(DragExitedEvent evt) {
			if(onDragExited != null) {
				onDragExited(evt);
				evt.StopImmediatePropagation();
			}
		}

		protected override void RegisterCallbacksOnTarget() {
			target.RegisterCallback<DragUpdatedEvent>(OnDragUpdatedEvent);
			target.RegisterCallback<DragPerformEvent>(OnDragPerformEvent);
			target.RegisterCallback<DragLeaveEvent>(OnDragLeaveEvent);
			target.RegisterCallback<DragEnterEvent>(OnDragEnterEvent);
			target.RegisterCallback<DragExitedEvent>(OnDragExitedEvent);
		}

		protected override void UnregisterCallbacksFromTarget() {
			target.UnregisterCallback<DragUpdatedEvent>(OnDragUpdatedEvent);
			target.UnregisterCallback<DragPerformEvent>(OnDragPerformEvent);
			target.UnregisterCallback<DragLeaveEvent>(OnDragLeaveEvent);
			target.UnregisterCallback<DragEnterEvent>(OnDragEnterEvent);
			target.UnregisterCallback<DragExitedEvent>(OnDragExitedEvent);
		}
	}

	/// <summary>
	/// A clickable element that can have icon, label, click event, and context menu.
	/// </summary>
	public class ClickableElement : VisualElement {
		public Clickable clickable { get; set; }

		public Action<EventBase> onClick;
		public Label label;
		public Image icon;
		private Image breadcrumb;
		public DropdownMenu menu;

		public ClickableElement() {
			Init("");
		}

		public ClickableElement(Action onClick) {
			this.onClick = _ => onClick?.Invoke();
			Init("");
		}

		public ClickableElement(Action<EventBase> onClick) {
			this.onClick = onClick;
			Init("");
		}

		public ClickableElement(string text) {
			Init(text);
		}

		public ClickableElement(string text, Action onClick) {
			this.onClick = _ => onClick?.Invoke();
			Init(text);
		}

		public ClickableElement(string text, Action<EventBase> onClick) {
			this.onClick = onClick;
			Init(text);
		}

		protected void Init(string text) {
			clickable = new Clickable((evt) => {
				if(onClick != null) {
					onClick(evt);
				}
				this.ShowMenu(menu);
			});
			this.AddManipulator(clickable);
			style.flexDirection = FlexDirection.Row;

			label = new Label(text);
			label.pickingMode = PickingMode.Ignore;
			Add(label);
		}

		public void ShowIcon(Texture icon) {
			if(this.icon == null) {
				this.icon = new Image() {
					name = "icon"
				};
				this.icon.pickingMode = PickingMode.Ignore;
				Insert(0, this.icon);
			}
			if(icon != null)
				this.icon.image = icon;
		}

		public void EnableBreadcrumb(bool enable) {
			if(breadcrumb == null) {
				breadcrumb = new Image() {
					name = "breadcrumb"
				};
				Add(breadcrumb);
			}
			if(enable) {
				breadcrumb.ShowElement();
			}
			else {
				breadcrumb.HideElement();
			}
		}
	}

	class SquareResizer : MouseManipulator {
		private Vector2 m_Start;
		protected bool m_Active;
		private VisualElement m_Panel;
		private Action<VisualElement> onChanged;
		private Action<VisualElement, Vector2> onDragged;

		public SquareResizer(VisualElement panel, Action<VisualElement, Vector2> onDragged, Action<VisualElement> onChanged = null) {
			m_Panel = panel;
			this.onChanged = onChanged;
			this.onDragged = onDragged;
			activators.Add(new ManipulatorActivationFilter { button = MouseButton.LeftMouse });
			m_Active = false;
		}

		protected override void RegisterCallbacksOnTarget() {
			target.RegisterCallback<MouseDownEvent>(OnMouseDown);
			target.RegisterCallback<MouseMoveEvent>(OnMouseMove);
			target.RegisterCallback<MouseUpEvent>(OnMouseUp);
		}

		protected override void UnregisterCallbacksFromTarget() {
			target.UnregisterCallback<MouseDownEvent>(OnMouseDown);
			target.UnregisterCallback<MouseMoveEvent>(OnMouseMove);
			target.UnregisterCallback<MouseUpEvent>(OnMouseUp);
		}

		protected void OnMouseDown(MouseDownEvent e) {
			if(m_Active) {
				e.StopImmediatePropagation();
				return;
			}

			if(CanStartManipulation(e)) {
				m_Start = e.localMousePosition;

				m_Active = true;
				target.CaptureMouse();
				e.StopPropagation();
			}
		}

		protected void OnMouseMove(MouseMoveEvent e) {
			if(!m_Active || !target.HasMouseCapture())
				return;

			Vector2 diff = e.localMousePosition - m_Start;

			onDragged?.Invoke(m_Panel, diff);
			e.StopPropagation();
		}

		protected void OnMouseUp(MouseUpEvent e) {
			if(!m_Active || !target.HasMouseCapture() || !CanStopManipulation(e))
				return;

			m_Active = false;
			target.ReleaseMouse();
			e.StopPropagation();

			onChanged?.Invoke(m_Panel);
		}
	}

	#endregion

	public class UIElementGraph : GraphEditor {
		public UGraphView graphView;
		[NonSerialized]
		public VisualElement graphContentView, graphRootView;
		[NonSerialized]
		public VisualElement toolbarView;
		[NonSerialized]
		public VisualElement rootContainer;
		[NonSerialized]
		public VisualElement rootContent;
		[NonSerialized]
		public VisualElement graphPanelView;
		[NonSerialized]
		public VisualElement inspectorPanel;
		[NonSerialized]
		public VisualElement tabbarContainer;
		private readonly Dictionary<uNodeEditor.TabData, ClickableElement> _tabElementCache = new Dictionary<uNodeEditor.TabData, ClickableElement>();
		[NonSerialized]
		public Toolbar statusContainerView;
		[NonSerialized]
		private NodeHelpCard nodeHelpCard;
		private bool nodeHelpDirty;
		private double lastNodeHelpRefresh;

		private GraphPanel graphPanel;

		private ToolbarMenu zoomStatus;
		private ToolbarToggle minimapStatus;
		private ToolbarButton leftVisibilityBtn;
		private ToolbarButton errorStatus;
		private Label errorLabel;
		private Image errorImage;
		private ToolbarButton debugButton;
		private ToolbarButton saveButton;
		private ToolbarButton frameButton;
		private ToolbarButton previewButton;
		private ToolbarButton compileButton;
		private ToolbarButton selectButton;
		private ToolbarButton refreshButton;
		private ToolbarToggle inspectorButton;
		[SerializeField]
		private float m_tabbarScroll;

		public static bool richText {
			get {
				var theme = UIElementUtility.Theme;
				return theme != null ? theme.textSettings.useRichText : true;
			}
		}

		private bool hasInitialize;

		public override void OnEnable() {
			InitToolbar();
			InitializeRootView();
			InitializeGraph();
			uNodeEditor.onChanged -= OnEditorChangedForNodeHelp;
			uNodeEditor.onChanged += OnEditorChangedForNodeHelp;
			nodeHelpDirty = true;
			base.OnEnable();
		}

		private string GetDebugName() {
			if(graphData.RootOwner is IScriptGraph scriptGraph) {
				var data = scriptGraph?.ScriptData;
				if(data != null) {
					if(data.debug == false) {
						return "C# Debug: Disable";
					}
				}
			}
			else if(graphData.graph is not IReflectionGraph && graphData.graph is ITypeWithScriptData scriptData) {
				var data = scriptData.ScriptData;
				if(data.debug == false || data.compileToScript == false) {
					return "C# Debug: Disable";
				}
			}

			string names = "None";

			if(!GraphDebug.useDebug) {
				names = "Disable";
			}
			else if(debugTarget != null) {
				if(debugTarget is UnityEngine.Object) {
					if(debugTarget == graphData.graph && graphData.graph is IInstancedGraph instanced) {
						if(instanced.OriginalGraph == graphData.graph) {
							names = "self";
						}
						else {
							names = "@" + graphData.graph.GetGraphName();
						}
					}
					else if(graphData.debugAnyScript) {
						names = "Auto: " + uNodeUtility.GetObjectName(debugTarget);
					}
					else {
						names = uNodeUtility.GetObjectName(debugTarget);
					}
				}
				else if(debugTarget is Type) {
					if(graphData.debugAnyScript) {
						names = "Auto: Static";
					}
					else {
						names = "Static: " + (debugTarget as Type).PrettyName();
					}
				}
				else if(graphData.debugAnyScript) {
					names = "Auto";
				}
				else {
					names = uNodeUtility.GetObjectName(debugTarget);
				}
			}
			else if(graphData.debugAnyScript) {
				if(graphData.graph is IInstancedGraph instanced) {
					if(instanced.OriginalGraph == graphData.graph) {
						names = "self";
					}
					else {
						names = "@" + graphData.graph.GetGraphName();
					}
					//if(runtime.runtimeBehaviour == null && Application.isPlaying) {
					//	debugObject = runtime;
					//}
				}
				else {
					names = "Auto";
				}
			}
			//if(graphData.graph is not IInstancedGraph) {
			//	names = "@" + graphData.graph.GetGraphName();
			//}
			return "Debug: " + names;
		}

		private void InitToolbar() {
			if(toolbarView != null && toolbarView.parent != null) {
				return;
			}
			var toolbar = new Toolbar() {
				name = "toolbar",
			};
			if(uNodePreference.editorTheme.visual == EditorThemeVisualMode.Dark) {
				toolbar.AddStyleSheet("uNodeStyles/NativeDarkThemeStyle");
			}
			else {
				toolbar.AddStyleSheet("uNodeStyles/NativeLightThemeStyle");
			}
			toolbar.AddStyleSheet("uNodeStyles/NativeGraphStyle");
			toolbarView = toolbar;
			window.rootVisualElement.Add(toolbar);
			leftVisibilityBtn = new ToolbarButton(() => {
				uNodeEditor.SavedData.leftVisibility = !uNodeEditor.SavedData.leftVisibility;
				uNodeEditor.SaveOptions();
				UpdateSidePanelButton();
				UpdateGraphPanelPosition();
			}) {
				tooltip = "Show or hide sidebar",
			};
			toolbar.Add(leftVisibilityBtn);

			UpdateSidePanelButton();

			#region Debug
			debugButton = new ToolbarButton() {
				text = GetDebugName(),
				clickable = new Clickable(evt => {
					if(evt is MouseUpEvent || evt is PointerUpEvent) {
						GenericMenu menu = new GenericMenu();
						menu.AddDisabledItem(new GUIContent("Script Debugger"), false);
						menu.AddSeparator("");
						if(graphData.graph is IScriptGraphType scriptGraph) {
							var data = scriptGraph.ScriptTypeData?.scriptGraph?.ScriptData;
							if(data != null) {
								menu.AddItem(new GUIContent("Debug Mode " + (data.debug ? " (Enabled) " : " (Disabled) ")), data.debug, delegate () {
									data.debug = !data.debug;
								});
								if(data.debug) {
									menu.AddItem(new GUIContent("Debug Value" + (data.debugValueNode ? " (Enabled) " : " (Disabled) ")), data.debugValueNode, delegate () {
										data.debugValueNode = !data.debugValueNode;
									});
								}
							}
						}
						else if(graphData.graph is IGraphWithScriptData graph) {
							menu.AddItem(new GUIContent("Debug Mode " + (graph.ScriptData.debug ? " (Enabled) " : " (Disabled) ")), graph.ScriptData.debug, delegate () {
								graph.ScriptData.debug = !graph.ScriptData.debug;
							});
							if(graph.ScriptData.debug) {
								menu.AddItem(new GUIContent("Debug Value" + (graph.ScriptData.debugValueNode ? " (Enabled) " : " (Disabled) ")), graph.ScriptData.debugValueNode, delegate () {
									graph.ScriptData.debugValueNode = !graph.ScriptData.debugValueNode;
								});
							}
						}
						menu.AddSeparator("");
						menu.AddDisabledItem(new GUIContent("Debug References"), false);
						menu.AddSeparator("");
						menu.AddItem(new GUIContent("None"), false, delegate () {
							debugTarget = null;
							graphData.debugSelf = false;
							graphData.debugAnyScript = false;
							GraphDebug.useDebug = true;
						});
						menu.AddItem(new GUIContent("Disable"), GraphDebug.useDebug == false, delegate () {
							GraphDebug.useDebug = !GraphDebug.useDebug;
						});
						menu.AddItem(new GUIContent("Auto"), graphData.debugAnyScript, delegate () {
							debugTarget = null;
							graphData.debugAnyScript = true;
							GraphDebug.useDebug = true;
						});
						//if(graphData.graph is IInstancedGraph instanced && instanced.OriginalGraph == graphData.graph) {
						//	menu.AddItem(new GUIContent("Self"), false, delegate () {
						//		debugTarget = null;
						//		GraphDebug.useDebug = true;
						//		if(graphData.graph is IInstancedGraph instancedGraph && instancedGraph.OriginalGraph != null) {
						//			uNodeEditor.Open(instancedGraph.OriginalGraph);
						//		}
						//	});
						//}
						if(graphData.graph != null) {
							if(Application.isPlaying) {
								HashSet<object> instances = new HashSet<object>(32);
								Action staticAction = null;
								void FindInstance(System.Runtime.CompilerServices.ConditionalWeakTable<object, GraphDebug.DebugData> debugMap) {
									foreach(var pair in debugMap) {
										if(instances.Count > 250)
											break;
										var debugObject = pair.Key;
										if(debugObject != null && debugObject != graphData.graph) {
											if(debugObject is Type) {
												//Static Debugging
												var type = debugObject as Type;
												if(type.FullName == graphData.graph.GetReflectionTypeName()) {
													staticAction += () => {
														menu.AddItem(new GUIContent("Static: " + type.PrettyName()), debugTarget == debugObject, delegate (object reference) {
															KeyValuePair<object, GraphDebug.DebugData> objPair = (KeyValuePair<object, GraphDebug.DebugData>)reference;
															debugTarget = objPair.Key;
															GraphDebug.useDebug = true;
														}, pair);
													};
												}
												continue;
											}
											if(debugObject is UnityEngine.Object && (debugObject as UnityEngine.Object) == null)
												continue;
											if(debugObject is IInstancedGraph) {
												if(uNodeUtility.IsCastableGraph((debugObject as IInstancedGraph).OriginalGraph, graphData.graph) == false)
													continue;
											}
											else if(debugObject.GetType().FullName != graphData.graph.GetReflectionTypeName()) {
												continue;
											}
											string niceName = uNodeUtility.GetObjectName(pair.Key);
											if(instances.Add(pair.Key)) {
												var id = instances.Count.ToString();
												if(pair.Key is not UnityEngine.Object) {
													id = GraphDebug.GetDebugID(pair.Key);
												}
												menu.AddItem(new GUIContent("Instances/" + id + "-" + niceName), debugTarget == debugObject, delegate (object reference) {
													var weakRef = reference as WeakReference;
													if(weakRef.IsAlive) {
														UnityEngine.Object o = weakRef.Target as UnityEngine.Object;
														if(o != null) {
															EditorGUIUtility.PingObject(o);
														}
														debugTarget = weakRef.Target;
														GraphDebug.useDebug = true;
													}
												}, new WeakReference(pair.Key));
											}
										}
									}
								}
								if(GraphDebug.debugData.ContainsKey(graphData.graph.GetGraphID())) {
									FindInstance(GraphDebug.debugData[graphData.graph.GetGraphID()]);
								}

								if(graphData.graph is IReflectionType) {
									var db = uNodeDatabase.instance;
									foreach(var (id, map) in GraphDebug.debugData) {
										var other = db.graphDatabases.FirstOrDefault(data => data.fileUniqueID == id)?.asset;
										if(other != null) {
											IGraph inherited = other;
											while(true) {
												inherited = RuntimeGraphUtility.GetInheritedGraph(inherited);
												if(inherited == null)
													break;
												if(inherited == graphData.graph) {
													FindInstance(map);
													break;
												}
											}
										}
									}
								}
								if(staticAction != null) {
									staticAction();
								}
							}

#if UNITY_6000_4_OR_NEWER
							var objs = GameObject.FindObjectsByType<MonoBehaviour>();
#else
							var objs = GameObject.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None);
#endif
							int counts = 0;
							foreach(var obj in objs) {
								if(counts > 250)
									break;
								if(obj == null)
									continue;
								if(obj is IInstancedGraph instancedGraph) {
									if(uNodeUtility.IsCastableGraph(instancedGraph.OriginalGraph, graphData.graph)) {
										menu.AddItem(new GUIContent("Scene/" + counts + "-" + obj.gameObject.name), debugTarget == obj as object, () => {
											if(obj != null) {
												EditorGUIUtility.PingObject(obj);
											}
											debugTarget = obj;
											GraphDebug.useDebug = true;
											//uNodeEditor.Open(instancedGraph.OriginalGraph);
										});
										counts++;
										continue;
									}
								}
								if(graphData.graph is IScriptGraphType scrptGraph) {
									if(scrptGraph.TypeName == obj.GetType().FullName) {
										string niceName = uNodeUtility.GetObjectName(obj);
										var id = ++counts;
										menu.AddItem(new GUIContent("Scene/" + id + "-" + niceName), debugTarget == obj as object, delegate (object reference) {
											var weakRef = reference as WeakReference;
											if(weakRef.IsAlive) {
												UnityEngine.Object o = weakRef.Target as UnityEngine.Object;
												if(o != null) {
													EditorGUIUtility.PingObject(o);
												}
												debugTarget = weakRef.Target;
												GraphDebug.useDebug = true;
											}
										}, new WeakReference(obj));
									}
								}
							}
						}
						menu.ShowAsContext();
					}
				})
			};
			toolbar.Add(debugButton);
#endregion

			frameButton = new ToolbarButton(() => {
				FrameGraph();
			}) {
				text = "Frame Graph",
				tooltip = "Frame the graph\nHotkey: F",
			};
			toolbar.Add(frameButton);

			saveButton = new ToolbarButton(() => {
				if(tabData.owner is ScriptableObject) {
					GraphEditorUtility.SaveGraph(tabData.owner);
				}
				GraphEditorUtility.SaveAllGraph();
			}) {
				text = "Save",
				tooltip = "Write all unsaved graph assets to disk.",
			};
			toolbar.Add(saveButton);

			toolbar.Add(new ToolbarSpacer() { flex = true });

			previewButton = new ToolbarButton() {
				text = "Preview",
				tooltip = "Preview C# Script\nHotkey: F9",
				clickable = new Clickable(() => {
					window?.PreviewSource();
				})
			};
			toolbar.Add(previewButton);

			compileButton = new ToolbarButton() {
				text = "Compile",
				tooltip = "Generate C# Script\nHotkey: F10 ( compile current graph )",
				clickable = new Clickable(Compile)
			};
			toolbar.Add(compileButton);

			selectButton = new ToolbarButton(() => {
				if(tabData.owner != null) {
					EditorGUIUtility.PingObject(tabData.owner);
				}
			}) {
				text = "Select",
				tooltip = "Select graph asset",
			};
			toolbar.Add(selectButton);

			refreshButton = new ToolbarButton(() => {
				window?.Refresh(true);
				window?.graphEditor.Validate();
			}) {
				text = "Refresh",
				tooltip = "Refresh the graph.\nHotkey: F5",
			};
			toolbar.Add(refreshButton);

			inspectorButton = new ToolbarToggle() {
				text = "Inspector",
				tooltip = "View to edit selected node, variable, function, etc",
			};
			inspectorButton.SetValueWithoutNotify(uNodeEditor.SavedData.rightVisibility);
			inspectorButton.RegisterValueChangedCallback(evt => {
				uNodeEditor.SavedData.rightVisibility = evt.newValue;
			});
			toolbar.Add(inspectorButton);

			var moreToolBtn = new ToolbarButton() {
				text = "☰",
				clickable = new Clickable(evt => {
					if(evt is MouseUpEvent || evt is PointerUpEvent) {
						GenericMenu menu = new GenericMenu();
						menu.AddItem(new GUIContent("Preference Editor"), false, () => {
							ActionWindow.Show(() => {
								uNodePreference.PreferencesGUI();
							});
						});
						menu.AddItem(new GUIContent("Node Display/Normal"), uNodePreference.preferenceData.displayKind == DisplayKind.Normal, () => {
							uNodePreference.preferenceData.displayKind = DisplayKind.Normal;
							uNodePreference.SavePreference();
							uNodeGUIUtility.GUIChangedMajor(null);
						});
						menu.AddItem(new GUIContent("Node Display/Partial"), uNodePreference.preferenceData.displayKind == DisplayKind.Partial, () => {
							uNodePreference.preferenceData.displayKind = DisplayKind.Partial;
							uNodePreference.SavePreference();
							uNodeGUIUtility.GUIChangedMajor(null);
						});
						menu.AddItem(new GUIContent("Node Display/Full"), uNodePreference.preferenceData.displayKind == DisplayKind.Full, () => {
							uNodePreference.preferenceData.displayKind = DisplayKind.Full;
							uNodePreference.SavePreference();
							uNodeGUIUtility.GUIChangedMajor(null);
						});
						menu.AddSeparator("");
						//menu.AddItem(new GUIContent("Graph Explorer"), false, () => {
						//	ExplorerWindow.ShowWindow();
						//});
						menu.AddItem(new GUIContent("Graph Inspector"), false, () => {
							GraphInspectorWindow.ShowWindow();
						});
						menu.AddItem(new GUIContent("Global Search"), false, () => {
							uNodeEditorUtility.ShowGlobalSearch();
						});
						menu.AddItem(new GUIContent("Graph Hierarchy"), false, () => {
							uNodeEditorUtility.ShowGraphHierarchy();
						});
						menu.AddItem(new GUIContent("Node Browser"), false, () => {
							uNodeEditorUtility.ShowNodeBrowser();
						});
						menu.AddItem(new GUIContent("Bookmarks"), false, () => {
							uNodeEditorUtility.ShowBookmark();
						});
						menu.AddItem(new GUIContent("Node Creator Wizard"), false, () => {
							NodeCreatorWindow.ShowWindow();
						});
#if UNODE_PRO
						menu.AddItem(new GUIContent("Live C# Preview"), false, () => {
							uNodeEditorUtility.ProBinding.CallbackShowCSharpPreview?.Invoke();
						});
#endif
						menu.AddSeparator("");
						menu.AddItem(new GUIContent("Graph Panel/Left Side"), uNodeEditor.SavedData.graphPanelPosition == PanelPosition.Left, () => {
							uNodeEditor.SavedData.graphPanelPosition = PanelPosition.Left;
							uNodeEditor.SaveOptions();
							UpdateGraphPanelPosition();
						});
						menu.AddItem(new GUIContent("Graph Panel/Right Side"), uNodeEditor.SavedData.graphPanelPosition == PanelPosition.Right, () => {
							uNodeEditor.SavedData.graphPanelPosition = PanelPosition.Right;
							uNodeEditor.SaveOptions();
							UpdateGraphPanelPosition();
						});
						menu.AddSeparator("");
						menu.AddItem(new GUIContent("Refresh All Graphs"), false, () => {
							uNodeEditor.ClearCache();
						});
						menu.AddItem(new GUIContent("Check All Graph Errors"), false, () => {
							GraphEditorUtility.ErrorChecker.CheckGraphErrors();
						});
						menu.AddItem(new GUIContent("Check Missing Types"), false, () => {
							AssetMissingTypeFixer.Open();
						});
						menu.AddItem(new GUIContent("Change All C# Type to Graph Type"), false, () => {
							//Update the database first
							GraphEditorUtility.UpdateDatabase();

							if(EditorUtility.DisplayDialog("", "This action will change all c# reference type to graph type, please backup your project before doing it.\nAre you sure you want to continue?", "Yes", "Cancel") == false) {
								return;
							}
							//Find all graphs
							var graphAssets = GraphEditorUtility.FindAllGraphIncludingNestedGraphs().ToArray();
							//Create backup before processing
							GraphEditorUtility.CreateBackup(graphAssets.Where(obj => AssetDatabase.IsMainAsset(obj)).Select(obj => AssetDatabase.GetAssetPath(obj)));

							HashSet<(Type type, UGraphElement element)> changedTypes = new();
							int totalChanged = 0;

							static Type GetRuntimeTypeFromNative(Type type) {
								if(type == null || type is RuntimeType) {
									return null;
								}
								if(type.IsArray) {
									var elementType = GetRuntimeTypeFromNative(type.GetElementType());
									if(elementType != null) {
										int rank = type.GetArrayRank();
										if(rank == 1) {
											return elementType.MakeArrayType();
										}
										else {
											return elementType.MakeArrayType(rank);
										}
									}
									return null;
								}
								if(type.IsGenericType) {
									bool valid = false;
									var genericTypes = type.GetGenericArguments();
									for(int i = 0; i < genericTypes.Length; i++) {
										var gtype = GetRuntimeTypeFromNative(genericTypes[i]);
										if(gtype != null) {
											valid = true;
											genericTypes[i] = gtype;
										}
									}
									if(valid) {
										return ReflectionUtils.MakeGenericType(type.GetGenericTypeDefinition(), genericTypes);
									}
									return null;
								}
								var runtimeType = ReflectionUtils.GetRuntimeType(type);
								if(runtimeType != null && string.IsNullOrEmpty(runtimeType.Name) == false) {
									return runtimeType;
								}
								return null;
							}

							Debug.Log("Searcing c# type to changed on " + graphAssets.Length + " graph assets");
							foreach(var asset in graphAssets) {
								//Debug.Log("Searcing on graph: " + asset, asset);

								bool changed = false;
								UGraphElement uElement = null;
								GraphEditorUtility.Analizer.AnalizeObject(asset, val => {
									if(val is UGraphElement) {
										uElement = val as UGraphElement;
									}
									if(val is SerializedType serializedType) {
										if(serializedType.type != null && serializedType.type is not RuntimeType) {
											var runtimeType = GetRuntimeTypeFromNative(serializedType.nativeType);
											if(runtimeType != null) {
												if(changed == false) {
													//Make sure to register undo before any action
													uNodeEditorUtility.RegisterUndo(uElement.graphContainer, "change c# type to graph type");
													changed = true;
												}
												serializedType.type = runtimeType;
												changedTypes.Add((runtimeType, uElement));
												return true;
											}
										}
									}
									else if(val is MemberData member) {
										if(member.IsTargetingReflection || member.IsTargetingType) {
											var startType = member.startType;
											if(startType != null && startType is not RuntimeType) {
												var runtimeType = GetRuntimeTypeFromNative(startType);

												if(runtimeType != null) {
													if(changed == false) {
														//Make sure to register undo before any action
														uNodeEditorUtility.RegisterUndo(uElement.graphContainer, "change c# type to graph type");
														changed = true;
													}

													var members = member.GetMembers(false);
													if(members != null && members.Length > 0) {
														for(int i = 0; i < members.Length; i++) {
															members[i] = ReflectionUtils.GetRuntimeMember(members[i]) ?? members[i];
														}
														member.CopyFrom(MemberData.CreateFromMembers(members));
													}
													var instance = member.serializedInstance;
													if(instance != null)
														member.serializedInstance.value = instance.serializedValue;

													member.startType = runtimeType;
													changedTypes.Add((runtimeType, uElement));
													return true;
												}
											}
										}
									}
									return false;
								});
								if(changed) {
									uNodeEditorUtility.MarkDirty(asset);
									Debug.Log("Found: " + changedTypes.Count + " c# type to changed on asset: " + asset, asset);
									foreach(var (type, element) in changedTypes) {
										Debug.Log("Native Type found: " + type + " in element: " + element + "\n" + GraphException.GetMessage(element));
									}
									totalChanged += changedTypes.Count;
									changedTypes.Clear();
								}
							}
							Debug.Log("Total c# type changed to graph type: " + totalChanged);
							if(totalChanged > 0) {
								uNodeEditor.ClearCache();
							}
						});
						menu.AddSeparator("");
						menu.AddItem(new GUIContent("Show All Breakpoints"), false, () => {
							GraphEditorUtility.ShowNodeUsages(node => {
								return GraphDebug.Breakpoint.HasBreakpoint(node);
							});
						});
						menu.AddItem(new GUIContent("Remove All Breakpoints"), false, () => {
							GraphDebug.Breakpoint.ClearBreakpoints();
						});
						menu.AddSeparator("");
						menu.AddItem(new GUIContent("Find Script Graph (Debug Enabled)"), false, () => {
							GraphEditorUtility.ShowGraphUsages(obj => {
								if(obj is IScriptGraph graph) {
									var data = graph.ScriptData;
									if(data != null) {
										return data.debug;
									}
								}
								return false;
							});
						});
						menu.ShowAsContext();
					}
				}),
			};
			toolbar.Add(moreToolBtn);
			UIElementUtility.ForceDarkToolbarStyleSheet(toolbar);
		}

		public override void OnDisable() {
			uNodeEditor.onChanged -= OnEditorChangedForNodeHelp;
			nodeHelpCard = null;
			graphPanel?.RemoveFromHierarchy();
			graphPanel = null;
			toolbarView?.RemoveFromHierarchy();
			toolbarView = null;
			tabbarContainer?.RemoveFromHierarchy();
			tabbarContainer = null;
			graphView?.RemoveFromHierarchy();
			graphView = null;
			mainTabView?.RemoveFromHierarchy();
			mainTabView = null;
			statusContainerView?.RemoveFromHierarchy();
			statusContainerView = null;
			graphContentView?.RemoveFromHierarchy();
			graphContentView = null;
			rootContainer?.RemoveFromHierarchy();
			rootContainer = null;
			OnNoTarget();
		}

		public override void OnNoTarget() {
			HideNodeHelpCard(true);
			if(graphContentView != null) {
				graphContentView.RemoveFromHierarchy();
				graphContentView = null;
			}
			statusContainerView?.RemoveFromHierarchy();
		}

		bool _isTabbarMarkedReload;
		public void MarkReloadTabbar() {
			if(!_isTabbarMarkedReload) {
				_isTabbarMarkedReload = true;
				uNodeThreadUtility.Queue(() => {
					_isTabbarMarkedReload = false;
					ReloadTabbar();
				});
			}
		}

		private void InitTabbar(VisualElement container) {
			if(_tabElementCache.Count > 0) {
				var activeTabs = new HashSet<uNodeEditor.TabData>(window.tabDatas);
				var stale = _tabElementCache.Keys.Where(k => !activeTabs.Contains(k)).ToArray();
				for(int i = 0; i < stale.Length; i++) {
					_tabElementCache.Remove(stale[i]);
				}
			}
			#region Main/Selection Tab
			if(window.mainTab != null && window.mainTab == window.selectedTab && !window.mainTab.selectedGraphData.IsValidGraph) {
				window.mainTab.owner = null;
				window.mainTab.graph = null;
				window.mainTab.selectedGraphData = new GraphEditorData();
			}
			var tabMainElement = new ClickableElement("Main") {
				name = "tab-element",
				onClick = (_) => {
					window.ChangeEditorTab(null);
				},
			};
			tabMainElement.ShowIcon(uNodeEditorUtility.GetTypeIcon(typeof(TypeIcons.GraphIcon)));
			tabMainElement.AddManipulator(new ContextualMenuManipulator((evt) => {
				evt.menu.AppendAction("Close All But This", (act) => {
					window.tabDatas.Clear();
					window.ChangeEditorTab(null);
					ReloadTabbar();
				}, DropdownMenuAction.AlwaysEnabled);
				evt.menu.AppendSeparator("");
				evt.menu.AppendAction("Find Object", (act) => {
					EditorGUIUtility.PingObject(window.mainTab.owner);
					ReloadTabbar();
				}, (act) => window.mainTab.owner != null ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
				evt.menu.AppendAction("Select Object", (act) => {
					EditorGUIUtility.PingObject(window.mainTab.owner);
#if UNITY_6000_4_OR_NEWER
					Selection.entityIds = new [] { window.mainTab.owner.GetEntityId() };
#else
					Selection.instanceIDs = new int[] { window.mainTab.owner.GetInstanceID() };
#endif
					ReloadTabbar();
				}, (act) => window.mainTab.owner != null ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
			}));
			if(window.selectedTab == window.mainTab) {
				tabMainElement.AddToClassList("tab-selected");
			}
			container.Add(tabMainElement);
			#endregion

			for(int i = 0; i < window.tabDatas.Count; i++) {
				var tabData = window.tabDatas[i];
				try {
					if(tabData == null) {
						window.tabDatas.RemoveAt(i);
						i--;
						continue;
					}
					else if(tabData.owner == null) {
						if(!object.ReferenceEquals(tabData.owner, null) &&
#if UNITY_6000_4_OR_NEWER
							EditorUtility.EntityIdToObject(tabData.owner.GetEntityId()) is UnityEngine.Object unityObject &&
#else
							EditorUtility.InstanceIDToObject(tabData.owner.GetInstanceID()) is UnityEngine.Object unityObject &&
#endif
							unityObject is IGraph graph) {

							var newTabData = new uNodeEditor.TabData(unityObject);

							var graphData = new GraphEditorData(unityObject);
							newTabData.graphDatas.Add(graphData);
							newTabData.selectedGraphData = graphData;
							if(tabData.selectedGraphData?.currentCanvas is UGraphElement oldCanvas && graph.GraphData.GetElementByID(oldCanvas.id) is UGraphElement newCanvas) {
								graphData.currentCanvas = newCanvas;
								graphData.position = tabData.selectedGraphData.position;
								graphData.zoomScale = tabData.selectedGraphData.zoomScale;
							}

							if(window.selectedTab == tabData) {
								tabData = newTabData;
								window.tabDatas[i] = tabData;
								window.Refresh(true);
							}
							else {
								tabData = newTabData;
								window.tabDatas[i] = tabData;
							}
						}
						else {
							window.tabDatas.RemoveAt(i);
							i--;
							continue;
						}
					}
					else {
						tabData.RemoveIncorrectDatas();
					}
				}
				catch(Exception ex) {
					Debug.LogException(ex);
					//window.tabDatas.RemoveAt(i);
					//i--;
					continue;
				}
				if(_tabElementCache.TryGetValue(tabData, out var cachedTabElement) && cachedTabElement != null) {
					cachedTabElement.RemoveFromHierarchy();
					var cachedLabel = tabData.locked ? ("[L] " + tabData.displayName) : tabData.displayName;
					cachedTabElement.label.text = cachedLabel;
					cachedTabElement.ShowIcon(uNodeEditorUtility.GetTypeIcon(tabData.owner));
					cachedTabElement.EnableInClassList("tab-selected", window.selectedTab == tabData);
					container.Add(cachedTabElement);
					continue;
				}
				var tabLabel = tabData.locked ? ("[L] " + tabData.displayName) : tabData.displayName;
				var tabElement = new ClickableElement(tabLabel) {
					name = "tab-element",
					onClick = (_) => {
						window.ChangeEditorTab(tabData);
					},
				};
				_tabElementCache[tabData] = tabElement;
				tabElement.RemoveManipulator(tabElement.clickable);
				tabElement.ShowIcon(uNodeEditorUtility.GetTypeIcon(tabData.owner));

				tabElement.AddManipulator(new DraggableElementManipulator() {
					dragTitle = "Drag Tab: " + tabData.displayName,
					getGenericData = () => {
						return new Dictionary<string, object>() {
							{ TabDragKEY, tabData }
						};
					},
					getObjectReferences = () => {
						return new[] { tabData.owner };
					}
				});
				tabElement.AddManipulator(tabElement.clickable);
				tabElement.AddManipulator(new DropableElementManipulator() {
					onDragUpdate = (evt) => {
						if(evt.currentTarget == tabElement) {
							var tab = DragAndDrop.GetGenericData(TabDragKEY) as uNodeEditor.TabData;
							if(tab != null) {
								DragAndDrop.visualMode = DragAndDropVisualMode.Generic;
							}
						}
					},
					onDragLeave = (evt) => {
						var tab = DragAndDrop.GetGenericData(TabDragKEY) as uNodeEditor.TabData;
						if(tab != null) {
							DragAndDrop.visualMode = DragAndDropVisualMode.Rejected;
						}
					},
					onDragPerform = (evt) => {
						var tab = DragAndDrop.GetGenericData(TabDragKEY) as uNodeEditor.TabData;
						if(tab == null || tab == tabData)
							return;
						//Find the window that currently owns the dragged tab.
						uNodeEditor sourceWindow = null;
						foreach(var w in uNodeEditor.openWindows) {
							if(w != null && w.tabDatas.Contains(tab)) { sourceWindow = w; break; }
						}
						if(sourceWindow != null && sourceWindow != window) {
							//Cross-window move.
							uNodeEditor.MoveTab(tab, sourceWindow, window);
						}
						else {
							//Reorder within the same window.
							var tabIndex = window.tabDatas.IndexOf(tab);
							var currentIndex = window.tabDatas.IndexOf(tabData);
							if(tabIndex >= 0 && currentIndex >= 0) {
								var selectedTab = window.selectedTab;
								window.tabDatas[tabIndex] = tabData;
								window.tabDatas[currentIndex] = tab;
								window.selectedTab = selectedTab;
								window.SaveEditorData();
								ReloadTabbar();
							}
						}
						DragAndDrop.AcceptDrag();
					},
				});
				tabElement.AddManipulator(new ContextualMenuManipulator((evt) => {
					evt.menu.AppendAction("Close", (act) => {
						var oldData = window.selectedTab;
						window.tabDatas.Remove(tabData);
						if(oldData == tabData || !window.tabDatas.Contains(oldData)) {
							window.selectedTab = null;
							window.ChangeEditorTab(null);
						}
						else {
							window.selectedTab = oldData;
						}
						window.SaveEditorData();
						ReloadTabbar();
					}, DropdownMenuAction.AlwaysEnabled);
					evt.menu.AppendAction("Close All", (act) => {
						window.tabDatas.Clear();
						window.SaveEditorData();
						window.ChangeEditorTab(null);
						ReloadTabbar();
					}, DropdownMenuAction.AlwaysEnabled);
					evt.menu.AppendAction("Close Others", (act) => {
						var current = tabData;
						window.tabDatas.Clear();
						window.tabDatas.Add(current);
						window.SaveEditorData();
						window.ChangeEditorTab(current);
						ReloadTabbar();
					}, DropdownMenuAction.AlwaysEnabled);
					evt.menu.AppendAction("Close to the Left", (act) => {
						int index = window.tabDatas.IndexOf(tabData);
						if(index > 0) {
							var selected = window.selectedTab;
							index--;
							while(index >= 0) {
								window.tabDatas.RemoveAt(index);
								index--;
							}
							if(selected == null || !window.tabDatas.Contains(selected)) {
								window.selectedTab = null;
								window.ChangeEditorTab(tabData);
							}
							else {
								window.selectedTab = selected;
							}
						}
						window.SaveEditorData();
						ReloadTabbar();
					}, DropdownMenuAction.AlwaysEnabled);
					evt.menu.AppendAction("Close to the Right", (act) => {
						int index = window.tabDatas.IndexOf(tabData);
						if(index >= 0) {
							var selected = window.selectedTab;
							index++;
							while(window.tabDatas.Count > index) {
								window.tabDatas.RemoveAt(index);
							}
							if(selected == null || !window.tabDatas.Contains(selected)) {
								window.selectedTab = null;
								window.ChangeEditorTab(tabData);
							}
							else {
								window.selectedTab = selected;
							}
						}
						window.SaveEditorData();
						ReloadTabbar();
					}, DropdownMenuAction.AlwaysEnabled);
					evt.menu.AppendSeparator("");
					evt.menu.AppendAction("Find Object", (act) => {
						EditorGUIUtility.PingObject(tabData.owner);
						ReloadTabbar();
					}, DropdownMenuAction.AlwaysEnabled);
					evt.menu.AppendAction("Select Object", (act) => {
						EditorGUIUtility.PingObject(tabData.owner);
#if UNITY_6000_4_OR_NEWER
						Selection.entityIds = new [] { tabData.owner.GetEntityId() };
#else
						Selection.instanceIDs = new int[] { tabData.owner.GetInstanceID() };
#endif
						ReloadTabbar();
					}, DropdownMenuAction.AlwaysEnabled);
					evt.menu.AppendSeparator("");
					evt.menu.AppendAction("Open in New Window", (act) => {
						if(tabData.owner != null) {
							uNodeEditor.OpenInNewWindow(tabData.owner);
						}
					}, DropdownMenuAction.AlwaysEnabled);
					evt.menu.AppendAction(tabData.locked ? "Unlock Tab" : "Lock Tab", (act) => {
						tabData.locked = !tabData.locked;
						window.SaveEditorData();
						ReloadTabbar();
					}, DropdownMenuAction.AlwaysEnabled);
					evt.menu.AppendAction("Move to New Window", (act) => {
						MoveTabToNewWindow(tabData);
					}, DropdownMenuAction.AlwaysEnabled);
				}));
				if(window.selectedTab == tabData) {
					tabElement.AddToClassList("tab-selected");
				}
				container.Add(tabElement);
			}

			#region Plus Tab
			{
				var plusElement = new ClickableElement("+") {
					name = "tab-element",
				};
				{
					plusElement.menu = new DropdownMenu();
					plusElement.menu.AppendAction("Open...", (act) => {
						uNodeEditor.OpenFilePanel(false, window);
						ReloadTabbar();
					});
					plusElement.menu.AppendAction("Open in New Window...", (act) => {
						uNodeEditor.OpenFilePanel(true);
						ReloadTabbar();
					});

					#region Recent Files
					List<UnityEngine.Object> lastOpenedObjects = uNodeEditor.FindLastOpenedGraphs();
					for(int i = 0; i < lastOpenedObjects.Count; i++) {
						var obj = lastOpenedObjects[i];
						if(obj is IGraph) {
							var root = obj as IGraph;
							plusElement.menu.AppendAction("Open Recent/" + root.GetGraphName(), (act) => {
								uNodeEditor.Open(root);
							});
						}
					}
					if(lastOpenedObjects.Count > 0) {
						plusElement.menu.AppendSeparator("Open Recent/");
						plusElement.menu.AppendAction("Open Recent/Clear Recent", (act) => {
							uNodeEditor.ClearLastOpenedGraphs();
						});
					}
					#endregion

					plusElement.menu.AppendSeparator("");
					plusElement.menu.AppendAction("Create New Graph...", (act) => {
						GraphCreatorWindow.ShowWindow();
					});
				}
				container.Add(plusElement);
			}
			#endregion
		}

		private void MoveTabToNewWindow(uNodeEditor.TabData tabData) {
			var oldWindow = window;
			if(oldWindow == null || tabData == null)
				return;
			var newWindow = uNodeEditor.ShowNewWindow();
			if(newWindow == null)
				return;
			oldWindow.tabDatas.Remove(tabData);
			newWindow.tabDatas.Add(tabData);
			var nextTab = oldWindow.selectedTab;
			if(nextTab == tabData || nextTab == oldWindow.mainTab) {
				nextTab = null;
			}
			oldWindow.ChangeEditorTab(nextTab);
			newWindow.ChangeEditorTab(tabData);
			oldWindow.SaveEditorData();
			newWindow.SaveEditorData();
			ReloadTabbar();
		}

		private void ReloadTabbar() {
			if(tabbarContainer != null) {
				tabbarContainer.RemoveFromHierarchy();
			}
			tabbarContainer = new VisualElement() {
				name = "tabbar-container"
			};
			tabbarContainer.AddStyleSheet("uNodeStyles/Tabbar");
			tabbarContainer.AddStyleSheet(UIElementUtility.Theme.tabbarStyle);

			#region Tabbar
			{
				var tabbar = new VisualElement() {
					name = "tabbar"
				};
				tabbarContainer.Add(tabbar);

				var scroll = new ScrollView(ScrollViewMode.Horizontal);
				scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
				tabbar.Add(scroll);
				scroll.horizontalScroller.highValue = float.MaxValue;
				scroll.scrollOffset = new(m_tabbarScroll, 0);
				scroll.horizontalScroller.valueChanged += (value) => {
					m_tabbarScroll = value;
				};
				InitTabbar(scroll);
			}
			#endregion

			ReloadPathbar();

			rootContent.Add(tabbarContainer);
			tabbarContainer.SendToBack();
		}

		private UnityEngine.Object _pathbarOwner;
		private IGraph _pathbarGraph;
		private UGraphElement _pathbarRoot;
		private UGraphElement _pathbarGroup;
		private int _pathbarVersion;
		private VisualElement _pathbarElement;

		private void ReloadPathbar() {
			if(graphData.graph == null) {
				_pathbarElement = null;
				return;
			}
			var currentRoot = graphData.selectedRoot;
			var currentGroup = graphData.selectedGroup;
			var graphVersion = graphData.graphData?.version ?? 0;
			if(_pathbarElement != null &&
				ReferenceEquals(_pathbarOwner, graphData.owner) &&
				ReferenceEquals(_pathbarGraph, graphData.graph) &&
				ReferenceEquals(_pathbarRoot, currentRoot) &&
				ReferenceEquals(_pathbarGroup, currentGroup) &&
				_pathbarVersion == graphVersion) {
				_pathbarElement.RemoveFromHierarchy();
				tabbarContainer.Add(_pathbarElement);
				return;
			}
			_pathbarOwner = graphData.owner;
			_pathbarGraph = graphData.graph;
			_pathbarRoot = currentRoot;
			_pathbarGroup = currentGroup;
			_pathbarVersion = graphVersion;
			var pathbar = new VisualElement() {
				name = "pathbar"
			};
			_pathbarElement = pathbar;
			if(graphData.graph != null) {
				var graph = new ClickableElement(graphData.graph.GetGraphName()) {
					name = "path-element"
				};
				graph.AddToClassList("path-graph");
				if(tabData.owner is IScriptGraph) {
					var scriptGraph = tabData.owner as IScriptGraph;
					graph.menu = new DropdownMenu();

					var graphs = scriptGraph.TypeList.references.Where(item => item is IGraph).Select(item => item as IGraph).ToArray();
					if(graphs == null)
						return;
					for(int i = 0; i < graphs.Length; i++) {
						var g = graphs[i];
						if(g == null)
							continue;
						graph.menu.AppendAction(g.GetGraphName(), (act) => {
							if(g == graphData.graph) {
								//var data = tabData.graphDatas.FirstOrDefault(item => item.graph == g);
								//if(data != null) {
								//	tabData.selectedGraphData = data;
								//}
								window.ChangeEditorSelection(null);
							}
							else {
								uNodeEditor.Open(g);
							}
						}, (act) => {
							if(g == graphData.graph) {
								return DropdownMenuAction.Status.Checked;
							}
							return DropdownMenuAction.Status.Normal;
						});
					}
				}
				Type graphIcon = typeof(TypeIcons.GraphIcon);
				if(graphData.graph is IClassGraph) {
					IClassGraph classSystem = graphData.graph as IClassGraph;
					graphIcon = classSystem.InheritType == typeof(ValueType) ? typeof(TypeIcons.StructureIcon) : typeof(TypeIcons.ClassIcon);
				}
				graph.ShowIcon(uNodeEditorUtility.GetTypeIcon(graphIcon));
				graph.EnableBreadcrumb(true);
				pathbar.Add(graph);
				var root = window.selectedTab.selectedGraphData.selectedRoot;
				if(root != null) {
					var function = new ClickableElement(root is MainGraphContainer ? $"[{graphData.MainGraphTitle}]" : root.Title) {
						name = "path-element"
					};
					function.AddToClassList("path-function");
					{
						function.onClick = evt => {
							if(graphData.currentCanvas == root) {
								window.ChangeEditorSelection(root);
							}
							else {
								graphData.currentCanvas = root;
								SelectionChanged();
								Refresh();
								UpdatePosition();
							}
						};
						function.AddManipulator(new ContextualMenuManipulator(evt => {
							if(graphData.IsSupportMainGraph) {
								evt.menu.AppendAction($"[{graphData.MainGraphTitle}]", (act) => {
									if(graphData.selectedRoot != null || graphData.selectedGroup != null) {
										graphData.ClearSelection();
										graphData.currentCanvas = null;
										Refresh();
										UpdatePosition();
									}
									window.ChangeEditorSelection(null);
								}, (act) => {
									if(graphData.selectedRoot == null) {
										return DropdownMenuAction.Status.Checked;
									}
									return DropdownMenuAction.Status.Normal;
								});
							}

							List<NodeContainer> roots = new List<NodeContainer>();
							roots.AddRange(graphData.graph.GetFunctions());
							roots.Sort((x, y) => string.Compare(x.name, y.name, StringComparison.OrdinalIgnoreCase));
							for(int i = 0; i < roots.Count; i++) {
								var r = roots[i];
								if(r == null)
									continue;
								evt.menu.AppendAction(r.name, (act) => {
									if(graphData.currentCanvas == r) {
										window.ChangeEditorSelection(r);
									}
									else {
										graphData.currentCanvas = r;
										SelectionChanged();
										Refresh();
										UpdatePosition();
									}
								}, (act) => {
									if(r == graphData.selectedRoot) {
										return DropdownMenuAction.Status.Checked;
									}
									return DropdownMenuAction.Status.Normal;
								});
							}
						}));
					}
					function.ShowIcon(uNodeEditorUtility.GetTypeIcon(root == null ? typeof(TypeIcons.StateIcon) : typeof(TypeIcons.MethodIcon)));
					pathbar.Add(function);
					if(graphData.graph != null && graphData.selectedGroup != null) {
						function.EnableBreadcrumb(true);
						List<NodeObject> GN = new List<NodeObject>();
						UGraphElement parent = graphData.selectedGroup;
						while(parent != null) {
							if(parent is NodeObject parentNode) {
								if(parentNode.node is ISuperNode) {
									GN.Add(parentNode);
								}
								if(parentNode.node is INodeWithCustomCanvas canvas) {
									parent = canvas.ParentCanvas;
									continue;
								}
							}
							else if(parent is NodeContainer) {
								break;
							}
							parent = parent.parent;
						}
						for(int i = GN.Count - 1; i >= 0; i--) {
							var nestedGraph = GN[i];
							var element = new ClickableElement(nestedGraph.GetTitle()) {
								name = "path-element",
								onClick = (_) => {
									window.ChangeEditorSelection(nestedGraph, false);
									if(graphData.selectedGroup != nestedGraph) {
										graphData.currentCanvas = nestedGraph;
										Refresh();
										UpdatePosition();
									}
								}
							};
							element.AddToClassList("path-nested");
							element.ShowIcon(uNodeEditorUtility.GetTypeIcon(nestedGraph.GetNodeIcon()));
							pathbar.Add(element);
							if(i != 0) {
								element.EnableBreadcrumb(true);
							}
						}
					}
				}
			}
			tabbarContainer.Add(pathbar);
		}

		public override void FrameGraph() {
			if(graphView != null) {
				graphView.FrameAll();
			}
		}

		public override void HandleShortcut(GraphShortcutType type) {
			if(graphView.HandleShortcut(type)) {

			}
			else if(graphPanel != null && graphPanel.HandleShortcut(type)) {

			}
			else {
				base.HandleShortcut(type);
			}
		}

		bool IsCurrentGraphChange(object obj) {
			if(obj == null || graphData == null)
				return false;
			if(ReferenceEquals(obj, graphData.owner) || ReferenceEquals(obj, graphData.graph) || ReferenceEquals(obj, graphData.RootOwner))
				return true;
			if(obj is IGraph graph) {
				return ReferenceEquals(graph.GraphData, graphData.graphData);
			}
			if(obj is Graph graphDataObj) {
				return ReferenceEquals(graphDataObj, graphData.graphData);
			}
			if(obj is UGraphElement element) {
				return ReferenceEquals(element.graph, graphData.graphData);
			}
			return false;
		}

		void MarkPanelDirty(object obj) {
			if(graphPanel == null)
				return;
			GraphPanel.PanelSection sections;
			if(obj is NodeObject nodeObject) {
				sections = nodeObject.node is BaseEventNode ? GraphPanel.PanelSection.Events : GraphPanel.PanelSection.None;
			}
			else if(obj is Variable) {
				sections = GraphPanel.PanelSection.Variables | GraphPanel.PanelSection.Local;
			}
			else if(obj is Property) {
				sections = GraphPanel.PanelSection.Properties;
			}
			else if(obj is Function) {
				sections = GraphPanel.PanelSection.Functions;
			}
			else if(obj is Constructor) {
				sections = GraphPanel.PanelSection.Constructors;
			}
			else {
				sections = GraphPanel.PanelSection.All;
			}
			graphPanel.MarkDirty(sections);
		}

		public override void GUIChanged(object obj, UIChangeType changeType) {
			if(obj is Node) {
				obj = (obj as Node).nodeObject;
			}
			MarkPanelDirty(obj);
			switch(changeType) {
				case UIChangeType.Small:
					if(obj is NodeObject) {
						var nodeObject = obj as NodeObject;
						if(graphView.cachedNodeMap.TryGetValue(nodeObject, out var view)) {
							if(graphView.nodeViews.Contains(view)) {
								if(view.autoReload) {
									//Reload the node if auto reload is true
									graphView.MarkRepaint(view);
								}
								else {
									view.UpdateUI();
									graphView.MarkRepaint(view);
								}
							}
							else {
								//This will ensure the node will create up to date views when the GUI changed.
								graphView.nodeViews.Remove(view);
								graphView.cachedNodeMap.Remove(nodeObject);
							}
						}
					}
					else if(IsCurrentGraphChange(obj)) {
						//Structural graph change (connect, disconnect, delete, etc.): reload views in every
						//window that is showing this graph.
						ReloadView(false);
					}
					else {
						MarkReloadTabbar();
					}
					break;
				case UIChangeType.Average:
					if(obj is NodeObject) {
						var nodeObject = obj as NodeObject;
						if(graphView.cachedNodeMap.TryGetValue(nodeObject, out var view)) {
							if(graphView.nodeViews.Contains(view)) {
								//Ensure to reload node view when the GUI changed
								graphView.MarkRepaint(view);
							}
							else {
								//This will ensure the node will create up to date views when the GUI changed.
								graphView.nodeViews.Remove(view);
								graphView.cachedNodeMap.Remove(nodeObject);
							}
						}
					}
					else if(obj is Variable || obj is Property || obj is Function || obj is Constructor) {
						ReloadView(true);
					}
					else if(IsCurrentGraphChange(obj)) {
						ReloadView(false);
					}
					else {
						MarkReloadTabbar();
					}
					break;
				case UIChangeType.Important:
					ReloadView(true);
					break;
			}
		}

		public override void ReloadView(bool fullReload) {
			if(graphContentView == null || graphView == null) {
				OnEnable();
			}
			if(nodeHelpCard != null && nodeHelpCard.isShown && !nodeHelpCard.isPinned) {
				HideNodeHelpCard();
			}
			MarkReloadTabbar();
			graphPanel?.MarkRepaint();
			graphView.MarkRepaint(fullReload);
			needReloadMainTab = true;
			nodeHelpDirty = true;
		}

		protected override void OnCanvasChanged() {
			base.OnCanvasChanged();
			HideNodeHelpCard(true);
			nodeHelpDirty = true;
		}

		public override void OnSelectionChanged() {
			graphView?.OnSelectionChanged();
		}

		#region Node Help
		private void OnEditorChangedForNodeHelp() {
			nodeHelpDirty = true;
		}

		public static void RefreshNodeHelpAll() {
			foreach(var w in uNodeEditor.openWindows) {
				if(w != null && w.graphEditor is UIElementGraph editor) {
					editor.RefreshNodeHelp();
				}
			}
		}

		public void RefreshNodeHelp() {
			if(!uNodePreference.showNodeHelp) {
				HideNodeHelpCard(true);
			}
		}

		public bool IsNodeHelpCardPinned => nodeHelpCard != null && nodeHelpCard.isPinned && nodeHelpCard.isShown;
		public bool HasNodeHelpCard => nodeHelpCard != null && nodeHelpCard.isShown;

		public void ShowNodeHelpCard(UNodeView view, bool pin = false) {
			if(view == null || view.nodeObject == null || !view.nodeObject.IsValid)
				return;
			if(!uNodePreference.showNodeHelp || graphData == null || graphData.owner == null || rootContainer == null)
				return;
			if(nodeHelpCard == null) {
				nodeHelpCard = new NodeHelpCard(this);
			}
			if(nodeHelpCard.parent != rootContainer) {
				rootContainer.Add(nodeHelpCard);
			}
			nodeHelpCard.BringToFront();
			var info = NodeHelpUtility.GetNodeHelp(view.nodeObject, graphData.owner, false);
			if(info == null)
				return;
			nodeHelpCard.Show(view, view.nodeObject, info);
			if(pin) {
				nodeHelpCard.SetPinned(true);
			}
			PositionNodeHelpCard(nodeHelpCard);
		}

		public void PositionNodeHelpCard(NodeHelpCard card) {
			if(card == null || rootContainer == null || !card.isShown)
				return;
			var view = card.currentView;
			if(view == null || view.panel == null || view.isHidden) {
				HideNodeHelpCard(true);
				return;
			}
			float rootWidth = rootContainer.layout.width;
			float rootHeight = rootContainer.layout.height;
			if(float.IsNaN(rootWidth) || rootWidth <= 0 || float.IsNaN(rootHeight) || rootHeight <= 0)
				return;
			float margin = 8f;
			float gap = 10f;
			float cardWidth = Mathf.Min(360f, Mathf.Max(220f, rootWidth - margin * 2));
			card.style.width = cardWidth;
			float cardHeight = card.layout.height > 0 ? card.layout.height : 220f;
			Rect nodeWorld = view.worldBound;
			Vector2 nodeTopLeft = rootContainer.WorldToLocal(new Vector2(nodeWorld.xMin, nodeWorld.yMin));
			Vector2 nodeTopRight = rootContainer.WorldToLocal(new Vector2(nodeWorld.xMax, nodeWorld.yMin));
			float x = nodeTopRight.x + gap;
			if(x + cardWidth > rootWidth - margin) {
				float leftX = nodeTopLeft.x - gap - cardWidth;
				if(leftX >= margin) {
					x = leftX;
				}
				else {
					x = Mathf.Max(margin, rootWidth - margin - cardWidth);
				}
			}
			float y = Mathf.Clamp(nodeTopLeft.y, margin, Mathf.Max(margin, rootHeight - margin - cardHeight));
			card.style.left = x;
			card.style.top = y;
			card.SetMaxBodyHeight(Mathf.Clamp(rootHeight * 0.60f, 120f, 420f));
		}

		public void NotifyNodeHelpHoverExit(UNodeView view) {
			if(nodeHelpCard == null || !nodeHelpCard.isShown || nodeHelpCard.isPinned)
				return;
			if(nodeHelpCard.currentView != view)
				return;
			ScheduleNodeHelpCardHideCheck(220);
		}

		public void OnNodeHelpCardHoverExit(NodeHelpCard card) {
			if(card == null || card != nodeHelpCard || card.isPinned)
				return;
			ScheduleNodeHelpCardHideCheck(220);
		}

		public void OnNodeHelpCardPinReleased(NodeHelpCard card) {
			if(card == null || card != nodeHelpCard || card.isPinned)
				return;
			var view = card.currentView;
			if(card.isCardHovered || (view != null && view.IsHelpHovered))
				return;
			HideNodeHelpCard();
		}

		private void ScheduleNodeHelpCardHideCheck(long delayMs) {
			if(rootContainer == null)
				return;
			UIElementUtility.ScheduleOnce(rootContainer, () => {
				if(nodeHelpCard == null || !nodeHelpCard.isShown || nodeHelpCard.isPinned)
					return;
				if(nodeHelpCard.isCardHovered)
					return;
				var view = nodeHelpCard.currentView;
				if(view != null && view.IsHelpHovered)
					return;
				HideNodeHelpCard();
			}, delayMs);
		}

		public void HideNodeHelpCardIfNotPinned() {
			if(nodeHelpCard != null && nodeHelpCard.isShown && !nodeHelpCard.isPinned) {
				HideNodeHelpCard();
			}
		}

		public void NotifyNodeHelpNodeRemoved(UNodeView view) {
			if(nodeHelpCard != null && nodeHelpCard.currentView == view) {
				HideNodeHelpCard(true);
			}
		}

		public void HideNodeHelpCard(bool resetPin = true) {
			if(nodeHelpCard == null)
				return;
			nodeHelpCard.Hide(resetPin);
		}

		private void RefreshPinnedNodeHelpCard() {
			if(nodeHelpCard == null || !nodeHelpCard.isShown || !nodeHelpCard.isPinned)
				return;
			var view = nodeHelpCard.currentView;
			if(view == null || view.isHidden || view.panel == null || view.nodeObject == null || !view.nodeObject.IsValid || graphData == null || graphData.owner == null) {
				HideNodeHelpCard(true);
				return;
			}
			var info = NodeHelpUtility.GetNodeHelp(view.nodeObject, graphData.owner, false);
			if(info == null) {
				HideNodeHelpCard(true);
				return;
			}
			nodeHelpCard.Show(view, view.nodeObject, info);
			PositionNodeHelpCard(nodeHelpCard);
		}
		#endregion

		public override void OnSearchChanged(string search) {
			base.OnSearchChanged(search);
			if(graphView != null) {
				graphView.OnSearchChanged(searchQuery);
			}
		}

		public override void OnSearchNext() {
			base.OnSearchNext();
			if(graphView != null) {
				graphView.OnSearchNext();
			}
		}

		public override void OnSearchPrev() {
			base.OnSearchPrev();
			if(graphView != null) {
				graphView.OnSearchPrev();
			}
		}

		public bool isGraphLoaded {
			get { return graphView != null && graphView.graphEditor != null; }
		}

		void InitializeRootView() {
			if(graphContentView != null) {
				graphContentView.RemoveFromHierarchy();
			}
			if(rootContainer == null) {
				rootContainer = new VisualElement() {
					name = "root-container",
				};
				if(uNodePreference.editorTheme.visual == EditorThemeVisualMode.Dark) {
					rootContainer.AddToClassList("DarkTheme");
					rootContainer.AddStyleSheet("uNodeStyles/NativeDarkThemeStyle");
				}
				else {
					rootContainer.AddToClassList("LightTheme");
					rootContainer.AddStyleSheet("uNodeStyles/NativeLightThemeStyle");
				}
				rootContainer.AddStyleSheet("uNodeStyles/NativeGraphStyle");
				rootContainer.AddStyleSheet("uNodeStyles/NativeControlStyle");
				rootContainer.AddStyleSheet(UIElementUtility.Theme.graphStyle);
				UIElementUtility.ForceDarkStyleSheet(rootContainer);

				graphPanelView = new VisualElement() {
					name = "graph-panel",
				};
				graphPanelView.Add(graphPanel = new GraphPanel(this));
				rootContainer.Add(graphPanelView);

				{
					var dragAnchor = new VisualElement() {
						name = "graph-splitter-left-anchor",
					};
					var splitterLeft = new VisualElement() {
						name = "graph-splitter-left",
					};
					splitterLeft.AddManipulator(new SquareResizer(graphPanelView, (e, diff) => {
						if(uNodeEditor.SavedData.graphPanelPosition == PanelPosition.Right) {
							e.style.width = e.layout.width - diff.x;
						}
						else {
							e.style.width = e.layout.width + diff.x;
						}
						uNodeEditor.SavedData.leftPanelWidth = e.style.width.value.value;
					}));
					dragAnchor.Add(splitterLeft);
					graphPanelView.Add(dragAnchor);
				}

				//var splitterRight = new VisualElement() {
				//	name = "graph-splitter-left",
				//};
				//rootContainer.Add(splitterRight);

				inspectorPanel = new VisualElement() {
					name = "inspector-panel",
				};
				{
					var dragAnchor = new VisualElement() {
						name = "graph-splitter-right-anchor",
					};
					var splitterLeft = new VisualElement() {
						name = "graph-splitter-right",
					};
					splitterLeft.AddManipulator(new SquareResizer(inspectorPanel, (e, diff) => {
						e.style.width = e.layout.width - diff.x;
						uNodeEditor.SavedData.rightPanelWidth = e.style.width.value.value;
					}));
					dragAnchor.Add(splitterLeft);
					inspectorPanel.Add(dragAnchor);
				}
				inspectorPanel.Add(new IMGUIContainer(OnInspectorGUI));

				rootContent = new VisualElement() {
					name = "root-content",
				};
				rootContainer.Add(rootContent);
			}
			if(rootContainer.parent != window.rootVisualElement) {
				rootContainer.RemoveFromHierarchy();
				window.rootVisualElement.Add(rootContainer);
			}
			graphContentView = new VisualElement() {
				name = "graph-content"
			};
			graphRootView = new VisualElement() {
				name = "graphRootView"
			};
			graphContentView.Add(graphRootView);
			rootContent.Add(graphContentView);

			InitStatusBar();
		}

		private Vector2 m_scrollInspectorPos;
		private void OnInspectorGUI() {
			m_scrollInspectorPos = EditorGUILayout.BeginScrollView(m_scrollInspectorPos);
			if(graphData != null) {
				CustomInspector.ShowInspector(graphData);
			}
			EditorGUILayout.EndScrollView();
		}

		private void ShowErrorStatusMenu() {
			var graph = graphData?.graph;
			var menu = new GenericMenu();
			int count = 0;
			if(graph != null) {
				if(GraphEditorUtility.ErrorChecker.defaultAnalizer.graphErrors.TryGetValue(graph, out var map)) {
					foreach(var pair in map) {
						if(pair.Key == null) continue;
						foreach(var error in pair.Value.GetErrors(InfoType.Error)) {
							if(error == null) continue;
							AddErrorMenuItem(menu, pair.Key, error);
							if(++count >= 12) goto DONE;
						}
					}
				}
				foreach(var pair in CompileErrorUtility.GetErrors(graph)) {
					if(pair.Key == null) continue;
					foreach(var error in pair.Value) {
						if(error == null || error.type != InfoType.Error) continue;
						AddErrorMenuItem(menu, pair.Key, error);
						if(++count >= 12) goto DONE;
					}
				}
			}
			DONE:
			if(count == 0) {
				menu.AddDisabledItem(new GUIContent("No errors in this graph"));
			}
			else {
				menu.AddSeparator("");
			}
			menu.AddItem(new GUIContent("Open Error Check"), false, () => ErrorCheckWindow.ShowWindow());
			menu.ShowAsContext();
		}

		private void AddErrorMenuItem(GenericMenu menu, UGraphElement element, ErrorMessage error) {
			string text = error.message ?? "Error";
			int newLine = text.IndexOf('\n');
			if(newLine >= 0) text = text.Substring(0, newLine);
			if(text.Length > 80) text = text.Substring(0, 80) + "...";
			string nodeName = element is IPrettyName pretty ? pretty.GetPrettyName() : element.name;
			menu.AddItem(new GUIContent($"{nodeName}: {text}"), false, () => {
				uNodeEditor.Highlight(element);
				if(element is NodeObject nodeObject) {
					if(uNodeEditor.window?.graphEditor is UIElementGraph uiGraph && uiGraph.graphView != null) {
						uiGraph.graphView.Frame(new[] { nodeObject });
					}
				}
			});
		}

		private int lastErrorCount;
		public override void OnErrorUpdated() {
			var errorCount = window != null ? window.ErrorsCount() : 0;
			if(lastErrorCount != errorCount) {
				errorLabel.text = errorCount + " errors";
				lastErrorCount = errorCount;
				if(errorCount > 0) {
					if(errorImage?.parent == null) {
						errorStatus?.Insert(0, errorImage);
					}
				}
				else {
					errorImage?.RemoveFromHierarchy();
				}
			}
		}

		private void InitStatusBar() {
			if(statusContainerView == null) {
				statusContainerView = new Toolbar() {
					name = "status-bar",
				};
				errorStatus = new ToolbarButton() {
					name = "status-error",
					//text = "0 errors",
					clickable = new Clickable(() => {
						ShowErrorStatusMenu();
					})
				};
				errorStatus.style.flexDirection = FlexDirection.Row;
				errorLabel = new Label("0 errors");
				errorImage = new Image();
				//errorImage.AddToClassList(HelpBox.iconUssClassName);
				errorImage.AddToClassList(HelpBox.iconErrorUssClassName);
				//errorStatus.Add(errorImage);
				errorStatus.Add(errorLabel);
				statusContainerView.Add(errorStatus);

				#region Snap
				var snapStatus = new ToolbarButton() {
					name = "status-snap",
				};
				{
					snapStatus.AddToClassList(ToolbarMenu.ussClassName);
					var m_TextElement = new TextElement();
					m_TextElement.AddToClassList(ToolbarMenu.textUssClassName);
					m_TextElement.pickingMode = PickingMode.Ignore;
					m_TextElement.text = "Snap";
					snapStatus.Add(m_TextElement);
					var m_ArrowElement = new VisualElement();
					m_ArrowElement.AddToClassList(ToolbarMenu.arrowUssClassName);
					m_ArrowElement.pickingMode = PickingMode.Ignore;
					snapStatus.Add(m_ArrowElement);
				}
				void updateSnapStatus() {
					snapStatus.EnableInClassList("toggle-on", uNodePreference.preferenceData.enableSnapping &&
						(uNodePreference.preferenceData.graphSnapping ||
						uNodePreference.preferenceData.gridSnapping ||
						uNodePreference.preferenceData.spacingSnapping ||
						uNodePreference.preferenceData.nodePortSnapping));
				}
				updateSnapStatus();
				snapStatus.clickable = new Clickable(evt => {
					GenericMenu menu = new GenericMenu();
					menu.AddItem(new GUIContent("Enable Snapping"), uNodePreference.preferenceData.enableSnapping, () => {
						uNodePreference.preferenceData.enableSnapping = !uNodePreference.preferenceData.enableSnapping;
						uNodePreference.SavePreference();
						updateSnapStatus();
					});
					menu.AddSeparator("");
					menu.AddItem(new GUIContent("Graph Snapping"), uNodePreference.preferenceData.graphSnapping, () => {
						uNodePreference.preferenceData.graphSnapping = !uNodePreference.preferenceData.graphSnapping;
						uNodePreference.SavePreference();
						updateSnapStatus();
					});
					menu.AddItem(new GUIContent("Node Port Snapping"), uNodePreference.preferenceData.nodePortSnapping, () => {
						uNodePreference.preferenceData.nodePortSnapping = !uNodePreference.preferenceData.nodePortSnapping;
						uNodePreference.SavePreference();
						updateSnapStatus();
					});
					menu.AddItem(new GUIContent("Grid Snapping"), uNodePreference.preferenceData.gridSnapping, () => {
						uNodePreference.preferenceData.gridSnapping = !uNodePreference.preferenceData.gridSnapping;
						uNodePreference.SavePreference();
						updateSnapStatus();
					});
					menu.AddItem(new GUIContent("Spacing Snapping"), uNodePreference.preferenceData.spacingSnapping, () => {
						uNodePreference.preferenceData.spacingSnapping = !uNodePreference.preferenceData.spacingSnapping;
						uNodePreference.SavePreference();
						updateSnapStatus();
					});
					menu.ShowAsContext();
				});
				statusContainerView.Add(snapStatus);
				#endregion

				#region Carry
				var carryStatus = new ToolbarToggle() {
					name = "status-carry",
					text = "Carry",
				};
				carryStatus.SetValueWithoutNotify(uNodePreference.preferenceData.carryNodes);
				carryStatus.RegisterValueChangedCallback(evt => {
					uNodePreference.preferenceData.carryNodes = evt.newValue;
					uNodePreference.SavePreference();
				});
				statusContainerView.Add(carryStatus);
				#endregion

				#region Dimmed unused nodes
				var dimStatus = new ToolbarToggle() {
					name = "status-dim",
					text = "Dim",
				};
				dimStatus.SetValueWithoutNotify(uNodePreference.preferenceData.dimUnusedNodes);
				dimStatus.RegisterValueChangedCallback(evt => {
					SetDimUnusedNodes(evt.newValue);
				});
				statusContainerView.Add(dimStatus);
				#endregion

				#region Node Help
				var helpStatus = new ToolbarToggle() {
					name = "status-help",
					text = "Help",
					tooltip = "Show inline node help: hover a node for its description, ports and generated C#, and see help for the selected node above this bar.",
				};
				helpStatus.SetValueWithoutNotify(uNodePreference.showNodeHelp);
				helpStatus.RegisterValueChangedCallback(evt => {
					uNodePreference.showNodeHelp = evt.newValue;
					RefreshNodeHelpAll();
				});
				statusContainerView.Add(helpStatus);
				#endregion

				#region Minimap
				var minimapTheme = UIElementUtility.Theme;
				if(minimapTheme != null) {
					minimapStatus = new ToolbarToggle() {
						name = "status-minimap",
						text = "Map",
						tooltip = "Show or hide the minimap",
					};
					minimapStatus.SetValueWithoutNotify(minimapTheme.enableMinimap);
					minimapStatus.RegisterValueChangedCallback(evt => {
						minimapTheme.enableMinimap = evt.newValue;
						uNodeEditorUtility.MarkDirty(minimapTheme);
						graphView?.ToggleMinimap(evt.newValue);
					});
					statusContainerView.Add(minimapStatus);
				}
				#endregion

				statusContainerView.Add(new ToolbarSpacer() {
					flex = true,
				});

				//One-line ECS compile status when an ECS graph is open.
				if(window != null) {
					window.EnsureEcsStatusLabel(statusContainerView);
				}

				#region Zoom
				zoomStatus = new ToolbarMenu() {
					name = "status-zoom",
					text = "Zoom : 1.00",
				};
				zoomStatus.variant = ToolbarMenu.Variant.Popup;
				//zoomStatus.menu.AppendAction("0.3x", act => {
				//	graphView.SetZoomScale(0.3f);
				//});
				//zoomStatus.menu.AppendAction("0.5x", act => {
				//	graphView.SetZoomScale(0.5f);
				//});
				//zoomStatus.menu.AppendAction("0.7x", act => {
				//	graphView.SetZoomScale(0.7f);
				//});
				zoomStatus.menu.AppendAction("1x", act => {
					graphView.SetZoomScale(1);
				});
				zoomStatus.menu.AppendAction("1.5x", act => {
					graphView.SetZoomScale(1.5f);
				});
				zoomStatus.menu.AppendAction("2x", act => {
					graphView.SetZoomScale(2f);
				});
				statusContainerView.Add(zoomStatus);
				#endregion

				#region Search
				var searchStatus = new ToolbarPopupSearchField() {
					name = "status-search",
				};
				searchStatus.RegisterValueChangedCallback(evt => {
					OnSearchChanged(evt.newValue);
				});
				statusContainerView.Add(searchStatus);

				var prevStatus = new ToolbarButton() {
					name = "status-snap",
					text = "Prev",
				};
				prevStatus.clicked += () => {
					OnSearchPrev();
				};
				statusContainerView.Add(prevStatus);

				var nextStatus = new ToolbarButton() {
					name = "status-snap",
					text = "Next",
				};
				nextStatus.clicked += () => {
					OnSearchNext();
				};
				statusContainerView.Add(nextStatus);

				prevStatus.SetEnabled(!string.IsNullOrEmpty(searchStatus.value.Trim()));
				nextStatus.SetEnabled(!string.IsNullOrEmpty(searchStatus.value.Trim()));
				searchStatus.RegisterValueChangedCallback(evt => {
					prevStatus.SetEnabled(!string.IsNullOrEmpty(evt.newValue.Trim()));
					nextStatus.SetEnabled(!string.IsNullOrEmpty(evt.newValue.Trim()));
				});
				#endregion
				UIElementUtility.ForceDarkToolbarStyleSheet(statusContainerView);
			}
		}

		public void InitializeGraph() {
			if(graphView != null && !graphRootView.Contains(graphView)) {
				graphView.RemoveFromHierarchy();
			}
			if(graphView == null)
				graphView = new UGraphView();
			if(!graphRootView.Contains(graphView))
				graphRootView.Add(graphView);
			graphView.Initialize(this);
			graphView.StretchToParentSize();
			ReloadTabbar();
		}

		private MainTabView mainTabView;
		private bool needReloadMainTab;

		private void SetGraphToolbarVisible(bool visible) {
			var display = visible ? DisplayStyle.Flex : DisplayStyle.None;
			if(leftVisibilityBtn != null)
				leftVisibilityBtn.style.display = display;
			if(frameButton != null)
				frameButton.style.display = display;
			if(previewButton != null)
				previewButton.style.display = display;
			if(compileButton != null)
				compileButton.style.display = display;
			if(selectButton != null)
				selectButton.style.display = display;
			if(refreshButton != null)
				refreshButton.style.display = display;
			if(inspectorButton != null)
				inspectorButton.style.display = display;
		}

		public override void DrawMainTab(uNodeEditor window) {
			base.DrawMainTab(window);
			SetGraphToolbarVisible(false);
			HideNodeHelpCard(true);
			nodeHelpDirty = true;
			if(rootContent == null) {
				OnEnable();
			}
			if(mainTabView == null) {
				mainTabView = new MainTabView(window);
			}
			if(needReloadMainTab) {
				needReloadMainTab = false;
				mainTabView.RefreshData();
			}
			if(mainTabView.parent == null) {
				rootContent.Add(mainTabView);
				mainTabView.BringToFront();
			}
			if(graphPanelView?.parent != null) {
				graphPanelView.RemoveFromHierarchy();
			}
		}

		public override void DrawCanvas(uNodeEditor window) {
			base.DrawCanvas(window);
			SetGraphToolbarVisible(true);
			if(graphContentView == null) {
				OnEnable();
			}
			if(!hasInitialize) {
				ReloadView();
				hasInitialize = true;
			}
			if(statusContainerView.parent == null) {
				rootContent.Add(statusContainerView);
				statusContainerView.BringToFront();
			}
			if(mainTabView?.parent != null) {
				mainTabView.RemoveFromHierarchy();
			}
			if(nodeHelpDirty && EditorApplication.timeSinceStartup - lastNodeHelpRefresh >= 0.4) {
				nodeHelpDirty = false;
				lastNodeHelpRefresh = EditorApplication.timeSinceStartup;
				RefreshPinnedNodeHelpCard();
			}

			if(Event.current.type == EventType.Repaint && uNodeThreadUtility.frame % 2 == 0) {
				zoomScale = graphView.scale;
				zoomStatus.text = "Zoom : " + zoomScale.ToString("F2");
				if(minimapStatus != null && UIElementUtility.Theme != null) {
					minimapStatus.SetValueWithoutNotify(UIElementUtility.Theme.enableMinimap);
				}
				if(graphPanelView != null) {
					if(uNodeEditor.SavedData.leftVisibility) {
						if(uNodeEditor.SavedData.graphPanelPosition == PanelPosition.Right) {
							if(graphPanelView.parent != rootContainer || rootContainer.IndexOf(graphPanelView) != rootContainer.childCount - 1) {
								graphPanelView.RemoveFromHierarchy();
								rootContainer.Add(graphPanelView);
								graphPanelView.RemoveFromClassList("panel-left");
								graphPanelView.AddToClassList("panel-right");
								graphPanelView.style.flexDirection = FlexDirection.Row;
							}
						}
						else {
							if(graphPanelView.parent != rootContainer || rootContainer.IndexOf(graphPanelView) != 0) {
								graphPanelView.RemoveFromHierarchy();
								rootContainer.Insert(0, graphPanelView);
								graphPanelView.RemoveFromClassList("panel-right");
								graphPanelView.AddToClassList("panel-left");
								graphPanelView.style.flexDirection = FlexDirection.RowReverse;
							}
						}
						graphPanelView.style.width = uNodeEditor.SavedData.leftPanelWidth;
					}
					else {
						if(graphPanelView.parent != null) {
							graphPanelView.RemoveFromHierarchy();
						}
					}
				}
				if(inspectorPanel != null) {
					if(uNodeEditor.SavedData.rightVisibility) {
						if(inspectorPanel.parent != graphContentView) {
							inspectorPanel.RemoveFromHierarchy();
							graphContentView.Add(inspectorPanel);
						}
						inspectorPanel.style.width = uNodeEditor.SavedData.rightPanelWidth;
					}
					else {
						if(inspectorPanel.parent != null) {
							inspectorPanel.RemoveFromHierarchy();
						}
					}
				}
				if(EditorUtility.IsPersistent(graphData.owner) == false) {
					if(saveButton.visible)
						saveButton.visible = false;
				}
				else {
					if(saveButton.visible == false)
						saveButton.visible = true;
				}
				if(graphData.IsGraphOpen) {
					if(frameButton.resolvedStyle.display == DisplayStyle.None)
						frameButton.SetDisplay(true);
				}
				else {
					if(frameButton.resolvedStyle.display == DisplayStyle.Flex)
						frameButton.SetDisplay(false);
				}
			}

			if(graphView.layout.Contains(mousePositionInScreen)) {
				graphView.IMGUIEvent(Event.current);
			}
			_debugData = GetDebugData();
			if(Event.current.type == EventType.Repaint && uNodeThreadUtility.frame % 2 == 0) {
				debugButton.text = GetDebugName();
			}
		}

		public void UpdateSidePanelButton() {
			if(leftVisibilityBtn != null) {
				if(uNodeEditor.SavedData.graphPanelPosition == PanelPosition.Right) {
					leftVisibilityBtn.text = uNodeEditor.SavedData.leftVisibility ? ">>" : "<<";
					leftVisibilityBtn.tooltip = "Show or hide sidebar (right panel)\nRight click to change panel position";
				}
				else {
					leftVisibilityBtn.text = uNodeEditor.SavedData.leftVisibility ? "<<" : ">>";
					leftVisibilityBtn.tooltip = "Show or hide sidebar (left panel)\nRight click to change panel position";
				}
			}
		}

		internal void ReloadGraphPanel() {
			graphPanel?.ReloadView();
		}

		public void UpdateGraphPanelPosition() {
			UpdateSidePanelButton();
			if(graphPanelView != null && rootContainer != null) {
				if(uNodeEditor.SavedData.leftVisibility) {
					if(uNodeEditor.SavedData.graphPanelPosition == PanelPosition.Right) {
						graphPanelView.RemoveFromClassList("panel-left");
						graphPanelView.AddToClassList("panel-right");
						graphPanelView.style.flexDirection = FlexDirection.Row;
						if(graphPanelView.parent != rootContainer || rootContainer.IndexOf(graphPanelView) != rootContainer.childCount - 1) {
							graphPanelView.RemoveFromHierarchy();
							rootContainer.Add(graphPanelView);
						}
					}
					else {
						graphPanelView.RemoveFromClassList("panel-right");
						graphPanelView.AddToClassList("panel-left");
						graphPanelView.style.flexDirection = FlexDirection.RowReverse;
						if(graphPanelView.parent != rootContainer || rootContainer.IndexOf(graphPanelView) != 0) {
							graphPanelView.RemoveFromHierarchy();
							rootContainer.Insert(0, graphPanelView);
						}
					}
					graphPanelView.style.width = uNodeEditor.SavedData.leftPanelWidth;
				}
				else {
					if(graphPanelView.parent != null) {
						graphPanelView.RemoveFromHierarchy();
					}
				}
			}
		}

		private GraphDebug.DebugData _debugData;

		public GraphDebug.DebugData GetDebugInfo() {
			if(_debugData == null) {
				_debugData = GetDebugData();
			}
			return _debugData;
		}

		public override void MoveCanvas(Vector2 position) {
			base.MoveCanvas(position);
			if(graphView != null) {
				graphView.UpdatePosition(graphData.position, zoomScale);
			}
			// ReloadView();
		}

		public override void SetZoomScale(float zoomScale) {
			base.SetZoomScale(zoomScale);
			if(graphView != null) {
				graphView.SetZoomScale(zoomScale);
			}
		}

		public override void Highlight(UGraphElement element) {
			if(element is NodeObject) {
				graphView.HighlightNodes(new NodeObject[] { element as NodeObject });
			}
		}

		public override void SelectionAddRegion(Vector2 position) {
			var selectedNodes = graphView.selection.Where(obj => obj is UNodeView view && view.nodeObject != null && view.isBlock == false).Select(obj => obj as UNodeView).ToArray();
			Rect rect;
			if(selectedNodes.Length > 0) {
				rect = UIElementUtility.GetNodeRect(selectedNodes);
			}
			else {
				rect = new Rect(position.x, position.y, 200, 130);
			}
			uNodeEditorUtility.RegisterUndo(graphData.owner, "Create region");
			NodeEditorUtility.AddNewNode<Nodes.NodeRegion>(graphData, default, (node) => {
				rect.x -= 30;
				rect.y -= 50;
				rect.width += 60;
				rect.height += 70;
				node.position = rect;
				node.nodeColor = new Color(UnityEngine.Random.Range(0f, 1f), UnityEngine.Random.Range(0f, 1f), UnityEngine.Random.Range(0f, 1f));
			});
			Refresh();
		}

		public override void MarkRepaint(IEnumerable<NodeObject> nodes) {
			graphView?.MarkRepaint(nodes);
		}

		public override void SetDimUnusedNodes(bool dim) {
			base.SetDimUnusedNodes(dim);
			graphView?.MarkRepaint();
		}
	}

	[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
	public class NodeCustomEditor : Attribute {
		public Type nodeType;

		public NodeCustomEditor(Type nodeType) {
			this.nodeType = nodeType;
		}
	}
}