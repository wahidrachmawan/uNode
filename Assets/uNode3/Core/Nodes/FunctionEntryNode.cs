using UnityEngine;
using System;
using System.Collections;
using System.Collections.Generic;

namespace MaxyGames.UNode.Nodes {
	public class FunctionEntryNode : BaseEntryNode {
		public FlowInput enter;

		public FlowOutput exit;

		[NonSerialized]
		public NodeContainerWithEntry container;

		protected override void OnRegister() {
			enter = new FlowInput(this, nameof(enter), flow => flow.Next(exit));
			exit = PrimaryFlowOutput(nameof(exit));
			container = nodeObject.GetObjectInParent<NodeContainerWithEntry>();
			if (container != null && container.Entry == this) {
				container.RegisterEntry(this);
			}
		}

		public override string GetTitle() {
			if(container is Function function && function.genericParameters != null && function.genericParameters.Length > 0) {
				return function.GetDisplayNameWithGenericParameters();
			}
			return base.GetTitle();
		}

		public override void CheckError(ErrorAnalyzer analizer) {
			base.CheckError(analizer);
			if (container != null && container.Entry != this) {
				analizer.RegisterError(this, "Multiple entry node is not supported.");
			}
		}
	}
}