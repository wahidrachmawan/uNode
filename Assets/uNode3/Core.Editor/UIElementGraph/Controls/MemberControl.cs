using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace MaxyGames.UNode.Editors.UIControl {
	[ControlField(typeof(MemberData))]
	public class MemberControl : ValueControl {
		ValueControl control;
		PopupElement popupElement;
		MemberData member => config.value as MemberData;

		string oldRichText;
		bool hideInstance = false;
		bool showInstance;
		Image iconElement;

		public MemberControl(ControlConfig config, bool autoLayout = false) : base(config, autoLayout) {
			Init();
		}

		void Init() {
			style.flexDirection = FlexDirection.Row;
			popupElement = new PopupElement();
			popupElement.richText = UIElementUtility.Theme.coloredReference;
			popupElement.visible = false;
			popupElement.AddManipulator(new LeftMouseClickable(PopupClick));
			popupElement.AddManipulator(new ContextualMenuManipulator(BuildContextualMenu));
			if(member == null) {
				config.value = MemberData.None;
			}

			if(config.filter == null) {
				config.filter = new FilterAttribute();
			}
			UpdateControl();
		}

		public void HideInstance(bool hide) {
			hideInstance = hide;
			UpdateControl();
		}

		public void UpdateControl() {
			if(control != null) {
				control.RemoveFromHierarchy();
				control = null;
				showInstance = false;
			}
			Type targetType = member.type;
			if(member.isTargeted) {
				tooltip = member.Tooltip;
				if(config.filter != null) {
					tooltip += "\n\nType Filter:\t" + config.filter.Tooltip;
				}
				if(member.targetType == MemberData.TargetType.Values && targetType != null) {
					// var mVal = member.Get();
					// if(mVal != null && !mVal.GetType().IsCastableTo(portType)) {
					// 	portType = mVal.GetType();
					// }
					var controlAtts = UIElementUtility.FindControlsField();
					ControlConfig config = new ControlConfig() {
						owner = this.config.owner,
						value = member.Get(null),
						filter = this.config.filter,
						type = targetType,
						onValueChanged = (val) => {
							this.config.OnValueChanged(MemberData.CreateFromValue(val, member.type));
							MarkDirtyRepaint();
						},
					};
					if(config.value == null) {
						if(config.type.IsValueType) {
							if(ReflectionUtils.CanCreateInstance(config.type)) {
								//Ensure to initialize value for value type since value type cannot be null
								config.value = ReflectionUtils.CreateInstance(config.type);
								member.CopyFrom(MemberData.CreateFromValue(config.value));
							}
							else {
								member.CopyFrom(MemberData.None);
							}
						}
					}
					else if(config.value.GetType().IsCastableTo(targetType) == false) {
						config.value = ReflectionUtils.CreateInstance(config.type);
						member.CopyFrom(MemberData.CreateFromValue(config.value));
					}
					control = UIElementUtility.CreateControl(targetType, config, ClassListContains("Layout"));
					if(control is ObjectControl && config.value == config.owner.nodeObject.graphContainer) {
						control = new DefaultControl(config, ClassListContains("Layout"));
					}
					if(control is StringControl && ClassListContains("multiline")) {
						(control as StringControl).field.multiline = true;
					}
					if(popupElement != null && popupElement.visible) {
						popupElement.visible = false;
						popupElement.RemoveFromHierarchy();
					}
				}
				else if(!member.IsTargetingUNode && !member.isStatic && !hideInstance && member.startType != null) {
					if(config.filter == null) {
						config.filter = new FilterAttribute();
					}
					FilterAttribute filter = config.filter;
					if(filter.UnityReference && !filter.OnlyGetType && !member.targetType.HasFlags(
						MemberData.TargetType.Values |
						MemberData.TargetType.Type |
						MemberData.TargetType.Null |
						MemberData.TargetType.uNodeGenericParameter)) {
						Type portType = member.startType;
						if(member.instance is MemberData) {
							portType = typeof(MemberData);
						}
						if(member.GetInstance() == config.owner.nodeObject.graphContainer) {
							//Self instance
							if(member.targetType != MemberData.TargetType.Self) {
								control = new PopupControl("this", ClassListContains("Layout"));
							}
						}
						else {
							CreateInstanceControl(portType);
						}
						showInstance = true;
					}
				}
			}
			if(popupElement != null) {
				if(!popupElement.visible && (control == null || showInstance || config.filter == null || config.filter.ValidTargetType != MemberData.TargetType.Values)) {
					UpdatePopupLabel();
					popupElement.style.visibility = StyleKeyword.Null;
					Add(popupElement);
				}
				popupElement.MarkDirtyRepaint();
			}
			if(control != null) {
				control.RemoveFromHierarchy();
				Insert(0, control);

				bool showIcon = false;
				if(config.filter != null) {
					if(member.targetType == MemberData.TargetType.Values && targetType != null) {
						var filterType = config.filter.Types.Count == 0 ? config.type : config.filter.GetActualType();
						if(filterType != targetType && member.Get(null) != null) {
							showIcon = true;
						}
					}
				}
				if(showIcon) {
					if(iconElement == null) {
						iconElement = new Image() { name = "member-icon" };
						Insert(0, iconElement);
					}
					iconElement.RemoveFromHierarchy();
					Insert(0, iconElement);
					iconElement.image = uNodeEditorUtility.GetTypeIcon(targetType);
				}
				else {
					if(iconElement != null && iconElement.parent != null) {
						iconElement.RemoveFromHierarchy();
					}
				}
			}
		}

		void CreateInstanceControl(Type instanceType) {
			var controlAtts = UIElementUtility.FindControlsField();
			ControlConfig config = new ControlConfig() {
				owner = this.config.owner,
				value = member.instance,
				filter = new FilterAttribute(member.startType),
				type = member.startType,
				onValueChanged = (val) => {
					bool flag3 = false;
					if(member.instance != null && !member.instance.GetType().IsCastableTo(instanceType)) {
						flag3 = true;
					}
					member.instance = val;
					this.config.OnValueChanged(member);
					MarkDirtyRepaint();
					if(flag3) {
						UpdateControl();
					}
				},
			};
			control = UIElementUtility.CreateControl(instanceType, config, ClassListContains("Layout"));
			if(control is ObjectControl) {
				var objectControl = control as ObjectControl;
				if(config.value != null && !config.value.GetType().IsCastableTo(instanceType)) {
					objectControl.style.backgroundColor = Color.red;
				}
				objectControl.AddManipulator(new ContextualMenuManipulator(evt => {
					object instance = member.instance;
					if(instance != null) {
						if(instance as GameObject) {
							var go = instance as GameObject;
							Component[] comps = go.GetComponents<Component>();
							evt.menu.AppendAction("0-" + typeof(GameObject).Name, (act) => {
								objectControl.config.OnValueChanged(go);
								UpdateControl();
							}, DropdownMenuAction.AlwaysEnabled);
							for(int x = 0; x < comps.Length; x++) {
								Component com = comps[x];
								evt.menu.AppendAction((x + 1) + "-" + com.GetType().Name, (act) => {
									objectControl.config.OnValueChanged(com);
									UpdateControl();
								}, DropdownMenuAction.AlwaysEnabled);
							}
						}
						else if(instance as Component) {
							var component = instance as Component;
							Component[] comps = component.GetComponents<Component>();
							evt.menu.AppendAction("0-" + typeof(GameObject).Name, (act) => {
								objectControl.config.OnValueChanged(new MemberData(component.gameObject));
								UpdateControl();
							}, DropdownMenuAction.AlwaysEnabled);
							for(int x = 0; x < comps.Length; x++) {
								Component com = comps[x];
								evt.menu.AppendAction((x + 1) + "-" + com.GetType().Name, (act) => {
									objectControl.config.OnValueChanged(com);
									UpdateControl();
								}, DropdownMenuAction.AlwaysEnabled);
							}
						}
					}
					evt.menu.AppendSeparator("");
					if(config.owner.nodeObject != null) {
						//uNodeRoot UNR = config.owner.targetNode.owner;
						//if(UNR != null) {
						//	GameObject go = UNR.gameObject;
						//	Component[] comps = go.GetComponents<Component>();
						//	evt.menu.AppendAction("this uNode/0-" + typeof(GameObject).Name, (act) => {
						//		objectControl.config.OnValueChanged(go);
						//		UpdateControl();
						//	}, DropdownMenuAction.AlwaysEnabled);
						//	for(int x = 0; x < comps.Length; x++) {
						//		Component com = comps[x];
						//		evt.menu.AppendAction("this uNode/" + x + "-" + com.GetType().Name, (act) => {
						//			objectControl.config.OnValueChanged(com);
						//			UpdateControl();
						//		}, DropdownMenuAction.AlwaysEnabled);
						//	}
						//}
					}
					evt.menu.AppendAction("Reset", (act) => {
						objectControl.config.OnValueChanged(null);
						UpdateControl();
					}, DropdownMenuAction.AlwaysEnabled);

				}));
			}
		}

		void PopupClick(MouseUpEvent mouseEvent) {
			var filter = config.filter;
			if(filter.OnlyGetType && filter.CanManipulateArray()) {
				TypeBuilderWindow.Show(Vector2.zero, config.targetCanvas, filter, delegate (MemberData[] types) {
					uNodeEditorUtility.RegisterUndo(config.targetObject);
					member.CopyFrom(types[0]);
					config.OnValueChanged(member);
					config.owner.OnValueChanged();
					UpdateControl();
					config.owner.MarkRepaint();
				}, new TypeItem[1] { member }).ChangePosition(GUIUtility.GUIToScreenPoint(mouseEvent.mousePosition));
			}
			else {
				if(config.portReference?.GetPort() is ValuePort port) {
					var pos = port.node.position.position;
					pos.x -= 200;
					pos.y += port.node.position.height / 2;
					stackedActions.Clear();
					ShowMenu(port, pos, config.owner.graphEditor, filter);
				}
				else {
					ItemSelector.ShowWindow(config.targetCanvas, filter, (m) => {
						m.ResetCache();
						config.OnValueChanged(m);
						config.owner.OnValueChanged();
						UpdateControl();
						config.owner.MarkRepaint();
					}).ChangePosition(GUIUtility.GUIToScreenPoint(mouseEvent.mousePosition));
				}
			}
		}

		static List<Action> stackedActions = new List<Action>();

		static void PopStackedAction() {
			if(stackedActions.Count > 0) {
				uNodeThreadUtility.Queue(static () => {
					var action = stackedActions[stackedActions.Count - 1];
					stackedActions.RemoveAt(stackedActions.Count - 1);
					action?.Invoke();
				});
			}
		}

		static void ShowMenu(ValuePort port, Vector2 positionInCanvas, GraphEditor graphEditor, FilterAttribute filter) {
			filter.MaxMethodParam = int.MaxValue;
			FilterAttribute FA = filter;
			var types = FA.Types;
			FA = new FilterAttribute(FA) {
				ValidateType = (type) => {
					for(int i = 0; i < types.Count; i++) {
						if(NodeEditorUtility.CanAutoConvertType(type, types[i])) {
							return true;
						}
					}
					return types.Count == 0;
				},
				// DisplayDefaultStaticType = false
			};
			var nodeObject = port.node;
			var customItems = new List<ItemSelector.CustomItem>();
			var editorData = graphEditor.graphData;
			var portType = port.type;
			PortCommandData commandData = new PortCommandData() {
				portType = portType,
				portName = port.GetPrettyName(),
				port = port,
				portKind = PortKind.ValueInput,
				filter = filter,
			};
			customItems.AddRange(ItemSelector.MakeCustomItems(commandData, graphEditor, nodeObject, positionInCanvas, () => {
				graphEditor.Refresh();
			}, types));
			var win = graphEditor.ShowNodeMenu(positionInCanvas, FA, (n) => {
				void ExecuteStackedAction(NodeObject nodeObject) {
					if(nodeObject.ValueInputs.Count > 0) {
						if(Event.current != null) {
							if(Event.current.control) {
								for(int i = nodeObject.ValueInputs.Count - 1; i >= 0; i--) {
									var port = nodeObject.ValueInputs[i];
									if(port.hasValidConnections == false) {
										stackedActions.Add(() => {
											ShowMenu(port, new Vector2(positionInCanvas.x - 200, positionInCanvas.y), graphEditor, port.filter ?? new FilterAttribute(port.type));
										});
									}
								}
							}
						}
					}
					PopStackedAction();
				}

				if(n.nodeObject.CanGetValue()) {
					if(n is MultipurposeNode mNode) {
						var type = mNode.nodeObject.ReturnType();
						Type rightType = type;
						for(int i = 0; i < types.Count; i++) {
							if(NodeEditorUtility.CanAutoConvertType(type, types[i])) {
								rightType = types[i];
								break;
							}
						}
						if(!type.IsCastableTo(rightType)) {
							NodeEditorUtility.AutoConvertPort(
								type,
								rightType,
								NodeEditorUtility.GetPort<ValueOutput>(n),
								NodeEditorUtility.GetPort<ValueInput>(nodeObject),
								(node) => {
									port.ConnectTo(NodeEditorUtility.GetPort<ValueOutput>(node));
									GraphUtility.PlaceFit.PlaceFitNodes(node);
									positionInCanvas.x -= 200;
								}, graphEditor.graphData.currentCanvas, new FilterAttribute(rightType));
							ExecuteStackedAction(n);
							return;
						}
					}
					port.ConnectTo(n.nodeObject.primaryValueOutput);
				}
				GraphUtility.PlaceFit.PlaceFitNodes(n);
				ExecuteStackedAction(n);
			}, NodeFilter.ValueInput, stackCreateNode: false, additionalItems: customItems, expandedCategory: new[] { "@", "Data", "Compare", "Math" },
				processMember: member => {
					if(port is ValueInput input) {
						if(member.targetType is MemberData.TargetType.Method or MemberData.TargetType.uNodeFunction or MemberData.TargetType.Constructor or MemberData.TargetType.uNodeConstructor) {
							return false;
						}
						if(member.targetType is MemberData.TargetType.Null or MemberData.TargetType.None or MemberData.TargetType.NodePort) {
							uNodeEditorUtility.RegisterUndo(input.node.graphContainer);
							input.AssignToDefault(member);
							graphEditor.MarkRepaint(port.node);
							graphEditor.window?.SyncOtherWindowsShowingSameGraph(false);
							PopStackedAction();
							return true;
						}
						if(member.targetType == MemberData.TargetType.Self) {
							if(portType != member.type) {
								return false;
							}
						}
						else if(member.isStatic == false && member.IsTargetingReflection) {
							return false;
						}
						if(member.type.IsCastableTo(input.type)) {
							uNodeEditorUtility.RegisterUndo(input.node.graphContainer);
							input.AssignToDefault(member);
							graphEditor.MarkRepaint(port.node);
							graphEditor.window?.SyncOtherWindowsShowingSameGraph(false);
							PopStackedAction();
							return true;
						}
					}
					return false;
				});
			var portFilter = filter;
			win.editorData.selectIconCallback = (tree) => {
				if(tree is ISelectorItemWithType selectorItemWithType) {
					var itemType = selectorItemWithType.ItemType;
					if(itemType != null) {
						if(portFilter.IsValidType(itemType) == false) {
							return uNodeEditorUtility.GetTypeIcon(typeof(TypeIcons.RefreshIcon));
						}
					}
				}
				return null;
			};
		}

		void AppendAutoCompleteTypeMenu(ContextualMenuPopulateEvent evt) {
			evt.menu.AppendAction("Auto Complete Type...", (e) => {
				AutoCompleteIntegration.OpenTypePicker(AutoCompleteIntegration.GetElementScreenRect(popupElement), member != null ? member.startType : null, type => {
					uNodeEditorUtility.RegisterUndo(config.targetObject);
					var newMember = new MemberData(type, MemberData.TargetType.Type);
					if(member != null) {
						member.CopyFrom(newMember);
						config.OnValueChanged(member);
					} else {
						config.value = newMember;
						config.OnValueChanged(newMember);
					}
					config.owner.OnValueChanged();
					config.owner.MarkRepaint();
					UpdateControl();
				});
			}, DropdownMenuAction.AlwaysEnabled);
		}

		private void BuildContextualMenu(ContextualMenuPopulateEvent evt) {
			if(config.type != null) {
				if(config.filter == null || !config.filter.SetMember && config.filter.IsValidTarget(MemberData.TargetType.Values)) {
					evt.menu.AppendAction("To Default", (e) => {
						var member = this.member;
						if(config.type == typeof(Type)) {
							member = new MemberData(typeof(object));
						}
						else if(config.type is RuntimeType) {
							member = MemberData.CreateFromValue(null, config.type);
						}
						else {
							member = new MemberData(ReflectionUtils.CanCreateInstance(config.type) ? ReflectionUtils.CreateInstance(config.type) : null) {
								startType = config.type,
								type = config.type,
							};
						}
						config.OnValueChanged(member);
						config.owner.OnValueChanged();
						config.owner.MarkRepaint();
						UpdateControl();
					}, DropdownMenuAction.AlwaysEnabled);
					if(config.type == typeof(object)) {
						var types = EditorReflectionUtility.GetCommonType();
						foreach(var t in types) {
							evt.menu.AppendAction("To Value/" + t.PrettyName(), (e) => {
								var member = new MemberData(ReflectionUtils.CanCreateInstance(t) ? ReflectionUtils.CreateInstance(t) : null) {
									startType = t,
									type = t,
								};
								config.OnValueChanged(member);
								config.owner.OnValueChanged();
								config.owner.MarkRepaint();
								UpdateControl();
							}, DropdownMenuAction.AlwaysEnabled);
						}
					}
					else if(config.type == typeof(Type)) {
						var mPos = GraphEditor.openedGraph != null ? GraphEditor.openedGraph.GetMousePosition() : Vector2.zero;
						evt.menu.AppendAction("Change Type", (e) => {
							TypeBuilderWindow.Show(mPos, config.targetCanvas, new FilterAttribute() { OnlyGetType = true },
								delegate (MemberData[] types) {
									uNodeEditorUtility.RegisterUndo(config.targetObject);
									member.CopyFrom(types[0]);
									config.OnValueChanged(member);
									config.owner.OnValueChanged();
									config.owner.MarkRepaint();
									UpdateControl();
								}, new TypeItem[1] { member });
						}, DropdownMenuAction.AlwaysEnabled);
					}
					if(!config.type.IsValueType) {
						evt.menu.AppendAction("To Null", (e) => {
							uNodeEditorUtility.RegisterUndo(config.targetObject);
							member.CopyFrom(MemberData.Null);
							config.OnValueChanged(member);
							config.owner.OnValueChanged();
							config.owner.MarkRepaint();
							UpdateControl();
						}, DropdownMenuAction.AlwaysEnabled);
					}
				}
			}
			if(config.type == typeof(Type) || (config.filter != null && config.filter.OnlyGetType)) {
				AppendAutoCompleteTypeMenu(evt);
			}
			if((config.filter == null || !config.filter.OnlyGetType) && member != null &&
				member.targetType != MemberData.TargetType.Type &&
				member.targetType != MemberData.TargetType.Values &&
				member.targetType != MemberData.TargetType.Null &&
				member.targetType != MemberData.TargetType.uNodeGenericParameter) {
				var receiverType = AutoCompleteIntegration.GetReceiverType(member, config.filter);
				if(receiverType != null) {
					evt.menu.AppendAction("Auto Complete Member...", (e) => {
						AutoCompleteIntegration.OpenMemberPicker(AutoCompleteIntegration.GetElementScreenRect(popupElement), receiverType, member, config.filter, newMember => {
							uNodeEditorUtility.RegisterUndo(config.targetObject);
							member.CopyFrom(newMember);
							config.OnValueChanged(member);
							config.owner.OnValueChanged();
							config.owner.MarkRepaint();
							UpdateControl();
						});
					}, DropdownMenuAction.AlwaysEnabled);
				}
			}
			if(member.isTargeted) {
				UIElementUtility.ShowReferenceMenu(evt, member);
			}
		}

		void UpdatePopupLabel() {
			if(popupElement != null) {
				if(control == null || showInstance) {
					if(member.targetType == MemberData.TargetType.NodePort) {
						popupElement.text = string.Empty;
					}
					else {
						popupElement.text = popupElement.richText ? uNodeUtility.GetNicelyDisplayName(config.value) : uNodeUtility.GetDisplayName(config.value);
					}
					popupElement.EnableInClassList("Layout", ClassListContains("Layout"));
				}
				else {
					popupElement.text = string.Empty;
					popupElement.tooltip = string.Empty;
					popupElement.EnableInClassList("Layout", false);
				}
				if(oldRichText != popupElement.text) {
					if(!string.IsNullOrEmpty(popupElement.text)) {
						popupElement.tooltip = uNodeEditorUtility.RemoveHTMLTag(popupElement.text);
					}
					oldRichText = popupElement.text;
				}
			}
		}

		protected override void ImmediateRepaint() {
			if(uNodeThreadUtility.frame % 2 == 0) return;
			if(visible && resolvedStyle.opacity != 0) {
				UpdatePopupLabel();
			}
		}
	}
}