using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace MaxyGames.UNode.Editors {
	internal static class NodeHelpStyle {
		public static bool isLight {
			get {
				var theme = uNodePreference.editorTheme;
				return theme != null && theme.visual == EditorThemeVisualMode.Light;
			}
		}

		public static Color background => isLight ? new Color(0.965f, 0.965f, 0.965f, 0.99f) : new Color(0.145f, 0.145f, 0.145f, 0.99f);
		public static Color border => isLight ? new Color(0.66f, 0.66f, 0.66f, 1f) : new Color(0.32f, 0.32f, 0.32f, 1f);
		public static Color title => isLight ? new Color(0.08f, 0.08f, 0.08f, 1f) : new Color(0.94f, 0.94f, 0.94f, 1f);
		public static Color body => isLight ? new Color(0.16f, 0.16f, 0.16f, 1f) : new Color(0.84f, 0.84f, 0.84f, 1f);
		public static Color muted => isLight ? new Color(0.42f, 0.42f, 0.42f, 1f) : new Color(0.62f, 0.62f, 0.62f, 1f);
		public static Color codeBackground => isLight ? new Color(0.90f, 0.90f, 0.90f, 1f) : new Color(0.095f, 0.095f, 0.095f, 1f);
		public static Color codeText => isLight ? new Color(0.12f, 0.22f, 0.12f, 1f) : new Color(0.78f, 0.87f, 0.78f, 1f);
		public static Color accent => isLight ? new Color(0.12f, 0.42f, 0.72f, 1f) : new Color(0.30f, 0.58f, 0.92f, 1f);
		public static Color buttonBackground => isLight ? new Color(0f, 0f, 0f, 0.07f) : new Color(1f, 1f, 1f, 0.10f);
		public static Color flowColor => new Color(0.90f, 0.62f, 0.20f, 1f);

		public static Color GetPortColor(NodeHelpPortInfo port) {
			if(port == null)
				return muted;
			if(port.isFlow)
				return flowColor;
			if(port.type != null)
				return uNodePreference.GetColorForType(port.type);
			return muted;
		}
	}

	/// <summary>
	/// Floating help card shown when hovering a node on the graph canvas.
	/// </summary>
	public class NodeHelpCard : VisualElement {
		private const float CardWidth = 360f;

		private readonly UIElementGraph graphEditor;
		private readonly Image icon;
		private readonly Label titleLabel;
		private readonly Label categoryLabel;
		private readonly Button pinButton;
		private readonly Button closeButton;
		private readonly ScrollView bodyScroll;
		private readonly Label descriptionLabel;
		private readonly Label commentLabel;
		private readonly VisualElement portsContainer;
		private readonly Label codeHeaderLabel;
		private readonly Label codeLabel;

		private NodeObject nodeObject;
		private UNodeView nodeView;
		private bool pinned;
		private bool cardHovered;
		private bool shown;
		private int showToken;

		public bool isPinned => pinned;
		public bool isCardHovered => cardHovered;
		public bool isShown => shown;
		public NodeObject currentNode => nodeObject;
		public UNodeView currentView => nodeView;

		public NodeHelpCard(UIElementGraph graphEditor) {
			this.graphEditor = graphEditor;
			name = "node-help-card";
			style.position = Position.Absolute;
			style.width = CardWidth;
			style.display = DisplayStyle.None;
			style.flexDirection = FlexDirection.Column;
			style.paddingTop = 10;
			style.paddingBottom = 10;
			style.paddingLeft = 10;
			style.paddingRight = 10;
			style.borderTopWidth = 1;
			style.borderBottomWidth = 1;
			style.borderLeftWidth = 1;
			style.borderRightWidth = 1;
			style.borderTopLeftRadius = 6;
			style.borderTopRightRadius = 6;
			style.borderBottomLeftRadius = 6;
			style.borderBottomRightRadius = 6;

			var header = new VisualElement();
			header.style.flexDirection = FlexDirection.Row;
			header.style.alignItems = Align.Center;
			header.style.marginBottom = 6;
			header.style.flexShrink = 0;
			Add(header);

			icon = new Image();
			icon.style.width = 16;
			icon.style.height = 16;
			icon.style.marginRight = 6;
			icon.style.flexShrink = 0;
			header.Add(icon);

			titleLabel = new Label();
			titleLabel.style.fontSize = 12;
			titleLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
			titleLabel.style.flexShrink = 1;
			titleLabel.style.overflow = Overflow.Hidden;
			titleLabel.style.textOverflow = TextOverflow.Ellipsis;
			header.Add(titleLabel);

			categoryLabel = new Label();
			categoryLabel.style.fontSize = 10;
			categoryLabel.style.marginLeft = 6;
			categoryLabel.style.flexShrink = 1;
			categoryLabel.style.overflow = Overflow.Hidden;
			categoryLabel.style.textOverflow = TextOverflow.Ellipsis;
			header.Add(categoryLabel);

			var spacer = new VisualElement();
			spacer.style.flexGrow = 1;
			spacer.style.flexShrink = 0;
			spacer.style.minWidth = 6;
			header.Add(spacer);

			pinButton = new Button(TogglePin) {
				text = "Pin",
				tooltip = "Keep this help card open",
			};
			pinButton.style.fontSize = 10;
			pinButton.style.height = 18;
			pinButton.style.paddingLeft = 6;
			pinButton.style.paddingRight = 6;
			pinButton.style.paddingTop = 0;
			pinButton.style.paddingBottom = 0;
			pinButton.style.marginLeft = 0;
			pinButton.style.marginRight = 2;
			pinButton.style.marginTop = 0;
			pinButton.style.marginBottom = 0;
			pinButton.style.borderTopLeftRadius = 3;
			pinButton.style.borderTopRightRadius = 3;
			pinButton.style.borderBottomLeftRadius = 3;
			pinButton.style.borderBottomRightRadius = 3;
			pinButton.style.flexShrink = 0;
			header.Add(pinButton);

			closeButton = new Button(Hide) {
				text = "×",
				tooltip = "Close",
			};
			closeButton.style.fontSize = 13;
			closeButton.style.width = 20;
			closeButton.style.height = 18;
			closeButton.style.paddingLeft = 0;
			closeButton.style.paddingRight = 0;
			closeButton.style.paddingTop = 0;
			closeButton.style.paddingBottom = 0;
			closeButton.style.marginLeft = 0;
			closeButton.style.marginRight = 0;
			closeButton.style.marginTop = 0;
			closeButton.style.marginBottom = 0;
			closeButton.style.borderTopLeftRadius = 3;
			closeButton.style.borderTopRightRadius = 3;
			closeButton.style.borderBottomLeftRadius = 3;
			closeButton.style.borderBottomRightRadius = 3;
			closeButton.style.flexShrink = 0;
			header.Add(closeButton);

			bodyScroll = new ScrollView(ScrollViewMode.Vertical);
			bodyScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
			bodyScroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
			bodyScroll.style.flexGrow = 1;
			Add(bodyScroll);

			var body = bodyScroll.contentContainer;

			descriptionLabel = new Label();
			descriptionLabel.style.fontSize = 11;
			descriptionLabel.style.whiteSpace = WhiteSpace.Normal;
			descriptionLabel.style.marginBottom = 4;
			body.Add(descriptionLabel);

			commentLabel = new Label();
			commentLabel.style.fontSize = 10;
			commentLabel.style.whiteSpace = WhiteSpace.Normal;
			commentLabel.style.marginBottom = 4;
			body.Add(commentLabel);

			portsContainer = new VisualElement();
			body.Add(portsContainer);

			codeHeaderLabel = new Label("GENERATED C#");
			codeHeaderLabel.style.fontSize = 9;
			codeHeaderLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
			codeHeaderLabel.style.marginTop = 6;
			codeHeaderLabel.style.marginBottom = 3;
			body.Add(codeHeaderLabel);

			codeLabel = new Label();
			codeLabel.style.fontSize = 10;
			codeLabel.style.whiteSpace = WhiteSpace.Normal;
			codeLabel.style.paddingTop = 6;
			codeLabel.style.paddingBottom = 6;
			codeLabel.style.paddingLeft = 6;
			codeLabel.style.paddingRight = 6;
			codeLabel.style.borderTopLeftRadius = 4;
			codeLabel.style.borderTopRightRadius = 4;
			codeLabel.style.borderBottomLeftRadius = 4;
			codeLabel.style.borderBottomRightRadius = 4;
			body.Add(codeLabel);

			RegisterCallback<MouseEnterEvent>(evt => {
				cardHovered = true;
			});
			RegisterCallback<MouseLeaveEvent>(evt => {
				cardHovered = false;
				if(graphEditor != null)
					graphEditor.OnNodeHelpCardHoverExit(this);
			});
			RegisterCallback<GeometryChangedEvent>(evt => {
				if(graphEditor != null && shown)
					graphEditor.PositionNodeHelpCard(this);
			});
			ApplyTheme();
		}

		private void ApplyTheme() {
			style.backgroundColor = NodeHelpStyle.background;
			style.borderTopColor = NodeHelpStyle.border;
			style.borderBottomColor = NodeHelpStyle.border;
			style.borderLeftColor = NodeHelpStyle.border;
			style.borderRightColor = NodeHelpStyle.border;
			titleLabel.style.color = NodeHelpStyle.title;
			categoryLabel.style.color = NodeHelpStyle.muted;
			commentLabel.style.color = NodeHelpStyle.muted;
			codeHeaderLabel.style.color = NodeHelpStyle.muted;
			codeLabel.style.backgroundColor = NodeHelpStyle.codeBackground;
			UpdatePinButton();
		}

		private void UpdatePinButton() {
			pinButton.text = pinned ? "Pinned" : "Pin";
			pinButton.style.backgroundColor = pinned ? NodeHelpStyle.accent : NodeHelpStyle.buttonBackground;
			pinButton.style.color = pinned ? Color.white : NodeHelpStyle.title;
			closeButton.style.backgroundColor = NodeHelpStyle.buttonBackground;
			closeButton.style.color = NodeHelpStyle.title;
		}

		public void Show(UNodeView view, NodeObject node, NodeHelpInfo info) {
			nodeView = view;
			nodeObject = node;
			showToken++;
			ApplyTheme();
			icon.image = uNodeEditorUtility.GetTypeIcon(node.GetNodeIcon());
			titleLabel.text = string.IsNullOrEmpty(info.title) ? "Node" : info.title;
			categoryLabel.text = info.category ?? string.Empty;
			categoryLabel.style.display = string.IsNullOrEmpty(info.category) ? DisplayStyle.None : DisplayStyle.Flex;
			descriptionLabel.text = info.description ?? string.Empty;
			descriptionLabel.style.color = info.isFallbackDescription ? NodeHelpStyle.muted : NodeHelpStyle.body;
			descriptionLabel.style.unityFontStyleAndWeight = info.isFallbackDescription ? FontStyle.Italic : FontStyle.Normal;
			if(!string.IsNullOrEmpty(info.comment)) {
				commentLabel.text = "Note: " + info.comment.Trim();
				commentLabel.style.display = DisplayStyle.Flex;
			}
			else {
				commentLabel.style.display = DisplayStyle.None;
			}
			BuildPorts(info);
			codeHeaderLabel.text = "GENERATED C#";
			codeHeaderLabel.style.display = DisplayStyle.Flex;
			codeLabel.style.display = DisplayStyle.Flex;
			codeLabel.text = "Generating C#…";
			codeLabel.style.color = NodeHelpStyle.muted;
			shown = true;
			style.display = DisplayStyle.Flex;
			UpdatePinButton();
			ScheduleCode(info);
		}

		private void BuildPorts(NodeHelpInfo info) {
			portsContainer.Clear();
			AddPortSection("INPUTS", info.inputs);
			AddPortSection("OUTPUTS", info.outputs);
		}

		private void AddPortSection(string headerText, List<NodeHelpPortInfo> ports) {
			if(ports == null || ports.Count == 0)
				return;
			var header = new Label(headerText);
			header.style.fontSize = 9;
			header.style.unityFontStyleAndWeight = FontStyle.Bold;
			header.style.color = NodeHelpStyle.muted;
			header.style.marginTop = 4;
			header.style.marginBottom = 2;
			portsContainer.Add(header);
			for(int i = 0; i < ports.Count; i++) {
				portsContainer.Add(CreatePortRow(ports[i]));
			}
		}

		private static VisualElement CreatePortRow(NodeHelpPortInfo port) {
			var row = new VisualElement();
			row.style.marginBottom = 3;
			row.style.flexDirection = FlexDirection.Column;

			var top = new VisualElement();
			top.style.flexDirection = FlexDirection.Row;
			top.style.alignItems = Align.Center;
			row.Add(top);

			var dot = new VisualElement();
			dot.style.width = 7;
			dot.style.height = 7;
			dot.style.borderTopLeftRadius = 4;
			dot.style.borderTopRightRadius = 4;
			dot.style.borderBottomLeftRadius = 4;
			dot.style.borderBottomRightRadius = 4;
			dot.style.backgroundColor = NodeHelpStyle.GetPortColor(port);
			dot.style.marginRight = 5;
			dot.style.flexShrink = 0;
			top.Add(dot);

			var nameLabel = new Label(port.name);
			nameLabel.style.fontSize = 10;
			nameLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
			nameLabel.style.color = NodeHelpStyle.body;
			top.Add(nameLabel);

			var typeLabel = new Label("(" + port.typeName + ")");
			typeLabel.style.fontSize = 10;
			typeLabel.style.color = NodeHelpStyle.muted;
			typeLabel.style.marginLeft = 4;
			top.Add(typeLabel);

			if(port.isConnected) {
				var connectedLabel = new Label("•");
				connectedLabel.style.fontSize = 10;
				connectedLabel.style.color = NodeHelpStyle.muted;
				connectedLabel.style.marginLeft = 4;
				connectedLabel.tooltip = "Connected";
				top.Add(connectedLabel);
			}

			if(!string.IsNullOrEmpty(port.description) && !string.Equals(port.description, port.typeName, StringComparison.Ordinal)) {
				var descLabel = new Label(port.description);
				descLabel.style.fontSize = 10;
				descLabel.style.color = NodeHelpStyle.muted;
				descLabel.style.whiteSpace = WhiteSpace.Normal;
				descLabel.style.marginLeft = 12;
				row.Add(descLabel);
			}
			return row;
		}

		private void ScheduleCode(NodeHelpInfo info) {
			if(graphEditor == null || graphEditor.graphData == null)
				return;
			var owner = graphEditor.graphData.owner;
			int token = showToken;
			UIElementUtility.ScheduleOnce(this, () => {
				if(token != showToken || nodeObject == null)
					return;
				bool fromLastGeneration;
				string snippet = NodeHelpUtility.GetCodeSnippet(owner, nodeObject, out fromLastGeneration);
				if(token != showToken)
					return;
				if(string.IsNullOrEmpty(snippet)) {
					codeLabel.text = "No generated C# is available for this node.";
					codeLabel.style.color = NodeHelpStyle.muted;
				}
				else {
					codeHeaderLabel.text = fromLastGeneration ? "LAST GENERATED C#" : "GENERATED C#";
					codeLabel.text = snippet;
					codeLabel.style.color = NodeHelpStyle.codeText;
				}
				if(graphEditor != null)
					graphEditor.PositionNodeHelpCard(this);
			}, 1);
		}

		public void SetMaxBodyHeight(float height) {
			bodyScroll.style.maxHeight = Mathf.Max(120f, height);
		}

		public void SetPinned(bool value) {
			if(pinned == value)
				return;
			pinned = value;
			UpdatePinButton();
		}

		private void TogglePin() {
			pinned = !pinned;
			UpdatePinButton();
			if(!pinned && graphEditor != null) {
				graphEditor.OnNodeHelpCardPinReleased(this);
			}
		}

		public void Hide() {
			Hide(true);
		}

		public void Hide(bool resetPin) {
			showToken++;
			if(resetPin)
				pinned = false;
			cardHovered = false;
			nodeView = null;
			nodeObject = null;
			shown = false;
			style.display = DisplayStyle.None;
			UpdatePinButton();
		}
	}
}
