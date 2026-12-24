using UnityEngine;
using System.Collections.Generic;
using MaxyGames.UNode;
using MaxyGames.UNode.Nodes;
using UnityEngine.UIElements;
using UnityEditor;

namespace MaxyGames.UNode.Editors {
	class DragHandlerMenuFor_CreateEvent : DragHandleMenuAction {
		public override string name => "Create Event Listener";

		public override int order => int.MinValue;

		public override void OnClick(DragHandlerData data) {
			if(data is DragHandlerDataForGraphElement d) {
				if(d.droppedTarget is NodeObject droppedNode && droppedNode.node is CSharpEventListener existing) {
					AssignTarget(existing, d, data);
					d.graphEditor.Refresh();
					return;
				}

				NodeEditorUtility.AddNewNode(d.graphData, d.mousePositionOnCanvas, delegate (CSharpEventListener node) {
					AssignTarget(node, d, data);
				});
				d.graphEditor.Refresh();
			}
		}

		private static void AssignTarget(CSharpEventListener node, DragHandlerDataForGraphElement d, DragHandlerData data) {
			if(data.draggedValue is Variable variable) {
				var member = variable.GetMemberInfo();
				if(member != null) {
					node.target = MemberData.CreateFromMember(member);
					node.Register();
					if(!node.target.isStatic) {
						node.instance.AssignToDefault(MemberData.This(d.graphData.graph));
					}
				}
			}
			else if(data.draggedValue is Property property) {
				var member = property.GetMemberInfo();
				if(member != null) {
					node.target = MemberData.CreateFromMember(member);
					node.Register();
					if(!node.target.isStatic) {
						node.instance.AssignToDefault(MemberData.This(d.graphData.graph));
					}
				}
			}
			node.Register();
		}

		public override bool IsValid(DragHandlerData data) {
			if(data is DragHandlerDataForGraphElement d) {
				if(d.draggedValue is Variable variable) {
					if(variable.type == null || !variable.type.IsSubclassOf(typeof(System.Delegate))) {
						return false;
					}
				}
				else if(d.draggedValue is Property property) {
					var type = property.ReturnType();
					if(type == null || !type.IsSubclassOf(typeof(System.Delegate))) {
						return false;
					}
				}
				else {
					return false;
				}

				if(d.graphData.currentCanvas is MainGraphContainer) {
					if(d.graphData.graph is not IStateGraph) {
						return false;
					}
				}
				else if(d.graphData.currentCanvas is NodeObject nodeObject) {
					if(nodeObject.node is not INodeWithEventHandler) {
						return false;
					}
				}
				return true;
			}
			return false;
		}
	}
}