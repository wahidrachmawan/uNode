using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Xml;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MaxyGames.UNode.Editors {
	public partial class ItemSelector : EditorWindow {
		private static ItemSelector window;
		private List<SearchProgress> progresses;

		private Manager treeManager;

		#region ShowWindows
		public static ItemSelector ShowType(object targetObject, FilterAttribute filter, Action<MemberData> selectCallback, List<CustomItem> customItems = null) {
			if(filter == null) {
				filter = FilterAttribute.DefaultTypeFilter;
			}
			else if(filter.OnlyGetType == false) {
				filter = new FilterAttribute(filter);
				filter.OnlyGetType = true;
			}
			ItemSelector window = ScriptableObject.CreateInstance(typeof(ItemSelector)) as ItemSelector;
			window.targetObject = targetObject;
			window.filter = filter;
			window.Init();
			window.selectCallback = selectCallback;
			if(customItems != null) {
				window.customItems = customItems;
			}
			ItemSelector.window = window;
			return window;
		}

		public static ItemSelector ShowWindow(
			object targetObject,
			FilterAttribute filter,
			Action<MemberData> selectCallback = null,
			List<CustomItem> customItems = null) {
			if(window == null) {
				window = ScriptableObject.CreateInstance(typeof(ItemSelector)) as ItemSelector;
			}
			window.targetObject = targetObject;
			window.filter = filter;
			window.selectCallback = selectCallback;
			window.Init();
			if(customItems != null) {
				window.customItems = customItems;
			}
			return window;
		}

		public static ItemSelector ShowAsNew(
			object targetObject,
			FilterAttribute filter,
			Action<MemberData> selectCallback = null,
			List<CustomItem> customItems = null) {
			ItemSelector window = ScriptableObject.CreateInstance(typeof(ItemSelector)) as ItemSelector;
			window.targetObject = targetObject;
			window.filter = filter;
			window.Init();
			window.selectCallback = selectCallback;
			if(customItems != null) {
				window.customItems = customItems;
			}
			return window;
		}

		public static ItemSelector ShowCustomItem(List<CustomItem> customItems, Action<MemberData> selectCallback = null, FilterAttribute filter = null, object targetObject = null) {
			var win = ShowWindow(targetObject, filter, selectCallback, customItems);
			win.displayDefaultItem = false;
			return win;
		}
		#endregion

		#region UnityEvent
		private void OnEnable() {
			treeManager = new Manager(new());
		}

		private void OnDisable() {
			window = null;
			editorData?.Dispose();
		}

		private void Update() {
			try {
				var progress = editorData.manager?.searchProgresses;
				if(progress != null && progress.Count > 0) {
					progresses = new List<SearchProgress>(progress);
				}
			}
			catch { }
			Repaint();
			//if(requiredRepaint) {
			//	Repaint();
			//	requiredRepaint = false;
			//}
		}

		private void OnInspectorUpdate() {
			if(requiredRepaint) {
				Repaint();
				requiredRepaint = false;
			}
		}

		void OpenTypeCompletion(Rect anchorRect) {
			string initialText = editorData.searchString ?? string.Empty;
			AutoCompleteWindow.CreateWindow(uNodeGUIUtility.GUIToScreenRect(anchorRect), items => {
				var member = CompletionEvaluator.CompletionsToMemberData(items);
				if(member != null && member.startType != null) {
					editorData.Select(member);
					return true;
				}
				return false;
			}, AutoCompleteIntegration.ForTypePicker(), initialText);
		}

		Type GetAutoCompleteReceiverType() {
			if(filter == null) {
				return null;
			}
			if(filter.Types != null && filter.Types.Count > 0) {
				return filter.Types[0];
			}
			return filter.GetActualType();
		}

		void OpenMemberCompletion(Rect anchorRect, Type receiverType) {
			string initialText = editorData.searchString ?? string.Empty;
			AutoCompleteIntegration.OpenMemberPicker(uNodeGUIUtility.GUIToScreenRect(anchorRect), receiverType, null, filter, member => {
				editorData.Select(member);
			}, initialText);
		}

		void DrawToolbar() {
			if(canSearch) {
				Rect rect = uNodeGUIUtility.GetRectCustomHeight(17);
				editorData.searchKind = (SearchKind)GUI.Toolbar(rect, (int)editorData.searchKind, new string[] { "Contains", "Start with", "Equals", "Ends with", "Relevant" }, new GUIStyle(EditorStyles.radioButton) { fontSize = 11 });
				if(!_hasFocus) {
					if(Event.current.type == EventType.Repaint) {
						editorData.searchField.SetFocus();
						_hasFocus = true;
					}
				}
				using(new EditorGUILayout.HorizontalScope()) {
					var search = editorData.searchField.OnToolbarGUI(editorData.searchString);
					if(search != editorData.searchString) {
						editorData.searchString = search;
					}
					if(filter != null) {
						Rect acRect = GUILayoutUtility.GetRect(28, 17, GUILayout.ExpandWidth(false));
						if(GUI.Button(acRect, new GUIContent("AC", filter.OnlyGetType ? "Auto Complete Type..." : "Auto Complete Member..."), EditorStyles.miniButton)) {
							if(filter.OnlyGetType) {
								OpenTypeCompletion(acRect);
							}
							else {
								var receiverType = GetAutoCompleteReceiverType();
								if(receiverType != null) {
									OpenMemberCompletion(acRect, receiverType);
								}
							}
						}
					}
				}
				if(displayDefaultItem && !filter.OnlyGetType) {
					editorData.searchFilter = (SearchFilter)GUI.Toolbar(uNodeGUIUtility.GetRectCustomHeight(17), (int)editorData.searchFilter, Enum.GetNames(typeof(SearchFilter)), EditorStyles.radioButton);
				}
			}
			if(editorData.manager.isDeep) {
				var items = editorData.manager.deepTrees;
				var lastItem = items.LastOrDefault().tree;
				if(lastItem != null) {
					string fullPath = string.Join(" > ", items.Select(i => GetPrettyTreeName(i.tree)));
					if(items.Count == 1 && lastItem is MemberTreeView) {
						var member = (lastItem as MemberTreeView).member;
						if(member is Type) {
							fullPath = (member as Type).PrettyName();
						}
						else {
							fullPath = member.DeclaringType.PrettyName() + "." + member.Name;
						}
					}
					bool canSelect = !(lastItem is SelectorGroupedTreeView || lastItem is NamespaceTreeView) && editorData.CanSelectTree(lastItem);
					var rect = uNodeGUIUtility.GetRect();
					if(GUI.Button(new Rect(rect.x, rect.y, canSelect ? rect.width - 60 : rect.width, rect.height), new GUIContent("<-" + lastItem.displayName, fullPath), EditorStyles.miniButton)) {
						editorData.manager.Back();
						return;
					}
					if(canSelect) {
						if(GUI.Button(new Rect(rect.x + rect.width - 60, rect.y, 60, rect.height), new GUIContent("[Select]"), EditorStyles.miniButton)) {
							editorData.manager.SelectDeepTrees();
							return;
						}
					}
				}
			}
		}

		void HandleEvent(Event evt) {
			if(!editorData.manager.HasFocus()) {
				editorData.manager.OnKeyEvent();
				//if(evt.isKey && evt.type == EventType.KeyDown && (evt.keyCode == KeyCode.DownArrow || evt.keyCode == KeyCode.UpArrow)) {
				//	editorData.searchField.SetFocus();
				//	return;
				//}
			}
			if(!editorData.searchField.HasFocus()) {
				if(evt.isKey && evt.type == EventType.KeyUp) {
					if(evt.modifiers == EventModifiers.Control && evt.keyCode == KeyCode.A) {
						editorData.searchField.SetFocus();
						evt.Use();
					}
					else {
						var key = evt.keyCode.ToString();
						if(key.Length == 1) {
							if(evt.shift || evt.capsLock) {
								editorData.searchString += key;
							}
							else {
								editorData.searchString += key.ToLower();
							}
							evt.Use();
						}
						else if(evt.keyCode == KeyCode.Backspace) {
							var str = editorData.searchString;
							if(str.Length > 0) {
								editorData.searchString = str.RemoveLast();
								evt.Use();
							}
						}
						else if(evt.keyCode == KeyCode.Space) {
							editorData.searchString += " ";
							evt.Use();
						}
					}
				}
			}
		}

		bool hasSetupMember = false;
		void OnGUI() {
			if(!XmlDoc.hasLoadDoc) {
				XmlDoc.LoadDocInBackground();
			}
			if(hasSetupMember) {
				HandleEvent(Event.current);
				DrawToolbar();
				if(!editorData.manager.isReloading) {
					Rect rect = GUILayoutUtility.GetRect(0, 100000, 0, 100000);
					editorData.manager.OnGUI(rect);
				}
				else {
					if(progresses != null && progresses.Count > 0) {
						for(int i = 0; i < progresses.Count; i++) {
							if(progresses[i] == null || i >= 4) {
								break;
							}
							EditorGUI.ProgressBar(uNodeGUIUtility.GetRect(), progresses[i].progress, progresses[i].info);
						}
					}
					else {
						EditorGUI.ProgressBar(uNodeGUIUtility.GetRect(), editorData.setup.progress, "Searching Items");
					}
				}
			}
			else {
				EditorGUI.ProgressBar(uNodeGUIUtility.GetRect(), editorData.setup.progress, "Loading Types");
			}
			if(Event.current.keyCode == KeyCode.Escape) {
				Close();
			}
		}
		#endregion

		#region Show Function
		static uNodePreference.PreferenceData _preferenceData;
		static uNodePreference.PreferenceData preferenceData {
			get {
				if(_preferenceData != uNodePreference.GetPreference()) {
					_preferenceData = uNodePreference.GetPreference();
				}
				return _preferenceData;
			}
		}
		#endregion
	}
}