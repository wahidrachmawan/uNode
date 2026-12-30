using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEditor;
using UnityEngine.UIElements;

namespace MaxyGames.UNode.Editors {
	/// <summary>
	/// Shared settings factories and opening helpers for the Roslyn auto completion window.
	/// </summary>
	public static class AutoCompleteIntegration {
		#region Settings
		/// <summary>
		/// Settings matching the graph Open Command: expressions and statements with graph symbols.
		/// </summary>
		public static CompletionEvaluator.CompletionSetting ForGraphCommand(object owner, IEnumerable<string> namespaces) {
			return new CompletionEvaluator.CompletionSetting() {
				owner = owner,
				namespaces = namespaces,
				allowExpression = true,
				allowStatement = true,
				allowSymbolKeyword = true,
			};
		}

		/// <summary>
		/// Settings for type name pickers: types, namespaces and type keywords only.
		/// </summary>
		public static CompletionEvaluator.CompletionSetting ForTypePicker() {
			return new CompletionEvaluator.CompletionSetting() {
				validCompletionKind = CompletionKind.Type | CompletionKind.Namespace | CompletionKind.Keyword,
			};
		}

		/// <summary>
		/// Settings for namespace text fields: namespaces only.
		/// </summary>
		public static CompletionEvaluator.CompletionSetting ForNamespace() {
			return new CompletionEvaluator.CompletionSetting() {
				validCompletionKind = CompletionKind.Namespace,
			};
		}

		/// <summary>
		/// Settings for free-form C# text fields (Formula/Expression nodes) with graph symbols and custom input symbols.
		/// </summary>
		public static CompletionEvaluator.CompletionSetting ForExpression(
			object owner,
			IEnumerable<string> namespaces,
			IEnumerable<CompletionInfo> symbols,
			bool allowStatements) {
			return new CompletionEvaluator.CompletionSetting() {
				owner = owner,
				namespaces = namespaces,
				customSymbols = symbols != null ? new List<CompletionInfo>(symbols) : null,
				allowExpression = true,
				allowStatement = allowStatements,
				allowSymbolKeyword = allowStatements,
			};
		}

		/// <summary>
		/// Settings for member pickers: members of <paramref name="receiverType"/>.
		/// </summary>
		public static CompletionEvaluator.CompletionSetting ForMember(Type receiverType, FilterAttribute filter = null) {
			var setting = new CompletionEvaluator.CompletionSetting() {
				receiverType = receiverType,
				validCompletionKind = CompletionKind.Field | CompletionKind.Property | CompletionKind.Method |
					CompletionKind.Constructor | CompletionKind.Event | CompletionKind.Type,
			};
			if(filter != null) {
				setting.validMemberType = filter.ValidMemberType;
				if(!filter.NestedType) {
					setting.validMemberType &= ~MemberTypes.NestedType;
				}
				setting.allowStaticMembers = filter.Static;
				setting.allowInstanceMembers = filter.Instance;
				if(filter.ValidTargetType != MemberData.TargetType.None || filter.InvalidTargetType != MemberData.TargetType.None) {
					if(!filter.IsValidTarget(MemberData.TargetType.Field)) {
						setting.validCompletionKind &= ~CompletionKind.Field;
					}
					if(!filter.IsValidTarget(MemberData.TargetType.Property)) {
						setting.validCompletionKind &= ~CompletionKind.Property;
					}
					if(!filter.IsValidTarget(MemberData.TargetType.Method)) {
						setting.validCompletionKind &= ~CompletionKind.Method;
					}
					if(!filter.IsValidTarget(MemberData.TargetType.Constructor)) {
						setting.validCompletionKind &= ~CompletionKind.Constructor;
					}
					if(!filter.IsValidTarget(MemberData.TargetType.Event)) {
						setting.validCompletionKind &= ~CompletionKind.Event;
					}
					if(!filter.IsValidTarget(MemberData.TargetType.Type)) {
						setting.validCompletionKind &= ~CompletionKind.Type;
					}
				}
			}
			return setting;
		}
		#endregion

