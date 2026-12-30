using System;
using System.Collections.Generic;
using System.Reflection;

namespace MaxyGames.UNode {
	/// <summary>
	/// Represents a generic parameter type (e.g. T) declared by a uNode Function.
	/// Mirrors System.Reflection generic parameter behavior.
	/// </summary>
	public class GenericParameterType : RuntimeType {
		public readonly GenericParameterData parameter;
		public readonly Function owner;

		public GenericParameterType(GenericParameterData parameter, Function owner) {
			this.parameter = parameter;
			this.owner = owner;
		}

		public override string Name => parameter != null && !string.IsNullOrEmpty(parameter.name) ? parameter.name : "T";

		public override string Namespace => null;

		public override string FullName => null;

		public override string AssemblyQualifiedName => null;

		public override Assembly Assembly => DeclaringType?.Assembly;

		public override Module Module => DeclaringType?.Module;

		public override Type UnderlyingSystemType => this;

		public override bool IsSerializable => false;

		public override Type BaseType {
			get {
				if(parameter != null && parameter.structConstraint) {
					return typeof(ValueType);
				}
				var constraint = parameter?.typeConstraint?.type;
				if(constraint != null && constraint != typeof(object) && !constraint.IsInterface) {
					return constraint;
				}
				return typeof(object);
			}
		}

		public override bool IsGenericParameter => true;

		public override bool IsGenericTypeParameter => false;

		public override bool IsGenericMethodParameter => true;

		public override bool ContainsGenericParameters => true;

		public override int GenericParameterPosition {
			get {
				if(owner != null && owner.genericParameters != null) {
					for(int i = 0; i < owner.genericParameters.Length; i++) {
						if(owner.genericParameters[i] == parameter) {
							return i;
						}
					}
				}
				return 0;
			}
		}

		public override GenericParameterAttributes GenericParameterAttributes {
			get {
				var attributes = GenericParameterAttributes.None;
				if(parameter != null) {
					if(parameter.structConstraint) {
						attributes |= GenericParameterAttributes.NotNullableValueTypeConstraint | GenericParameterAttributes.DefaultConstructorConstraint;
					}
					else {
						if(parameter.classConstraint) {
							attributes |= GenericParameterAttributes.ReferenceTypeConstraint;
						}
						if(parameter.newConstraint) {
							attributes |= GenericParameterAttributes.DefaultConstructorConstraint;
						}
					}
				}
				return attributes;
			}
		}

		public override Type[] GetGenericParameterConstraints() {
			var constraint = parameter?.typeConstraint?.type;
			bool hasConstraint = constraint != null && constraint != typeof(object);
			if(parameter != null && parameter.structConstraint) {
				if(hasConstraint) {
					return new[] { constraint, typeof(ValueType) };
				}
				return new[] { typeof(ValueType) };
			}
			if(hasConstraint) {
				return new[] { constraint };
			}
			return Type.EmptyTypes;
		}

		public override Type DeclaringType {
			get {
				if(owner != null && owner.graphContainer != null) {
					return ReflectionUtils.GetRuntimeType(owner.graphContainer);
				}
				return null;
			}
		}

		public override MethodBase DeclaringMethod {
			get {
				if(owner == null) {
					return null;
				}
				var graphType = owner.graphContainer != null ? ReflectionUtils.GetRuntimeType(owner.graphContainer) as RuntimeGraphType : null;
				if(graphType != null) {
					var methods = graphType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
					for(int i = 0; i < methods.Length; i++) {
						if(methods[i] is RuntimeGraphMethod runtimeMethod && runtimeMethod.target != null && runtimeMethod.target.reference == owner) {
							return runtimeMethod;
						}
					}
					return new RuntimeGraphMethod(graphType, new FunctionRef(owner));
				}
				return null;
			}
		}

		protected override bool IsValueTypeImpl() {
			return parameter != null && parameter.structConstraint;
		}

		public override bool IsEnum => false;

		public override bool IsAssignableFrom(Type c) {
			if(c == null) {
				return false;
			}
			return ReferenceEquals(this, c) || Equals(c);
		}

		public override bool IsInstanceOfType(object o) {
			return false;
		}

		/// <summary>
		/// Runtime compatibility check used by uNode conversion/type-checking.
		/// Unlike <see cref="IsInstanceOfType"/>, this returns true for values compatible with the generic parameter constraints.
		/// </summary>
		public bool IsValueCompatible(object o) {
			if(o == null) {
				return !IsValueType;
			}
			if(o is RuntimeType) {
				return true;
			}
			var valueType = o.GetType();
			if(parameter != null) {
				if(parameter.structConstraint && !valueType.IsValueType) {
					return false;
				}
				if(parameter.classConstraint && valueType.IsValueType) {
					return false;
				}
			}
			var constraint = ConstraintType;
			if(constraint != null && constraint != typeof(object)) {
				if(!constraint.IsInstanceOfType(o) && !valueType.IsCastableTo(constraint)) {
					return false;
				}
			}
			return true;
		}

		public override bool Equals(object obj) {
			if(ReferenceEquals(this, obj)) {
				return true;
			}
			if(obj is GenericParameterType other) {
				if(parameter != null || other.parameter != null) {
					return ReferenceEquals(parameter, other.parameter);
				}
				return owner == other.owner && Name == other.Name;
			}
			return false;
		}

