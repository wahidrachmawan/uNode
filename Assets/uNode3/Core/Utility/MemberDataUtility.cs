using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using System.Reflection;

namespace MaxyGames.UNode {
	public static class MemberDataUtility {
		public const string RUNTIME_ID = "[runtime]";

		public static MemberData.ItemData CreateItemData(Variable variable) {
			if(variable == null)
				throw new ArgumentNullException(nameof(variable));
			if(variable.graphContainer == null)
				throw new NullReferenceException("The graph container is null");
			return new MemberData.ItemData() {
				name = variable.name,
				reference = new VariableRef(variable),
			};
		}

		public static MemberData.ItemData CreateItemData(Property property) {
			if(property == null)
				throw new ArgumentNullException(nameof(property));
			if(property.graphContainer == null)
				throw new NullReferenceException("The graph container is null");
			return new MemberData.ItemData() {
				name = property.name,
				reference = new PropertyRef(property),
			};
		}

		public static MemberData.ItemData CreateItemData(Function function) {
			if(function == null)
				throw new ArgumentNullException(nameof(function));
			if(function.graphContainer == null)
				throw new NullReferenceException("The graph container is null");
			var data = new MemberData.ItemData() {
				name = function.name,
				reference = new FunctionRef(function),
			};
			GenericParameterData[] genericParamArgs = function.genericParameters;
			if(genericParamArgs.Length > 0) {
				TypeData[] param = new TypeData[genericParamArgs.Length];
				for(int i = 0; i < genericParamArgs.Length; i++) {
					param[i] = GetTypeData(genericParamArgs[i].value);
				}
				data.genericArguments = param;
			}
			var paramsInfo = function.parameters;
			if(paramsInfo.Count > 0) {
				data.parameters = ParameterDataToTypeDatas(paramsInfo, genericParamArgs);
			}
			return data;
		}

		public static MemberData.ItemData CreateItemData(ParameterRef parameter) {
			if(parameter == null)
				throw new ArgumentNullException(nameof(parameter));
			if(parameter.reference == null || parameter.reference.graphContainer == null)
				throw new NullReferenceException("The graph container is null");
			return new MemberData.ItemData() {
				name = parameter.name,
				reference = parameter,
			};
		}

		public static MemberData.ItemData CreateItemData(Function function, Type[] genericTypes) {
			if(function == null)
				throw new ArgumentNullException(nameof(function));
			if(function.graphContainer == null)
				throw new NullReferenceException("The graph container is null");
			var data = new MemberData.ItemData() {
				name = function.name,
				reference = new FunctionRef(function),
			};
			GenericParameterData[] genericParamArgs = function.genericParameters;
			if(genericParamArgs.Length > 0) {
				if(genericTypes != null && genericTypes.Length == genericParamArgs.Length) {
					TypeData[] param = new TypeData[genericTypes.Length];
					for(int i = 0; i < genericTypes.Length; i++) {
						param[i] = MemberDataUtility.GetTypeData(genericTypes[i]);
					}
					data.genericArguments = param;
				}
				else {
					throw new System.Exception("Can't Add Function because incorrect given generic types.");
				}
			}
			var paramsInfo = function.parameters;
			if(paramsInfo.Count > 0) {
				data.parameters = ParameterDataToTypeDatas(paramsInfo, genericParamArgs);
			}
			return data;
		}

		public static MemberData.ItemData CreateItemData(MemberInfo member) {
			MemberData.ItemData iData = new MemberData.ItemData() {
				name = member.Name,
			};
			if(member is IRuntimeMemberWithRef) {
				var reference = (member as IRuntimeMemberWithRef).GetReference();
				iData.reference = reference;
				iData.name = RUNTIME_ID;
			}
			MethodInfo methodInfo = member as MethodInfo;
			if(member is EventInfo) {
				methodInfo = ((EventInfo)(member)).EventHandlerType.GetMethod("Invoke");
			}
			ConstructorInfo ctor = member as ConstructorInfo;
			if(methodInfo != null || ctor != null) {
				Type[] genericMethodArgs = methodInfo != null ? methodInfo.GetGenericArguments() : null;
				if(genericMethodArgs != null && genericMethodArgs.Length > 0) {
					TypeData[] param = new TypeData[genericMethodArgs.Length];
					for(int i = 0; i < genericMethodArgs.Length; i++) {
						param[i] = GetTypeData(genericMethodArgs[i], null);
					}
					iData.genericArguments = param;
				}
				ParameterInfo[] paramsInfo = methodInfo != null ? methodInfo.GetParameters() : ctor.GetParameters();
				if(paramsInfo.Length > 0) {
					TypeData[] paramData = new TypeData[paramsInfo.Length];
					for(int x = 0; x < paramsInfo.Length; x++) {
						TypeData gData = GetTypeData(paramsInfo[x], genericMethodArgs != null ? genericMethodArgs.Select(it => it.Name).ToArray() : null);
						paramData[x] = gData;
					}
					iData.parameters = paramData;
				}
			}
			return iData;
		}

		public static bool HasGenericArguments(Type type) {
			return type != null && (type.GetGenericArguments().Length > 0 ||
				type.HasElementType && HasGenericArguments(type.GetElementType()));
		}

		public static TypeData GetTypeData(ParameterInfo parameter, params string[] genericName) {
			string name = null;
			if(parameter.ParameterType.IsGenericParameter) {
				name = "#" + GetGenericIndex(parameter.ParameterType.Name, genericName);
			}
			else {
				return GetTypeData(parameter.ParameterType, genericName);
			}
			return new TypeData(name);
		}

