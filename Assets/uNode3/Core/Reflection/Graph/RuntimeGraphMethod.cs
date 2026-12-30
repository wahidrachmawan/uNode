using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Reflection;

namespace MaxyGames.UNode {
	public class RuntimeGraphMethod : RuntimeMethod<FunctionRef>, ISummary, IRuntimeMemberWithRef {
		private Type[] functionTypes;
		private Type[] genericArguments;
		private RuntimeGraphMethod genericDefinition;
		private Dictionary<string, RuntimeGraphMethod> genericInstances;

		public RuntimeGraphMethod(RuntimeType owner, FunctionRef target) : base(owner, target) {
			this.target = target;
		}

		private RuntimeGraphMethod(RuntimeType owner, FunctionRef target, Type[] genericArguments, RuntimeGraphMethod definition) : base(owner, target) {
			this.target = target;
			this.genericArguments = genericArguments;
			this.genericDefinition = definition;
		}

		public override string Name => target.name;

		public override Type ReturnType {
			get {
				target.reference?.EnsureGenericParameterOwners();
				Type returnType = target.ReturnType();
				if(genericArguments != null && genericArguments.Length > 0) {
					returnType = MemberDataUtility.SubstituteType(returnType, genericArguments);
				}
				return returnType;
			}
		}

		public override bool IsGenericMethod {
			get {
				var reference = target.reference;
				return reference != null && reference.genericParameters != null && reference.genericParameters.Length > 0;
			}
		}

		public override bool IsGenericMethodDefinition => IsGenericMethod && genericArguments == null;

		public override bool IsConstructedGenericMethod => IsGenericMethod && genericArguments != null;

		public override bool ContainsGenericParameters {
			get {
				if(IsGenericMethodDefinition) {
					return true;
				}
				if(genericArguments != null) {
					for(int i = 0; i < genericArguments.Length; i++) {
						if(genericArguments[i] != null && genericArguments[i].ContainsGenericParameters) {
							return true;
						}
					}
				}
				return false;
			}
		}

		public override Type[] GetGenericArguments() {
			if(genericArguments != null) {
				return genericArguments;
			}
			var reference = target.reference;
			reference?.EnsureGenericParameterOwners();
			if(reference != null && reference.genericParameters != null && reference.genericParameters.Length > 0) {
				var result = new Type[reference.genericParameters.Length];
				for(int i = 0; i < result.Length; i++) {
					result[i] = reference.genericParameters[i].genericType;
				}
				return result;
			}
			return Type.EmptyTypes;
		}

		public override MethodInfo GetGenericMethodDefinition() {
			if(!IsGenericMethod) {
				throw new InvalidOperationException($"Method: {Name} is not a generic method.");
			}
			return genericDefinition ?? this;
		}

		public override MethodInfo MakeGenericMethod(params Type[] typeArguments) {
			if(!IsGenericMethod || genericArguments != null) {
				throw new InvalidOperationException($"Method: {Name} is not a generic method definition. MakeGenericMethod may only be called on a method for which MethodBase.IsGenericMethodDefinition is true.");
			}
			if(typeArguments == null) {
				throw new ArgumentNullException(nameof(typeArguments));
			}
			var reference = target.reference;
			reference.EnsureGenericParameterOwners();
			if(typeArguments.Length != reference.genericParameters.Length) {
				throw new ArgumentException($"The type or method has {reference.genericParameters.Length} generic parameter(s), but {typeArguments.Length} generic argument(s) were provided. A generic argument must be provided for each generic parameter.");
			}
			bool isOwnGenericParameters = true;
			for(int i = 0; i < typeArguments.Length; i++) {
				if(typeArguments[i] == null) {
					throw new ArgumentNullException(nameof(typeArguments));
				}
				if(!reference.genericParameters[i].IsValidTypeArgument(typeArguments[i])) {
					throw new ArgumentException($"GenericArguments[{i}], '{typeArguments[i]}', on '{this}' violates the constraint of type '{reference.genericParameters[i].name}'.");
				}
				if(isOwnGenericParameters) {
					var ownType = reference.genericParameters[i].genericType;
					if(!ReferenceEquals(typeArguments[i], ownType) && !typeArguments[i].Equals(ownType)) {
						isOwnGenericParameters = false;
					}
				}
			}
			if(isOwnGenericParameters) {
				return this;
			}
			string key = string.Join(",", typeArguments.Select(GetTypeKey));
			if(genericInstances == null) {
				genericInstances = new Dictionary<string, RuntimeGraphMethod>();
			}
			if(!genericInstances.TryGetValue(key, out var result)) {
				result = new RuntimeGraphMethod(owner, target, typeArguments, this);
				genericInstances[key] = result;
			}
			return result;
		}

		private static string GetTypeKey(Type type) {
			if(type == null) {
				return "<null>";
			}
			if(type is GenericParameterType genericParameter) {
				return "gp:" + (genericParameter.owner != null ? genericParameter.owner.id : 0) + ":" + genericParameter.Name + ":" + genericParameter.GenericParameterPosition;
			}
			if(type.IsArray) {
				return GetTypeKey(type.GetElementType()) + "[]";
			}
			if(type.IsGenericType) {
				var definition = type.GetGenericTypeDefinition();
				var args = type.GetGenericArguments();
				return (definition != null ? definition.FullName ?? definition.Name : type.FullName ?? type.Name) + "<" + string.Join(",", args.Select(GetTypeKey)) + ">";
			}
			return type.AssemblyQualifiedName ?? type.FullName ?? type.Name;
		}

