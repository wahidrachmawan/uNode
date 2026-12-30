using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEngine.UIElements;
using UnityEditor.UIElements;
using System;
using System.Linq;
using System.Xml;
using System.Reflection;

namespace MaxyGames.UNode.Editors {
	public class AutoCompleteWindow : EditorWindow {
		#region Styles
		private static class Styles {
			public static readonly GUIStyle textAreaStyle;

			// Default background Color(0.76f, 0.76f, 0.76f)
			private static readonly Color bgColorLightSkin = new Color(0.87f, 0.87f, 0.87f);
			// Default background Color(0.22f, 0.22f, 0.22f)
			private static readonly Color bgColorDarkSkin = new Color(0.2f, 0.2f, 0.2f);
			// Default text Color(0.0f, 0.0f, 0.0f)
			private static readonly Color textColorLightSkin = new Color(0.0f, 0.0f, 0.0f);
			// Default text Color(0.706f, 0.706f, 0.706f)
			private static readonly Color textColorDarkSkin = new Color(0.706f, 0.706f, 0.706f);

			private static Texture2D _backgroundTexture;
			public static Texture2D backgroundTexture {
				get {
					if(_backgroundTexture == null) {
						_backgroundTexture = new Texture2D(1, 1, TextureFormat.RGBA32, false, true);
						_backgroundTexture.SetPixel(0, 0, EditorGUIUtility.isProSkin ? bgColorDarkSkin : bgColorLightSkin);
						_backgroundTexture.Apply();
					}
					return _backgroundTexture;
				}
			}

			static Styles() {
				textAreaStyle = new GUIStyle(EditorStyles.textArea);
				textAreaStyle.padding = new RectOffset();

				var style = textAreaStyle.focused;
				style.background = backgroundTexture;
				style.textColor = EditorGUIUtility.isProSkin ? textColorDarkSkin : textColorLightSkin;

				textAreaStyle.focused = style;
				textAreaStyle.active = style;
				textAreaStyle.onActive = style;
				textAreaStyle.hover = style;
				textAreaStyle.normal = style;
				textAreaStyle.onNormal = style;
			}
		}
		#endregion

		#region Create Window
		public static AutoCompleteWindow CreateWindow(Rect position, Func<CompletionInfo[], bool> onConfirm, CompletionEvaluator.CompletionSetting setting = null, string initialText = null, int caretIndex = -1) {
			var window = CreateInstance(typeof(AutoCompleteWindow)) as AutoCompleteWindow;
			window.windowMode = CompletionWindowMode.Command;
			window.onConfirm = onConfirm;
			window.initialText = initialText;
			window.initialCaretIndex = caretIndex;
			window.completionEvaluator = setting != null ? new CompletionEvaluator(setting) : new CompletionEvaluator();
			window.ShowAsDropDown(position, new Vector2(200, 100));
			return window;
		}

		public static AutoCompleteWindow CreateWindow(Vector2 position, Func<CompletionInfo[], bool> onConfirm, CompletionEvaluator.CompletionSetting setting = null, string initialText = null, int caretIndex = -1) {
			var window = CreateInstance(typeof(AutoCompleteWindow)) as AutoCompleteWindow;
			window.windowMode = CompletionWindowMode.Command;
			window.onConfirm = onConfirm;
			window.initialText = initialText;
			window.initialCaretIndex = caretIndex;
			window.completionEvaluator = setting != null ? new CompletionEvaluator(setting) : new CompletionEvaluator();
			Vector2 windowSize = new Vector2(300, 20);
			window.ShowAsDropDown(WindowUtility.MousePosToRect(position, Vector2.zero), windowSize);
			return window;
		}

		/// <summary>
		/// Opens the completion window as a text editor: the text field starts with <paramref name="initialText"/>
		/// and the caret at <paramref name="caretIndex"/>; <paramref name="onApply"/> receives the edited text and caret.
		/// </summary>
		public static AutoCompleteWindow CreateTextWindow(Rect position, string initialText, int caretIndex, Func<string, int, bool> onApply, CompletionEvaluator.CompletionSetting setting, bool multiline = false) {
			var window = CreateInstance(typeof(AutoCompleteWindow)) as AutoCompleteWindow;
			window.windowMode = CompletionWindowMode.TextEdit;
			window.onApplyText = onApply;
			window.initialText = initialText ?? string.Empty;
			window.initialCaretIndex = caretIndex;
			window.multiline = multiline;
			window.completionEvaluator = setting != null ? new CompletionEvaluator(setting) : new CompletionEvaluator();
			window.ShowAsDropDown(position, new Vector2(200, multiline ? 80 : 100));
			return window;
		}
		#endregion