		public static TypeData GetTypeData(Type type, params string[] genericName) {
			if(type == null)
				throw new ArgumentNullException(nameof(type));
			TypeData data = new TypeData();
			int array = 0;
			while(type.IsArray) {
				type = type.GetElementType();
				array++;
			}
			string name;
			if(type.IsGenericParameter) {
				if(genericName != null && genericName.Length > 0) {
					name = "#" + GetGenericIndex(type.Name, genericName);
				}
				else {
					name = "$" + type.Name;
					if(type is GenericParameterType genericParameterType && genericParameterType.owner != null) {
						data.reference = new FunctionRef(genericParameterType.owner);
					}
				}
			}
			else if(type is RuntimeType) {
				if(type.IsByRef) {
					data.name = "&";
					var elementType = type.GetElementType();
					data.parameters = new TypeData[] { GetTypeData(elementType, genericName) };
					return data;
				}
				if(type is IRuntimeMemberWithRef memberWithRef) {
					name = RUNTIME_ID;
					data.reference = memberWithRef.GetReference();
				}
				else if(type is IFakeType) {
					if(type.IsArray) {
						data.name = "?";
						var elementType = type.GetElementType();
						data.parameters = new TypeData[] { GetTypeData(elementType, genericName) };
						return data;
					}
					else if(type.IsGenericType) {
						Type[] genericArgs = type.GetGenericArguments();
						if(genericArgs.Length > 0) {
							data.parameters = new TypeData[genericArgs.Length];
							for(int i = 0; i < genericArgs.Length; i++) {
								data.parameters[i] = GetTypeData(genericArgs[i], genericName);
							}
						}
						else if(data.parameters.Length == 0) {
							data.parameters = null;
						}
						if(!type.IsGenericTypeDefinition) {
							type = type.GetGenericTypeDefinition();
						}
						name = "!" + type.FullName;
					}
					else {
						throw new Exception("Unsupported RuntimeType: " + type);
					}
				}
				else if(type is MissingType) {
					if(type is MissingGraphType) {
						name = RUNTIME_ID;
						data.reference = NativeTypeRef.FromMissingType(type as MissingGraphType);
					}
					else {
						name = type.Name;
					}
				}
				else {
					throw new Exception("Unsupported RuntimeType: " + type);
				}
			}
			else if(type.IsGenericType) {
				Type[] genericArgs = type.GetGenericArguments();
				if(genericArgs.Length > 0) {
					data.parameters = new TypeData[genericArgs.Length];
					for(int i = 0; i < genericArgs.Length; i++) {
						data.parameters[i] = GetTypeData(genericArgs[i], genericName);
					}
				}
				else if(data.parameters.Length == 0) {
					data.parameters = null;
				}
				if(!type.IsGenericTypeDefinition) {
					type = type.GetGenericTypeDefinition();
				}
				name = type.FullName;
			}
			else {
				name = type.FullName;
			}
			while(array > 0) {
				name += "[]";
				array--;
			}
			data.name = name;
			return data;
		}

		public static TypeData GetTypeData(MemberData member) {
			if(member.targetType == MemberData.TargetType.uNodeGenericParameter) {
				var genericData = new TypeData("$" + member.name);
				if(member.startItem != null && member.startItem.reference != null) {
					genericData.reference = member.startItem.reference;
				}
				return genericData;
			}
			Type type = member.Get<Type>(null);
			TypeData data = new TypeData();
			int array = 0;
			while(type.IsArray) {
				type = type.GetElementType();
				array++;
			}
			string name;
			if(type.IsGenericParameter) {
				name = "$" + type.Name;
			}
			else if(type is RuntimeType) {
				if(type.IsByRef) {
					data.name = "&";
					var elementType = type.GetElementType();
					data.parameters = new TypeData[] { GetTypeData(elementType, null) };
					return data;
				}
				if(type is IRuntimeMemberWithRef memberWithRef) {
					name = RUNTIME_ID;
					data.reference = memberWithRef.GetReference();
				}
				else if(type is IFakeType) {
					if(type.IsArray) {
						data.name = "?";
						var elementType = type.GetElementType();
						data.parameters = new TypeData[] { GetTypeData(elementType, null) };
						return data;
					}
					else if(type.IsGenericType) {
						Type[] genericArgs = type.GetGenericArguments();
						if(genericArgs.Length > 0) {
							data.parameters = new TypeData[genericArgs.Length];
							for(int i = 0; i < genericArgs.Length; i++) {
								data.parameters[i] = GetTypeData(genericArgs[i], null);
							}
						}
						else if(data.parameters.Length == 0) {
							data.parameters = null;
						}
						if(!type.IsGenericTypeDefinition) {
							type = type.GetGenericTypeDefinition();
						}
						name = "!" + type.FullName;
					}
					else {
						throw new Exception("Unsupported RuntimeType: " + type);
					}
				}
				else if(type is MissingType) {
					if(type is MissingGraphType) {
						name = RUNTIME_ID;
						data.reference = NativeTypeRef.FromMissingType(type as MissingGraphType);
					}
					else {
						name = type.Name;
					}
				}
				else {
					throw new Exception("Unsupported RuntimeType: " + type);
				}
			}
			else if(type.IsGenericType) {
				Type[] genericArgs = type.GetGenericArguments();
				if(genericArgs.Length > 0) {
					data.parameters = new TypeData[genericArgs.Length];
					for(int i = 0; i < genericArgs.Length; i++) {
						data.parameters[i] = GetTypeData(genericArgs[i], null);
					}
				}
				else if(data.parameters.Length == 0) {
					data.parameters = null;
				}
				if(!type.IsGenericTypeDefinition) {
					type = type.GetGenericTypeDefinition();
				}
				name = type.FullName;
			}
			else {
				name = type.FullName;
			}
			while(array > 0) {
				name += "[]";
				array--;
			}
			data.name = name;
			return data;
		}

		public static int GetGenericIndex(string name, params string[] genericName) {
			if(genericName != null) {
				for(int i = 0; i < genericName.Length; i++) {
					if(genericName[i] == name) {
						return i;
					}
				}
			}
			return 0;
		}

		public static void ReflectGenericData(TypeData data, Action<TypeData> action) {
			action(data);
			if(data.parameters != null) {
				foreach(TypeData d in data.parameters) {
					ReflectGenericData(d, action);
				}
			}
		}

