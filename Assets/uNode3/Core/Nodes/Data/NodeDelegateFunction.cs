using UnityEngine;
using System.Linq;
using System.Collections.Generic;
using System;
using System.Reflection;
using System.Linq.Expressions;

namespace MaxyGames.UNode.Nodes {
	[NodeMenu("Data", "Delegate Function", typeof(System.Delegate))]
	[Description("Create a delegate from c# method or graph function")]
	public class NodeDelegateFunction : ValueNode {
		public MultipurposeMember member = new MultipurposeMember();

		public MemberData target => member.target;

		public ValueInput instance { get; set; }

		protected override void OnRegister() {
			base.OnRegister();
			if(target.isAssigned && target.isStatic == false) {
				if(target.targetType != MemberData.TargetType.uNodeFunction) {
					instance = ValueInput(nameof(instance), target.startType);
				}
			}
		}

		#region Codegen
		public override void OnGeneratorInitialize() {
			base.OnGeneratorInitialize();
		}

		protected override string GenerateValueCode() {
			string result;
			if(instance != null) {
				result = CG.Value(instance).CGAccess(CG.Nameof(member.target));
			}
			else {
				result = CG.Nameof(member.target);
			}
			if(output.GetConnectedPorts().All(port => port.GetNode() is NodeSetValue)) {
				return result;
			}
			return CG.New(ReturnType(), result);
		}
		#endregion

		public override object GetValue(Flow flow) {
			if(target.isAssigned) {
				if(target.targetType == MemberData.TargetType.uNodeFunction) {
					var function = target.startItem.GetReferenceValue() as Function;
					if(function != null) {
						if(function.genericParameters != null && function.genericParameters.Length > 0) {
							throw new NotSupportedException($"Cannot create delegate for generic function: {function.name}. Generic function delegates are not supported.");
						}
						return function.GetDelegate(flow);
					}
				}
				else {
					var members = target.GetMembers();
					var lastMember = members[members.Length - 1] as MethodInfo;
					if(lastMember is IRuntimeMemberWithRef runtimeMemberWithRef) {
						var function = runtimeMemberWithRef.GetReferenceValue() as Function;
						if(function != null) {
							return function.GetDelegate(flow);
						}
					}
					if(instance != null) {
						return CustomDelegate.CreateDelegate(lastMember, instance.GetValue(flow));
					}
					else {
						return CustomDelegate.CreateDelegate(lastMember, null);
					}
				}
			}
			return null;
		}

		protected override bool CanGetValue() {
			return true;
		}

		protected override System.Type ReturnType() {
			if(target.isAssigned) {
				if(target.targetType == MemberData.TargetType.uNodeFunction) {
					var function = target.startItem.GetReferenceValue() as Function;
					if(function != null) {
						if(function.genericParameters != null && function.genericParameters.Length > 0) {
							return typeof(Delegate);
						}
						var type = function.ReturnType();
						var parameters = function.parameters.Select(p => p.isByRef ? p.Type.MakeByRefType() :  p.Type);
						if(parameters.Any(p => p.IsByRef) == false) {
							if(type == typeof(void)) {
								var delType = CustomDelegate.GetActionDelegateType(parameters.ToArray());
								foreach(var p in output.GetConnectedPorts()) {
									if(p.type.IsCastableTo(delType)) {
										delType = p.type;
										break;
									}
								}
								return delType;
							}
							else {
								var delType = CustomDelegate.GetFuncDelegateType(parameters.Append(type).ToArray());
								foreach(var p in output.GetConnectedPorts()) {
									if(p.type.IsCastableTo(delType)) {
										delType = p.type;
										break;
									}
								}
								return delType;
							}
						}
						else {
							var delType = CustomDelegate.GetDelegateType(parameters.Append(type).ToArray());
							foreach(var p in output.GetConnectedPorts()) {
								if(p.type.IsCastableTo(delType)) {
									delType = p.type;
									break;
								}
							}
							return delType;
						}
					}
				}
				else {
					var members = target.GetMembers(false);
					if(members != null && members.Length > 0) {
						var method = members[members.Length - 1] as MethodInfo;
						if(method != null) {
							var type = method.ReturnType;
							var parameters = method.GetParameters().Select(p => p.ParameterType);
							if(parameters.Any(p => p.IsByRef) == false) {
								if(type == typeof(void)) {
									var delType = CustomDelegate.GetActionDelegateType(parameters.ToArray());
									foreach(var p in output.GetConnectedPorts()) {
										if(p.type.IsCastableTo(delType)) {
											delType = p.type;
											break;
										}
									}
									return delType;
								}
								else {
									var delType = CustomDelegate.GetFuncDelegateType(parameters.Append(type).ToArray());
									foreach(var p in output.GetConnectedPorts()) {
										if(p.type.IsCastableTo(delType)) {
											delType = p.type;
											break;
										}
									}
									return delType;
								}
							}
						}
					}
				}
			}
			return typeof(Delegate);
		}

		public override string GetTitle() {
			if(target.isAssigned) {
				return $"Delegate: {target.GetDisplayName()}";
			}
			return "Delegate Function";
		}

		public override string GetRichTitle() {
			if(target.isAssigned) {
				return $"Delegate: {target.GetNicelyDisplayName()}";
			}
			return "Delegate Function";
		}

		public override void CheckError(ErrorAnalyzer analizer) {
			analizer.CheckValue(target, nameof(target), this);
			if(target.isAssigned) {
				if(target.isDeepTarget) {
					analizer.RegisterError(this, "Target is not support to use deep member targeting.");
				}
				if(target.targetType == MemberData.TargetType.uNodeFunction) {
					var function = target.startItem.GetReferenceValue() as Function;
					if(function != null && function.genericParameters != null && function.genericParameters.Length > 0) {
						analizer.RegisterError(this, "Delegate creation for generic functions is not supported.");
					}
				}
			}
		}
	}
}