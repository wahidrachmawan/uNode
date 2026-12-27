using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace MaxyGames.UNode.Editors {
	public class ErrorCheckWindow : EditorWindow {
		public static ErrorCheckWindow window;
		[SerializeField]
		public static bool onlySelectedGraph = true;
		private ListView listView;
		private int _localUpdateID = -1;

		class ErrorData {
			public UGraphElementRef element;
			public ErrorMessage message;
			public string graphName;
		}

		static int _updateID;
		static List<ErrorData> allMessages = new List<ErrorData>();
		static List<ErrorData> errorMessages = new List<ErrorData>();
		static string searchText = string.Empty;
		static bool showErrors = true;
		static bool showWarnings = true;
		static ErrorData selectedData;

		[MenuItem("Tools/uNode/Error Check")]
		public static void ShowWindow() {
			window = (ErrorCheckWindow)GetWindow(typeof(ErrorCheckWindow));
			window.titleContent = new GUIContent("Error Check");
			window.minSize = new Vector2(320, 280);
			window.Show();
		}

		public static void UpdateErrorMessages() {
			_updateID++;
			allMessages.Clear();
			if(window == null)
				return;
			if(onlySelectedGraph) {
				var selectedGraph = uNodeEditor.window?.graphData.graph;
				if(selectedGraph != null) {
					CollectFromAnalyzer(selectedGraph);
					CollectFromCompiler(selectedGraph);
				}
			}
			else {
				foreach(var (key, map) in GraphEditorUtility.ErrorChecker.defaultAnalizer.graphErrors) {
					CollectFromAnalyzer(key);
				}
				foreach(var pair in CompileErrorUtility.GetAllErrors()) {
					if(pair.Key != null && pair.Value != null) {
						allMessages.Add(new ErrorData() {
							element = new UGraphElementRef(pair.Key),
							message = pair.Value,
							graphName = GetGraphName(pair.Key),
						});
					}
				}
			}
			ApplyFilters();
		}

		private static void CollectFromAnalyzer(IGraph graph) {
			if(graph == null)
				return;
			if(GraphEditorUtility.ErrorChecker.defaultAnalizer.graphErrors.TryGetValue(graph, out var map)) {
				foreach(var pair in map) {
					var data = pair.Value;
					var reference = new UGraphElementRef(pair.Key);
					foreach(var error in data.GetErrors()) {
						if(error == null) continue;
						allMessages.Add(new ErrorData() {
							element = reference,
							message = error,
							graphName = GetGraphName(pair.Key),
						});
					}
				}
			}
		}

		private static void CollectFromCompiler(IGraph graph) {
			foreach(var pair in CompileErrorUtility.GetErrors(graph)) {
				var reference = new UGraphElementRef(pair.Key);
				foreach(var error in pair.Value) {
					if(error == null) continue;
					allMessages.Add(new ErrorData() {
						element = reference,
						message = error,
						graphName = GetGraphName(pair.Key),
					});
				}
			}
		}

		private static void ApplyFilters() {
			errorMessages.Clear();
			string query = searchText == null ? string.Empty : searchText.Trim();
			foreach(var data in allMessages) {
				if(data.message == null) continue;
				if(data.message.type == InfoType.Error && !showErrors) continue;
				if(data.message.type == InfoType.Warning && !showWarnings) continue;
				if(query.Length > 0) {
					bool match = false;
					if(!string.IsNullOrEmpty(data.message.message) &&
						data.message.message.IndexOf(query, System.StringComparison.OrdinalIgnoreCase) >= 0) {
						match = true;
					}
					if(!match && !string.IsNullOrEmpty(data.graphName) &&
						data.graphName.IndexOf(query, System.StringComparison.OrdinalIgnoreCase) >= 0) {
						match = true;
					}
					if(!match && data.element.reference != null &&
						GetElementPath(data.element.reference).IndexOf(query, System.StringComparison.OrdinalIgnoreCase) >= 0) {
						match = true;
					}
					if(!match) continue;
				}
				errorMessages.Add(data);
			}
			_updateID++;
		}

		private static string GetGraphName(UGraphElement element) {
			if(element == null || element.graphContainer == null)
				return string.Empty;
			var graph = element.graphContainer;
			if(graph is Object obj && obj != null)
				return obj.name;
			return graph.ToString();
		}

		private void OnEnable() {
			window = this;
			UpdateErrorMessages();
			listView = new ListView(errorMessages,
				makeItem: () => {
					var ve = new VisualElement() {
						name = "list-element",
					};
					ve.style.paddingLeft = 5;
					ve.style.paddingRight = 5;
					ve.style.flexGrow = 1;
					ve.Add(new Label() {
						name = "element-label",
					});
					ve.Add(new Label() {
						name = "element-sub-label",
					});
					var detail = new Label() {
						name = "element-detail-label",
					};
					detail.style.whiteSpace = WhiteSpace.Normal;
					detail.style.opacity = 0.75f;
					ve.Add(detail);
					return ve;
				},
				bindItem: (ve, index) => {
					if(index < 0 || index >= errorMessages.Count)
						return;
					var data = errorMessages[index];
					var label = ve.Q<Label>("element-label");
					var sublabel = ve.Q<Label>("element-sub-label");
					var detail = ve.Q<Label>("element-detail-label");
					var lines = (data.message.message ?? string.Empty).Split('\n');
					label.text = lines.Length > 0 ? lines[0] : string.Empty;
					detail.text = lines.Length > 1 ? string.Join("\n", lines.Skip(1)).Trim() : string.Empty;
					detail.style.display = detail.text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
					bool isWarning = data.message.type == InfoType.Warning;
					label.style.color = isWarning ? new Color(0.9f, 0.75f, 0.2f) : new Color(0.95f, 0.4f, 0.4f);
					string path = GetElementPath(data.element.reference);
					sublabel.text = string.IsNullOrEmpty(data.graphName) ? path : $"{data.graphName}  >  {path}";
					if(data.message.autoFix != null) {
						sublabel.text += "   [double-click to fix]";
					}
				});
			listView.fixedItemHeight = 58;
			listView.selectionType = SelectionType.Single;
#if UNITY_2022_3_OR_NEWER
			listView.selectionChanged += SelectionChanged;
			listView.itemsChosen += ItemsChosen;
#else
			listView.onSelectionChange += SelectionChanged;
			listView.onItemsChosen += ItemsChosen;
#endif
			listView.showAlternatingRowBackgrounds = AlternatingRowBackground.All;
			listView.horizontalScrollingEnabled = true;
			listView.style.flexGrow = 1;

			var toolbar = new Toolbar();
			toolbar.Add(new ToolbarButton() {
				text = "Refresh",
				clickable = new Clickable(() => {
					UpdateErrorMessages();
				}),
			});
			var searchField = new ToolbarSearchField();
			searchField.style.minWidth = 120;
			searchField.style.flexGrow = 1;
			searchField.RegisterValueChangedCallback(evt => {
				searchText = evt.newValue;
				ApplyFilters();
			});
			toolbar.Add(searchField);
			toolbar.Add(new ToolbarSpacer() { flex = true });
			var errorsToggle = new ToolbarToggle() {
				text = "Errors",
			};
			errorsToggle.SetValueWithoutNotify(showErrors);
			errorsToggle.RegisterValueChangedCallback(evt => {
				showErrors = evt.newValue;
				ApplyFilters();
			});
			toolbar.Add(errorsToggle);
			var warningsToggle = new ToolbarToggle() {
				text = "Warnings",
			};
			warningsToggle.SetValueWithoutNotify(showWarnings);
			warningsToggle.RegisterValueChangedCallback(evt => {
				showWarnings = evt.newValue;
				ApplyFilters();
			});
			toolbar.Add(warningsToggle);
			var onlySelectedGraphBtn = new ToolbarToggle() {
				name = "only-selected-graph",
				text = "Only Selected Graph",
			};
			onlySelectedGraphBtn.SetValueWithoutNotify(onlySelectedGraph);
			onlySelectedGraphBtn.RegisterValueChangedCallback(evt => {
				onlySelectedGraph = evt.newValue;
				UpdateErrorMessages();
			});
			toolbar.Add(onlySelectedGraphBtn);
			rootVisualElement.Add(toolbar);
			rootVisualElement.Add(listView);
		}

		private static string GetElementPath(UGraphElement element, bool richText = false) {
			string path = null;
			if(element != null) {
				var current = element;
				while(current != null) {
					string str;
					if(richText && current is IRichName richName) {
						str = richName.GetRichName();
					} else if(current is IPrettyName prettyName) {
						str = prettyName.GetPrettyName();
					} else {
						str = current.name;
					}
					if(!string.IsNullOrEmpty(str)) {
						path = str + path.AddFirst(" > ");
					}
					current = current.parent;
				}
			}
			return path ?? string.Empty;
		}

		internal static List<(string name, Texture icon)> GetElementPathWithIcon(UGraphElement element, bool richText = false, bool fullPath = false) {
			var result = new List<(string, Texture)>();
			if(element != null) {
				var current = element;
				while(current != null) {
					if(!fullPath && current.parent == null) break;
					string str;
					if(richText && current is IRichName richName) {
						str = richName.GetRichName();
					}
					else if(current is IPrettyName prettyName) {
						str = prettyName.GetPrettyName();
					}
					else {
						str = current.name;
					}
					if(!string.IsNullOrEmpty(str)) {
						result.Insert(0, (str, uNodeEditorUtility.GetTypeIcon(current)));
					}
					current = current.parent;
				}
			}
			return result;
		}

		private static void SelectionChanged(IEnumerable<object> obj) {
			selectedData = obj.FirstOrDefault() as ErrorData;
		}

		private static void ItemsChosen(IEnumerable<object> obj) {
			var data = obj.FirstOrDefault() as ErrorData;
			if(data == null)
				return;
			if(data.message != null && data.message.autoFix != null) {
				var element = data.element.reference;
				if(element != null) {
					uNodeEditorUtility.RegisterUndo(element, "Auto Fix");
					ErrorMessage autoFix = data.message;
					GraphEditorUtility.ErrorChecker.ClearErrorMessages(element);
					CompileErrorUtility.Clear(element.graphContainer);
					autoFix.autoFix(Event.current != null ? Event.current.mousePosition : Vector2.zero);
					uNodeGUIUtility.GUIChanged(element, UIChangeType.Important);
					UpdateErrorMessages();
					if(element.graphContainer is UnityEngine.Object graphOwner) {
						uNodeEditor.RefreshEditorsFor(graphOwner);
					}
					else {
						uNodeEditor.RefreshEditor(false);
					}
				}
			}
			else {
				OpenElement(data.element.reference);
			}
		}

		private static void OpenElement(UGraphElement element) {
			if(element == null)
				return;
			if(element is NodeObject nodeObject && nodeObject != null) {
				uNodeEditor.Highlight(nodeObject);
				var graph = uNodeEditor.window?.graphEditor as UIElementGraph;
				if(graph?.graphView != null) {
					graph.graphView.Frame(new[] { nodeObject });
					graph.graphView.HighlightNodes(new[] { nodeObject });
				}
			}
			else {
				uNodeEditor.Open(element.graphContainer);
				uNodeEditor.window?.ChangeEditorSelection(element);
			}
		}

		private void Update() {
			if(_localUpdateID != _updateID) {
				_localUpdateID = _updateID;
				if(listView != null) {
					listView.itemsSource = errorMessages;
					listView.RefreshItems();
				}
			}
		}
	}
}
