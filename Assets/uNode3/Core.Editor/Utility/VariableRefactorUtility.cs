using UnityEngine;

namespace MaxyGames.UNode.Editors {
	/// <summary>
	/// Refactor operations for graph variables.
	/// </summary>
	public static class VariableRefactorUtility {
		/// <summary>
		/// True when the variable is inside a local variable container (function or linked macro)
		/// and not inside the graph class variable container.
		/// </summary>
		public static bool IsLocalVariable(Variable variable) {
			if(variable == null || !variable.IsValid)
				return false;
			var graph = variable.graph;
			if(graph == null || variable.parent == null)
				return false;
			var container = variable.parent.GetObjectInParent<VariableContainer>();
			return container != null && container != graph.variableContainer;
		}

		/// <summary>
		/// Move a local variable to the graph class variable container.
		/// Returns true when the variable was moved.
		/// </summary>
		public static bool MoveLocalVariableToClassVariable(Variable variable) {
			if(!IsLocalVariable(variable))
				return false;
			var graph = variable.graph;
			if(graph == null || !graph.CanAddVariable())
				return false;
			var localSystem = variable.GetObjectInParent<ILocalVariableSystem>();
			if(localSystem == null)
				return false;

			uNodeEditorUtility.RegisterUndo(variable, "Move to class variable: " + variable.name);

			string uniqueName = GraphEditorUtility.GetUniqueName(variable.name, graph);
			if(uniqueName != variable.name) {
				variable.name = uniqueName;
			}
			// Class variables keep their value on the graph instance.
			variable.resetOnEnter = false;
			variable.modifier.SetPrivate();
			if(localSystem is Function function && function.modifier.Static) {
				variable.modifier.Static = true;
			}
			// Same graph asset: SetParent keeps the element id, so references stay valid.
			variable.SetParent(graph.variableContainer);
			UpdateVariableReferences(variable);

			EditorReflectionUtility.UpdateRuntimeType(graph.graphContainer);
			return true;
		}

		private static void UpdateVariableReferences(Variable variable) {
			var graph = variable.graph;
			if(graph == null)
				return;
			graph.ForeachInChildrens(element => {
				GraphEditorUtility.Analizer.AnalizeObject(element,
					obj => obj is MemberData member && IsVariableReference(member, variable),
					obj => {
						var member = obj as MemberData;
						if(member.targetType == MemberData.TargetType.uNodeLocalVariable) {
							member.targetType = MemberData.TargetType.uNodeVariable;
						}
						if(member.Items != null) {
							foreach(var item in member.Items) {
								if(item != null &&
									item.reference is UReference reference &&
									object.ReferenceEquals(reference.GetGraphElement(), variable)) {
									reference.SetGraphElement(variable);
									item.name = variable.name;
								}
							}
						}
						member.ResetCache();
					});
			}, true);
		}

		private static bool IsVariableReference(MemberData member, Variable variable) {
			if(member.targetType != MemberData.TargetType.uNodeVariable &&
				member.targetType != MemberData.TargetType.uNodeLocalVariable)
				return false;
			if(member.startItem == null)
				return false;
			return object.ReferenceEquals(member.startItem.GetReferenceValue(), variable);
		}
	}
}