		#region Symbols
		/// <summary>
		/// Builds custom parameter symbols from node inputs, skipping invalid or duplicate names.
		/// </summary>
		public static List<CompletionInfo> CreateInputSymbols(IEnumerable<(string name, Type type)> inputs, Type fallbackType = null) {
			var result = new List<CompletionInfo>();
			if(inputs == null) {
				return result;
			}
			var names = new HashSet<string>(StringComparer.Ordinal);
			foreach(var input in inputs) {
				string name = input.name;
				if(string.IsNullOrEmpty(name) || !RoslynHostSymbols.IsValidIdentifier(name)) {
					continue;
				}
				if(!names.Add(name)) {
					continue;
				}
				Type type = input.type ?? fallbackType ?? typeof(object);
				result.Add(new CompletionInfo() {
					name = name,
					kind = CompletionKind.uNodeParameter,
					member = type,
					isResolved = true,
				});
			}
			return result;
		}
		#endregion

		#region Open
		/// <summary>
		/// Opens the type completion picker and invokes <paramref name="onSelected"/> with the selected type.
		/// </summary>
		public static AutoCompleteWindow OpenTypePicker(Rect screenRect, Type currentType, Action<Type> onSelected) {
			return AutoCompleteWindow.CreateWindow(screenRect, (items) => {
				var member = CompletionEvaluator.CompletionsToMemberData(items);
				if(member != null && member.startType != null) {
					onSelected?.Invoke(member.startType);
					return true;
				}
				return false;
			}, ForTypePicker(), GetTypeCompletionText(currentType));
		}

		/// <summary>
		/// Opens the completion window as a text editor for an existing text field.
		/// </summary>
		public static AutoCompleteWindow OpenTextEditor(
			Rect screenRect,
			string text,
			int caret,
			Action<string, int> onApply,
			CompletionEvaluator.CompletionSetting setting,
			bool multiline = false) {
			string startText = text ?? string.Empty;
			if(caret < 0 || caret > startText.Length) {
				caret = startText.Length;
			}
			return AutoCompleteWindow.CreateTextWindow(screenRect, startText, caret, (resultText, resultCaret) => {
				onApply?.Invoke(resultText, resultCaret);
				return true;
			}, setting, multiline);
		}

		/// <summary>
		/// Converts a single member/type completion into the same MemberData shape produced by ItemSelector selection.
		/// </summary>
		public static MemberData CompletionToMemberData(CompletionInfo completion) {
			if(completion == null) {
				return null;
			}
			if(completion.member is Type type) {
				return new MemberData(type);
			}
			if(completion.member is MemberInfo memberInfo) {
				return new MemberData(memberInfo);
			}
			return null;
		}

		/// <summary>
		/// Determines the receiver type for a member field from the filter or the current member value.
		/// </summary>
		public static Type GetReceiverType(MemberData value, FilterAttribute filter) {
			if(filter != null && filter.Types != null && filter.Types.Count == 1 && filter.Types[0] != null) {
				return filter.Types[0];
			}
			if(value != null) {
				if(value.startType != null) {
					return value.startType;
				}
				if(value.type != null) {
					return value.type;
				}
			}
			return null;
		}

		/// <summary>
		/// Returns the last identifier of the current member value for prefilling a member picker.
		/// </summary>
		public static string GetMemberCompletionText(MemberData value) {
			if(value == null || value.Items == null) {
				return null;
			}
			for(int i = value.Items.Length - 1; i >= 0; i--) {
				var item = value.Items[i];
				if(item != null && !string.IsNullOrEmpty(item.name) && RoslynHostSymbols.IsValidIdentifier(item.name)) {
					return item.name;
				}
			}
			return null;
		}

		/// <summary>
		/// Opens the member picker for <paramref name="receiverType"/> and invokes <paramref name="onSelected"/> with the selected member.
		/// </summary>
		public static AutoCompleteWindow OpenMemberPicker(Rect screenRect, Type receiverType, MemberData currentValue, FilterAttribute filter, Action<MemberData> onSelected, string initialText = null) {
			if(receiverType == null) {
				return null;
			}
			return AutoCompleteWindow.CreateWindow(screenRect, items => {
				if(items == null || items.Length == 0) {
					return false;
				}
				var member = CompletionToMemberData(items[items.Length - 1]);
				if(member == null) {
					return false;
				}
				member.ResetCache();
				onSelected?.Invoke(member);
				return true;
			}, ForMember(receiverType, filter), initialText ?? GetMemberCompletionText(currentValue));
		}