		public enum CompletionWindowMode {
			Command,
			TextEdit,
		}

		private TooltipWindow tooltipWindow;
		private Func<CompletionInfo[], bool> onConfirm;

		private TextEditor textEditor;

		private CompletionEvaluator completionEvaluator;
		private CompletionInfo[] completions;
		private CompletionInfo selectedCompletion;

		private TextField textField;
		private TreeView treeView;
		private Label emptyLabel;

		private float currentHeight;
		private float currentWidth;
		private float targetWidth = 260f;
		private float height = 200;
		private int overrideIndex;
		private List<CompletionInfo> memberPaths;
		private int newOverrideIndex;
		private bool needUpdateTooltip;
		private bool showCompletionList;
		private bool showEmptyState;
		private bool isClosed;
		private string lastCompletedText;

		private CompletionWindowMode windowMode = CompletionWindowMode.Command;
		private Func<string, int, bool> onApplyText;
		private string initialText;
		private int initialCaretIndex = -1;
		private bool multiline;
		private VisualElement footer;

		private void OnEnable() {
			isClosed = false;
		}
		private void OnDisable() {
			isClosed = true;
			completionEvaluator?.StopCompletionWorker();
			if(tooltipWindow != null) {
				tooltipWindow.Close();
			}
		}

		private void OnGUI() {
			if(textField == null) {
				return;
			}
			if(Event.current.type == EventType.Repaint) {
				height = Mathf.Max(textField.layout.height, 20);
				if(footer != null) {
					height += 20;
				}
				try {
					if(showCompletionList && completions?.Length > 0 && treeView != null) {
						height += treeView.fixedItemHeight * completions.Length + 20;
					} else if(showEmptyState) {
						height += 24;
					}
				} catch { }
				height = Mathf.Min(Mathf.Max(height, 20), 400);
				float width = Mathf.Max(targetWidth, 220f);
				if(currentHeight != height || Mathf.Abs(currentWidth - width) > 0.5f) {
					bool grow = height > currentHeight;
					currentHeight = height;
					currentWidth = width;
					if(grow) {
						maxSize = new Vector2(width, 400);
						minSize = new Vector2(width, height);
					}
					else {
						minSize = new Vector2(width, 20);
						maxSize = new Vector2(width, height);
					}
					if(Mathf.Abs(position.width - width) > 0.5f) {
						position = new Rect(position.x, position.y, width, position.height);
					}
				}
			}
			if(textField.focusController.focusedElement != textField && (windowMode == CompletionWindowMode.TextEdit || string.IsNullOrEmpty(textField.text) == false)) {
				textField.Focus();
				if(windowMode == CompletionWindowMode.TextEdit) {
					int caret = textField.cursorIndex;
					if(caret < 0 || caret > textField.text.Length) {
						caret = textField.text.Length;
					}
					textField.cursorIndex = caret;
					textField.selectIndex = caret;
				}
				else {
					textField.cursorIndex = textField.text.Length;
				}
			}
			if(needUpdateTooltip) {
				DoUpdateTooltip();
			}
		}

		private bool OnAutocompleteConfirm() {
			var confirmedInput = selectedCompletion;
			if(confirmedInput == null && completions?.Length > 0) {
				confirmedInput = completions[0];
			}
			if(confirmedInput == null) {
				return false;
			}
			var text = textField.text ?? string.Empty;
			int caretIndex = textField.cursorIndex;
			if(caretIndex < 0 || caretIndex > text.Length) {
				caretIndex = text.Length;
			}
			var result = CompletionInsertion.Apply(text, caretIndex, confirmedInput);
			if(!result.changed) {
				if(windowMode == CompletionWindowMode.TextEdit) {
					if(multiline) {
						return false;
					}
					ApplyText();
					return true;
				}
				if(onConfirm != null) {
					completionEvaluator.Evaluate(memberPaths, confirmedInput, (infos) => {
						if(onConfirm(infos)) {
							Close();
						}
					});
				}
				return true;
			}
			textField.value = result.text;
			textField.cursorIndex = result.caretIndex;
			textField.selectIndex = result.caretIndex;
			return true;
		}

		private void ApplyText() {
			if(windowMode != CompletionWindowMode.TextEdit || onApplyText == null) {
				return;
			}
			string text = textField != null ? textField.text ?? string.Empty : string.Empty;
			int caret = textField != null ? textField.cursorIndex : text.Length;
			if(caret < 0 || caret > text.Length) {
				caret = text.Length;
			}
			if(onApplyText(text, caret)) {
				Close();
			}
		}