		public static TypeData[] ParameterDataToTypeDatas(IList<ParameterData> parameters, GenericParameterData[] genericParameters = null) {
			if(genericParameters == null) {
				genericParameters = new GenericParameterData[0];
			}
			string[] genericNames = genericParameters.Length > 0 ? genericParameters.Select(p => p.name).ToArray() : null;
			TypeData[] paramData = new TypeData[parameters.Count];
			for(int x = 0; x < parameters.Count; x++) {
				var serializedType = parameters[x].type;
				if(serializedType != null && serializedType.typeKind == SerializedTypeKind.GenericParameter) {
					paramData[x] = CreateGenericParameterTypeData(serializedType.typeName, genericNames);
					continue;
				}
				if(serializedType != null && serializedType.isNative) {
					paramData[x] = new TypeData() { name = serializedType.type.FullName };
				}
				else {
					var type = serializedType?.type;
					if(type == null) {
						paramData[x] = new TypeData() { name = typeof(object).FullName };
					}
					else if(type is IRuntimeMemberWithRef runtimeRefType) {
						paramData[x] = new TypeData() {
							name = RUNTIME_ID,
							reference = runtimeRefType.GetReference()
						};
					}
					else if(type is IFakeType) {
						paramData[x] = GetTypeData(type, genericNames);
					}
					else if(type.IsGenericParameter || (type.IsArray && type.GetElementType().IsGenericParameter)) {
						paramData[x] = CreateGenericParameterTypeData(type.Name, genericNames);
					}
					else {
						paramData[x] = GetTypeData(type, genericNames);
					}
				}
			}
			return paramData;
		}

		internal static string StripArraySuffix(string name, out int arrayCount) {
			arrayCount = 0;
			if(string.IsNullOrEmpty(name)) {
				return name;
			}
			while(name.EndsWith("[]")) {
				name = name.Substring(0, name.Length - 2);
				arrayCount++;
			}
			return name;
		}

		internal static bool TryParseGenericParameterName(string typeName, out string name, out int arrayCount) {
			arrayCount = 0;
			name = null;
			if(string.IsNullOrEmpty(typeName) || typeName[0] != '$') {
				return false;
			}
			name = StripArraySuffix(typeName.Substring(1), out arrayCount);
			return true;
		}

		private static TypeData CreateGenericParameterTypeData(string typeName, string[] genericNames) {
			if(string.IsNullOrEmpty(typeName)) {
				return new TypeData("$T");
			}
			string n = StripArraySuffix(typeName, out _);
			string suffix = typeName.Substring(n.Length);
			if(genericNames != null) {
				for(int i = 0; i < genericNames.Length; i++) {
					if(genericNames[i] == n) {
						return new TypeData("#" + i + suffix);
					}
				}
			}
			return new TypeData("$" + n + suffix);
		}

		/// <summary>
		/// Resolve a TypeData that represents a generic parameter (e.g. $T or $T[]) to its GenericParameterType.
		/// </summary>
		public static Type GetGenericParameterType(TypeData typeData) {
			if(typeData == null || !TryParseGenericParameterName(typeData.name, out string name, out int array)) {
				return null;
			}
			var data = FindGenericData(name, typeData.reference);
			if(data == null) {
				return null;
			}
			Type t = data.genericType;
			while(array > 0) {
				t = ReflectionUtils.MakeArrayType(t);
				array--;
			}
			return t;
		}

		/// <summary>
		/// Resolve a generic argument TypeData, preserving generic parameter references (e.g. T) instead of the erased constraint type.
		/// </summary>
		public static Type GetGenericArgumentType(TypeData typeData) {
			if(typeData == null) {
				return null;
			}
			if(TryParseGenericParameterName(typeData.name, out string name, out int array)) {
				var data = FindGenericData(name, typeData.reference);
				Type t = data?.genericType ?? typeof(object);
				while(array > 0) {
					t = ReflectionUtils.MakeArrayType(t);
					array--;
				}
				return t;
			}
			return GetParameterType(typeData, null, false, true);
		}

		public static Type[] GetGenericArgumentTypes(MemberData.ItemData item) {
			if(item == null || item.genericArguments == null || item.genericArguments.Length == 0) {
				return Type.EmptyTypes;
			}
			Type[] result = new Type[item.genericArguments.Length];
			for(int i = 0; i < result.Length; i++) {
				result[i] = GetGenericArgumentType(item.genericArguments[i]);
			}
			return result;
		}

		/// <summary>
		/// Substitute generic parameter types in a declared type with the given generic arguments.
		/// </summary>
		public static Type SubstituteType(Type declaredType, Type[] genericArguments) {
			if(declaredType == null) {
				return null;
			}
			if(declaredType.IsByRef) {
				return SubstituteType(declaredType.GetElementType(), genericArguments).MakeByRefType();
			}
			if(declaredType.IsArray) {
				return ReflectionUtils.MakeArrayType(SubstituteType(declaredType.GetElementType(), genericArguments));
			}
			if(declaredType is GenericParameterType genericParameterType) {
				int index = genericParameterType.GenericParameterPosition;
				if(genericArguments != null && index >= 0 && index < genericArguments.Length && genericArguments[index] != null) {
					return genericArguments[index];
				}
				return genericParameterType.BaseType;
			}
			if(declaredType.IsGenericParameter) {
				int index = declaredType.GenericParameterPosition;
				if(genericArguments != null && index >= 0 && index < genericArguments.Length && genericArguments[index] != null) {
					return genericArguments[index];
				}
				return declaredType;
			}
			if(declaredType.IsGenericType && genericArguments != null && genericArguments.Length > 0) {
				var args = declaredType.GetGenericArguments();
				bool changed = false;
				var newArgs = new Type[args.Length];
				for(int i = 0; i < args.Length; i++) {
					newArgs[i] = SubstituteType(args[i], genericArguments);
					if(newArgs[i] != args[i]) {
						changed = true;
					}
				}
				if(changed) {
					var definition = declaredType.GetGenericTypeDefinition();
					if(definition != null) {
						return ReflectionUtils.MakeGenericType(definition, newArgs);
					}
				}
			}
			return declaredType;
		}

