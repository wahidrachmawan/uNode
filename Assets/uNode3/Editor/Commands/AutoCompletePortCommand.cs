using UnityEngine;

namespace MaxyGames.UNode.Editors.Commands {
	class AutoCompletePortCommand : PortMenuCommand {
		public override string name {
			get {
				return "Create from Auto Complete...";
			}
		}

		public override bool onlyContextMenu => true;

		public override bool IsValidPort(Node source, PortCommandData data) {
			return data != null && data.portKind == PortKind.ValueInput && data.port is ValuePort;
		}

		public override void OnClick(Node source, PortCommandData data, Vector2 mousePosition) {
			if(graph == null || data == null || !(data.port is ValuePort targetPort)) {
				return;
			}
			AutoCompleteIntegration.OpenGraphCommand(graph, mousePositionOnCanvas, nodes => {
				if(nodes == null || nodes.Count == 0) {
					return;
				}
				var created = nodes[nodes.Count - 1];
				if(created != null && targetPort != null) {
					ValueOutput output = created.primaryValueOutput;
					if(output == null) {
						foreach(var port in created.ValueOutputs) {
							if(port != null && port.CanGetValue()) {
								output = port;
								break;
							}
						}
					}
					if(output != null) {
						try {
							output.ConnectTo(targetPort);
						}
						catch { }
					}
				}
				if(graph.graphData != null) {
					graph.graphData.ClearSelection();
					graph.graphData.AddToSelection(nodes);
					graph.SelectionChanged();
				}
			});
		}
	}
}
