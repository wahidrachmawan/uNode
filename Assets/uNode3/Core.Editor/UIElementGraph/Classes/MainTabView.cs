using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace MaxyGames.UNode.Editors {
	internal class MainTabView : VisualElement {
		private const string CompactClass = "is-compact";
		private const float CompactBreakpoint = 720f;
		private const int MaxRecentCount = 6;

		private class GraphEntry {
			public UnityEngine.Object asset;
			public IGraph graph;
			public string graphName;
			public string namespaceName;
			public string comment;
			public Texture icon;
			public string kind;
		}

		private readonly uNodeEditor window;

		private VisualElement contentRoot;
		private ScrollView rootScrollView;
		private ScrollView explorerScrollView;
		private VisualElement explorerScrollContent;
		private VisualElement sideColumn;
		private VisualElement selectionCardContent;
		private VisualElement recentCardContent;
		private ToolbarSearchField searchField;
		private Label searchPlaceholder;
		private Label explorerCountLabel;

		private readonly List<GraphEntry> entries = new List<GraphEntry>();
		private readonly Dictionary<string, bool> expandedNamespaces = new Dictionary<string, bool>();
		private UnityEngine.Object selectedAsset;
		private bool isSearching;

		public MainTabView(uNodeEditor window) {
			this.window = window;

			name = "main-tab";
			UIElementUtility.AddStyleSheet(this, "uNodeStyles/MainTab");

			rootScrollView = new ScrollView(ScrollViewMode.Vertical) {
				name = "main-tab-scroll"
			};
			rootScrollView.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
			rootScrollView.verticalScrollerVisibility = ScrollerVisibility.Hidden;
			contentRoot = rootScrollView.contentContainer;
			contentRoot.AddToClassList("main-tab-scroll-content");
			Add(rootScrollView);

			BuildHeader();
			BuildBody();

			RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
			RegisterCallback<AttachToPanelEvent>(OnAttach);
			RegisterCallback<DetachFromPanelEvent>(OnDetach);

			RefreshData();
			RefreshSelectionCard();
		}

		private void OnAttach(AttachToPanelEvent evt) {
			Selection.selectionChanged -= RefreshSelectionCard;
			Selection.selectionChanged += RefreshSelectionCard;
			RefreshSelectionCard();
			RebuildRecent();
		}

		private void OnDetach(DetachFromPanelEvent evt) {
			Selection.selectionChanged -= RefreshSelectionCard;
		}

		private void OnGeometryChanged(GeometryChangedEvent evt) {
			bool compact = evt.newRect.width < CompactBreakpoint;
			EnableInClassList(CompactClass, compact);
			if(rootScrollView != null) {
				rootScrollView.verticalScrollerVisibility = compact ? ScrollerVisibility.Auto : ScrollerVisibility.Hidden;
			}
		}

		private void BuildHeader() {
			var header = new VisualElement() {
				name = "main-tab-header"
			};
			header.AddToClassList("main-tab-header");

			var titleBlock = new VisualElement() {
				name = "main-tab-title-block"
			};
			titleBlock.AddToClassList("main-tab-title-block");

			var title = new Label("uNode") {
				name = "main-tab-title"
			};
			title.AddToClassList("main-tab-title");

			var subtitle = new Label("Visual scripting for Unity — open a graph or start something new.");
			subtitle.AddToClassList("main-tab-subtitle");

			titleBlock.Add(title);
			titleBlock.Add(subtitle);

			var actions = new VisualElement() {
				name = "main-tab-header-actions"
			};
			actions.AddToClassList("main-tab-header-actions");

			var newButton = new Button(() => GraphCreatorWindow.ShowWindow()) {
				text = "New Graph",
				name = "main-tab-new-button"
			};
			newButton.AddToClassList("main-tab-button");
			newButton.AddToClassList("primary");

			var openButton = new Button(() => uNodeEditor.OpenFilePanel(false, window)) {
				text = "Open Graph",
				name = "main-tab-open-button"
			};
			openButton.AddToClassList("main-tab-button");

			actions.Add(newButton);
			actions.Add(openButton);

			header.Add(titleBlock);
			header.Add(actions);
			contentRoot.Add(header);
		}

		private void BuildBody() {
			var body = new VisualElement() {
				name = "main-tab-body"
			};
			body.AddToClassList("main-tab-body");

			{ // Explorer
				var explorer = new VisualElement() {
					name = "main-tab-explorer"
				};
				explorer.AddToClassList("main-tab-card");
				explorer.AddToClassList("main-tab-explorer");

				var explorerHeader = new VisualElement() {
					name = "main-tab-explorer-header"
				};
				explorerHeader.AddToClassList("main-tab-card-header");

				var explorerTitle = new Label("Graphs");
				explorerTitle.AddToClassList("main-tab-card-title");

				explorerCountLabel = new Label();
				explorerCountLabel.AddToClassList("main-tab-card-subtitle");

				explorerHeader.Add(explorerTitle);
				explorerHeader.Add(explorerCountLabel);
				explorer.Add(explorerHeader);

				var searchRow = new VisualElement() {
					name = "main-tab-search-row"
				};
				searchRow.AddToClassList("main-tab-search-row");

				var searchContainer = new VisualElement() {
					name = "main-tab-search-container"
				};
				searchContainer.AddToClassList("main-tab-search-container");

				searchField = new ToolbarSearchField() {
					name = "main-tab-search"
				};
				searchPlaceholder = new Label("Search graphs...") {
					pickingMode = PickingMode.Ignore
				};
				searchPlaceholder.AddToClassList("main-tab-search-placeholder");
				searchField.RegisterValueChangedCallback(evt => {
					if(searchPlaceholder != null) {
						searchPlaceholder.style.display = string.IsNullOrEmpty(evt.newValue) ? DisplayStyle.Flex : DisplayStyle.None;
					}
					RebuildExplorer();
				});
				searchField.RegisterCallback<KeyDownEvent>(OnSearchKeyDown);

				searchContainer.Add(searchField);
				searchContainer.Add(searchPlaceholder);

				var refreshButton = new ToolbarButton(RefreshData) {
					text = "Refresh",
					name = "main-tab-refresh"
				};

				searchRow.Add(searchContainer);
				searchRow.Add(refreshButton);
				explorer.Add(searchRow);

				explorerScrollView = new ScrollView(ScrollViewMode.Vertical) {
					name = "main-tab-explorer-list"
				};
				explorerScrollView.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
				explorerScrollContent = explorerScrollView.contentContainer;
				explorerScrollContent.AddToClassList("main-tab-explorer-list-content");
				explorer.Add(explorerScrollView);

				body.Add(explorer);
			}

			sideColumn = new VisualElement() {
				name = "main-tab-side"
			};
			sideColumn.AddToClassList("main-tab-side");

			{ // Selection
				var selectionCard = CreateCard("Selection");
				selectionCardContent = new VisualElement() {
					name = "main-tab-selection-content"
				};
				selectionCardContent.AddToClassList("main-tab-card-content");
				selectionCard.Add(selectionCardContent);
			}

			{ // Recent
				var recentCard = CreateCard("Recent");
				recentCardContent = new VisualElement() {
					name = "main-tab-recent-content"
				};
				recentCardContent.AddToClassList("main-tab-card-content");
				recentCard.Add(recentCardContent);
			}

			body.Add(sideColumn);
			contentRoot.Add(body);
		}

		private VisualElement CreateCard(string title) {
			var card = new VisualElement();
			card.AddToClassList("main-tab-card");

			var header = new VisualElement();
			header.AddToClassList("main-tab-card-header");

			var titleLabel = new Label(title);
			titleLabel.AddToClassList("main-tab-card-title");
			header.Add(titleLabel);

			card.Add(header);
			sideColumn.Add(card);
			return card;
		}

		public void RefreshData() {
			RebuildEntries();
			RebuildExplorer();
			RebuildRecent();
		}

		private void RebuildEntries() {
			entries.Clear();
			var seen = new HashSet<UnityEngine.Object>();
			var assets = GraphEditorUtility.FindAllGraphAssets();
			foreach(var asset in assets) {
				if(asset == null)
					continue;
				if(asset is IScriptGraph scriptGraph) {
					if(scriptGraph.TypeList == null)
						continue;
					foreach(var type in scriptGraph.TypeList) {
						if(type is IGraph graph) {
							AddEntry(graph, seen);
						}
					}
				}
				else if(asset is IGraph graph) {
					AddEntry(graph, seen);
				}
			}
		}

		private void AddEntry(IGraph graph, HashSet<UnityEngine.Object> seen) {
			var asset = graph as UnityEngine.Object;
			if(asset == null || !seen.Add(asset))
				return;
			string namespaceName = graph is MacroGraph ? "Macro" : graph.GetGraphNamespace();
			if(string.IsNullOrEmpty(namespaceName)) {
				namespaceName = "global";
			}
			string comment = graph.GraphData != null ? graph.GraphData.comment : null;
			entries.Add(new GraphEntry() {
				asset = asset,
				graph = graph,
				graphName = graph is IScriptGraphType scriptType ? scriptType.GetDisplayTypeName() : graph.GetGraphName(),
				namespaceName = namespaceName,
				comment = comment,
				icon = uNodeEditorUtility.GetTypeIcon(asset),
				kind = GetGraphKind(graph)
			});
		}

		private static string GetGraphKind(IGraph graph) {
			if(graph is MacroGraph)
				return "Macro";
			if(graph is IClassGraph classGraph) {
				return classGraph.InheritType == typeof(ValueType) ? "Struct" : "Class";
			}
			return "Graph";
		}

		private bool IsNamespaceExpanded(string namespaceName) {
			if(expandedNamespaces.TryGetValue(namespaceName, out bool expanded))
				return expanded;
			return true;
		}

		private void RebuildExplorer() {
			if(explorerScrollContent == null)
				return;
			explorerScrollContent.Clear();

			string search = (searchField?.value ?? string.Empty).Trim();
			isSearching = search.Length > 0;

			IEnumerable<GraphEntry> filtered = entries;
			if(isSearching) {
				filtered = entries.Where(e =>
					Contains(e.graphName, search) ||
					Contains(e.namespaceName, search) ||
					Contains(e.comment, search));
			}
			var groups = filtered
				.GroupBy(e => e.namespaceName)
				.OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
				.ToList();

			int total = groups.Sum(g => g.Count());
			if(explorerCountLabel != null) {
				explorerCountLabel.text = isSearching ? $"{total} of {entries.Count} graphs" : $"{entries.Count} graphs";
			}

			if(total == 0) {
				var empty = new Label(isSearching ? "No graphs match your search." : "No uNode graphs in this project yet. Use New Graph to create one.");
				empty.AddToClassList("main-tab-empty");
				explorerScrollContent.Add(empty);
				return;
			}

			foreach(var group in groups) {
				bool expanded = isSearching || IsNamespaceExpanded(group.Key);

				var header = new VisualElement();
				header.AddToClassList("main-tab-group-header");

				var arrow = new Label(expanded ? "▾" : "▸");
				arrow.AddToClassList("main-tab-group-arrow");
				arrow.pickingMode = PickingMode.Ignore;

				var namespaceLabel = new Label(group.Key);
				namespaceLabel.AddToClassList("main-tab-group-name");
				namespaceLabel.pickingMode = PickingMode.Ignore;

				var countLabel = new Label(group.Count().ToString());
				countLabel.AddToClassList("main-tab-group-count");
				countLabel.pickingMode = PickingMode.Ignore;

				header.Add(arrow);
				header.Add(namespaceLabel);
				header.Add(countLabel);

				if(!isSearching) {
					string key = group.Key;
					header.AddManipulator(new Clickable(_ => {
						expandedNamespaces[key] = !IsNamespaceExpanded(key);
						RebuildExplorer();
					}));
				}

				explorerScrollContent.Add(header);

				if(!expanded)
					continue;

				foreach(var entry in group.OrderBy(e => e.graphName, StringComparer.OrdinalIgnoreCase)) {
					explorerScrollContent.Add(CreateGraphRow(entry));
				}
			}
		}

		private static bool Contains(string value, string search) {
			return !string.IsNullOrEmpty(value) && value.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
		}

		private VisualElement CreateGraphRow(GraphEntry entry) {
			var row = new VisualElement();
			row.AddToClassList("main-tab-graph-row");
			if(entry.asset == selectedAsset) {
				row.AddToClassList("selected");
			}
			row.userData = entry;
			row.focusable = true;
			row.tooltip = string.IsNullOrEmpty(entry.comment) ? entry.namespaceName + "." + entry.graphName : entry.comment;

			var icon = new Image() {
				image = entry.icon,
				pickingMode = PickingMode.Ignore
			};
			icon.AddToClassList("main-tab-row-icon");

			var nameLabel = new Label(entry.graphName) {
				pickingMode = PickingMode.Ignore
			};
			nameLabel.AddToClassList("main-tab-row-name");

			var kindLabel = new Label(entry.kind) {
				pickingMode = PickingMode.Ignore
			};
			kindLabel.AddToClassList("main-tab-row-badge");

			row.Add(icon);
			row.Add(nameLabel);
			row.Add(kindLabel);

			row.RegisterCallback<MouseDownEvent>(evt => {
				if(evt.button != 0)
					return;
				selectedAsset = entry.asset;
				UpdateRowSelection();
				if(evt.clickCount == 2) {
					OpenEntry(entry);
					evt.StopPropagation();
				}
				else {
					row.Focus();
				}
			});

			row.RegisterCallback<KeyDownEvent>(evt => {
				if(evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter) {
					OpenEntry(entry);
					evt.StopPropagation();
				}
				else if(evt.keyCode == KeyCode.DownArrow) {
					MoveSelection(1);
					evt.StopPropagation();
				}
				else if(evt.keyCode == KeyCode.UpArrow) {
					MoveSelection(-1);
					evt.StopPropagation();
				}
				else if(evt.keyCode == KeyCode.Escape && isSearching) {
					searchField.value = string.Empty;
					searchField.Focus();
					evt.StopPropagation();
				}
			});

			row.AddManipulator(new ContextualMenuManipulator(evt => {
				evt.menu.AppendAction("Open", _ => OpenEntry(entry), DropdownMenuAction.AlwaysEnabled);
				evt.menu.AppendSeparator("");
				evt.menu.AppendAction("Reveal in Project", _ => RevealEntry(entry), DropdownMenuAction.AlwaysEnabled);
				evt.menu.AppendAction("Copy Path", _ => {
					var path = AssetDatabase.GetAssetPath(entry.asset);
					if(!string.IsNullOrEmpty(path)) {
						EditorGUIUtility.systemCopyBuffer = path;
					}
				}, DropdownMenuAction.AlwaysEnabled);
			}));

			return row;
		}

		private void UpdateRowSelection() {
			if(explorerScrollContent == null)
				return;
			foreach(var child in explorerScrollContent.Children()) {
				if(child.ClassListContains("main-tab-graph-row")) {
					child.EnableInClassList("selected", child.userData is GraphEntry entry && entry.asset == selectedAsset);
				}
			}
		}

		private void OnSearchKeyDown(KeyDownEvent evt) {
			if(evt.keyCode == KeyCode.DownArrow) {
				MoveSelection(1);
				evt.StopPropagation();
			}
			else if(evt.keyCode == KeyCode.UpArrow) {
				MoveSelection(-1);
				evt.StopPropagation();
			}
			else if(evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter) {
				OpenSelected();
				evt.StopPropagation();
			}
			else if(evt.keyCode == KeyCode.Escape && !string.IsNullOrEmpty(searchField.value)) {
				searchField.value = string.Empty;
				evt.StopPropagation();
			}
		}

		private void MoveSelection(int delta) {
			if(explorerScrollContent == null)
				return;
			var rows = new List<VisualElement>();
			foreach(var child in explorerScrollContent.Children()) {
				if(child.ClassListContains("main-tab-graph-row")) {
					rows.Add(child);
				}
			}
			if(rows.Count == 0)
				return;
			int current = rows.FindIndex(r => r.userData is GraphEntry entry && entry.asset == selectedAsset);
			int next = current < 0 ? (delta >= 0 ? 0 : rows.Count - 1) : Mathf.Clamp(current + delta, 0, rows.Count - 1);
			var row = rows[next];
			if(row.userData is GraphEntry selectedEntry) {
				selectedAsset = selectedEntry.asset;
			}
			UpdateRowSelection();
			row.Focus();
			explorerScrollView?.ScrollTo(row);
		}

		private void OpenSelected() {
			if(selectedAsset == null)
				return;
			OpenEntry(entries.FirstOrDefault(e => e.asset == selectedAsset));
		}

		private static void OpenEntry(GraphEntry entry) {
			if(entry == null || entry.graph == null)
				return;
			uNodeEditor.Open(entry.graph);
		}

		private static void RevealEntry(GraphEntry entry) {
			if(entry == null || entry.asset == null)
				return;
			string path = AssetDatabase.GetAssetPath(entry.asset);
			var asset = !string.IsNullOrEmpty(path) ? AssetDatabase.LoadMainAssetAtPath(path) : null;
			var target = asset != null ? asset : entry.asset;
			EditorGUIUtility.PingObject(target);
			Selection.activeObject = target;
		}

		private void RefreshSelectionCard() {
			if(selectionCardContent == null)
				return;
			selectionCardContent.Clear();

			var gameObject = Selection.activeGameObject;
			if(gameObject == null) {
				var hint = new Label("Select a GameObject in the Hierarchy to create or edit a scene graph.");
				hint.AddToClassList("main-tab-hint");
				selectionCardContent.Add(hint);
				return;
			}

			var objectRow = new VisualElement() {
				name = "main-tab-selection-object"
			};
			objectRow.AddToClassList("main-tab-selection-object");

			var icon = new Image() {
				image = EditorGUIUtility.GetIconForObject(gameObject),
				pickingMode = PickingMode.Ignore
			};
			icon.AddToClassList("main-tab-selection-icon");

			var nameLabel = new Label(gameObject.name) {
				pickingMode = PickingMode.Ignore
			};
			nameLabel.AddToClassList("main-tab-selection-name");

			objectRow.Add(icon);
			objectRow.Add(nameLabel);
			selectionCardContent.Add(objectRow);

			if(uNodeEditorUtility.IsPrefab(gameObject)) {
				var comp = gameObject.GetComponent<IInstancedGraph>();
				if(comp != null && comp.OriginalGraph != null) {
					var editButton = new Button(() => uNodeEditor.Open(comp.OriginalGraph)) {
						text = "Edit Graph"
					};
					editButton.AddToClassList("main-tab-button");
					selectionCardContent.Add(editButton);

					var note = new Label("Prefab instances are edited through their original graph.");
					note.AddToClassList("main-tab-hint");
					selectionCardContent.Add(note);
				}
				else {
					var note = new Label("This prefab instance has no uNode graph to edit.");
					note.AddToClassList("main-tab-hint");
					selectionCardContent.Add(note);
				}
			}
			else {
				var createButton = new Button(() => {
					var graph = gameObject.AddComponent<GraphComponent>();
					uNodeEditor.Open(graph);
				}) {
					text = "Create from Selection"
				};
				createButton.AddToClassList("main-tab-button");
				createButton.AddToClassList("primary");
				selectionCardContent.Add(createButton);

				var note = new Label("Adds a uNode Graph Component to the selected object and opens it.");
				note.AddToClassList("main-tab-hint");
				selectionCardContent.Add(note);
			}
		}

		private void RebuildRecent() {
			if(recentCardContent == null)
				return;
			recentCardContent.Clear();

			int shown = 0;
			foreach(var obj in uNodeEditor.FindLastOpenedGraphs()) {
				if(obj is not IGraph graph)
					continue;
				var row = new VisualElement() {
					userData = graph
				};
				row.AddToClassList("main-tab-recent-row");
				row.focusable = true;

				var icon = new Image() {
					image = uNodeEditorUtility.GetTypeIcon(obj),
					pickingMode = PickingMode.Ignore
				};
				icon.AddToClassList("main-tab-row-icon");

				var nameLabel = new Label(graph is IScriptGraphType scriptType ? scriptType.GetDisplayTypeName() : graph.GetGraphName()) {
					pickingMode = PickingMode.Ignore
				};
				nameLabel.AddToClassList("main-tab-row-name");

				row.Add(icon);
				row.Add(nameLabel);
				row.AddManipulator(new Clickable(_ => uNodeEditor.Open(graph)));
				row.RegisterCallback<KeyDownEvent>(evt => {
					if(evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter) {
						uNodeEditor.Open(graph);
						evt.StopPropagation();
					}
				});

				recentCardContent.Add(row);

				shown++;
				if(shown >= MaxRecentCount)
					break;
			}

			if(shown == 0) {
				var hint = new Label("No recent graphs yet.");
				hint.AddToClassList("main-tab-hint");
				recentCardContent.Add(hint);
				return;
			}

			var clearButton = new Button(() => {
				uNodeEditor.ClearLastOpenedGraphs();
				RebuildRecent();
			}) {
				text = "Clear Recent"
			};
			clearButton.AddToClassList("main-tab-link");
			recentCardContent.Add(clearButton);
		}
	}
}
