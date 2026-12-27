using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace MaxyGames.UNode.Editors {
	public partial class uNodeEditor {
		/// <summary>
		/// Set by the uNode DOTS editor assembly (when present) to detect ECS graphs
		/// without a hard assembly reference from the core editor.
		/// </summary>
		public static Func<UnityEngine.Object, bool> IsEcsGraph;

		/// <summary>
		/// Set by the uNode DOTS editor assembly to provide a one-line ECS compile status.
		/// </summary>
		public static Func<string> GetEcsCompileStatusText;

		/// <summary>
		/// Set by the uNode DOTS editor assembly. Called when the ECS status label is clicked.
		/// </summary>
		public static Action OnEcsStatusClicked;

		/// <summary>
		/// Raised when the ECS compile status changes. Core repaints all open windows.
		/// </summary>
		public static event Action EcsCompileStatusChanged;

		internal Label _ecsStatusLabel;

		/// <summary>
		/// Create the ECS status item inside the given status bar if needed and return it.
		/// </summary>
		internal Label EnsureEcsStatusLabel(VisualElement parent) {
			if(_ecsStatusLabel == null && parent != null) {
				var label = new Label();
				label.name = "status-ecs";
				label.pickingMode = PickingMode.Position;
				label.tooltip = "Click to open the ECS compile window or the first error.";
				label.RegisterCallback<ClickEvent>(evt => {
					try {
						OnEcsStatusClicked?.Invoke();
					}
					catch(Exception ex) {
						Debug.LogException(ex);
					}
					evt.StopPropagation();
				});
				label.style.height = 18;
				label.style.marginLeft = 4;
				label.style.marginRight = 8;
				label.style.unityTextAlign = TextAnchor.MiddleCenter;
				label.style.color = Color.white;
				label.style.fontSize = 11;
				label.style.display = DisplayStyle.None;
				parent.Add(label);
				_ecsStatusLabel = label;
			}
			return _ecsStatusLabel;
		}

		/// <summary>
		/// Update the ECS status label. The label is shown only when an ECS graph is open.
		/// </summary>
		internal void UpdateEcsStatusLabel() {
			try {
				string ecsText = null;
				if(IsEcsGraph != null && GetEcsCompileStatusText != null) {
					var graphObj = graphData != null ? graphData.graph as UnityEngine.Object : null;
					if(graphObj != null && IsEcsGraph(graphObj)) {
						ecsText = GetEcsCompileStatusText();
					}
				}
				var label = _ecsStatusLabel;
				if(label == null && rootVisualElement != null) {
					label = EnsureEcsStatusLabel(rootVisualElement.Q<VisualElement>("status-bar"));
				}
				if(label != null) {
					label.text = ecsText ?? string.Empty;
					label.style.display = string.IsNullOrEmpty(ecsText) ? DisplayStyle.None : DisplayStyle.Flex;
				}
			}
			catch(Exception ex) {
				Debug.LogException(ex);
			}
		}

		/// <summary>
		/// Notify all open uNode editor windows that the ECS compile status changed.
		/// </summary>
		public static void NotifyEcsCompileStatusChanged() {
			try {
				EcsCompileStatusChanged?.Invoke();
			}
			catch {
			}
			foreach(var w in openWindows) {
				if(w != null) {
					try {
						w.Repaint();
					}
					catch {
					}
				}
			}
		}
	}
}