		public override MethodAttributes Attributes {
			get {
				var modifier = target.reference?.modifier;
				if(modifier != null) {
					MethodAttributes att;
					if(modifier.isPublic) {
						att = MethodAttributes.Public;
					}
					else if(modifier.isProtected) {
						if(modifier.Internal) {
							att = MethodAttributes.FamORAssem;
						}
						else {
							att = MethodAttributes.Family;
						}
					}
					else {
						att = MethodAttributes.Private;
					}
					att |= MethodAttributes.HideBySig;
					if(modifier.Virtual || modifier.Abstract || modifier.Override) {
						att |= MethodAttributes.Virtual;
						if(!modifier.Override) {
							att |= MethodAttributes.NewSlot;
						}
					}
					if(modifier.Abstract) {
						att |= MethodAttributes.Abstract;
					}
					if(modifier.Sealed && (modifier.Virtual || modifier.Override)) {
						att |= MethodAttributes.Final;
					}
					if(modifier.Static || (owner != null && owner.IsAbstract && owner.IsSealed)) {
						att |= MethodAttributes.Static;
					}
					return att;
				}
				return base.Attributes;
			}
		}

		public override CallingConventions CallingConvention {
			get {
				return IsStatic ? CallingConventions.Standard : CallingConventions.Standard | CallingConventions.HasThis;
			}
		}

		public override MethodInfo GetBaseDefinition() {
			var modifier = target.reference?.modifier;
			if(modifier == null || !modifier.Override || owner == null) {
				return this;
			}
			var baseMethod = ReflectionUtils.FindBaseMethod(owner.BaseType, target.reference);
			if(baseMethod != null) {
				return baseMethod.GetBaseDefinition();
			}
			return this;
		}

		public override object Invoke(object obj, BindingFlags invokeAttr, Binder binder, object[] parameters, CultureInfo culture) {
			if(IsStatic) {
				if(owner is RuntimeGraphType runtimeGraph) {
					if(runtimeGraph.target != null) {
						if(runtimeGraph.target is IInstancedGraph instanced && instanced.Instance != null) {
							return DoInvoke(instanced, parameters);
						}
						if(runtimeGraph.target is IGraph graph) {
							if(target.reference == null) {
								throw new Exception($"Function: {target.name} was removed from graph: {owner}");
							}
							var instance = RuntimeGraphUtility.InitializeObjectGraph(graph, null);
							return target.reference.Invoke(instance, genericArguments, parameters);
						}
						return DoInvoke(runtimeGraph.target, parameters);
					}
					throw new NullReferenceException("The graph reference cannot be null");
				}
				throw new NotImplementedException();
			} else if(obj == null) {
				throw new NullReferenceException("The instance member cannot be null");
			}
			return DoInvoke(obj, parameters);
		}

		protected object DoInvoke(object obj, object[] parameters) {
			if(obj is IInstancedGraph instanced && instanced.Instance != null) {
				if(target.reference == null) {
					throw new Exception($"Function: {target.name} was removed from graph: {owner}");
				}
				return target.reference.Invoke(instanced.Instance, genericArguments, parameters);
			}
			else {
				if(obj is IRuntimeGenericFunction genericRuntime) {
					return genericRuntime.InvokeFunction(target.name, genericArguments, GetParamTypes(), parameters);
				}
				if(obj is IRuntimeFunction runtime) {
					if(genericArguments != null && genericArguments.Length > 0) {
						throw new NotSupportedException($"Invoking generic function: {Name} is not supported by runtime type: {obj.GetType()}");
					}
					return runtime.InvokeFunction(target.name, GetParamTypes(), parameters);
				}
				throw new Exception($"Invalid given instance when accessing function: {Name} from type: {owner.PrettyName(true)}\nThe instance type is: " + (obj != null ? obj.GetType() : "null"));
			}
		}

		//TODO: cache return parameters
		public override ParameterInfo[] GetParameters() {
			var reference = target.reference;
			reference?.EnsureGenericParameterOwners();
			var types = reference?.Parameters;
			if(types != null) {
				var param = new ParameterInfo[types.Count];
				for (int i = 0; i < types.Count;i++) {
					param[i] = new RuntimeGraphParameter(types[i], genericArguments, this, i);
				}
				return param;
			}
			return new ParameterInfo[0];
		}

		public override string ToString() {
			var genericArgs = GetGenericArguments();
			string name = Name;
			if(genericArgs.Length > 0) {
				name += "[" + string.Join(", ", genericArgs.Select(FormatType)) + "]";
			}
			var parameters = GetParameters();
			return FormatType(ReturnType) + " " + name + "(" + string.Join(", ", parameters.Select(p => FormatType(p.ParameterType))) + ")";
		}

		private static string FormatType(Type type) {
			if(type == null) {
				return "Void";
			}
			if(type.IsGenericType) {
				return type.ToString();
			}
			return type.Name;
		}

		public string GetSummary() {
			return target.GetSummary();
		}

		private Type[] GetParamTypes() {
			if(functionTypes == null) {
				var types = target.reference?.Parameters.Select(p => p.Type).ToArray();
				if(types != null && genericArguments != null && genericArguments.Length > 0) {
					for(int i = 0; i < types.Length; i++) {
						types[i] = MemberDataUtility.SubstituteType(types[i], genericArguments);
					}
				}
				functionTypes = types;
			}
			return functionTypes;
		}

		public BaseReference GetReference() {
			return target;
		}
	}
}
