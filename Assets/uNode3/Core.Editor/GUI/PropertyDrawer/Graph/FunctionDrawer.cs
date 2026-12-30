using UnityEngine;
using UnityEditor;
using UnityEditorInternal;
using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace MaxyGames.UNode.Editors.Drawer {
	class FunctionDrawer : UGraphElementDrawer<Function> {
		private class GenericParameterListState {
			public readonly List<GenericParameterData> list = new List<GenericParameterData>();
			public readonly Dictionary<GenericParameterData, string> nameErrors = new Dictionary<GenericParameterData, string>();
			public GenericParameterData[] syncedArray;
			public string removeError;
		}

		private static readonly ConditionalWeakTable<Function, GenericParameterListState> genericParameterStates = new ConditionalWeakTable<Function, GenericParameterListState>();
		private static readonly string[] genericConstraintKindOptions = { "None", "class", "struct", "new()", "class, new()" };

		protected override void DrawHeader(ref DrawerOption option) {
			var value = option.value as Function;
			EditorGUI.BeginDisabledGroup(value.parent is Property);
			DrawNicelyHeader(ref option, value.ReturnType());
			if(value.genericParameters != null && value.genericParameters.Length > 0) {
				EditorGUILayout.LabelField("Signature", value.GetDisplayNameWithGenericParameters());
			}
			EditorGUI.EndDisabledGroup();
		}

		protected override void DoDraw(ref DrawerOption option) {
			var value = option.value as Function;
			bool isFromProperty = value.parent is Property;
			if(isFromProperty == false) {
				UInspector.Draw(option.property[nameof(Function.modifier)]);
			}
			EditorGUI.BeginDisabledGroup(isFromProperty);
			uNodeGUIUtility.EditType(value.ReturnType(), new GUIContent("Return Type"), type => {
				if(type == null)
					type = typeof(void);
				value.returnType = type;
				uNodeGUIUtility.GUIChangedMajor(value);
			}, targetObject: value, filter: new FilterAttribute() { OnlyGetType = true, VoidType = true });
			
			if(value.modifier.Static) {
				bool isExtension = value.attributes.Any(a => a.attributeType == typeof(System.Runtime.CompilerServices.ExtensionAttribute));

				if(isExtension != EditorGUILayout.Toggle("Extension", isExtension)) {
					if(isExtension == false) {
						value.attributes.Add(new AttributeData(typeof(System.Runtime.CompilerServices.ExtensionAttribute)));
					} else {
						var att = value.attributes.First(a => a.attributeType == typeof(System.Runtime.CompilerServices.ExtensionAttribute));
						value.attributes.Remove(att);
					}
				}
			}

			UInspector.Draw(option.property[nameof(Function.parameters)]);

			DrawGenericParameters(value, option);

			bool isInterface = option.unityObject is IScriptInterface or GraphInterface;
			if(!isInterface) {
				uNodeGUI.DrawAttribute(value.attributes, option.unityObject, (a) => {
					value.attributes = a;
				}, AttributeTargets.Method);
			}
			EditorGUI.EndDisabledGroup();
		}

		private static GenericParameterListState GetState(Function value) {
			value.EnsureGenericParameterOwners();
			var state = genericParameterStates.GetValue(value, _ => new GenericParameterListState());
			bool needsSync = state.syncedArray != value.genericParameters;
			if(!needsSync) {
				if(state.list.Count != value.genericParameters.Length) {
					needsSync = true;
				}
				else {
					for(int i = 0; i < state.list.Count; i++) {
						if(!ReferenceEquals(state.list[i], value.genericParameters[i])) {
							needsSync = true;
							break;
						}
					}
				}
			}
			if(needsSync) {
				state.list.Clear();
				state.list.AddRange(value.genericParameters);
				state.nameErrors.Clear();
				state.syncedArray = value.genericParameters;
			}
			return state;
		}

		private static void SyncToFunction(Function value, GenericParameterListState state) {
			var seen = new HashSet<GenericParameterData>();
			for(int i = 0; i < state.list.Count; i++) {
				var gp = state.list[i];
				if(gp == null) {
					continue;
				}
				if(!seen.Add(gp)) {
					var clone = new GenericParameterData(gp.name) {
						typeConstraint = gp.typeConstraint != null ? new SerializedType(gp.typeConstraint) : null,
						classConstraint = gp.classConstraint,
						structConstraint = gp.structConstraint,
						newConstraint = gp.newConstraint,
						owner = value,
					};
					state.list[i] = clone;
					gp = clone;
				}
				if(gp.owner != value) {
					gp.owner = value;
				}
			}
			value.genericParameters = state.list.ToArray();
			state.syncedArray = value.genericParameters;
			uNodeGUIUtility.GUIChangedMajor(value);
		}

		private static void AddGenericParameter(Function value, GenericParameterListState state) {
			uNodeEditorUtility.RegisterUndo(value, "Add Generic Parameter");
			string name = "T";
			int index = 0;
			while(state.list.Any(p => p != null && p.name == name)) {
				index++;
				name = "T" + index;
			}
			state.list.Add(new GenericParameterData(name) { owner = value });
			state.removeError = null;
			SyncToFunction(value, state);
		}

		private static void RemoveGenericParameter(Function value, GenericParameterListState state, int index) {
			if(index < 0 || index >= state.list.Count) {
				return;
			}
			var gp = state.list[index];
			if(gp != null && GraphEditorUtility.HasGenericParameterReferences(value, gp.name)) {
				state.removeError = $"Cannot remove generic parameter '{gp.name}' because it is still referenced in this graph.";
				return;
			}
			state.removeError = null;
			uNodeEditorUtility.RegisterUndo(value, "Remove Generic Parameter");
			state.list.RemoveAt(index);
			if(gp != null) {
				state.nameErrors.Remove(gp);
			}
			SyncToFunction(value, state);
		}

		private static List<string> GetGenericParameterErrors(Function value, GenericParameterData gp, GenericParameterListState state) {
			var errors = new List<string>();
			if(gp == null) {
				return errors;
			}
			if(state != null && state.nameErrors.TryGetValue(gp, out var pendingError)) {
				errors.Add(pendingError);
			}
			else if(!GraphEditorUtility.ValidateGenericParameterName(value, gp, gp.name, out string nameError)) {
				errors.Add(nameError);
			}
			if(gp.classConstraint && gp.structConstraint) {
				errors.Add("A generic parameter cannot have both class and struct constraints.");
			}
			if(gp.structConstraint && gp.newConstraint) {
				errors.Add("new() constraint is redundant with struct constraint.");
			}
			if(gp.typeConstraint != null && gp.typeConstraint.isAssigned) {
				var constraint = gp.typeConstraint.type;
				if(constraint != null && constraint != typeof(object)) {
					if(constraint.IsGenericParameter || constraint.ContainsGenericParameters) {
						errors.Add($"Generic parameter '{gp.name}' constraint cannot reference a generic parameter: '{constraint.PrettyName()}'.");
					}
					else if(gp.structConstraint && !constraint.IsInterface) {
						errors.Add($"Generic parameter '{gp.name}' with struct constraint cannot have base type constraint '{constraint.PrettyName()}'.");
					}
					else if(constraint.IsSealed) {
						errors.Add($"Generic parameter '{gp.name}' cannot use sealed type '{constraint.PrettyName()}' as constraint.");
					}
					else if(constraint.IsValueType && !gp.structConstraint) {
						errors.Add($"Generic parameter '{gp.name}' cannot use value type '{constraint.PrettyName()}' as constraint.");
					}
				}
			}
			return errors;
		}

		private static int GetGenericConstraintKindIndex(GenericParameterData gp, out string invalidLabel) {
			invalidLabel = null;
			if(gp == null)
				return 0;
			if(!gp.classConstraint && !gp.structConstraint && !gp.newConstraint)
				return 0;
			if(gp.classConstraint && !gp.structConstraint && !gp.newConstraint)
				return 1;
			if(!gp.classConstraint && gp.structConstraint && !gp.newConstraint)
				return 2;
			if(!gp.classConstraint && !gp.structConstraint && gp.newConstraint)
				return 3;
			if(gp.classConstraint && !gp.structConstraint && gp.newConstraint)
				return 4;
			var parts = new List<string>();
			if(gp.classConstraint)
				parts.Add("class");
			if(gp.structConstraint)
				parts.Add("struct");
			if(gp.newConstraint)
				parts.Add("new()");
			invalidLabel = "Invalid (" + string.Join(", ", parts) + ")";
			return genericConstraintKindOptions.Length;
		}

		private static float GetGenericParameterElementHeight(Function value, GenericParameterListState state, int index) {
			float lineHeight = EditorGUIUtility.singleLineHeight;
			float spacing = EditorGUIUtility.standardVerticalSpacing;
			float height = lineHeight * 3 + spacing * 2 + 6;
			var gp = index >= 0 && index < state.list.Count ? state.list[index] : null;
			if(gp != null) {
				height += GetGenericParameterErrors(value, gp, state).Count * (lineHeight + 2);
			}
			return height;
		}

		private static void DrawGenericParameterElement(Rect rect, GenericParameterData gp, Function value, DrawerOption option, GenericParameterListState state) {
			if(gp == null) {
				return;
			}
			if(gp.owner != value) {
				gp.owner = value;
			}
			rect.y += 2;
			float lineHeight = EditorGUIUtility.singleLineHeight;
			float spacing = EditorGUIUtility.standardVerticalSpacing;
			float width = rect.width;
			Rect nameRect = new Rect(rect.x, rect.y, width, lineHeight);
			nameRect = EditorGUI.PrefixLabel(nameRect, new GUIContent("Name"));
			EditorGUI.BeginChangeCheck();
			string newName = EditorGUI.TextField(nameRect, gp.name);
			if(EditorGUI.EndChangeCheck() && newName != gp.name) {
				if(GraphEditorUtility.ValidateGenericParameterName(value, gp, newName, out string error)) {
					string oldName = gp.name;
					uNodeEditorUtility.RegisterUndo(value, "Rename Generic Parameter");
					gp.name = newName;
					state.nameErrors.Remove(gp);
					GraphEditorUtility.RenameGenericParameter(value, oldName, newName);
					uNodeGUIUtility.GUIChangedMajor(value);
				}
				else {
					state.nameErrors[gp] = error;
				}
			}
			else if(state.nameErrors.TryGetValue(gp, out var pendingError) && GraphEditorUtility.ValidateGenericParameterName(value, gp, gp.name, out _)) {
				state.nameErrors.Remove(gp);
			}
			Rect constraintRect = new Rect(rect.x, rect.y + lineHeight + spacing, width, lineHeight);
			uNodeGUIUtility.EditType(constraintRect, gp.typeConstraint ?? SerializedType.None, new GUIContent("Type Constraint", "Base class or interface constraint (e.g. where T : IComparable)"), type => {
				gp.typeConstraint = type;
				uNodeGUIUtility.GUIChangedMajor(value);
			}, filter: new FilterAttribute() { OnlyGetType = true, UnityReference = false }, targetObject: option.unityObject);
			Rect constraintKindRect = new Rect(rect.x, rect.y + (lineHeight + spacing) * 2, width, lineHeight);
			int constraintKindIndex = GetGenericConstraintKindIndex(gp, out string invalidConstraintLabel);
			string[] constraintKindOptions;
			if(invalidConstraintLabel != null) {
				constraintKindOptions = new string[genericConstraintKindOptions.Length + 1];
				Array.Copy(genericConstraintKindOptions, constraintKindOptions, genericConstraintKindOptions.Length);
				constraintKindOptions[genericConstraintKindOptions.Length] = invalidConstraintLabel;
			}
			else {
				constraintKindOptions = genericConstraintKindOptions;
			}
			constraintKindRect = EditorGUI.PrefixLabel(constraintKindRect, new GUIContent("Special", "Special constraints: class, struct, new()"));
			EditorGUI.BeginChangeCheck();
			int newConstraintKindIndex = EditorGUI.Popup(constraintKindRect, constraintKindIndex, constraintKindOptions);
			if(EditorGUI.EndChangeCheck() && newConstraintKindIndex != constraintKindIndex && newConstraintKindIndex >= 0 && newConstraintKindIndex < genericConstraintKindOptions.Length) {
				uNodeEditorUtility.RegisterUndo(value, "Change Generic Parameter Constraints");
				gp.classConstraint = newConstraintKindIndex == 1 || newConstraintKindIndex == 4;
				gp.structConstraint = newConstraintKindIndex == 2;
				gp.newConstraint = newConstraintKindIndex == 3 || newConstraintKindIndex == 4;
				state.removeError = null;
				SyncToFunction(value, state);
			}
			var errors = GetGenericParameterErrors(value, gp, state);
			float errorY = rect.y + (lineHeight + spacing) * 3;
			for(int i = 0; i < errors.Count; i++) {
				EditorGUI.HelpBox(new Rect(rect.x, errorY, width, lineHeight), errors[i], MessageType.Error);
				errorY += lineHeight + 2;
			}
		}

		private void DrawGenericParameters(Function value, DrawerOption option) {
			EditorGUILayout.Space();
			if(value.parent is Property) {
				EditorGUILayout.HelpBox("Property accessor functions cannot be generic.", MessageType.Info);
				return;
			}
			bool isUnityMessage = GraphEditorUtility.IsUnityMessageFunction(value);
			if(isUnityMessage) {
				EditorGUILayout.HelpBox("Unity message functions cannot be generic.", MessageType.Error);
			}
			var state = GetState(value);
			if(state.removeError != null) {
				EditorGUILayout.HelpBox(state.removeError, MessageType.Error);
			}
			var reorderable = uNodeGUI.GetReorderableList(
				state.list,
				"Generic Parameters",
				(rect, index, gp) => DrawGenericParameterElement(rect, gp, value, option, state),
				add: isUnityMessage ? null : (rect) => AddGenericParameter(value, state),
				remove: (index) => RemoveGenericParameter(value, state, index),
				reorder: (list, oldIndex, newIndex) => {
					state.removeError = null;
					SyncToFunction(value, state);
				},
				elementHeight: (index) => GetGenericParameterElementHeight(value, state, index),
				undoObject: option.unityObject,
				onChanged: () => {
					state.removeError = null;
					SyncToFunction(value, state);
				});
			reorderable.displayAdd = !isUnityMessage;
			reorderable.displayRemove = true;
			reorderable.DoLayoutList();
		}
	}
}