		/// <summary>
		/// Resolve generic parameter types in a runtime type using the current flow's generic arguments.
		/// </summary>
		public static Type ResolveRuntimeType(Type type, Flow flow) {
			if(type == null || !type.ContainsGenericParameters) {
				return type;
			}
			var genericArguments = flow?.graphRunner?.genericArguments;
			if(genericArguments != null && genericArguments.Length > 0) {
				type = SubstituteType(type, genericArguments);
			}
			if(type is GenericParameterType genericParameterType) {
				var boundType = flow != null ? flow.GetGenericArgument(genericParameterType.parameter) : null;
				if(boundType != null) {
					return boundType;
				}
				var baseType = genericParameterType.BaseType;
				return baseType != null && baseType != typeof(object) ? baseType : typeof(object);
			}
			if(type.ContainsGenericParameters) {
				return ReflectionUtils.GetNativeType(type) ?? typeof(object);
			}
			return type;
		}

		/// <summary>
		/// Resolve a generic parameter type to its constraint type (or object when unconstrained).
		/// </summary>
		public static Type ResolveGenericConstraintType(Type type) {
			int guard = 0;
			while(type is GenericParameterType genericParameterType && guard++ < 32) {
				var baseType = genericParameterType.BaseType;
				if(baseType == null || baseType == type) {
					break;
				}
				type = baseType;
			}
			return type ?? typeof(object);
		}

		/// <summary>
		/// Replace generic parameter references inside a TypeData with their constraint type (or object).
		/// </summary>
		public static bool ResolveGenericTypeDataToConstraint(TypeData data) {
			if(data == null) {
				return false;
			}
			bool changed = false;
			if(!string.IsNullOrEmpty(data.name) && (data.name[0] == '$' || data.name[0] == '#')) {
				bool isGenericParameter = data.name[0] == '$';
				string n = StripArraySuffix(data.name.Substring(1), out int array);
				Type resolved = typeof(object);
				if(isGenericParameter) {
					var genericData = FindGenericData(n, data.reference);
					if(genericData != null) {
						resolved = ResolveGenericConstraintType(genericData.value);
					}
				}
				while(array > 0) {
					resolved = ReflectionUtils.MakeArrayType(resolved);
					array--;
				}
				data.name = resolved.FullName ?? resolved.Name;
				data.reference = null;
				data.parameters = null;
				changed = true;
			}
			if(data.parameters != null) {
				for(int i = 0; i < data.parameters.Length; i++) {
					if(ResolveGenericTypeDataToConstraint(data.parameters[i])) {
						changed = true;
					}
				}
			}
			return changed;
		}

		/// <summary>
		/// The all items name from ItemData.
		/// </summary>
		/// <param name="item"></param>
		/// <param name="targets"></param>
		/// <param name="GenericType"></param>
		/// <param name="ParameterType"></param>
		public static void GetItemName(MemberData.ItemData item, out string[] GenericType, out string[] ParameterType) {
			string[] GType = Array.Empty<string>();
			string[] PType = Array.Empty<string>();
			if(item != null) {
				if(item.reference != null && (item.genericArguments == null || item.genericArguments.Length == 0)) {
					if(item.GetReferenceValue() is IParameterSystem parameterSystem) {
						PType = new string[parameterSystem.Parameters.Count];
						for(int i = 0; i < parameterSystem.Parameters.Count; i++) {
							PType[i] = parameterSystem.Parameters[i].type.typeName;
						}
					}
				}
				else {
					if(item.genericArguments != null) {
						GType = new string[item.genericArguments.Length];
						for(int i = 0; i < GType.Length; i++) {
							GType[i] = GetGenericName(item.genericArguments[i]);
						}
					}
					if(item.parameters != null) {
						PType = new string[item.parameters.Length];
						for(int i = 0; i < PType.Length; i++) {
							PType[i] = GetParameterName(item.parameters[i], GType);
						}
					}
				}
			}
			GenericType = GType;
			ParameterType = PType;
		}

		/// <summary>
		/// The all items name from ItemData.
		/// </summary>
		/// <param name="item"></param>
		/// <param name="targets"></param>
		/// <param name="GenericType"></param>
		/// <param name="ParameterType"></param>
		public static void GetRichItemName(MemberData.ItemData item, out string[] GenericType, out string[] ParameterType) {
			string[] GType = Array.Empty<string>();
			string[] PType = Array.Empty<string>();
			if(item != null) {
				if(item.reference != null && (item.genericArguments == null || item.genericArguments.Length == 0)) {
					if(item.GetReferenceValue() is IParameterSystem parameterSystem) {
						PType = new string[parameterSystem.Parameters.Count];
						for(int i = 0; i < parameterSystem.Parameters.Count; i++) {
							PType[i] = parameterSystem.Parameters[i].type.GetRichName();
						}
					}
				}
				else {
					if(item.genericArguments != null) {
						GType = new string[item.genericArguments.Length];
						for(int i = 0; i < GType.Length; i++) {
							GType[i] = GetRichGenericName(item.genericArguments[i]);
						}
					}
					if(item.parameters != null) {
						PType = new string[item.parameters.Length];
						for(int i = 0; i < PType.Length; i++) {
							PType[i] = GetRichParameterName(item.parameters[i], GType);
						}
					}
				}
			}
			GenericType = GType;
			ParameterType = PType;
		}

