using UnityEngine;
using UnityEditor;
using System;
using System.Linq;
using System.Collections.Generic;

namespace MaxyGames.UNode.Editors {
    [CustomEditor(typeof(ScriptGraph), true)]
    public class ScriptGraphEditor : GraphAssetEditor {
		IScriptGraphType renamingType;
		string renameText;
		string renameError;

		public override void DrawGUI(bool isInspector) {
			var asset = target as ScriptGraph;
			using(new EditorGUILayout.HorizontalScope()) {
				asset.Namespace = EditorGUILayout.DelayedTextField("Namespace", asset.Namespace);
				Rect acRect = GUILayoutUtility.GetRect(24, EditorGUIUtility.singleLineHeight, GUILayout.ExpandWidth(false));
				AutoCompleteIntegration.AutoCompleteButton(acRect, asset.Namespace, result => {
					if(asset.Namespace == result) {
						return;
					}
					asset.Namespace = result;
					uNodeEditorUtility.MarkDirty(asset);
				}, AutoCompleteIntegration.ForNamespace());
			}
			uNodeGUI.DrawNamespace("Using Namespaces", asset.UsingNamespaces, asset, (arr) => {
				asset.UsingNamespaces = arr as List<string> ?? arr.ToList();
				uNodeEditorUtility.MarkDirty(asset);
			});
			if(isInspector) {
				EditorGUILayout.LabelField("Classes", EditorStyles.centeredGreyMiniLabel);
				using(new EditorGUILayout.VerticalScope("Box")) {
					DrawTypes(asset, null, 0);
					EditorGUILayout.Space();
					if(GUILayout.Button("New Type")) {
						ShowCreateTypeMenu(asset, null);
					}
				}
			}
		}

		void DrawTypes(ScriptGraph asset, IScriptGraphType parent, int depth) {
			List<IScriptGraphType> types = (parent != null
				? parent.GetNestedTypes()
				: asset.TypeList.GetTypes().Where(t => t.GetParentType() == null)).ToList();
			foreach(var type in types) {
				if(type == null) continue;
				if(depth > 64) continue;
				string label = !string.IsNullOrEmpty(type.ScriptName) ? type.ScriptName : !string.IsNullOrEmpty(type.TypeName) ? type.TypeName : asset.name;
				if(ReferenceEquals(renamingType, type)) {
					DrawRenameRow(asset, type, depth);
				}
				else {
					using(new EditorGUILayout.HorizontalScope()) {
						GUILayout.Space(depth * 16);
						string validationError = type.GetValidationError();
						if(!string.IsNullOrEmpty(validationError)) {
							GUILayout.Label(GetValidationContent(validationError), GUILayout.Width(18), GUILayout.Height(18));
						}
						if(GUILayout.Button(label, EditorStyles.miniButtonLeft, GUILayout.ExpandWidth(true))) {
							uNodeEditor.Open(type);
						}
						if(type.CanHaveNestedTypes()) {
							if(GUILayout.Button(new GUIContent("+", "New Nested Type"), EditorStyles.miniButtonMid, GUILayout.Width(22))) {
								ShowCreateTypeMenu(asset, type);
							}
						}
						if(GUILayout.Button(new GUIContent("Rename", "Rename this type"), EditorStyles.miniButtonMid, GUILayout.Width(60))) {
							renamingType = type;
							renameText = type.ScriptName;
							renameError = null;
						}
						if(GUILayout.Button(new GUIContent("Remove", "Remove this type"), EditorStyles.miniButtonRight, GUILayout.Width(60))) {
							RemoveType(asset, type);
						}
					}
				}
				DrawTypes(asset, type, depth + 1);
			}
		}

		void DrawRenameRow(ScriptGraph asset, IScriptGraphType type, int depth) {
			using(new EditorGUILayout.HorizontalScope()) {
				GUILayout.Space(depth * 16);
				renameText = EditorGUILayout.TextField(renameText);
				if(GUILayout.Button("Apply", EditorStyles.miniButton, GUILayout.Width(50))) {
					if(ScriptGraphEditorUtility.TryRenameScriptType(asset, type, renameText, out var error, out var externalReferences)) {
						renamingType = null;
						renameError = null;
						uNodeGUIUtility.GUIChangedMajor(type as UnityEngine.Object);
						Repaint();
						if(externalReferences != null && externalReferences.Count > 0) {
							string message = $"Renamed to '{renameText}'.\n\nThe following graphs still reference the old compiled type name and need to be recompiled:\n\n{ScriptGraphEditorUtility.FormatReferenceList(externalReferences)}";
							EditorUtility.DisplayDialog("Rename Script Type", message, "OK");
						}
					}
					else {
						renameError = error;
					}
				}
				if(GUILayout.Button("Cancel", EditorStyles.miniButton, GUILayout.Width(55))) {
					renamingType = null;
					renameError = null;
				}
			}
			if(!string.IsNullOrEmpty(renameError)) {
				EditorGUILayout.HelpBox(renameError, MessageType.Error);
			}
		}

		void ShowCreateTypeMenu(ScriptGraph asset, IScriptGraphType parent) {
			var menu = new GenericMenu();
			string prefix = parent != null ? "Nested " : string.Empty;
			menu.AddItem(new GUIContent(prefix + "Class"), false, () => CreateType(asset, typeof(ClassScript), parent, parent != null ? "newNestedClass" : "newClass", false));
			menu.AddItem(new GUIContent(prefix + "Struct"), false, () => CreateType(asset, typeof(ClassScript), parent, parent != null ? "newNestedStruct" : "newStruct", true));
			menu.AddItem(new GUIContent(prefix + "Interface"), false, () => CreateType(asset, typeof(InterfaceScript), parent, parent != null ? "newNestedInterface" : "newInterface", false));
			menu.AddItem(new GUIContent(prefix + "Enum"), false, () => CreateType(asset, typeof(EnumScript), parent, parent != null ? "newNestedEnum" : "newEnum", false));
			menu.ShowAsContext();
		}

		void CreateType(ScriptGraph asset, Type type, IScriptGraphType parent, string baseName, bool isStruct) {
			try {
				var created = ScriptGraphEditorUtility.CreateScriptType(asset, type, parent, baseName, isStruct);
				if(created != null) {
					uNodeEditorUtility.MarkDirty(asset);
					uNodeEditor.Open(created);
					Repaint();
				}
			}
			catch(Exception ex) {
				Debug.LogException(ex);
				EditorUtility.DisplayDialog("Create Script Type", ex.Message, "OK");
			}
		}

		void RemoveType(ScriptGraph asset, IScriptGraphType type) {
			var references = ScriptGraphEditorUtility.FindScriptTypeReferences(asset, type);
			if(references.Count > 0) {
				string message = $"The type '{type.ScriptName}' is referenced by:\n\n{ScriptGraphEditorUtility.FormatReferenceList(references)}\n\nRemove it and its nested types anyway?";
				if(!EditorUtility.DisplayDialog("Remove Script Type", message, "Remove", "Cancel"))
					return;
			}
			if(ScriptGraphEditorUtility.RemoveScriptType(asset, type, references.Count > 0)) {
				if(ReferenceEquals(renamingType, type)) {
					renamingType = null;
					renameError = null;
				}
				Repaint();
			}
		}

		static GUIContent GetValidationContent(string error) {
			var icon = EditorGUIUtility.IconContent("console.erroricon.sml");
			if(icon != null && icon.image != null) {
				return new GUIContent(icon.image, error);
			}
			return new GUIContent("!", error);
		}
	}
}
