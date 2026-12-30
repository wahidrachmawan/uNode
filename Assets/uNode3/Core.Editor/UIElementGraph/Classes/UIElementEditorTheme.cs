using System;
using UnityEngine;
using UnityEditor;
using UnityEngine.UIElements;

namespace MaxyGames.UNode.Editors {
	public enum DisplayValueKind {
		Outside,
		Inside,
	}

	[System.Serializable]
	public class UIElementEditorTheme : EditorTheme {
		public bool coloredPortBorder = true;
		public bool coloredReference;
		public bool coloredNodeBorder = true;
		public DisplayValueKind preferredDisplayValue;

		[Header("Minimap")]
		public bool enableMinimap = true;
		[Range(0.1f, 1)]
		public float minimapOpacity = 0.6f;
		public Color minimapViewportColor = new Color(0.106f, 0.337f, 0.671f, 0.9f);
		public Color minimapSelectedNodeColor = new Color(0.42f, 0.68f, 1f, 0.95f);
		public Color minimapViewportFillColor = new Color(0.106f, 0.337f, 0.671f, 0.16f);
		public Color minimapSearchMatchColor = new Color(1f, 0.78f, 0.25f, 0.95f);

		public enum MinimapType {
			Floating,
			Anchored,
			UpperLeft,
			UpperRight,
			BottomLeft,
			BottomRight,
		}
		[HideInInspector]
		public MinimapType minimapType;
		[HideInInspector]
		public Rect minimapPosition = new Rect(0, 0, 200, 180);
		
		[Header("Debug Hierarchy Color")]
		public Color nodeSuccessColor = Color.green;
		public Color nodeFailureColor = Color.red;
		public Color nodeRunningColor = Color.blue;

		[Header("Styles")]
		public StyleSheet graphStyle;
		public StyleSheet nodeStyle;
		// public StyleSheet controlStyle;
		public StyleSheet blockStyle;
		public StyleSheet transitionStyle;
		public StyleSheet graphPanelStyle;
		public StyleSheet portStyle;
		public StyleSheet tabbarStyle;

		public override Type GetGraphType() {
			return typeof(UIElementGraph);
		}
	}

	[CustomEditor(typeof(UIElementEditorTheme), true)]
	class UIElementEditorThemeEditor : Editor {
		public override void OnInspectorGUI() {
			base.OnInspectorGUI();
			if(GUILayout.Button("Reload Editor")) {
				uNodePreference.ReloadTheme();
			}
		}
	}
}