		/// <summary>
		/// Get generic name from TypeData.
		/// </summary>
		/// <param name="genericData"></param>
		/// <param name="targets"></param>
		/// <returns></returns>
		public static string GetGenericName(TypeData genericData) {
			string n = StripArraySuffix(genericData.name, out int array);
			System.Type t = null;
			if(n[0] == '$') {
				n = n.Remove(0, 1);
			}
			else if(n[0] == '&') {
				return GetGenericName(genericData.parameters[0]) + '&';
			}
			else if(n == RUNTIME_ID || genericData.reference != null) {
				var reference = genericData.reference;
				if(reference != null) {
					return reference.name;
				}
			}
			else {
				t = TypeSerializer.Deserialize(n, false);
				if(t == null)
					return n;
			}
			if(t != null && t.IsGenericTypeDefinition && genericData.parameters != null && genericData.parameters.Length > 0) {
				string[] T = new string[genericData.parameters.Length];
				for(int i = 0; i < genericData.parameters.Length; i++) {
					T[i] = GetGenericName(genericData.parameters[i]);
				}
				n = String.Format("{0}<{1}>", t.Name.Split('`')[0], String.Join(", ", T));
			}
			while(array > 0) {
				n += "[]";
				array--;
			}
			return n;
		}

		/// <summary>
		/// Get parameter name from TypeData.
		/// </summary>
		/// <param name="genericData"></param>
		/// <param name="types"></param>
		/// <returns></returns>
		public static string GetParameterName(TypeData genericData, IList<string> types = null) {
			string n = StripArraySuffix(genericData.name, out int array);
			Type t = null;
			switch(n[0]) {
				case '$': {//For generic param
					n = n.Remove(0, 1);
					GenericParameterData data = FindGenericData(n, genericData.reference);
					if(data != null) {
						t = data.value;
					}
					else {
						t = typeof(object);
					}
					break;
				}
				case '#': {//for parameter references by index
					n = n.Remove(0, 1);
					if(types != null) {
						n = types[int.Parse(n)];
						t = TypeSerializer.Deserialize(n, false);
					}
					break;
				}
				case '[': {//for default runtime type references
					if(n == RUNTIME_ID) {
						var reference = genericData.reference;
						if(reference != null) {
							if(array > 0) {
								string str = null;
								while(array > 0) {
									array--;
									str += "[]";
								}
								return reference.name + str;
							}
							if(reference.name != null) {
								return reference.name;
							}
							if(reference is NativeTypeRef typeRef) {
								return typeRef.typeName;
							}
							return null;
						}
					}
					else {
						goto default;
					}
					break;
				}
				case '!': {//Generic runtime type
					t = TypeSerializer.Deserialize(n.Remove(0, 1), false);
					break;
				}
				case '?': {//Array runtime type
					string str = null;
					while(array > 0) {
						array--;
						str += "[]";
					}
					return GetParameterName(genericData.parameters[0], types) + str;
				}
				case '&': {//By Ref Type
					return GetParameterName(genericData.parameters[0], types) + '&';
				}
				default: {
					t = TypeSerializer.Deserialize(n, false);
					break;
				}
			}
			if(t != null && t.IsGenericTypeDefinition && genericData.parameters != null && genericData.parameters.Length > 0) {
				string[] T = new string[genericData.parameters.Length];
				for(int i = 0; i < genericData.parameters.Length; i++) {
					T[i] = GetParameterName(genericData.parameters[i], types);
				}
				n = String.Format("{0}<{1}>", t.Name.Split('`')[0], String.Join(", ", T));
			}
			while(array > 0) {
				n += "[]";
				array--;
			}
			return n;
		}

		/// <summary>
		/// Get generic name from TypeData.
		/// </summary>
		/// <param name="genericData"></param>
		/// <param name="targets"></param>
		/// <returns></returns>
		public static string GetRichGenericName(TypeData genericData) {
			string n = StripArraySuffix(genericData.name, out int array);
			System.Type t = null;
			if(n[0] == '$') {
				n = n.Remove(0, 1);
			}
			else if(n[0] == '&') {
				return GetRichGenericName(genericData.parameters[0]) + '&';
			}
			else if(n == RUNTIME_ID || genericData.reference != null) {
				var reference = genericData.reference;
				if(reference != null) {
					return reference.name;
				}
			}
			else {
				t = TypeSerializer.Deserialize(n, false);
				if(t == null)
					return n;
			}
			if(t != null) {
				if(t.IsGenericTypeDefinition && genericData.parameters != null && genericData.parameters.Length > 0) {
					string[] T = new string[genericData.parameters.Length];
					for(int i = 0; i < genericData.parameters.Length; i++) {
						T[i] = GetRichGenericName(genericData.parameters[i]);
					}
					n = String.Format("{0}<{1}>", uNodeUtility.WrapTextWithTypeColor(t.Name.Split('`')[0], t), String.Join(", ", T));
				}
				else {
					n = uNodeUtility.WrapTextWithTypeColor(t.PrettyName(), t);
				}
			}
			while(array > 0) {
				n += "[]";
				array--;
			}
			return n;
		}

		/// <summary>
		/// Get parameter name from TypeData.
		/// </summary>
		/// <param name="genericData"></param>
		/// <param name="types"></param>
		/// <returns></returns>
		public static string GetRichParameterName(TypeData genericData, IList<string> types = null) {
			string n = StripArraySuffix(genericData.name, out int array);
			Type t = null;
			switch(n[0]) {
				case '$': {//For generic param
					n = n.Remove(0, 1);
					GenericParameterData data = FindGenericData(n, genericData.reference);
					if(data != null) {
						t = data.value;
					}
					else {
						t = typeof(object);
					}
					break;
				}
				case '#': {//for parameter references by index
					n = n.Remove(0, 1);
					if(types != null) {
						n = types[int.Parse(n)];
						t = TypeSerializer.Deserialize(n, false);
					}
					break;
				}
				case '[': {//for default runtime type references
					if(n == RUNTIME_ID) {
						var reference = genericData.reference;
						if(reference != null) {
							return reference.name;
						}
					}
					else {
						goto default;
					}
					break;
				}
				case '!': {//Generic runtime type
					t = TypeSerializer.Deserialize(n.Remove(0, 1), false);
					break;
				}
				case '?': {//Array runtime type
					return GetRichParameterName(genericData.parameters[0], types) + "[]";
				}
				case '&': {//By Ref Type
					return GetRichParameterName(genericData.parameters[0], types) + '&';
				}
				default: {
					t = TypeSerializer.Deserialize(n, false);
					break;
				}
			}
			if(t != null) {
				if(t.IsGenericTypeDefinition && genericData.parameters != null && genericData.parameters.Length > 0) {
					string[] T = new string[genericData.parameters.Length];
					for(int i = 0; i < genericData.parameters.Length; i++) {
						T[i] = GetRichParameterName(genericData.parameters[i], types);
					}
					n = String.Format("{0}<{1}>", uNodeUtility.WrapTextWithTypeColor(t.PrettyName().Split('`')[0], t), String.Join(", ", T));
				}
				else {
					n = uNodeUtility.WrapTextWithTypeColor(t.PrettyName(), t);
				}
			}
			while(array > 0) {
				n += "[]";
				array--;
			}
			return n;
		}