		private void OnAutocompleteConfirmPlainText() {
			if(onConfirm == null || memberPaths == null || memberPaths.Count == 0) {
				return;
			}
			if(!string.Equals(textField.text, lastCompletedText, StringComparison.Ordinal)) {
				return;
			}
			var path = new List<CompletionInfo>(memberPaths);
			while(path.Count > 0 && path[path.Count - 1].kind == CompletionKind.None) {
				path.RemoveAt(path.Count - 1);
			}
			if(path.Count == 0) {
				return;
			}
			if(onConfirm(path.ToArray())) {
				Close();
			}
		}


		private void CreateGUI() {
			var root = rootVisualElement;
			root.RegisterCallback<FocusOutEvent>(evt => {
				var related = evt.relatedTarget as VisualElement;
				if(related != null && !root.Contains(related)) {
					Close();
				}
			}, TrickleDown.TrickleDown);
			root.RegisterCallback<KeyDownEvent>(evt => {
				if(evt.keyCode == KeyCode.Escape) {
					Close();
					evt.StopImmediatePropagation();
#pragma warning disable CS0618 // Type or member is obsolete
					evt.PreventDefault();
#pragma warning restore CS0618 // Type or member is obsolete
					return;
				}
				if(evt.keyCode == KeyCode.Space && evt.ctrlKey) {
					RequestCompletions(textField != null ? textField.text : string.Empty);
					evt.StopImmediatePropagation();
#pragma warning disable CS0618 // Type or member is obsolete
					evt.PreventDefault();
#pragma warning restore CS0618 // Type or member is obsolete
					return;
				}
				bool overloadUp = evt.altKey && evt.keyCode == KeyCode.UpArrow;
				bool overloadDown = evt.altKey && evt.keyCode == KeyCode.DownArrow;
				if(overloadUp || overloadDown) {
					if(overloadUp) {
						newOverrideIndex--;
						if(newOverrideIndex < 0) {
							newOverrideIndex = 0;
						}
					}
					else {
						newOverrideIndex++;
					}
					UpdateTooltip();
					evt.StopImmediatePropagation();
#pragma warning disable CS0618 // Type or member is obsolete
					evt.PreventDefault();
#pragma warning restore CS0618 // Type or member is obsolete
					return;
				}
				bool listVisible = showCompletionList && completions?.Length > 0 && selectedCompletion != null;
				bool navigateList = selectedCompletion != null && completions != null && (windowMode != CompletionWindowMode.TextEdit || listVisible);
				if(navigateList) {
					var index = Array.IndexOf(completions, selectedCompletion);
					if(index >= 0) {
						switch(evt.keyCode) {
							case KeyCode.UpArrow:
								index = index > 0 ? index - 1 : completions.Length - 1;
								selectedCompletion = completions[index];
								newOverrideIndex = 0;
								treeView.RefreshItems();
								treeView.ScrollToItem(index);
								UpdateTooltip();
								break;
							case KeyCode.DownArrow:
								index = index + 1 < completions.Length ? index + 1 : 0;
								selectedCompletion = completions[index];
								newOverrideIndex = 0;
								treeView.RefreshItems();
								treeView.ScrollToItem(index);
								UpdateTooltip();
								break;
							case KeyCode.PageUp:
								index = Mathf.Max(0, index - 10);
								selectedCompletion = completions[index];
								newOverrideIndex = 0;
								treeView.RefreshItems();
								treeView.ScrollToItem(index);
								UpdateTooltip();
								break;
							case KeyCode.PageDown:
								index = Mathf.Min(completions.Length - 1, index + 10);
								selectedCompletion = completions[index];
								newOverrideIndex = 0;
								treeView.RefreshItems();
								treeView.ScrollToItem(index);
								UpdateTooltip();
								break;
							case KeyCode.Home:
								index = 0;
								selectedCompletion = completions[index];
								newOverrideIndex = 0;
								treeView.RefreshItems();
								treeView.ScrollToItem(index);
								UpdateTooltip();
								break;
							case KeyCode.End:
								index = completions.Length - 1;
								selectedCompletion = completions[index];
								newOverrideIndex = 0;
								treeView.RefreshItems();
								treeView.ScrollToItem(index);
								UpdateTooltip();
								break;
						}
					}
				}
				else if(windowMode != CompletionWindowMode.TextEdit) {
					switch(evt.keyCode) {
						case KeyCode.UpArrow:
							newOverrideIndex--;
							if(newOverrideIndex < 0) {
								newOverrideIndex = 0;
							}
							UpdateTooltip();
							break;
						case KeyCode.DownArrow:
							newOverrideIndex++;
							UpdateTooltip();
							break;
					}
				}
				bool applyShortcut = windowMode == CompletionWindowMode.TextEdit &&
					(evt.ctrlKey || evt.commandKey) &&
					(evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter);
				if(applyShortcut) {
					ApplyText();
					StopKeyEvent(evt);
					return;
				}
				bool confirmKey = evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter || evt.keyCode == KeyCode.Tab;
				bool consumeKey = false;
				if(confirmKey) {
					if(windowMode == CompletionWindowMode.TextEdit) {
						if(completions?.Length > 0) {
							bool handled = OnAutocompleteConfirm();
							if(handled) {
								consumeKey = true;
							}
							else if(multiline && evt.keyCode != KeyCode.Tab) {
								//Let Enter insert a newline when there is nothing to accept.
								consumeKey = false;
							}
							else {
								consumeKey = true;
							}
						}
						else if(multiline) {
							//Enter inserts a newline; consume Tab so focus stays in the text field.
							consumeKey = evt.keyCode == KeyCode.Tab;
						}
						else {
							ApplyText();
							consumeKey = true;
						}
					}
					else {
						if(completions?.Length > 0) {
							OnAutocompleteConfirm();
						}
						else {
							OnAutocompleteConfirmPlainText();
						}
						consumeKey = true;
					}
				}
				bool navigationKey = evt.keyCode == KeyCode.UpArrow || evt.keyCode == KeyCode.DownArrow || evt.keyCode == KeyCode.PageUp || evt.keyCode == KeyCode.PageDown || evt.keyCode == KeyCode.Home || evt.keyCode == KeyCode.End;
				bool consumeNavigation = navigationKey && (windowMode != CompletionWindowMode.TextEdit || listVisible);
				if(consumeKey || consumeNavigation) {
					StopKeyEvent(evt);
				}
			}, TrickleDown.TrickleDown);
			textField = new TextField();
			if(multiline) {
				textField.multiline = true;
				textField.style.minHeight = 64;
				textField.style.maxHeight = 140;
				textField.style.whiteSpace = WhiteSpace.Normal;
			}
			root.Add(textField);
			textField.RegisterValueChangedCallback(TextChanged);
			string startText = initialText ?? string.Empty;
			int startCaret = initialCaretIndex < 0 || initialCaretIndex > startText.Length ? startText.Length : initialCaretIndex;
			if(startText.Length > 0) {
				textField.SetValueWithoutNotify(startText);
			}
			textField.cursorIndex = startCaret;
			textField.selectIndex = startCaret;
			textField.Focus();
			treeView = new TreeView(() => {
				var element = new VisualElement();
				element.style.flexDirection = FlexDirection.Row;
				return element;
			}, (element, index) => {
				if(completions == null || index < 0 || index >= completions.Length) {
					return;
				}
				var completion = completions[index];

				//Cleanup
				foreach(var child in element.Children().ToArray()) {
					child.RemoveFromHierarchy();
				}
				var root = new VisualElement();
				root.style.flexDirection = FlexDirection.Row;
				root.StretchToParentWidth();
				root.RegisterCallback<MouseDownEvent>(evt => {
					selectedCompletion = completion;
					newOverrideIndex = 0;
					treeView.RefreshItems();
					UpdateTooltip();
					if(textField != null) {
						textField.Focus();
					}
					if(evt.clickCount == 2) {
						OnAutocompleteConfirm();
					}
				});
				element.Add(root);

				if(completion == selectedCompletion) {
					GUISkin guiSkin = EditorGUIUtility.GetBuiltinSkin(EditorSkin.Inspector);
					root.style.backgroundColor = guiSkin.settings.selectionColor;
				}
				else {
					root.RegisterCallback<MouseEnterEvent>(evt => {
						if(selectedCompletion != completion) {
							root.style.backgroundColor = new Color(1f, 1f, 1f, 0.08f);
						}
					});
					root.RegisterCallback<MouseLeaveEvent>(evt => {
						if(selectedCompletion != completion) {
							root.style.backgroundColor = Color.clear;
						}
					});
				}
				Texture icon = null;
				var label = new Label();
				label.text = completions[index].name;
				if(completion.isIndexer) {
					label.text = "this[]";
				}
				else if(completion.kind == CompletionKind.Type && completion.genericArity > 0) {
					label.text += "<" + new string(',', completion.genericArity - 1) + ">";
				}
				label.style.marginLeft = 4;
				label.style.flexGrow = 1;
				label.style.unityTextAlign = TextAnchor.MiddleLeft;
				label.style.overflow = Overflow.Hidden;
				label.style.textOverflow = TextOverflow.Ellipsis;
				if(completion.kind == CompletionKind.Type) {
					var type = completion.member as Type;
					if(type.IsClass) {
						icon = uNodeEditorUtility.GetTypeIcon(typeof(TypeIcons.ClassIcon));
					}
					else if(type.IsInterface) {
						icon = uNodeEditorUtility.GetTypeIcon(typeof(TypeIcons.InterfaceIcon));
					}
					else if(type.IsEnum) {
						icon = uNodeEditorUtility.GetTypeIcon(typeof(TypeIcons.EnumIcon));
					}
					else {
						icon = uNodeEditorUtility.GetTypeIcon(typeof(TypeIcons.StructureIcon));
					}
				}
				else {
					switch(completion.kind) {
						case CompletionKind.Namespace:
							icon = uNodeEditorUtility.GetTypeIcon(typeof(TypeIcons.NamespaceIcon));
							break;
						case CompletionKind.Keyword:
							icon = uNodeEditorUtility.GetTypeIcon(typeof(TypeIcons.KeywordIcon));
							break;
						case CompletionKind.Field:
						case CompletionKind.uNodeVariable:
							icon = uNodeEditorUtility.GetTypeIcon(typeof(TypeIcons.FieldIcon));
							break;
						case CompletionKind.Event:
							icon = uNodeEditorUtility.GetTypeIcon(typeof(TypeIcons.EventIcon));
							break;
						case CompletionKind.Method:
						case CompletionKind.uNodeFunction:
							icon = uNodeEditorUtility.GetTypeIcon(typeof(TypeIcons.MethodIcon));
							break;
						case CompletionKind.Property:
						case CompletionKind.uNodeProperty:
							icon = uNodeEditorUtility.GetTypeIcon(typeof(TypeIcons.PropertyIcon));
							break;
						case CompletionKind.uNodeLocalVariable:
							icon = uNodeEditorUtility.GetTypeIcon(typeof(TypeIcons.LocalVariableIcon));
							break;
						case CompletionKind.uNodeParameter:
							icon = uNodeEditorUtility.GetTypeIcon(typeof(TypeIcons.LocalVariableIcon));
							break;
						default:
							icon = uNodeEditorUtility.GetTypeIcon(typeof(TypeIcons.ExtensionIcon));
							break;
					}
				}
				var image = new Image();
				image.SetSize(new Vector2(20, 20));
				image.image = icon;
				root.Add(image);
				root.Add(label);
			});
			//To make sure we are handling selection manually
			treeView.selectionType = SelectionType.None;
			//Setup the item height
			treeView.fixedItemHeight = 20;
			treeView.virtualizationMethod = CollectionVirtualizationMethod.FixedHeight;
			treeView.showBorder = true;
			treeView.showAlternatingRowBackgrounds = AlternatingRowBackground.All;

			treeView.HideElement();
			treeView.SetEnabled(false);
			root.Add(treeView);

			emptyLabel = new Label("No completions");
			emptyLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
			emptyLabel.style.color = new Color(0.65f, 0.65f, 0.65f);
			emptyLabel.HideElement();
			emptyLabel.SetEnabled(false);
			root.Add(emptyLabel);

			if(windowMode == CompletionWindowMode.TextEdit) {
				footer = new VisualElement();
				footer.style.flexDirection = FlexDirection.Row;
				footer.style.minHeight = 20;
				var applyLabel = new Label("Apply");
				applyLabel.style.paddingLeft = 6;
				applyLabel.style.paddingRight = 6;
				applyLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
				applyLabel.RegisterCallback<MouseDownEvent>(evt => {
					if(evt.button == 0) {
						evt.StopImmediatePropagation();
						ApplyText();
					}
				});
				footer.Add(applyLabel);
				var hint = new Label(multiline ? "Ctrl+Enter apply · Esc cancel" : "Enter apply · Esc cancel");
				hint.style.color = new Color(0.65f, 0.65f, 0.65f);
				hint.style.unityTextAlign = TextAnchor.MiddleRight;
				hint.style.flexGrow = 1;
				hint.style.paddingRight = 4;
				footer.Add(hint);
				root.Add(footer);
			}
			if(startText.Length > 0 || (completionEvaluator != null && completionEvaluator.HasReceiverType)) {
				RequestCompletions(startText);
			}
		}