		public override int GetHashCode() {
			if(parameter != null) {
				return parameter.GetHashCode();
			}
			return Name.GetHashCode();
		}

		public override string ToString() {
			return Name;
		}

		public override Type GetGenericTypeDefinition() {
			throw new InvalidOperationException("This operation is only valid on generic types.");
		}

		private Type ConstraintType => parameter?.typeConstraint?.type;

		private List<Type> GetLookupTypes() {
			var result = new List<Type>();
			var constraint = ConstraintType;
			if(constraint != null && constraint != typeof(object)) {
				if(constraint.IsInterface) {
					result.Add(typeof(object));
					result.Add(constraint);
					result.AddRange(constraint.GetInterfaces());
				}
				else {
					result.Add(constraint);
				}
			}
			else if(parameter != null && parameter.structConstraint) {
				result.Add(typeof(ValueType));
			}
			else {
				result.Add(typeof(object));
			}
			return result;
		}

		private static void AddUnique<T>(List<T> list, T[] items) where T : MemberInfo {
			if(items == null) {
				return;
			}
			for(int i = 0; i < items.Length; i++) {
				var item = items[i];
				if(item != null && !list.Contains(item)) {
					list.Add(item);
				}
			}
		}

		public override FieldInfo GetField(string name, BindingFlags bindingAttr) {
			var lookup = GetLookupTypes();
			for(int i = 0; i < lookup.Count; i++) {
				var field = lookup[i].GetField(name, bindingAttr);
				if(field != null) {
					return field;
				}
			}
			return null;
		}

		public override FieldInfo[] GetFields(BindingFlags bindingAttr) {
			var result = new List<FieldInfo>();
			var lookup = GetLookupTypes();
			for(int i = 0; i < lookup.Count; i++) {
				AddUnique(result, lookup[i].GetFields(bindingAttr));
			}
			return result.ToArray();
		}

		public override MethodInfo[] GetMethods(BindingFlags bindingAttr) {
			var result = new List<MethodInfo>();
			var lookup = GetLookupTypes();
			for(int i = 0; i < lookup.Count; i++) {
				AddUnique(result, lookup[i].GetMethods(bindingAttr));
			}
			return result.ToArray();
		}

		public override PropertyInfo[] GetProperties(BindingFlags bindingAttr) {
			var result = new List<PropertyInfo>();
			var lookup = GetLookupTypes();
			for(int i = 0; i < lookup.Count; i++) {
				AddUnique(result, lookup[i].GetProperties(bindingAttr));
			}
			return result.ToArray();
		}

		public override EventInfo GetEvent(string name, BindingFlags bindingAttr) {
			var lookup = GetLookupTypes();
			for(int i = 0; i < lookup.Count; i++) {
				var evt = lookup[i].GetEvent(name, bindingAttr);
				if(evt != null) {
					return evt;
				}
			}
			return null;
		}

		public override EventInfo[] GetEvents(BindingFlags bindingAttr) {
			var result = new List<EventInfo>();
			var lookup = GetLookupTypes();
			for(int i = 0; i < lookup.Count; i++) {
				AddUnique(result, lookup[i].GetEvents(bindingAttr));
			}
			return result.ToArray();
		}

		public override Type GetNestedType(string name, BindingFlags bindingAttr) {
			var lookup = GetLookupTypes();
			for(int i = 0; i < lookup.Count; i++) {
				var nestedType = lookup[i].GetNestedType(name, bindingAttr);
				if(nestedType != null) {
					return nestedType;
				}
			}
			return null;
		}

		public override Type[] GetNestedTypes(BindingFlags bindingAttr) {
			var result = new List<Type>();
			var lookup = GetLookupTypes();
			for(int i = 0; i < lookup.Count; i++) {
				AddUnique(result, lookup[i].GetNestedTypes(bindingAttr));
			}
			return result.ToArray();
		}

		public override MemberInfo[] GetMembers(BindingFlags bindingAttr) {
			var members = new List<MemberInfo>();
			members.AddRange(GetConstructors(bindingAttr));
			members.AddRange(GetFields(bindingAttr));
			members.AddRange(GetProperties(bindingAttr));
			members.AddRange(GetMethods(bindingAttr));
			members.AddRange(GetEvents(bindingAttr));
			members.AddRange(GetNestedTypes(bindingAttr));
			return members.ToArray();
		}

		public override Type GetInterface(string fullname, bool ignoreCase) {
			SplitName(fullname, out var name, out var ns);
			var interfaces = GetInterfaces();
			for(int i = 0; i < interfaces.Length; i++) {
				var iface = interfaces[i];
				if(!FilterApplyPrefixLookup(iface, name, ignoreCase)) {
					continue;
				}
				if(ns != null && !string.Equals(iface.Namespace, ns)) {
					continue;
				}
				return iface;
			}
			return null;
		}

		public override Type[] GetInterfaces() {
			var constraint = ConstraintType;
			if(constraint == null || constraint == typeof(object)) {
				return Type.EmptyTypes;
			}
			if(constraint.IsInterface) {
				var interfaces = constraint.GetInterfaces();
				var result = new Type[interfaces.Length + 1];
				result[0] = constraint;
				Array.Copy(interfaces, 0, result, 1, interfaces.Length);
				return result;
			}
			return constraint.GetInterfaces();
		}

		protected override TypeAttributes GetAttributeFlagsImpl() {
			return TypeAttributes.Public;
		}
	}
}