		/// <summary>
		/// Get the generic types from ItemData.
		/// </summary>
		/// <param name="item"></param>
		/// <param name="targets"></param>
		/// <returns></returns>
		public static Type[] GetGenericTypes(MemberData.ItemData item) {
			Type[] GType = Type.EmptyTypes;
			if(item.genericArguments != null) {
				GType = new Type[item.genericArguments.Length];
				for(int i = 0; i < GType.Length; i++) {
					GType[i] = GetGenericType(item.genericArguments[i]);
				}
			}
			return GType;
		}

		/// <summary>
		/// Get the parameter types from ItemData.
		/// </summary>
		/// <param name="item"></param>
		/// <param name="targets"></param>
		/// <param name="genericType"></param>
		/// <returns></returns>
		public static Type[] GetParameterTypes(MemberData.ItemData item, params Type[] genericType) {
			Type[] PType = Type.EmptyTypes;
			if(item.parameters != null) {
				PType = new Type[item.parameters.Length];
				for(int i = 0; i < PType.Length; i++) {
					PType[i] = GetParameterType(item.parameters[i], genericType);
				}
			}
			return PType;
		}

		/// <summary>
		/// Deserialize the MemberData Item only for Generic Parameter
		/// </summary>
		/// <param name="item"></param>
		/// <param name="targets"></param>
		/// <returns></returns>
		public static Type[] DeserializeItemGeneric(MemberData.ItemData item, params object[] targets) {
			return DeserializeItemGeneric(item, targets as IList<object>);
		}

		/// <summary>
		/// Deserialize the MemberData Item only for Generic Parameter
		/// </summary>
		/// <param name="item"></param>
		/// <param name="targets"></param>
		/// <returns></returns>
		public static Type[] DeserializeItemGeneric(MemberData.ItemData item) {
			Type[] GType = Type.EmptyTypes;
			if(item != null) {
				if(item.genericArguments != null && item.genericArguments.Length > 0) {
					GType = new Type[item.genericArguments.Length];
					for(int i = 0; i < GType.Length; i++) {
						GType[i] = GetGenericType(item.genericArguments[i]);
					}
				}
			}
			return GType;
		}

		/// <summary>
		/// Deserialize the MemberData Item
		/// </summary>
		/// <param name="item"></param>
		/// <param name="targets"></param>
		/// <param name="ParameterType"></param>
		public static void DeserializeMemberItem(MemberData.ItemData item, out Type[] ParameterType) {
			Type[] GType = Type.EmptyTypes;
			Type[] PType = Type.EmptyTypes;
			if(item != null) {
				if(item.reference != null && (item.genericArguments == null || item.genericArguments.Length == 0)) {
					if(item.GetReferenceValue() is IParameterSystem parameterSystem) {
						PType = new Type[parameterSystem.Parameters.Count];
						for(int i = 0; i < parameterSystem.Parameters.Count; i++) {
							PType[i] = parameterSystem.Parameters[i].Type;
						}
					}
				}
				else {
					if(item.genericArguments != null && item.genericArguments.Length > 0) {
						GType = new Type[item.genericArguments.Length];
						for(int i = 0; i < GType.Length; i++) {
							GType[i] = GetGenericType(item.genericArguments[i]);
						}
					}
					if(item.parameters != null && item.parameters.Length > 0) {
						PType = new Type[item.parameters.Length];
						for(int i = 0; i < PType.Length; i++) {
							PType[i] = GetParameterType(item.parameters[i], GType);
						}
					}
				}
			}
			ParameterType = PType;
		}

		/// <summary>
		/// Deserialize the MemberData Item
		/// </summary>
		/// <param name="item"></param>
		/// <param name="targets"></param>
		/// <param name="GenericType"></param>
		/// <param name="ParameterType"></param>
		public static void DeserializeMemberItem(MemberData.ItemData item, out Type[] GenericType, out Type[] ParameterType, bool throwError = true) {
			Type[] GType = Type.EmptyTypes;
			Type[] PType = Type.EmptyTypes;
			if(item != null) {
				if(item.reference != null && (item.genericArguments == null || item.genericArguments.Length == 0)) {
					if(item.GetReferenceValue() is IParameterSystem parameterSystem) {
						PType = new Type[parameterSystem.Parameters.Count];
						for(int i = 0; i < parameterSystem.Parameters.Count; i++) {
							PType[i] = parameterSystem.Parameters[i].Type;
						}
					}
				}
				else {
					if(item.genericArguments != null) {
						GType = new Type[item.genericArguments.Length];
						for(int i = 0; i < GType.Length; i++) {
							GType[i] = GetGenericType(item.genericArguments[i], throwError);
						}
					}
					if(item.parameters != null) {
						PType = new Type[item.parameters.Length];
						for(int i = 0; i < PType.Length; i++) {
							PType[i] = GetParameterType(item.parameters[i], GType, throwError);
						}
					}
				}
			}
			GenericType = GType;
			ParameterType = PType;
		}