		/// <summary>
		/// Opens command completion for graph node creation at <paramref name="graphPosition"/>.
		/// </summary>
		public static AutoCompleteWindow OpenGraphCommand(GraphEditor graphEditor, Vector2 graphPosition, Action<List<NodeObject>> onCreated = null) {
			if(graphEditor == null || graphEditor.graphData == null) {
				return null;
			}
			var graphData = graphEditor.graphData;
			IEnumerable<string> namespaces = null;
			if(graphData.graph != null) {
				namespaces = graphData.graph.GetUsingNamespaces();
			}
			var window = AutoCompleteWindow.CreateWindow(Vector2.zero, items => {
				var nodes = CompletionEvaluator.CompletionsToGraphs(CompletionEvaluator.SimplifyCompletions(items), graphData, graphPosition);
				if(nodes != null && nodes.Count > 0) {
					onCreated?.Invoke(nodes);
					graphEditor.Refresh();
					return true;
				}
				return false;
			}, ForGraphCommand(graphData.currentCanvas, namespaces));
			return window.ChangePosition(graphEditor.GetMenuPosition());
		}

		/// <summary>
		/// Returns a parseable C# name for prefilling a type picker, or null when the type cannot be prefilled safely.
		/// </summary>
		public static string GetTypeCompletionText(Type type) {
			if(type == null || type.IsGenericType || type.IsGenericParameter || type.IsArray || type.IsByRef || type.IsPointer) {
				return null;
			}
			if(type.IsNested && type.DeclaringType != null) {
				string declaring = GetTypeCompletionText(type.DeclaringType);
				return string.IsNullOrEmpty(declaring) ? null : declaring + "." + type.Name;
			}
			if(string.IsNullOrEmpty(type.FullName)) {
				return type.Name;
			}
			return type.FullName;
		}
		#endregion

		#region Menus and IMGUI
		/// <summary>
		/// Adds an "Auto Complete Type..." item to an IMGUI context menu.
		/// </summary>
		public static void AddTypeCompletionMenu(GenericMenu menu, Rect screenRect, Type currentType, Action<Type> onSelected) {
			if(menu == null) {
				return;
			}
			menu.AddItem(new GUIContent("Auto Complete Type..."), false, () => {
				OpenTypePicker(screenRect, currentType, onSelected);
			});
		}

		/// <summary>
		/// Adds an "Auto Complete Type..." item to a UI Toolkit context menu.
		/// </summary>
		public static void AddTypeCompletionMenu(ContextualMenuPopulateEvent evt, Rect screenRect, Type currentType, Action<Type> onSelected) {
			if(evt == null) {
				return;
			}
			evt.menu.AppendAction("Auto Complete Type...", e => {
				OpenTypePicker(screenRect, currentType, onSelected);
			});
		}

		/// <summary>
		/// Returns the screen-space rect of a UI Toolkit element, or an empty rect when it is not attached to a window.
		/// </summary>
		public static Rect GetElementScreenRect(VisualElement element) {
			var window = EditorWindow.focusedWindow;
			if(element == null || window == null || element.panel == null) {
				return new Rect(Vector2.zero, Vector2.zero);
			}
			Vector2 topLeft = element.GetScreenMousePosition(Vector2.zero, window);
			return new Rect(topLeft, element.worldBound.size);
		}

		/// <summary>
		/// Draws a compact IMGUI button that opens the text-edit completion window for <paramref name="currentText"/>.
		/// </summary>
		public static bool AutoCompleteButton(Rect rect, string currentText, Action<string> onApply, CompletionEvaluator.CompletionSetting setting, bool multiline = false) {
			return AutoCompleteButton(rect, new GUIContent("AC", "Auto Complete (C# symbols, graph variables, types)"), currentText, onApply, setting, multiline);
		}

		/// <summary>
		/// Draws an IMGUI button with custom content that opens the text-edit completion window for <paramref name="currentText"/>.
		/// </summary>
		public static bool AutoCompleteButton(Rect rect, GUIContent content, string currentText, Action<string> onApply, CompletionEvaluator.CompletionSetting setting, bool multiline = false) {
			if(!GUI.Button(rect, content ?? new GUIContent("AC", "Auto Complete (C# symbols, graph variables, types)"))) {
				return false;
			}
			string text = currentText ?? string.Empty;
			OpenTextEditor(uNodeGUIUtility.GUIToScreenRect(rect), text, text.Length, (result, resultCaret) => {
				onApply?.Invoke(result);
			}, setting, multiline);
			return true;
		}
		#endregion
	}
}