		private static void StopKeyEvent(KeyDownEvent evt) {
			evt.StopImmediatePropagation();
#pragma warning disable CS0618 // Type or member is obsolete
			evt.PreventDefault();
#pragma warning restore CS0618 // Type or member is obsolete
		}

		private void TextChanged(ChangeEvent<string> evt) {
			RequestCompletions(evt.newValue);
		}

		private void RequestCompletions(string text) {
			var previousSelected = selectedCompletion;
			selectedCompletion = null;
			newOverrideIndex = 0;
			showCompletionList = false;
			showEmptyState = false;
			if(emptyLabel != null) {
				emptyLabel.HideElement();
				emptyLabel.SetEnabled(false);
			}

			int caretIndex = textField != null ? textField.cursorIndex : -1;
			completionEvaluator.SetInput(text, caretIndex, completions => {
				if(isClosed || treeView == null) {
					return;
				}
				this.completions = completions ?? new CompletionInfo[0];
				this.memberPaths = completionEvaluator.memberPaths;
				lastCompletedText = text;

				float desiredWidth = 240f;
				for(int i = 0; i < this.completions.Length; i++) {
					desiredWidth = Mathf.Max(desiredWidth, this.completions[i].name.Length * 7.2f + 80f);
				}
				targetWidth = Mathf.Clamp(desiredWidth, 240f, 520f);

				showCompletionList = false;
				showEmptyState = false;
				treeView.HideElement();
				treeView.SetEnabled(false);
				if(emptyLabel != null) {
					emptyLabel.HideElement();
					emptyLabel.SetEnabled(false);
				}
				if(this.completions.Length > 0) {
					bool flag = true;
					if(this.completions.Length == 1) {
						if(/*this.completions[0].name.Trim() == text.Trim() ||*/
							this.completions[0].isSymbol ||
							this.completions[0].isDot ||
							this.completions[0].kind == CompletionKind.Literal) {
							flag = false;
						}
					}
					if(flag) {
						selectedCompletion = this.completions[0];
						if(previousSelected != null) {
							for(int i = 0; i < this.completions.Length; i++) {
								var candidate = this.completions[i];
								if(candidate.name == previousSelected.name && candidate.kind == previousSelected.kind) {
									selectedCompletion = candidate;
									break;
								}
							}
						}
						var items = new List<TreeViewItemData<CompletionInfo>>(this.completions.Length);
						for(int i = 0; i < this.completions.Length; i++) {
							items.Add(new TreeViewItemData<CompletionInfo>(i, this.completions[i], null));
						}
						if(items.Count > 0) {
							showCompletionList = true;
							treeView.SetEnabled(true);
							treeView.ShowElement();
							treeView.SetRootItems(items);
							treeView.Rebuild();
							int selectedIndex = Array.IndexOf(this.completions, selectedCompletion);
							if(selectedIndex > 0) {
								treeView.ScrollToItem(selectedIndex);
							}
							//SetExpands(container, treeView);
						}
					}
				}
				else if(!string.IsNullOrEmpty(text) && emptyLabel != null) {
					showEmptyState = true;
					emptyLabel.SetEnabled(true);
					emptyLabel.ShowElement();
				}
				UpdateTooltip();
			});
		}