		/// <summary>
		/// Get the Type of Parameter.
		/// </summary>
		/// <param name="typeData"></param>
		/// <param name="types"></param>
		/// <param name="targets"></param>
		/// <returns></returns>
		public static Type GetParameterType(TypeData typeData, IList<Type> types = null, bool throwError = true, bool preferGenericParameter = false) {
			string n = StripArraySuffix(typeData.name, out int array);
			Type t = null;
			switch(n[0]) {
				case '$': {//For generic param
					n = n.Remove(0, 1);
					GenericParameterData data = FindGenericData(n, typeData.reference);
					if(data != null) {
						t = preferGenericParameter ? (Type)data.genericType : data.value;
					}
					else {
						t = typeof(object);
					}
					break;
				}
				case '#': {//for parameter references by index
					n = n.Remove(0, 1);
					if(types != null) {
						t = types[int.Parse(n)];
					}
					else {
						t = typeof(object);
					}
					break;
				}
				case '[': {//for default runtime type references
					if(n == RUNTIME_ID) {
						var reference = typeData.reference?.ReferenceValue;
						if(reference != null) {
							if(reference is Type type) {
								if(array > 0) {
									return ReflectionUtils.MakeArrayType(type);
								}
								return type;
							}
							if(array > 0) {
								var result = ReflectionUtils.GetRuntimeType(reference);
								return ReflectionUtils.MakeArrayType(result);
							}
							return ReflectionUtils.GetRuntimeType(reference);
						}
					}
					else {
						goto default;
					}
					break;
				}
				case '!': {//Generic runtime type
					t = TypeSerializer.Deserialize(n.Remove(0, 1), throwError);
					if(t == null) {
						return RuntimeType.FromMissingType(n.Remove(0, 1));
					}
					if(t.IsGenericTypeDefinition && typeData.parameters != null && typeData.parameters.Length > 0) {
						Type[] T = new Type[typeData.parameters.Length];
						for(int i = 0; i < typeData.parameters.Length; i++) {
							T[i] = GetParameterType(typeData.parameters[i], types, throwError, preferGenericParameter);
						}
						t = ReflectionFaker.FakeGenericType(t, T);
						while(array > 0) {
							t = ReflectionFaker.FakeArrayType(t);
							array--;
						}
						return t;
					}
					break;
				}
				case '?': {//Array runtime type
					return ReflectionUtils.MakeArrayType(GetParameterType(typeData.parameters[0], types, throwError, preferGenericParameter));
				}
				case '&': {//By Ref Type
					return GetParameterType(typeData.parameters[0], types, throwError, preferGenericParameter)?.MakeByRefType();
				}
				default: {
					t = TypeSerializer.Deserialize(n, throwError);
					if(t == null) {
						return RuntimeType.FromMissingType(n);
					}
					break;
				}
			}
			if(t == null)
				return null;
			if(t.IsGenericTypeDefinition && typeData.parameters != null && typeData.parameters.Length > 0) {
				Type[] T = new Type[typeData.parameters.Length];
				for(int i = 0; i < typeData.parameters.Length; i++) {
					T[i] = GetParameterType(typeData.parameters[i], types, throwError, preferGenericParameter);
				}
				t = ReflectionUtils.MakeGenericType(t, T);
			}
			while(array > 0) {
				t = ReflectionUtils.MakeArrayType(t);
				array--;
			}
			return t;
		}

		/// <summary>
		/// Get the Type of Parameter.
		/// </summary>
		/// <param name="typeData"></param>
		/// <param name="types"></param>
		/// <param name="targets"></param>
		/// <returns></returns>
		public static System.Type GetParameterType(TypeData typeData, IList<GenericParameterData> types) {
			string n = StripArraySuffix(typeData.name, out int array);
			System.Type t = null;
			switch(n[0]) {
				case '$': {//For generic param
					n = n.Remove(0, 1);
					GenericParameterData data = FindGenericData(n, typeData.reference);
					if(data != null) {
						t = data.value;
					}
					else {
						t = typeof(object);
					}
					break;
				}
				case '#': {//for parameter references by index
					n = n.Remove(0, 1);
					if(types != null) {
						t = types[int.Parse(n)].value;
					}
					else {
						t = typeof(object);
					}
					break;
				}
				case '[': {//for default runtime type references
					if(n == RUNTIME_ID) {
						var reference = typeData.reference?.ReferenceValue;
						if(reference != null) {
							if(reference is Type type) {
								if(array > 0) {
									return ReflectionUtils.MakeArrayType(type);
								}
								return type;
							}
							if(array > 0) {
								var result = ReflectionUtils.GetRuntimeType(reference);
								return ReflectionUtils.MakeArrayType(result);
							}
							return ReflectionUtils.GetRuntimeType(reference);
						}
					}
					else {
						goto default;
					}
					break;
				}
				case '!': {//Generic runtime type
					t = TypeSerializer.Deserialize(n.Remove(0, 1));
					if(t.IsGenericTypeDefinition && typeData.parameters != null && typeData.parameters.Length > 0) {
						Type[] T = new Type[typeData.parameters.Length];
						for(int i = 0; i < typeData.parameters.Length; i++) {
							T[i] = GetParameterType(typeData.parameters[i], types);
						}
						t = ReflectionFaker.FakeGenericType(t, T);
						while(array > 0) {
							t = ReflectionFaker.FakeArrayType(t);
							array--;
						}
						return t;
					}
					break;
				}
				case '?': {//Array runtime type
					return ReflectionFaker.FakeArrayType(GetParameterType(typeData.parameters[0], types));
				}
				case '&': {//By Ref Type
					return GetParameterType(typeData.parameters[0], types)?.MakeByRefType();
				}
				default: {
					t = TypeSerializer.Deserialize(n);
					break;
				}
			}
			if(t.IsGenericTypeDefinition && typeData.parameters != null && typeData.parameters.Length > 0) {
				Type[] T = new Type[typeData.parameters.Length];
				for(int i = 0; i < typeData.parameters.Length; i++) {
					T[i] = GetParameterType(typeData.parameters[i], types);
				}
				t = t.MakeGenericType(T);
			}
			while(array > 0) {
				t = t.MakeArrayType();
				array--;
			}
			return t;
		}

