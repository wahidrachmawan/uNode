using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace MaxyGames.UNode.Editors {
	/// <summary>
	/// Debugger surface for uNode: breakpoints, play/pause controls and the runtime values collected by GraphDebug.
	/// </summary>
	public class GraphDebugWindow : EditorWindow {
		private const string autoOpenPrefKey = "uNode.Debugger.AutoOpenOnHit";
		private const float staleValueSeconds = 3f;
		private const int maxDisplayLength = 160;

		private static GraphDebugWindow window;
		private static UGraphElement lastHitElement;
		private static object lastHitOwner;
		private static int lastHitGraphId;
		private static double lastHitTime;
		private static readonly Dictionary<int, IGraph> knownGraphs = new Dictionary<int, IGraph>();

		private int selectedGraphId;
		private object selectedTarget;
		private bool showStaleValues;
		private string filter = string.Empty;
		private readonly HashSet<string> collapsedNodes = new HashSet<string>();

		private VisualElement root;
		private VisualElement statusDot;
		private Label statusLabel;
		private Button continueButton;
		private Button pauseButton;
		private Button stopButton;
		private Toggle autoOpenToggle;
		private VisualElement lastHitContainer;
		private Label lastHitLabel;
		private string lastHitSummary = string.Empty;
		private UGraphElement renderedHitElement;
		private object renderedHitOwner;
		private double renderedHitTime;
		private bool hasRenderedHit;
		private Foldout breakpointsFoldout;
		private ListView breakpointsListView;
		private VisualElement breakpointsEmptyBox;
		private Button clearBreakpointsButton;
		private Foldout valuesFoldout;
		private VisualElement graphRow;
		private DropdownField graphDropdown;
		private VisualElement instanceRow;
		private DropdownField instanceDropdown;
		private TextField filterField;
		private Toggle showStaleToggle;
		private VisualElement valuesList;

		private readonly List<int> graphOptionIds = new List<int>();
		private readonly List<InstanceOption> instanceOptions = new List<InstanceOption>();
		private readonly List<BreakpointRow> breakpointItems = new List<BreakpointRow>();
		private string graphOptionsSignature = string.Empty;
		private string instanceOptionsSignature = string.Empty;
		private string breakpointSignature = string.Empty;
		private bool updatingPickers;
		private bool dirty = true;
		private double suppressValuesRefreshUntil;
		private bool lastPlaying;
		private bool lastPaused;
		private double nextTick;
		private Dictionary<int, IGraph> graphCache;
		private readonly HashSet<string> loggedErrors = new HashSet<string>();

		private class InstanceOption {
			public object owner;
			public string label;
		}

		private class BreakpointRow {
			public bool isHeader;
			public int graphId;
			public int nodeId;
			public int count;
			public string graphName;
			public string title;
			public UGraphElement element;
			public Texture icon;
		}

		private struct PortValueInfo {
			public string portName;
			public string typeName;
			public string displayValue;
			public string fullValue;
		}

		[MenuItem("Tools/uNode/Debugger", false, 100)]
		public static void ShowWindow() {
			window = GetWindow<GraphDebugWindow>();
			window.titleContent = new GUIContent("uNode Debugger");
			window.minSize = new Vector2(340, 380);
			window.Show();
		}

		public static void NotifyBreakpointHit(UGraphElement element, object owner = null) {
			lastHitElement = element;
			lastHitOwner = owner;
			lastHitGraphId = 0;
			if(element != null) {
				try {
					if(element.graphContainer != null) {
						lastHitGraphId = element.graphContainer.GetGraphID();
						RegisterKnownGraph(lastHitGraphId, element.graphContainer);
					}
				}
				catch(Exception) { }
			}
			lastHitTime = EditorApplication.timeSinceStartup;
			if(window == null && EditorPrefs.GetBool(autoOpenPrefKey, true)) {
				ShowWindow();
			}
			window?.ApplyBreakpointHit();
		}

		private static void RegisterKnownGraph(int graphId, IGraph graph) {
			if(graphId == 0 || graph == null) {
				return;
			}
			knownGraphs[graphId] = graph;
			if(window != null && window.graphCache != null) {
				window.graphCache[graphId] = graph;
			}
		}

		private void ApplyBreakpointHit() {
			if(lastHitGraphId != 0) {
				selectedGraphId = lastHitGraphId;
			}
			selectedTarget = lastHitOwner;
			graphOptionsSignature = string.Empty;
			instanceOptionsSignature = string.Empty;
			dirty = true;
		}

		private void OnEnable() {
			window = this;
			minSize = new Vector2(340, 380);
			EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
			EditorApplication.update += OnEditorUpdate;
			graphCache = null;
			dirty = true;
		}

		private void OnDisable() {
			EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
			EditorApplication.update -= OnEditorUpdate;
			if(window == this) {
				window = null;
			}
		}

		private void OnPlayModeStateChanged(PlayModeStateChange state) {
			if(state == PlayModeStateChange.ExitingPlayMode || state == PlayModeStateChange.EnteredEditMode) {
				lastHitElement = null;
				lastHitOwner = null;
				lastHitGraphId = 0;
				selectedGraphId = 0;
				selectedTarget = null;
				graphOptionsSignature = string.Empty;
				instanceOptionsSignature = string.Empty;
				knownGraphs.Clear();
				graphCache = null;
			}
			dirty = true;
		}

		private void CreateGUI() {
			window = this;
			root = rootVisualElement;
			root.style.flexGrow = 1;
			root.style.flexDirection = FlexDirection.Column;

			BuildToolbar();

			var scroll = new ScrollView(ScrollViewMode.Vertical);
			scroll.style.flexGrow = 1;
			root.Add(scroll);

			lastHitContainer = new VisualElement();
			scroll.Add(lastHitContainer);

			BuildBreakpointsSection(scroll);
			BuildValuesSection(scroll);

			dirty = true;
			Tick();
		}

		private void OnEditorUpdate() {
			if(root == null || root.panel == null) {
				return;
			}
			double now = EditorApplication.timeSinceStartup;
			if(now < nextTick) {
				return;
			}
			nextTick = now + 0.2;
			Tick();
		}

		private void Tick() {
			if(root == null) {
				return;
			}
			bool playing = Application.isPlaying;
			bool paused = EditorApplication.isPaused;
			if(playing != lastPlaying || paused != lastPaused) {
				lastPlaying = playing;
				lastPaused = paused;
				dirty = true;
			}
			UpdateToolbar(playing, paused);

			string signature = GetBreakpointSignature();
			bool breakpointsChanged = signature != breakpointSignature;
			if(breakpointsChanged) {
				breakpointSignature = signature;
			}

			if(dirty) {
				RefreshLastHit(playing, paused);
			}
			UpdateLastHitAge(playing, paused);
			if(dirty || breakpointsChanged) {
				RebuildBreakpoints();
			}
			if(dirty || (playing && EditorApplication.timeSinceStartup >= suppressValuesRefreshUntil)) {
				RefreshValues(playing);
			}
			dirty = false;
		}

		private void BuildToolbar() {
			var bar = new VisualElement();
			bar.style.flexDirection = FlexDirection.Row;
			bar.style.alignItems = Align.Center;
			bar.style.paddingLeft = 6;
			bar.style.paddingRight = 6;
			bar.style.paddingTop = 4;
			bar.style.paddingBottom = 4;
			bar.style.backgroundColor = EditorGUIUtility.isProSkin
				? new Color(0.16f, 0.16f, 0.16f, 1f)
				: new Color(0.75f, 0.75f, 0.75f, 1f);
			bar.style.borderBottomWidth = 1;
			bar.style.borderBottomColor = EditorGUIUtility.isProSkin
				? new Color(0.1f, 0.1f, 0.1f, 1f)
				: new Color(0.55f, 0.55f, 0.55f, 1f);

			statusDot = new VisualElement();
			statusDot.style.width = 8;
			statusDot.style.height = 8;
			statusDot.style.borderTopLeftRadius = 4;
			statusDot.style.borderTopRightRadius = 4;
			statusDot.style.borderBottomLeftRadius = 4;
			statusDot.style.borderBottomRightRadius = 4;
			bar.Add(statusDot);

			statusLabel = new Label("Not in Play Mode");
			statusLabel.style.marginLeft = 6;
			statusLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
			bar.Add(statusLabel);

			bar.Add(MakeSpacer());

			continueButton = new Button(() => {
				EditorApplication.isPaused = false;
				dirty = true;
			}) { text = "Continue", tooltip = "Resume a paused game" };
			StyleToolbarButton(continueButton);
			bar.Add(continueButton);

			pauseButton = new Button(() => {
				EditorApplication.isPaused = true;
				dirty = true;
			}) { text = "Pause", tooltip = "Pause the game" };
			StyleToolbarButton(pauseButton);
			bar.Add(pauseButton);

			stopButton = new Button(() => {
				EditorApplication.isPlaying = false;
				dirty = true;
			}) { text = "Stop", tooltip = "Exit Play Mode" };
			StyleToolbarButton(stopButton);
			bar.Add(stopButton);

			autoOpenToggle = new Toggle("Auto-open") {
				value = EditorPrefs.GetBool(autoOpenPrefKey, true),
				tooltip = "Open this window automatically when a breakpoint is hit"
			};
			autoOpenToggle.style.marginLeft = 6;
			autoOpenToggle.RegisterValueChangedCallback(evt => EditorPrefs.SetBool(autoOpenPrefKey, evt.newValue));
			bar.Add(autoOpenToggle);

			root.Add(bar);
		}

		private static void StyleToolbarButton(Button button) {
			button.style.marginLeft = 2;
			button.style.marginRight = 2;
			button.style.paddingLeft = 8;
			button.style.paddingRight = 8;
			button.style.marginTop = 0;
			button.style.marginBottom = 0;
		}

		private void UpdateToolbar(bool playing, bool paused) {
			Color color;
			string text;
			if(!playing) {
				color = new Color(0.55f, 0.55f, 0.55f);
				text = "Not in Play Mode";
			}
			else if(paused) {
				color = new Color(0.98f, 0.72f, 0.3f);
				text = "Paused";
			}
			else {
				color = new Color(0.38f, 0.8f, 0.45f);
				text = "Running";
			}
			statusDot.style.backgroundColor = color;
			if(statusLabel.text != text) {
				statusLabel.text = text;
			}
			continueButton.SetEnabled(playing);
			pauseButton.SetEnabled(playing && !paused);
			stopButton.SetEnabled(playing);
		}

		private void BuildBreakpointsSection(VisualElement parent) {
			breakpointsFoldout = new Foldout { text = "Breakpoints", value = true };
			breakpointsFoldout.style.marginLeft = 4;
			breakpointsFoldout.style.marginRight = 4;
			breakpointsFoldout.style.marginTop = 4;
			parent.Add(breakpointsFoldout);

			var headerRow = new VisualElement();
			headerRow.style.flexDirection = FlexDirection.Row;
			headerRow.style.justifyContent = Justify.FlexEnd;
			breakpointsFoldout.Add(headerRow);

			clearBreakpointsButton = new Button(() => {
				GraphDebug.Breakpoint.ClearBreakpoints();
				uNodeEditor.RefreshEditor(true);
				dirty = true;
			}) { text = "Clear All", tooltip = "Remove all breakpoints in every graph" };
			clearBreakpointsButton.style.marginTop = 0;
			clearBreakpointsButton.style.marginBottom = 2;
			headerRow.Add(clearBreakpointsButton);

			breakpointsListView = new ListView {
				itemsSource = breakpointItems,
				fixedItemHeight = 22f,
				virtualizationMethod = CollectionVirtualizationMethod.FixedHeight,
				showAlternatingRowBackgrounds = AlternatingRowBackground.All,
				showBorder = true,
				selectionType = SelectionType.None,
				makeItem = MakeBreakpointItem,
				bindItem = BindBreakpointItem,
			};
			breakpointsListView.style.marginTop = 2;
			breakpointsListView.style.marginBottom = 4;
			breakpointsFoldout.Add(breakpointsListView);

			breakpointsEmptyBox = MakeHelpBox("No breakpoints. Select a node in the graph and press Ctrl+F9 or use the node context menu.", InfoColor);
			breakpointsFoldout.Add(breakpointsEmptyBox);
		}

		private void RebuildBreakpoints() {
			breakpointItems.Clear();
			var breakpoints = GraphDebug.Breakpoint.Get;
			int total = 0;
			if(breakpoints != null) {
				EnsureGraphCache();
				foreach(var group in breakpoints.OrderBy(pair => GetGraphName(pair.Key))) {
					if(group.Value == null || group.Value.Count == 0) {
						continue;
					}
					string graphName = GetGraphName(group.Key);
					Texture graphIcon = null;
					if(graphCache.TryGetValue(group.Key, out var graph) && graph is UnityEngine.Object graphObject && graphObject != null) {
						graphIcon = uNodeEditorUtility.GetTypeIcon(graphObject);
					}
					breakpointItems.Add(new BreakpointRow {
						isHeader = true,
						graphId = group.Key,
						graphName = graphName,
						count = group.Value.Count,
						icon = graphIcon,
					});
					foreach(var nodeId in group.Value.OrderBy(id => id)) {
						total++;
						var element = ResolveElement(group.Key, nodeId);
						Texture nodeIcon = null;
						if(element is NodeObject nodeObject) {
							try {
								nodeIcon = uNodeEditorUtility.GetTypeIcon(nodeObject.GetNodeIcon());
							}
							catch(Exception) { }
						}
						breakpointItems.Add(new BreakpointRow {
							graphId = group.Key,
							nodeId = nodeId,
							graphName = graphName,
							title = GetElementTitle(element, nodeId),
							element = element,
							icon = nodeIcon,
						});
					}
				}
			}
			breakpointsFoldout.text = total > 0 ? $"Breakpoints ({total})" : "Breakpoints";
			clearBreakpointsButton.SetEnabled(total > 0);
			bool hasRows = breakpointItems.Count > 0;
			SetDisplay(breakpointsListView, hasRows);
			SetDisplay(breakpointsEmptyBox, !hasRows);
			if(hasRows) {
				breakpointsListView.itemsSource = breakpointItems;
				breakpointsListView.Rebuild();
				breakpointsListView.style.height = Mathf.Clamp(breakpointItems.Count * 22f + 4f, 48f, 240f);
			}
		}

		private VisualElement MakeBreakpointItem() {
			var row = new VisualElement();
			row.style.flexDirection = FlexDirection.Row;
			row.style.alignItems = Align.Center;
			row.style.flexGrow = 1;
			row.RegisterCallback<MouseDownEvent>(evt => {
				if(evt.button != 0 || evt.clickCount != 2) {
					return;
				}
				if(evt.target is VisualElement target && HasButtonAncestor(target, row)) {
					return;
				}
				if(row.userData is BreakpointRow item && !item.isHeader) {
					NavigateToBreakpoint(item);
					evt.StopPropagation();
				}
			});
			return row;
		}

		private void BindBreakpointItem(VisualElement element, int index) {
			element.Clear();
			if(index < 0 || index >= breakpointItems.Count) {
				element.userData = null;
				return;
			}
			var item = breakpointItems[index];
			element.userData = item;
			element.style.paddingLeft = 0;

			if(item.isHeader) {
				var headerIcon = MakeListIcon(item.icon);
				if(headerIcon != null) {
					element.Add(headerIcon);
				}
				var headerLabel = new Label(item.graphName + "  (" + item.count + ")");
				headerLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
				element.Add(headerLabel);
				return;
			}

			element.style.paddingLeft = 12;
			var pathContainer = BuildBreakpointPath(item);
			element.Add(pathContainer);

			var goButton = new Button(() => NavigateToBreakpoint(item)) {
				text = "Go to",
				tooltip = item.element != null ? "Go to node (or double-click)" : "Node no longer exists in this graph"
			};
			StyleListRowButton(goButton);
			goButton.SetEnabled(item.element != null);
			element.Add(goButton);

			var removeButton = new Button(() => RemoveBreakpoint(item)) {
				text = "Remove",
				tooltip = "Remove breakpoint"
			};
			StyleListRowButton(removeButton);
			element.Add(removeButton);
		}

		private VisualElement BuildBreakpointPath(BreakpointRow item) {
			var container = new VisualElement();
			container.style.flexDirection = FlexDirection.Row;
			container.style.alignItems = Align.Center;
			container.style.flexGrow = 1;
			container.style.flexShrink = 1;
			container.style.overflow = Overflow.Hidden;
			if(item.element == null) {
				container.style.opacity = 0.5f;
			}

			var paths = item.element != null ? ErrorCheckWindow.GetElementPathWithIcon(item.element, richText: true) : null;
			if(paths != null && paths.Count > 0) {
				for(int i = 0; i < paths.Count; i++) {
					if(i > 0) {
						var separator = new Label(">");
						separator.style.marginLeft = 4;
						separator.style.marginRight = 4;
						separator.style.opacity = 0.55f;
						container.Add(separator);
					}
					var path = paths[i];
					var icon = MakeListIcon(path.icon);
					if(icon != null) {
						container.Add(icon);
					}
					var label = new Label(path.name);
					label.enableRichText = true;
					label.style.flexShrink = 1;
					label.style.overflow = Overflow.Hidden;
					container.Add(label);
				}
			}
			else {
				var icon = MakeListIcon(item.icon);
				if(icon != null) {
					container.Add(icon);
				}
				var label = new Label(item.title);
				label.style.overflow = Overflow.Hidden;
				container.Add(label);
			}

			container.tooltip = GetElementPathText(item.element, item.title);
			return container;
		}

		private static string GetElementPathText(UGraphElement element, string fallback) {
			if(element == null) {
				return fallback;
			}
			var paths = ErrorCheckWindow.GetElementPathWithIcon(element, richText: false);
			if(paths == null || paths.Count == 0) {
				return fallback;
			}
			return string.Join(" > ", paths.Select(path => path.name));
		}

		private static VisualElement MakeListIcon(Texture icon) {
			if(icon == null) {
				return null;
			}
			var image = new Image { image = icon as Texture2D };
			image.style.width = 16;
			image.style.height = 16;
			image.style.marginRight = 4;
			image.style.flexShrink = 0;
			return image;
		}

		private static void StyleListRowButton(Button button) {
			button.style.marginTop = 0;
			button.style.marginBottom = 0;
			button.style.marginLeft = 4;
			button.style.marginRight = 0;
			button.style.paddingLeft = 6;
			button.style.paddingRight = 6;
			button.style.height = 18;
		}

		private static bool HasButtonAncestor(VisualElement target, VisualElement stopAt) {
			for(var current = target; current != null && current != stopAt; current = current.parent) {
				if(current is Button) {
					return true;
				}
			}
			return false;
		}

		private void NavigateToBreakpoint(BreakpointRow item) {
			if(item != null && item.element != null) {
				GoToElement(item.element);
			}
		}

		private void GoToElement(UGraphElement element) {
			if(element == null) {
				return;
			}
			try {
				uNodeEditor.Highlight(element);
			}
			catch(Exception ex) {
				Debug.LogWarning("[uNode Debugger] Could not navigate to element: " + ex.Message);
			}
		}

		private void RemoveBreakpoint(BreakpointRow item) {
			if(item == null) {
				return;
			}
			GraphDebug.Breakpoint.RemoveBreakpoint(item.graphId, item.nodeId);
			if(item.element != null) {
				uNodeGUIUtility.GUIChanged(item.element);
			}
			dirty = true;
		}

		private void BuildValuesSection(VisualElement parent) {
			valuesFoldout = new Foldout { text = "Runtime Values", value = true };
			valuesFoldout.style.marginLeft = 4;
			valuesFoldout.style.marginRight = 4;
			valuesFoldout.style.marginTop = 4;
			parent.Add(valuesFoldout);

			graphRow = MakePickerRow("Graph", out graphDropdown);
			valuesFoldout.Add(graphRow);
			graphDropdown.RegisterValueChangedCallback(evt => {
				if(updatingPickers) {
					return;
				}
				int index = graphDropdown.index;
				if(index >= 0 && index < graphOptionIds.Count) {
					selectedGraphId = graphOptionIds[index];
					selectedTarget = null;
					instanceOptionsSignature = string.Empty;
					dirty = true;
				}
			});

			instanceRow = MakePickerRow("Instance", out instanceDropdown);
			valuesFoldout.Add(instanceRow);
			instanceDropdown.RegisterValueChangedCallback(evt => {
				if(updatingPickers) {
					return;
				}
				int index = instanceDropdown.index;
				if(index >= 0 && index < instanceOptions.Count) {
					selectedTarget = instanceOptions[index].owner;
					dirty = true;
				}
			});

			var controlsRow = new VisualElement();
			controlsRow.style.flexDirection = FlexDirection.Row;
			controlsRow.style.alignItems = Align.Center;
			controlsRow.style.marginTop = 2;
			controlsRow.style.marginBottom = 2;

			filterField = new TextField();
			filterField.style.flexGrow = 1;
			filterField.RegisterValueChangedCallback(evt => {
				filter = evt.newValue ?? string.Empty;
				dirty = true;
			});
			controlsRow.Add(filterField);

			showStaleToggle = new Toggle("Show stale") {
				value = showStaleValues,
				tooltip = "Show values older than " + staleValueSeconds + "s"
			};
			showStaleToggle.style.marginLeft = 6;
			showStaleToggle.RegisterValueChangedCallback(evt => {
				showStaleValues = evt.newValue;
				dirty = true;
			});
			controlsRow.Add(showStaleToggle);

			valuesFoldout.Add(controlsRow);

			valuesList = new VisualElement();
			root.RegisterCallback<PointerDownEvent>(evt => {
				suppressValuesRefreshUntil = EditorApplication.timeSinceStartup + 0.35;
			}, TrickleDown.TrickleDown);
			valuesFoldout.Add(valuesList);
		}

		private VisualElement MakePickerRow(string labelText, out DropdownField dropdown) {
			var row = new VisualElement();
			row.style.flexDirection = FlexDirection.Row;
			row.style.alignItems = Align.Center;
			row.style.marginTop = 2;
			row.style.marginBottom = 2;

			var label = new Label(labelText);
			label.style.width = 60;
			row.Add(label);

			dropdown = new DropdownField();
			dropdown.style.flexGrow = 1;
			row.Add(dropdown);
			return row;
		}

		private void RefreshLastHit(bool playing, bool paused) {
			bool hasHit = lastHitElement != null;
			if(hasHit && hasRenderedHit &&
				ReferenceEquals(renderedHitElement, lastHitElement) &&
				ReferenceEquals(renderedHitOwner, lastHitOwner) &&
				renderedHitTime == lastHitTime) {
				UpdateLastHitAge(playing, paused);
				return;
			}
			lastHitContainer.Clear();
			hasRenderedHit = false;
			lastHitLabel = null;
			renderedHitElement = lastHitElement;
			renderedHitOwner = lastHitOwner;
			renderedHitTime = lastHitTime;
			if(!hasHit) {
				lastHitContainer.Add(MakeHelpBox("No breakpoint hit yet. Add a breakpoint and enter Play Mode.", InfoColor));
				return;
			}
			string graphName = GetGraphName(lastHitGraphId);
			string title = GetElementTitle(lastHitElement, lastHitElement.id);
			string ownerLabel = lastHitOwner != null ? "  •  " + GetOwnerLabel(lastHitOwner) : string.Empty;
			lastHitSummary = graphName + " > " + title + ownerLabel;

			var box = new VisualElement();
			box.style.flexDirection = FlexDirection.Row;
			box.style.alignItems = Align.Center;
			box.style.marginTop = 4;
			box.style.marginLeft = 4;
			box.style.marginRight = 4;
			box.style.paddingTop = 6;
			box.style.paddingBottom = 6;
			box.style.paddingLeft = 8;
			box.style.paddingRight = 6;
			box.style.backgroundColor = new Color(WarnColor.r, WarnColor.g, WarnColor.b, 0.12f);
			box.style.borderLeftWidth = 3;
			box.style.borderLeftColor = new Color(WarnColor.r, WarnColor.g, WarnColor.b, 0.8f);

			lastHitLabel = new Label(FormatLastHitText(playing, paused));
			lastHitLabel.style.flexGrow = 1;
			lastHitLabel.style.flexShrink = 1;
			lastHitLabel.style.whiteSpace = WhiteSpace.Normal;
			box.Add(lastHitLabel);

			var goButton = new Button(() => {
				if(lastHitElement != null) {
					GoToElement(lastHitElement);
				}
			}) { text = "Go to Node", tooltip = "Highlight the node in the graph editor" };
			goButton.style.marginLeft = 6;
			goButton.style.marginTop = 0;
			goButton.style.marginBottom = 0;
			box.Add(goButton);

			lastHitContainer.Add(box);
			hasRenderedHit = true;
		}

		private void UpdateLastHitAge(bool playing, bool paused) {
			if(hasRenderedHit && lastHitLabel != null) {
				string text = FormatLastHitText(playing, paused);
				if(lastHitLabel.text != text) {
					lastHitLabel.text = text;
				}
			}
		}

		private string FormatLastHitText(bool playing, bool paused) {
			double elapsed = EditorApplication.timeSinceStartup - lastHitTime;
			string prefix = playing && paused ? "Paused at" : "Last breakpoint hit:";
			return $"{prefix} {lastHitSummary}  ({elapsed:0.0}s ago)";
		}

		private void RefreshValues(bool playing) {
			if(!playing) {
				SetDisplay(graphRow, false);
				SetDisplay(instanceRow, false);
				valuesList.Clear();
				valuesList.Add(MakeHelpBox("Enter Play Mode to collect runtime values. Breakpoints still work while playing.", InfoColor));
				return;
			}
			if(!GraphDebug.useDebug) {
				SetDisplay(graphRow, false);
				SetDisplay(instanceRow, false);
				valuesList.Clear();
				valuesList.Add(MakeHelpBox("Runtime value collection is disabled (GraphDebug.useDebug = false).", WarnColor));
				return;
			}

			var ids = new List<int>();
			foreach(var graphId in GraphDebug.debugData.Keys) {
				if(graphId != 0 && !ids.Contains(graphId)) {
					ids.Add(graphId);
				}
			}
			if(lastHitGraphId != 0 && !ids.Contains(lastHitGraphId)) {
				ids.Add(lastHitGraphId);
			}
			ids.Sort((a, b) => string.CompareOrdinal(GetGraphName(a), GetGraphName(b)));

			string optionsSignature = string.Join(",", ids);
			if(optionsSignature != graphOptionsSignature) {
				graphOptionsSignature = optionsSignature;
				graphOptionIds.Clear();
				graphOptionIds.AddRange(ids);
				updatingPickers = true;
				graphDropdown.choices = ids.Select(GetGraphName).ToList();
				if(selectedGraphId == 0 || !ids.Contains(selectedGraphId)) {
					int preferred = lastHitGraphId;
					if(preferred == 0) {
						try {
							if(uNodeEditor.window?.graphData?.graph != null) {
								preferred = uNodeEditor.window.graphData.graph.GetGraphID();
							}
						}
						catch(Exception) { }
					}
					if(!ids.Contains(preferred)) {
						preferred = ids.Count > 0 ? ids[0] : 0;
					}
					selectedGraphId = preferred;
					selectedTarget = null;
				}
				int selectedIndex = graphOptionIds.IndexOf(selectedGraphId);
				if(selectedIndex >= 0) {
					graphDropdown.index = selectedIndex;
				}
				updatingPickers = false;
			}

			bool hasGraph = selectedGraphId != 0;
			SetDisplay(graphRow, hasGraph);
			if(!hasGraph) {
				SetDisplay(instanceRow, false);
				valuesList.Clear();
				valuesList.Add(MakeHelpBox("No debug data recorded yet. Run a graph in Play Mode.", InfoColor));
				return;
			}

			GraphDebug.DebugData data = null;
			ConditionalWeakTable<object, GraphDebug.DebugData> table = null;
			if(GraphDebug.debugData.TryGetValue(selectedGraphId, out table) && table != null) {
				var owners = new List<object>();
				foreach(var pair in table) {
					owners.Add(pair.Key);
				}
				owners.Sort((a, b) => string.CompareOrdinal(GetOwnerLabel(a), GetOwnerLabel(b)));

				var totals = new Dictionary<string, int>();
				foreach(var owner in owners) {
					string label = GetOwnerLabel(owner);
					int count;
					totals.TryGetValue(label, out count);
					totals[label] = count + 1;
				}
				var seen = new Dictionary<string, int>();
				var labels = new List<string>();
				var signatureBuilder = new StringBuilder();
				foreach(var owner in owners) {
					string label = GetOwnerLabel(owner);
					if(totals[label] > 1) {
						int seenCount;
						seen.TryGetValue(label, out seenCount);
						seen[label] = seenCount + 1;
						label = label + " [" + (seenCount + 1) + "]";
					}
					labels.Add(label);
					signatureBuilder.Append(owner == null ? 0 : owner.GetHashCode()).Append(':').Append(label).Append(';');
				}
				string instancesSignature = signatureBuilder.ToString();
				if(instancesSignature != instanceOptionsSignature) {
					instanceOptionsSignature = instancesSignature;
					instanceOptions.Clear();
					for(int i = 0; i < owners.Count; i++) {
						instanceOptions.Add(new InstanceOption { owner = owners[i], label = labels[i] });
					}
					updatingPickers = true;
					instanceDropdown.choices = labels;
					updatingPickers = false;
				}

				bool hasTarget = selectedTarget != null && table.TryGetValue(selectedTarget, out data);
				if(!hasTarget) {
					object preferred = lastHitOwner;
					if(preferred == null) {
						try {
							preferred = uNodeEditor.window?.graphData?.debugTarget;
						}
						catch(Exception) { }
					}
					if(preferred != null && table.TryGetValue(preferred, out data)) {
						selectedTarget = preferred;
					}
					else if(owners.Count > 0) {
						selectedTarget = owners[0];
						table.TryGetValue(selectedTarget, out data);
					}
					else {
						selectedTarget = null;
					}
				}
				int targetIndex = selectedTarget != null ? instanceOptions.FindIndex(option => ReferenceEquals(option.owner, selectedTarget)) : -1;
				updatingPickers = true;
				if(targetIndex >= 0 && instanceDropdown.index != targetIndex) {
					instanceDropdown.index = targetIndex;
				}
				updatingPickers = false;
				SetDisplay(instanceRow, owners.Count > 0);
			}
			else {
				if(instanceOptionsSignature != string.Empty) {
					instanceOptionsSignature = string.Empty;
					instanceOptions.Clear();
					updatingPickers = true;
					instanceDropdown.choices = new List<string>();
					updatingPickers = false;
				}
				SetDisplay(instanceRow, false);
			}

			if(data == null) {
				valuesList.Clear();
				valuesList.Add(MakeHelpBox("No debug data recorded for this graph yet.", InfoColor));
				return;
			}

			IGraph graph = null;
			EnsureGraphCache();
			graphCache.TryGetValue(selectedGraphId, out graph);
			if(graph == null) {
				valuesList.Clear();
				valuesList.Add(MakeHelpBox("The selected graph asset is not loaded.", WarnColor));
				return;
			}
			RenderValues(graph, data);
		}

		private void RenderValues(IGraph graph, GraphDebug.DebugData data) {
			valuesList.Clear();

			var nodes = new List<NodeObject>();
			try {
				graph.GraphData.ForeachInChildrens(element => {
					if(element is NodeObject nodeObject && nodeObject.node != null) {
						nodes.Add(nodeObject);
					}
				}, true);
			}
			catch(Exception ex) {
				LogErrorOnce(ex, "GraphDebugWindow.RenderValues: " + graph.GetGraphID());
			}

			int visibleNodes = 0;
			foreach(var nodeObject in nodes) {
				if(nodeObject == null || nodeObject.node == null) {
					continue;
				}
				Node node = nodeObject.node;
				StateType? state = null;
				float stateAge = 0;
				if(data.nodeDebug.TryGetValue(node.id, out var flow) && flow != null && flow.isValid) {
					stateAge = GraphDebug.debugTime - flow.time;
					if(showStaleValues || stateAge <= staleValueSeconds) {
						state = flow.nodeState;
					}
				}

				var portValues = new List<PortValueInfo>();
				try {
					foreach(var port in nodeObject.ValueInputs) {
						var debugValue = data.GetDebugValue(port);
						if(!debugValue.isValid) {
							continue;
						}
						float age = GraphDebug.debugTime - debugValue.time;
						if(!showStaleValues && age > staleValueSeconds) {
							continue;
						}
						string fullValue = FormatValue(debugValue.value);
						portValues.Add(new PortValueInfo {
							portName = port.name,
							typeName = port.type != null ? port.type.Name : "?",
							fullValue = fullValue,
							displayValue = Truncate(fullValue, maxDisplayLength),
						});
					}
				}
				catch(Exception ex) {
					LogErrorOnce(ex, "GraphDebugWindow.RenderValues port: " + node.id);
				}

				string title = GetElementTitle(nodeObject, nodeObject.id);
				if(!MatchesFilter(title, portValues)) {
					continue;
				}
				if(state == null && portValues.Count == 0) {
					continue;
				}
				visibleNodes++;
				AddNodeRow(graph, nodeObject, title, state, stateAge, portValues);
			}

			if(visibleNodes == 0) {
				string message = string.IsNullOrEmpty(filter)
					? "No runtime values recorded yet. Run a graph in Play Mode."
					: "No nodes match the filter.";
				valuesList.Add(MakeHelpBox(message, InfoColor));
			}
		}

		private bool MatchesFilter(string title, List<PortValueInfo> portValues) {
			if(string.IsNullOrEmpty(filter)) {
				return true;
			}
			if(title != null && title.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) {
				return true;
			}
			foreach(var value in portValues) {
				if((value.portName != null && value.portName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) ||
					(value.fullValue != null && value.fullValue.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)) {
					return true;
				}
			}
			return false;
		}

		private void AddNodeRow(IGraph graph, NodeObject nodeObject, string title, StateType? state, float stateAge, List<PortValueInfo> portValues) {
			string key = selectedGraphId + ":" + nodeObject.id;
			bool expanded = !collapsedNodes.Contains(key);

			var nodeElement = new VisualElement();
			nodeElement.style.marginTop = 1;
			nodeElement.style.marginBottom = 1;

			var header = new VisualElement();
			header.style.flexDirection = FlexDirection.Row;
			header.style.alignItems = Align.Center;
			header.style.minHeight = 20;

			var arrow = new Button(() => {
				if(collapsedNodes.Contains(key)) {
					collapsedNodes.Remove(key);
				}
				else {
					collapsedNodes.Add(key);
				}
				dirty = true;
			}) { text = expanded ? "▾" : "▸", tooltip = expanded ? "Collapse" : "Expand" };
			arrow.style.width = 18;
			arrow.style.height = 16;
			arrow.style.paddingLeft = 0;
			arrow.style.paddingRight = 0;
			arrow.style.paddingTop = 0;
			arrow.style.paddingBottom = 0;
			arrow.style.marginTop = 0;
			arrow.style.marginBottom = 0;
			arrow.style.marginLeft = 0;
			arrow.style.marginRight = 2;
			arrow.style.borderTopWidth = 0;
			arrow.style.borderRightWidth = 0;
			arrow.style.borderBottomWidth = 0;
			arrow.style.borderLeftWidth = 0;
			arrow.style.backgroundColor = Color.clear;
			header.Add(arrow);

			var titleLabel = new Label(title);
			titleLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
			titleLabel.style.flexShrink = 1;
			titleLabel.style.overflow = Overflow.Hidden;
			titleLabel.tooltip = title;
			header.Add(titleLabel);

			if(state.HasValue) {
				header.Add(MakeBadge(state.Value.ToString(), StateColor(state.Value), stateAge));
			}
			else if(portValues.Count > 0) {
				header.Add(MakeBadge("Values", new Color(0.6f, 0.65f, 0.72f), 0));
			}

			header.Add(MakeSpacer());

			var goButton = new Button(() => GoToElement(nodeObject)) {
				text = "Go to",
				tooltip = "Highlight this node in the graph editor"
			};
			goButton.style.marginTop = 0;
			goButton.style.marginBottom = 0;
			goButton.style.marginLeft = 4;
			goButton.style.paddingLeft = 6;
			goButton.style.paddingRight = 6;
			goButton.style.height = 16;
			header.Add(goButton);
			nodeElement.Add(header);

			if(expanded) {
				foreach(var value in portValues) {
					nodeElement.Add(MakePortRow(value));
				}
			}

			valuesList.Add(nodeElement);
		}

		private static VisualElement MakePortRow(PortValueInfo info) {
			var row = new VisualElement();
			row.style.flexDirection = FlexDirection.Row;
			row.style.alignItems = Align.Center;
			row.style.paddingLeft = 20;
			row.style.paddingRight = 2;
			row.style.minHeight = 18;

			var portLabel = new Label(info.portName);
			portLabel.style.minWidth = 70;
			portLabel.style.maxWidth = 140;
			portLabel.style.flexShrink = 0;
			portLabel.style.overflow = Overflow.Hidden;
			portLabel.tooltip = info.portName;
			row.Add(portLabel);

			var typeLabel = new Label(info.typeName);
			typeLabel.style.minWidth = 60;
			typeLabel.style.flexShrink = 0;
			typeLabel.style.opacity = 0.6f;
			typeLabel.style.fontSize = 10;
			typeLabel.style.marginRight = 6;
			row.Add(typeLabel);

			var valueLabel = new Label(info.displayValue);
			valueLabel.style.flexGrow = 1;
			valueLabel.style.flexShrink = 1;
			valueLabel.style.overflow = Overflow.Hidden;
			valueLabel.tooltip = info.fullValue;
			row.Add(valueLabel);

			var copyButton = new Button(() => {
				EditorGUIUtility.systemCopyBuffer = info.fullValue;
			}) { text = "Copy", tooltip = "Copy value to clipboard" };
			copyButton.style.marginTop = 0;
			copyButton.style.marginBottom = 0;
			copyButton.style.marginLeft = 4;
			copyButton.style.paddingLeft = 6;
			copyButton.style.paddingRight = 6;
			copyButton.style.height = 16;
			row.Add(copyButton);

			return row;
		}

		private static VisualElement MakeBadge(string text, Color color, float age) {
			var badge = new VisualElement();
			badge.style.flexDirection = FlexDirection.Row;
			badge.style.alignItems = Align.Center;
			badge.style.marginLeft = 6;
			badge.style.paddingLeft = 5;
			badge.style.paddingRight = 5;
			badge.style.marginTop = 1;
			badge.style.marginBottom = 1;
			badge.style.borderTopLeftRadius = 8;
			badge.style.borderTopRightRadius = 8;
			badge.style.borderBottomLeftRadius = 8;
			badge.style.borderBottomRightRadius = 8;
			badge.style.backgroundColor = new Color(color.r, color.g, color.b, 0.2f);

			var label = new Label(text);
			label.style.fontSize = 10;
			label.style.color = color;
			badge.Add(label);

			if(age > staleValueSeconds) {
				var ageLabel = new Label($"{(int)age}s");
				ageLabel.style.fontSize = 9;
				ageLabel.style.marginLeft = 4;
				ageLabel.style.opacity = 0.6f;
				badge.Add(ageLabel);
			}
			return badge;
		}

		private static Color StateColor(StateType state) {
			switch(state) {
				case StateType.Success:
					return new Color(0.45f, 0.82f, 0.45f);
				case StateType.Failure:
					return new Color(0.95f, 0.45f, 0.45f);
				default:
					return new Color(0.4f, 0.68f, 0.98f);
			}
		}

		private static readonly Color InfoColor = new Color(0.42f, 0.65f, 0.95f);
		private static readonly Color WarnColor = new Color(0.95f, 0.72f, 0.35f);

		private static VisualElement MakeHelpBox(string message, Color accent) {
			var box = new VisualElement();
			box.style.marginTop = 4;
			box.style.marginBottom = 4;
			box.style.marginLeft = 4;
			box.style.marginRight = 4;
			box.style.paddingTop = 6;
			box.style.paddingBottom = 6;
			box.style.paddingLeft = 8;
			box.style.paddingRight = 8;
			box.style.backgroundColor = new Color(accent.r, accent.g, accent.b, 0.12f);
			box.style.borderLeftWidth = 3;
			box.style.borderLeftColor = new Color(accent.r, accent.g, accent.b, 0.8f);

			var label = new Label(message);
			label.style.whiteSpace = WhiteSpace.Normal;
			label.style.color = EditorGUIUtility.isProSkin
				? new Color(0.82f, 0.82f, 0.82f)
				: new Color(0.2f, 0.2f, 0.2f);
			box.Add(label);
			return box;
		}

		private static VisualElement MakeSpacer() {
			var spacer = new VisualElement();
			spacer.style.flexGrow = 1;
			return spacer;
		}

		private static void SetDisplay(VisualElement element, bool visible) {
			if(element != null) {
				element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
			}
		}

		private static string Truncate(string text, int maxLength) {
			if(string.IsNullOrEmpty(text) || text.Length <= maxLength) {
				return text ?? string.Empty;
			}
			return text.Substring(0, maxLength) + "…";
		}

		private static string FormatValue(object value) {
			try {
				if(value == null) {
					return "null";
				}
				if(value is string text) {
					return "\"" + text + "\"";
				}
				if(value is Type type) {
					return type.Name;
				}
				if(value is UnityEngine.Object unityObject) {
					return unityObject != null ? unityObject.name + " (" + unityObject.GetType().Name + ")" : "<destroyed object>";
				}
				if(value is IEnumerable enumerable) {
					var parts = new List<string>();
					int count = 0;
					foreach(var item in enumerable) {
						if(count >= 5) {
							parts.Add("…");
							break;
						}
						parts.Add(FormatSimpleValue(item));
						count++;
					}
					string suffix = parts.Count > 5 ? "+" : string.Empty;
					return value.GetType().Name + "[" + count + suffix + "] { " + string.Join(", ", parts) + " }";
				}
				return value.ToString();
			}
			catch(Exception) {
				return "<" + value.GetType().Name + ">";
			}
		}

		private static string FormatSimpleValue(object value) {
			if(value == null) {
				return "null";
			}
			if(value is string text) {
				return "\"" + text + "\"";
			}
			if(value is UnityEngine.Object unityObject) {
				return unityObject != null ? unityObject.name : "<destroyed object>";
			}
			string result;
			try {
				result = value.ToString();
			}
			catch(Exception) {
				result = value.GetType().Name;
			}
			return Truncate(result, 40);
		}

		private static string GetOwnerLabel(object owner) {
			if(owner == null) {
				return "None";
			}
			if(owner is Type type) {
				return type.Name;
			}
			if(owner is UnityEngine.Object unityObject) {
				return unityObject != null ? unityObject.name + " (" + unityObject.GetType().Name + ")" : "Destroyed object";
			}
			string text = null;
			try {
				text = owner.ToString();
			}
			catch(Exception) { }
			return string.IsNullOrEmpty(text) ? owner.GetType().Name : text;
		}

		private string GetBreakpointSignature() {
			var breakpoints = GraphDebug.Breakpoint.Get;
			if(breakpoints == null || breakpoints.Count == 0) {
				return string.Empty;
			}
			var builder = new StringBuilder();
			foreach(var pair in breakpoints.OrderBy(pair => pair.Key)) {
				builder.Append(pair.Key).Append(':');
				if(pair.Value != null) {
					foreach(var nodeId in pair.Value.OrderBy(id => id)) {
						builder.Append(nodeId).Append(',');
					}
				}
				builder.Append(';');
			}
			return builder.ToString();
		}

		private void EnsureGraphCache() {
			if(graphCache != null) {
				return;
			}
			graphCache = new Dictionary<int, IGraph>();
			try {
				foreach(var asset in GraphEditorUtility.FindAllGraphIncludingNestedGraphs()) {
					if(asset is IGraph graph) {
						try {
							int graphId = graph.GetGraphID();
							if(graphId != 0) {
								graphCache[graphId] = graph;
							}
						}
						catch(Exception ex) {
							LogErrorOnce(ex, "GraphDebugWindow.EnsureGraphCache.GetGraphID");
						}
					}
				}
			}
			catch(Exception ex) {
				LogErrorOnce(ex, "GraphDebugWindow.EnsureGraphCache");
			}
			foreach(var pair in knownGraphs) {
				if(pair.Value != null && !graphCache.ContainsKey(pair.Key)) {
					graphCache[pair.Key] = pair.Value;
				}
			}
		}

		private UGraphElement ResolveElement(int graphId, int nodeId) {
			EnsureGraphCache();
			if(graphCache.TryGetValue(graphId, out var graph)) {
				try {
					var element = graph.GraphData.GetElementByID(nodeId);
					if(element != null) {
						return element;
					}
				}
				catch(Exception ex) {
					LogErrorOnce(ex, "GraphDebugWindow.ResolveElement: " + graphId + ":" + nodeId);
				}
			}
			try {
				if(uNodeEditor.window?.graphData?.graph != null) {
					var current = uNodeEditor.window.graphData.graph;
					if(current.GetGraphID() == graphId) {
						var element = current.GraphData.GetElementByID(nodeId);
						if(element != null) {
							return element;
						}
					}
				}
			}
			catch(Exception ex) {
				LogErrorOnce(ex, "GraphDebugWindow.ResolveElement open: " + graphId + ":" + nodeId);
			}
			return null;
		}

		private string GetGraphName(int graphId) {
			if(graphId == 0) {
				return "Graph";
			}
			EnsureGraphCache();
			if(graphCache.TryGetValue(graphId, out var graph)) {
				string name = GetDisplayGraphName(graph);
				if(!string.IsNullOrEmpty(name)) {
					return name;
				}
			}
			if(lastHitElement != null && lastHitGraphId == graphId) {
				string name = GetDisplayGraphName(lastHitElement.graphContainer);
				if(!string.IsNullOrEmpty(name)) {
					return name;
				}
			}
			try {
				var current = uNodeEditor.window?.graphData?.graph;
				if(current != null && current.GetGraphID() == graphId) {
					string name = GetDisplayGraphName(current);
					if(!string.IsNullOrEmpty(name)) {
						return name;
					}
				}
			}
			catch(Exception) { }
			return "Graph #" + graphId;
		}

		private static string GetDisplayGraphName(IGraph graph) {
			if(graph == null) {
				return null;
			}
			try {
				string graphName = graph.GetGraphName();
				if(!string.IsNullOrEmpty(graphName)) {
					return graphName;
				}
			}
			catch(Exception) { }
			if(graph is UnityEngine.Object unityObject && unityObject != null) {
				return unityObject.name;
			}
			return null;
		}

		private static string GetElementTitle(UGraphElement element, int nodeId) {
			if(element == null) {
				return "#" + nodeId;
			}
			if(element is IPrettyName pretty) {
				return pretty.GetPrettyName();
			}
			return string.IsNullOrEmpty(element.name) ? "#" + nodeId : element.name;
		}

		private void LogErrorOnce(Exception ex, string context) {
			if(loggedErrors.Add(context)) {
				Debug.LogWarning("[uNode Debugger] " + context + ": " + ex.Message);
			}
		}
	}
}
