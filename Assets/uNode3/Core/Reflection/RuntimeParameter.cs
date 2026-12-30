using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace MaxyGames.UNode {
	public abstract class RuntimeParameter<T> : RuntimeParameter {
		public readonly T target;

		public override Type ParameterType => typeof(T);

        public RuntimeParameter(T target) {
			this.target = target;
		}
	}

	public class RuntimeGraphParameter : RuntimeParameter<ParameterData> {
		private readonly Type[] genericArguments;
		private readonly MethodInfo member;
		private readonly int position;

		public RuntimeGraphParameter(ParameterData target) : base(target) { }

		public RuntimeGraphParameter(ParameterData target, Type[] genericArguments, MethodInfo member, int position) : base(target) {
			this.genericArguments = genericArguments;
			this.member = member;
			this.position = position;
		}

		public override string Name => target.name;

		public override MemberInfo Member => member ?? base.Member;

		public override int Position => position >= 0 ? position : base.Position;

		public override Type ParameterType {
			get {
				Type type = target.Type;
				if(genericArguments != null && genericArguments.Length > 0) {
					type = MemberDataUtility.SubstituteType(type, genericArguments);
				}
				switch(target.refKind) {
					case RefKind.Out:
					case RefKind.Ref:
					case RefKind.In:
						return ReflectionUtils.MakeByRefType(type);
				}
				return type;
			}
		}

		public override bool HasDefaultValue => target.hasDefaultValue;

		public override object DefaultValue => target.defaultValue;

		public override object RawDefaultValue => target.defaultValue;

		public override ParameterAttributes Attributes {
			get {
				var result = ParameterAttributes.None;
				if (target.refKind == RefKind.Out) {
					result = ParameterAttributes.Out;
				}
				//else if (target.refKind == RefKind.Ref) {
				//	return ParameterAttributes.Retval;
				//}
				else if(target.refKind == RefKind.In) {
					result = ParameterAttributes.In;
				}
				if(target.hasDefaultValue) {
					result |= ParameterAttributes.HasDefault;
					result |= ParameterAttributes.Optional;
				}
				return result;
			}
		}
	}

	public class RuntimeParameterInfo : RuntimeParameter {
		private readonly string name;
		private readonly Type type;
		private readonly ParameterAttributes attributes = ParameterAttributes.None;
		private readonly MemberInfo member;
		private readonly int position;
		private readonly bool hasDefaultValue;
		private readonly object defaultValue;

		public RuntimeParameterInfo(Type type) : this(type.Name.ToLower(), type, ParameterAttributes.None, null, -1) { }

		public RuntimeParameterInfo(string name, Type type) : this(name, type, ParameterAttributes.None, null, -1) { }

		public RuntimeParameterInfo(string name, Type type, ParameterAttributes attributes) : this(name, type, attributes, null, -1) { }

		public RuntimeParameterInfo(string name, Type type, ParameterAttributes attributes, MemberInfo member, int position, bool hasDefaultValue = false, object defaultValue = null) {
			this.name = name;
			this.type = type;
			this.attributes = attributes;
			this.member = member;
			this.position = position;
			this.hasDefaultValue = hasDefaultValue;
			this.defaultValue = defaultValue;
		}

		public override string Name => name;
		public override Type ParameterType => type;
		public override ParameterAttributes Attributes => attributes;
		public override MemberInfo Member => member ?? base.Member;
		public override int Position => position >= 0 ? position : base.Position;
		public override bool HasDefaultValue => hasDefaultValue;
		public override object DefaultValue => defaultValue;
		public override object RawDefaultValue => defaultValue;
	}

	public class RuntimeReturnParameter : RuntimeParameter {
		private readonly MethodInfo method;

		public RuntimeReturnParameter(MethodInfo method) {
			this.method = method;
		}

		public override string Name => null;
		public override Type ParameterType => method.ReturnType;
		public override MemberInfo Member => method;
		public override int Position => -1;
		public override ParameterAttributes Attributes => ParameterAttributes.None;
		public override bool HasDefaultValue => false;
		public override object DefaultValue => DBNull.Value;
		public override object RawDefaultValue => DBNull.Value;
	}

	public abstract class RuntimeParameter : ParameterInfo {
		public override ParameterAttributes Attributes => ParameterAttributes.None;

		public override object DefaultValue => null;

		public override bool HasDefaultValue => false;

		public override MemberInfo Member => base.Member;

		public override int MetadataToken => 0;

		public override IEnumerable<CustomAttributeData> CustomAttributes => base.CustomAttributes;

		public override int Position => base.Position;

		public override object RawDefaultValue => base.RawDefaultValue;

		public override object[] GetCustomAttributes(bool inherit) {
			return base.GetCustomAttributes(inherit);
		}

		public override object[] GetCustomAttributes(Type attributeType, bool inherit) {
			return base.GetCustomAttributes(attributeType, inherit);
		}

		public override IList<CustomAttributeData> GetCustomAttributesData() {
			return base.GetCustomAttributesData();
		}

		public override bool IsDefined(Type attributeType, bool inherit) {
			return base.IsDefined(attributeType, inherit);
		}

		public override string ToString() {
			var parameterType = ParameterType;
			string typeName = parameterType == null ? string.Empty : ReflectionUtils.FormatTypeName(parameterType);
			if(string.IsNullOrEmpty(Name)) {
				return typeName;
			}
			return typeName + " " + Name;
		}
	}
}