		/// <summary>
		/// Find a GenericParameterData by name.
		/// </summary>
		/// <param name="name"></param>
		/// <param name="targets"></param>
		/// <returns></returns>
		public static GenericParameterData FindGenericData(string name, BaseReference reference) {
			if(reference == null)
				return null;
			if(reference is FunctionRef functionRef) {
				return functionRef.reference?.GetGenericParameter(name);
			}
			if(reference is IGenericParameterSystem system) {
				return system.GetGenericParameter(name);
			}
			return null;
		}

		/// <summary>
		/// Get the Type of Generic Parameter.
		/// </summary>
		/// <param name="genericData"></param>
		/// <returns></returns>
		public static System.Type GetGenericType(TypeData genericData, bool throwError = true) {
			string n = StripArraySuffix(genericData.name, out int array);
			System.Type t = null;
			switch(genericData.name[0]) {
				case '$': {//For generic param
					GenericParameterData data = FindGenericData(n.Remove(0, 1), genericData.reference);
					if(data != null) {
						t = data.value;
					}
					else {
						t = typeof(object);
					}
					break;
				}
				case '[': {//for default runtime type references
					if(n == RUNTIME_ID) {
						var reference = genericData.reference.ReferenceValue;
						if(reference != null) {
							if(reference is Type type) {
								if(array > 0) {
									return ReflectionUtils.MakeArrayType(type);
								}
								return type;
							}
							if(array > 0) {
								var result = ReflectionUtils.GetRuntimeType(reference);
								return ReflectionUtils.MakeArrayType(result);
							}
							return ReflectionUtils.GetRuntimeType(reference);
						}
					}
					else {
						goto default;
					}
					break;
				}
				case '!': {//Generic runtime type
					t = TypeSerializer.Deserialize(n.Remove(0, 1), throwError);
					if(t == null) {
						return RuntimeType.FromMissingType(n.Remove(0, 1));
					}
					if(t.IsGenericTypeDefinition && genericData.parameters != null && genericData.parameters.Length > 0) {
						Type[] T = new Type[genericData.parameters.Length];
						for(int i = 0; i < genericData.parameters.Length; i++) {
							var GP = GetGenericType(genericData.parameters[i], throwError);
							if(GP is MissingType) {
								return GP;
							}
							T[i] = GP;
						}
						t = ReflectionFaker.FakeGenericType(t, T);
					}
					break;
				}
				case '?': {//Array runtime type
					t = GetGenericType(genericData.parameters[0], throwError);
					if(t is MissingType) {
						return t;
					}
					t = ReflectionFaker.FakeArrayType(t);
					break;
				}
				case '&': {//By Ref Type
					t = GetGenericType(genericData.parameters[0], throwError);
					if(t is MissingType) {
						return t;
					}
					t = t.MakeByRefType();
					break;
				}
				default: {
					t = TypeSerializer.Deserialize(n, throwError);
					if(t == null) {
						return RuntimeType.FromMissingType(n);
					}
					break;
				}
			}
			if(t != null && t.IsGenericTypeDefinition && genericData.parameters != null && genericData.parameters.Length > 0) {
				Type[] T = new Type[genericData.parameters.Length];
				for(int i = 0; i < genericData.parameters.Length; i++) {
					var GP = GetGenericType(genericData.parameters[i], throwError);
					if(GP is MissingType) {
						return GP;
					}
					T[i] = GP;
				}
				t = t.MakeGenericType(T);
			}
			while(array > 0) {
				t = t.MakeArrayType();
				array--;
			}
			return t;
		}

		/// <summary>
		/// Create list of type data from Members.
		/// </summary>
		/// <param name="members"></param>
		/// <returns></returns>
		public static List<TypeData> MakeTypeDatas(IList<MemberData> members) {
			List<TypeData> typeDatas = new List<TypeData>();
			foreach(MemberData member in members) {
				if(member.genericData != null) {
					typeDatas.Add(member.genericData);
				}
				else {
					typeDatas.Add(GetTypeData(member));
				}
			}
			return typeDatas;
		}

		// private static List<MemberData.ItemData> BuildItemFromMemberInfos(IEnumerable<MemberInfo> members) {
		// 	return null;
		// }


		private static MemberData.ItemData BuildItemFromMemberInfo(MemberInfo member) {
			MemberData.ItemData iData = null;
			MethodBase methodInfo = member as MethodBase;
			if(methodInfo != null) {
				Type[] genericMethodArgs = Type.EmptyTypes;
				if(methodInfo.MemberType != MemberTypes.Constructor) {
					if(genericMethodArgs != null && genericMethodArgs.Length > 0) {
						TypeData[] param = new TypeData[genericMethodArgs.Length];
						for(int i = 0; i < genericMethodArgs.Length; i++) {
							param[i] = MemberDataUtility.GetTypeData(genericMethodArgs[i], null);
						}
						iData = new MemberData.ItemData() { genericArguments = param };
					}
				}
				ParameterInfo[] paramsInfo = methodInfo.GetParameters();
				if(paramsInfo.Length > 0) {
					TypeData[] paramData = new TypeData[paramsInfo.Length];
					for(int x = 0; x < paramsInfo.Length; x++) {
						TypeData gData = MemberDataUtility.GetTypeData(paramsInfo[x],
							genericMethodArgs != null ? genericMethodArgs.Select(it => it.Name).ToArray() : null);
						paramData[x] = gData;
					}
					if(iData == null) {
						iData = new MemberData.ItemData();
					}
					iData.parameters = paramData;
				}
			}
			return iData;
		}

		public static object GetActualInstance(MemberData member) {
			switch(member.targetType) {
				case MemberData.TargetType.uNodeVariable:
				case MemberData.TargetType.uNodeLocalVariable:
					return MemberData.CreateFromValue(member.startItem.GetReferenceValue() as Variable);
				case MemberData.TargetType.uNodeProperty:
					return MemberData.CreateFromValue(member.startItem.GetReferenceValue() as Property);
				case MemberData.TargetType.uNodeParameter:
					var parameterRef = member.startItem.GetReference<ParameterRef>();
					return MemberData.CreateFromValue(parameterRef);
			}
			return member.instance;
		}
	}
}