		private void UpdateTooltip() {
			needUpdateTooltip = true;
		}

		public void DoUpdateTooltip() {
			overrideIndex = newOverrideIndex;
			bool closeTooltip = true;
			MethodBase methodBase = null;
			int numOfOverload = 0;
			if(memberPaths?.Count > 0) {
				bool flag = false;
				for(int i = memberPaths.Count - 1; i > 0; i--) {
					var mPath = memberPaths[i];
					if(mPath.isSymbol) {
						switch(mPath.name) {
							case "(":
							case "<": {//For constructor, function and genric.
								var member = memberPaths[i - 1];
								if(member.member is MethodInfo) {
									MethodInfo[] memberInfos = null;
									if(member.member.ReflectedType != null) {
										memberInfos = member.member.ReflectedType.GetMethods();
									}
									else if(member.member.DeclaringType != null) {
										memberInfos = member.member.DeclaringType.GetMethods();
									}
									if(memberInfos != null) {
										memberInfos = memberInfos.Where(m =>
											m.Name.Equals(member.name)).ToArray();
										if(memberInfos != null && memberInfos.Length > 0) {
											if(overrideIndex + 1 > memberInfos.Length) {
												overrideIndex = memberInfos.Length - 1;
												newOverrideIndex = overrideIndex;
											}
											methodBase = memberInfos[overrideIndex];
											numOfOverload = memberInfos.Length;
											//Update the member to the current overloaded method
											mPath.member = methodBase;
										}
									}
								}
								else if(member.member is ConstructorInfo) {
									ConstructorInfo[] memberInfos = null;
									if(member.member.ReflectedType != null) {
										memberInfos = member.member.ReflectedType.GetConstructors(
											BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
									}
									else if(member.member.DeclaringType != null) {
										memberInfos = member.member.DeclaringType.GetConstructors(
											BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
									}
									if(memberInfos != null) {
										memberInfos = memberInfos.Where(m =>
											m.Name.Equals(member.name)).ToArray();
										if(memberInfos != null && memberInfos.Length > 0) {
											if(overrideIndex + 1 > memberInfos.Length) {
												overrideIndex = memberInfos.Length - 1;
												newOverrideIndex = overrideIndex;
											}
											methodBase = memberInfos[overrideIndex];
											numOfOverload = memberInfos.Length;
											//Update the member to the current overloaded method
											mPath.member = methodBase;
										}
									}
								}
								break;
							}
							case "["://For indexer

								break;
							case ")":
							case ">":
							case "]":
								flag = true;
								break;
						}
					}
					if(methodBase != null || flag)
						break;
				}
			}
			if(methodBase == null && selectedCompletion != null && selectedCompletion.kind == CompletionKind.Method) {
				MethodInfo selectedMethod = selectedCompletion.member as MethodInfo;
				if(selectedMethod != null) {
					var overloads = ReflectionUtils.GetOverloadingMethod(selectedMethod);
					if(overloads != null && overloads.Length > 0) {
						if(overrideIndex < 0) {
							overrideIndex = 0;
						} else if(overrideIndex >= overloads.Length) {
							overrideIndex = overloads.Length - 1;
							newOverrideIndex = overrideIndex;
						}
						methodBase = overloads[overrideIndex];
						numOfOverload = overloads.Length;
					}
				}
			}
			List<GUIContent> contents = new List<GUIContent>();
			if(selectedCompletion != null) {
				switch(selectedCompletion.kind) {
					case CompletionKind.Type: {
						Type type = selectedCompletion.member as Type;
						if(type != null) {
							contents.Add(new GUIContent(type.PrettyName(true), uNodeEditorUtility.GetIcon(type)));
						}
						break;
					}
					case CompletionKind.Field: {
						FieldInfo field = selectedCompletion.member as FieldInfo;
						if(field != null) {
							contents.Add(new GUIContent(field.FieldType.PrettyName(true) + " " + field.Name, uNodeEditorUtility.GetIcon(field)));
							if(XmlDoc.hasLoadDoc) {
								XmlElement documentation = XmlDoc.XMLFromMember(field);
								if(documentation != null && documentation["summary"] != null) {
									contents.Add(new GUIContent("Documentation ▼ " + documentation["summary"].InnerText.Trim().AddLineInFirst()));
								}
							}
						}
						break;
					}
					case CompletionKind.Property: {
						PropertyInfo property = selectedCompletion.member as PropertyInfo;
						if(property != null) {
							contents.Add(new GUIContent(property.PropertyType.PrettyName(true) + " " + property.Name, uNodeEditorUtility.GetIcon(property)));
							if(XmlDoc.hasLoadDoc) {
								XmlElement documentation = XmlDoc.XMLFromMember(property);
								if(documentation != null && documentation["summary"] != null) {
									contents.Add(new GUIContent("Documentation ▼ " + documentation["summary"].InnerText.Trim().AddLineInFirst()));
								}
							}
						}
						break;
					}
					case CompletionKind.Event: {
						EventInfo ev = selectedCompletion.member as EventInfo;
						if(ev != null) {
							contents.Add(new GUIContent(ev.EventHandlerType.PrettyName(true) + " " + ev.Name, uNodeEditorUtility.GetIcon(ev)));
							if(XmlDoc.hasLoadDoc) {
								XmlElement documentation = XmlDoc.XMLFromMember(ev);
								if(documentation != null && documentation["summary"] != null) {
									contents.Add(new GUIContent("Documentation ▼ " + documentation["summary"].InnerText.Trim().AddLineInFirst()));
								}
							}
						}
						break;
					}
					case CompletionKind.Method: {
						MethodInfo method = selectedCompletion.member as MethodInfo;
						if(method != null && method != methodBase) {
							ResolveMethodTooltip(method, numOfOverload, contents);
						}
						break;
					}
					case CompletionKind.uNodeVariable:
					case CompletionKind.uNodeLocalVariable:
					case CompletionKind.uNodeParameter:
					case CompletionKind.uNodeProperty:
					case CompletionKind.uNodeFunction: {
						Type memberType = selectedCompletion.member as Type;
						if(memberType != null) {
							contents.Add(new GUIContent(memberType.PrettyName(true) + " " + selectedCompletion.name, uNodeEditorUtility.GetIcon(memberType)));
						} else {
							contents.Add(new GUIContent(selectedCompletion.name));
						}
						break;
					}
					case CompletionKind.Keyword: {
						contents.Add(new GUIContent(selectedCompletion.name));
						break;
					}
				}
				if(contents.Count > 0) {
					contents.Add(new GUIContent(""));
				}
			}
			if(methodBase != null) {
				ResolveMethodTooltip(methodBase, numOfOverload, contents);
			}

			if(contents.Count > 0) {
				GUIContent c = null;
				for(int i = 0; i < contents.Count; i++) {
					if(c == null ||
						uNodeEditorUtility.RemoveHTMLTag(c.text).Length <
						uNodeEditorUtility.RemoveHTMLTag(contents[i].text).Length) {
						c = contents[i];
					}
				}
				float width = uNodeGUIStyle.RichLabel.CalcSize(c).x + 20;
				float y = Mathf.Min(position.y, Mathf.Max(0, Screen.currentResolution.height - 120));
				if(position.x + position.width + width <= Screen.currentResolution.width) {
					tooltipWindow = TooltipWindow.Show(new Vector2(position.x + position.width, y), contents, width);
				}
				else {
					tooltipWindow = TooltipWindow.Show(new Vector2(Mathf.Max(0, position.x - width), y), contents, width);
				}
				closeTooltip = false;
			}
			if(closeTooltip && tooltipWindow != null) {
				tooltipWindow.Close();
			}
		}

		private void ResolveMethodTooltip(MethodBase methodBase, int numOfOverload, List<GUIContent> contents) {
			if(methodBase is MethodInfo) {
				contents.Add(new GUIContent(
					EditorReflectionUtility.GetPrettyMethodName(methodBase as MethodInfo),
					uNodeEditorUtility.GetIcon(methodBase)));
			}
			else if(methodBase is ConstructorInfo) {
				contents.Add(new GUIContent(
					EditorReflectionUtility.GetPrettyConstructorName(methodBase as ConstructorInfo),
					uNodeEditorUtility.GetIcon(methodBase)));
			}
			var mType = ReflectionUtils.GetMemberType(methodBase);
			#region Docs
			if(XmlDoc.hasLoadDoc) {
				XmlElement documentation = XmlDoc.XMLFromMember(methodBase);
				if(documentation != null) {
					contents.Add(new GUIContent("Documentation ▼ " + documentation["summary"].InnerText.Trim().AddLineInFirst()));
				}
				var parameters = methodBase.GetParameters();
				if(parameters.Length > 0) {
					for(int x = 0; x < parameters.Length; x++) {
						Type PType = parameters[x].ParameterType;
						if(PType != null) {
							contents.Add(new GUIContent(parameters[x].Name + " : " +
								uNodeUtility.GetDisplayName(PType),
								uNodeEditorUtility.GetTypeIcon(PType)));
							if(documentation != null && documentation["param"] != null) {
								XmlNode paramDoc = null;
								XmlNode doc = documentation["param"];
								while(doc.NextSibling != null) {
									if(doc.Attributes["name"] != null && doc.Attributes["name"].Value.Equals(parameters[x].Name)) {
										paramDoc = doc;
										break;
									}
									doc = doc.NextSibling;
								}
								if(paramDoc != null && !string.IsNullOrEmpty(paramDoc.InnerText)) {
									contents.Add(new GUIContent(paramDoc.InnerText.Trim()));
								}
							}
						}
					}
				}
			}
			#endregion
			//contents.Add(new GUIContent("Return	: " + mType.PrettyName(true), uNodeEditorUtility.GetTypeIcon(mType)));
			if(numOfOverload > 0)
				contents.Add(new GUIContent("▲ " + (overrideIndex + 1).ToString() + " of " + numOfOverload + " ▼"));
		}
	}
}