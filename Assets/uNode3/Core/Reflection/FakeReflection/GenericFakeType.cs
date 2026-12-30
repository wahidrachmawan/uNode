using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;

namespace MaxyGames.UNode {
	class GenericFakeType : FakeType {
		readonly Type genericType;
		readonly Type[] genericParameters;
		readonly Type[] parameterConstraints;

		public GenericFakeType(Type genericType, Type[] genericParameters) : base(GetActualGenericType(genericType, genericParameters)) {
			this.genericParameters = genericParameters;
			if(genericType.IsConstructedGenericType) {
				genericType = genericType.GetGenericTypeDefinition();
			}
			this.genericType = genericType;
			parameterConstraints = genericType.GetGenericArguments();
		}

		public override string Name => genericType.Name;
		public override string Namespace => genericType.Namespace;
		public override Assembly Assembly => genericType.Assembly;
		public override Module Module => genericType.Module;
		public override Guid GUID => genericType.GUID;
		public override bool IsSerializable => genericType.IsSerializable;
		public override bool ContainsGenericParameters {
			get {
				for(int i = 0; i < genericParameters.Length; i++) {
					if(genericParameters[i] == null || genericParameters[i].ContainsGenericParameters) {
						return true;
					}
				}
				return false;
			}
		}
		public override Type[] GenericTypeArguments => genericParameters;
		public override string FullName {
			get {
				if(ContainsGenericParameters) {
					return null;
				}
				return genericType.FullName + "[" + string.Join(",", genericParameters.Select(p => "[" + (p.AssemblyQualifiedName ?? p.FullName ?? p.Name) + "]")) + "]";
			}
		}
		public override string AssemblyQualifiedName {
			get {
				if(ContainsGenericParameters) {
					return null;
				}
				return genericType.AssemblyQualifiedName;
			}
		}

		public override bool Equals(object obj) {
			if(ReferenceEquals(this, obj)) {
				return true;
			}
			if(obj is GenericFakeType other) {
				if(genericType != other.genericType || genericParameters.Length != other.genericParameters.Length) {
					return false;
				}
				for(int i = 0; i < genericParameters.Length; i++) {
					if(!Equals(genericParameters[i], other.genericParameters[i])) {
						return false;
					}
				}
				return true;
			}
			return false;
		}

		public override int GetHashCode() {
			int hash = genericType.GetHashCode();
			for(int i = 0; i < genericParameters.Length; i++) {
				hash = hash * 31 + (genericParameters[i] != null ? genericParameters[i].GetHashCode() : 0);
			}
			return hash;
		}

		static BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

		public override bool IsNativeMember {
			get {
				if(!ReflectionUtils.IsNativeType(genericType)) {
					return false;
				}
				for(int i = 0; i < genericParameters.Length; i++) {
					if(!ReflectionUtils.IsNativeType(genericParameters[i])) {
						return false;
					}
				}
				return true;
			}
		}

		public override Type GetNativeType() {
			var gType = ReflectionUtils.GetNativeType(genericType);
			if(gType == null)
				return null;
			var pType = new Type[genericParameters.Length];
			for(int i = 0; i < pType.Length; i++) {
				pType[i] = ReflectionUtils.GetNativeType(genericParameters[i]);
				if(pType[i] == null)
					return null;
			}
			return gType.MakeGenericType(pType);
		}

		private static Type FindGenericType(Type type, Type genericDefinition) {
			if(type == null) {
				return null;
			}
			if(type is GenericFakeType fakeType) {
				return fakeType.genericType == genericDefinition ? fakeType : null;
			}
			if(type.IsGenericType && type.GetGenericTypeDefinition() == genericDefinition) {
				return type;
			}
			var interfaces = type.GetInterfaces();
			for(int i = 0; i < interfaces.Length; i++) {
				var iface = interfaces[i];
				if(iface.IsGenericType && iface.GetGenericTypeDefinition() == genericDefinition) {
					return iface;
				}
			}
			var baseType = type.BaseType;
			while(baseType != null) {
				if(baseType.IsGenericType && baseType.GetGenericTypeDefinition() == genericDefinition) {
					return baseType;
				}
				baseType = baseType.BaseType;
			}
			return null;
		}

		private static bool IsTypeArgumentCompatible(Type parameter, Type argument) {
			if(parameter == null || argument == null) {
				return false;
			}
			if(parameter is GenericParameterType genericParameter) {
				return genericParameter.parameter != null && genericParameter.parameter.IsValidTypeArgument(argument);
			}
			if(parameter is GenericFakeType parameterGeneric && argument is GenericFakeType argumentGeneric) {
				if(parameterGeneric.genericType != argumentGeneric.genericType ||
					parameterGeneric.genericParameters.Length != argumentGeneric.genericParameters.Length) {
					return false;
				}
				for(int i = 0; i < parameterGeneric.genericParameters.Length; i++) {
					if(!IsTypeArgumentCompatible(parameterGeneric.genericParameters[i], argumentGeneric.genericParameters[i])) {
						return false;
					}
				}
				return true;
			}
			if(parameter is ArrayFakeType parameterArray && argument is ArrayFakeType argumentArray) {
				return IsTypeArgumentCompatible(parameterArray.GetElementType(), argumentArray.GetElementType());
			}
			return ReflectionUtils.IsTypeEqual(parameter, argument);
		}

		private bool IsCompatibleWith(Type constructedType) {
			if(constructedType == null) {
				return false;
			}
			var args = constructedType.GetGenericArguments();
			if(args.Length != genericParameters.Length) {
				return false;
			}
			for(int i = 0; i < args.Length; i++) {
				if(!IsTypeArgumentCompatible(genericParameters[i], args[i])) {
					return false;
				}
			}
			return true;
		}

		public override bool IsInstanceOfType(object o) {
			if(ContainsGenericParameters) {
				return false;
			}
			return IsValueCompatible(o);
		}

		public override bool IsAssignableFrom(Type c) {
			if(c == null) {
				return false;
			}
			if(ReferenceEquals(this, c) || Equals(c)) {
				return true;
			}
			return !ContainsGenericParameters && IsAssignableFromCompatible(c);
		}

		/// <summary>
		/// Runtime compatibility check used by uNode conversion/type-checking.
		/// </summary>
		public bool IsValueCompatible(object o) {
			if(o == null) {
				return false;
			}
			var constructed = FindGenericType(o.GetType(), genericType);
			return constructed != null && IsCompatibleWith(constructed);
		}

		/// <summary>
		/// Runtime assignability check used by uNode conversion/type-checking.
		/// </summary>
		public bool IsAssignableFromCompatible(Type c) {
			if(c == null) {
				return false;
			}
			if(ReferenceEquals(this, c) || Equals(c)) {
				return true;
			}
			if(c is GenericFakeType other) {
				return other.genericType == genericType && IsCompatibleWith(other);
			}
			if(c is ArrayFakeType) {
				return false;
			}
			var constructed = FindGenericType(c, genericType);
			return constructed != null && IsCompatibleWith(constructed);
		}

		public override Type[] GetGenericArguments() {
			EnsureInitialized();
			return genericParameters ?? base.GetGenericArguments();
		}

		public override Type GetGenericTypeDefinition() {
			return genericType;
		}

		public override Type[] GetInterfaces() {
			var ifaces = genericType.GetInterfaces();
			var result = new Type[ifaces.Length];
			for(int i = 0; i < ifaces.Length; i++) {
				var type = ifaces[i];
				if(type.IsGenericType) {
					var types = type.GetGenericArguments();

					Type ChangeType(Type type) {
						for(int y = 0; y < parameterConstraints.Length; y++) {
							if(type == parameterConstraints[y]) {
								return genericParameters[y];
							}
						}
						if(type.IsGenericType && type.IsConstructedGenericType) {
							bool changed = false;
							var args = type.GetGenericArguments();
							for(int x = 0; x < args.Length; x++) {
								if(args[x].IsGenericParameter) {
									args[x] = ChangeType(args[x]);
									changed = true;
								}
							}
							if(changed) {
								var def = type.GetGenericTypeDefinition();
								return ReflectionUtils.MakeGenericType(def, args);
							}
						}
						return type;
					}

					for(int x = 0; x < types.Length; x++) {
						types[x] = ChangeType(types[x]);
					}
					var definition = type.GetGenericTypeDefinition();
					result[i] = ReflectionUtils.MakeGenericType(definition, types);
					continue;
				}
				//TODO: add support for array
				//else if(type.IsArray) {

				//}
				result[i] = type;
			}
			return result;
		}

		public override Type GetInterface(string fullname, bool ignoreCase) {
			SplitName(fullname, out var name, out var ns);
			var parameterConstraints = this.parameterConstraints;
			var ifaces = genericType.GetInterfaces();
			for(int i = 0; i < ifaces.Length; i++) {
				var type = ifaces[i];
				if(!FilterApplyPrefixLookup(type, name, ignoreCase)) {
					continue;
				}
				if(ns != null && !type.Namespace.Equals(ns)) {
					continue;
				}
				if(type.IsGenericType) {
					var types = type.GetGenericArguments();
					for(int x = 0; x < types.Length; x++) {
						for(int y = 0; y < parameterConstraints.Length; y++) {
							if(types[x] == parameterConstraints[y]) {
								types[x] = genericParameters[y];
								break;
							}
						}
					}
					var definition = type.GetGenericTypeDefinition();
					return ReflectionUtils.MakeGenericType(definition, types);
				}
				//TODO: add support for array
				//else if(type.IsArray) {

				//}
				return type;
			}
			//var nativeType = GetNativeType();
			//if(nativeType != null) {
			//	return nativeType.GetInterface(name, ignoreCase);
			//}
			return null;
		}

		public override string ToString() {
			return genericType.FullName + "[" + string.Join(",", genericParameters.Select(t => t.ToString())) + "]";
		}

		private static Type GetActualNativeType(Type type) {
			if(type is RuntimeType) {
				if(type is IRuntimeType prType) {
					return prType.GetNativeType() ?? typeof(IRuntimeClass);
				}
				else if(type is INativeType nType) {
					return nType.GetNativeType() ?? (type.IsValueType ? typeof(int) : typeof(object));
				}
				else {
					return typeof(IRuntimeClass);
				}
			}
			else {
				return type;
			}
		}

		protected override void Initialize() {
			var gArgs = genericType.GetGenericArguments();
			var members = genericType.GetMembers(flags);
			foreach(var member in members) {
				switch(member.MemberType) {
					case MemberTypes.Field: {
						var field = member as FieldInfo;
						var mType = field.FieldType;
						if(mType.IsGenericParameter) {
							field = target.GetField(field.Name, flags);
							if(field == null) {
								break;
							}
							declaredMembers[member] = new FakeField(this, field, genericParameters[IndexOf(gArgs, p => p.Name == mType.Name)]);
						}
						else if(mType.ContainsGenericParameters) {
							field = target.GetField(field.Name, flags);
							if(field == null) {
								break;
							}
							if(mType.IsByRef) {
								var elementType = mType.GetElementType();
								if(elementType.IsGenericParameter) {
									declaredMembers[field] = new FakeField(this, field, genericParameters[IndexOf(gArgs, p => p.Name == elementType.Name)].MakeByRefType());
								}
								break;
							}
							if(mType.IsArray) {
								var elementType = mType.GetElementType();
								var arrayRank = mType.GetArrayRank();
								if(arrayRank == 1 && elementType.IsGenericParameter) {
									declaredMembers[field] = new FakeField(
										this,
										field,
										ReflectionFaker.FakeArrayType(genericParameters[IndexOf(gArgs, p => p.Name == elementType.Name)])
									);
									break;
								}
								//TODO: support for multi-dimensional array
							}
							declaredMembers[field] = null;
						}
						break;
					}
					case MemberTypes.Property: {
						var property = member as PropertyInfo;
						var mType = property.PropertyType;
						if(mType.IsGenericParameter) {
							try {
								property = target.GetProperty(property.Name, flags);
							}
							catch (AmbiguousMatchException) {
								property = target.GetProperty(property.Name, flags, null, null, new Type[] { property.GetMethod.GetParameters()[0].ParameterType }, null);
							}
							if(property == null) {
								break;
							}
							declaredMembers[member] = new FakeProperty(this, property, genericParameters[IndexOf(gArgs, p => p.Name == mType.Name)]);
						}
						else if(mType.ContainsGenericParameters) {
							property = target.GetProperty(property.Name, flags);
							if(property == null) {
								break;
							}
							//if(pType.IsConstructedGenericType) {
							//	declaredMembers[member] = member;
							//	break;
							//}
							if(mType.IsByRef) {
								var elementType = mType.GetElementType();
								if(elementType.IsGenericParameter) {
									declaredMembers[property] = new FakeProperty(this, property, genericParameters[IndexOf(gArgs, p => p.Name == elementType.Name)].MakeByRefType());
								}
								break;
							}
							if(mType.IsArray) {
								var elementType = mType.GetElementType();
								var arrayRank = mType.GetArrayRank();
								if(arrayRank == 1 && elementType.IsGenericParameter) {
									declaredMembers[property] = new FakeProperty(
										this, 
										property, 
										ReflectionFaker.FakeArrayType(genericParameters[IndexOf(gArgs, p => p.Name == elementType.Name)])
									);
									break;
								}
								//TODO: support for multi-dimensional array
							}
							declaredMembers[property] = null;
						}
						break;
					}
					case MemberTypes.Method: {
						var method = member as MethodInfo;
						bool flag = false;
						var methodType = method.ReturnType;
						if(methodType.IsGenericParameter) {
							methodType = genericParameters[IndexOf(gArgs, p => p.Name == methodType.Name)];
							flag = true;
						}
						var parameters = method.GetParameters();
						Type[] paramTypes = new Type[parameters.Length];
						for(int i = 0; i < parameters.Length; i++) {
							var pType = parameters[i].ParameterType;
							if(pType.IsGenericParameter) {
								parameters[i] = new FakeParameter(parameters[i], genericParameters[IndexOf(gArgs, p => p.Name == pType.Name)]);
								paramTypes[i] = GetActualNativeType(parameters[i].ParameterType);
								flag = true;
							}
							else if(pType.ContainsGenericParameters) {
								void ValidateParameterType(Type t, out Type runtimeType, out Type nativeType) {
									if(t.IsGenericParameter) {
										int idx = IndexOf(gArgs, p => p.Name == t.Name);
										if(idx >= 0) {
											runtimeType = genericParameters[idx];
											nativeType = GetActualNativeType(genericParameters[idx]);
										}
										else {
											runtimeType = null;
											nativeType = null;
										}
										return;
									}
									else if(t.IsGenericType) {
										var gTypes = t.GetGenericArguments();
										var nativeTypes = new Type[gTypes.Length];
										for(int x = 0; x < gTypes.Length; x++) {
											if(gTypes[x].IsGenericParameter) {
												int idx = IndexOf(gArgs, p => p.Name == gTypes[x].Name);
												if(idx >= 0) {
													gTypes[x] = genericParameters[idx];
													nativeTypes[x] = GetActualNativeType(genericParameters[idx]);
												}
												else {
													runtimeType = null;
													nativeType = null;
													return;
												}
											}
											else if(gTypes[x].ContainsGenericParameters) {
												ValidateParameterType(gTypes[x], out var rType, out var nType);
												if(rType == null) {
													runtimeType = null;
													nativeType = null;
													return;
												}
												gTypes[x] = rType;
												nativeTypes[x] = nType;
											}
											else {
												nativeTypes[x] = t;
											}
										}
										if(t.IsConstructedGenericType) {
											t = t.GetGenericTypeDefinition();
										}
										runtimeType = ReflectionFaker.FakeGenericType(t, gTypes);
										nativeType = t.MakeGenericType(nativeTypes);
									}
									else if(t.IsArray) {
										if(t.GetArrayRank() == 1) {
											var elementType = t.GetElementType();
											Type nElementType;
											if(elementType.IsGenericParameter) {
												int idx = IndexOf(gArgs, p => p.Name == elementType.Name);
												if(idx >= 0) {
													elementType = genericParameters[idx];
													nElementType = GetActualNativeType(genericParameters[idx]);
												}
												else {
													runtimeType = null;
													nativeType = null;
													return;
												}
											}
											else if(elementType.ContainsGenericParameters) {
												ValidateParameterType(elementType, out var rType, out var nType);
												if(rType == null) {
													runtimeType = null;
													nativeType = null;
													return;
												}
												elementType = rType;
												nElementType = nType;
											}
											else {
												nElementType = t;
											}
											runtimeType = ReflectionFaker.FakeArrayType(elementType);
											nativeType = nElementType.MakeArrayType();
										}
										else {
											runtimeType = null;
											nativeType = null;
										}
									}
									else if(t.IsByRef) {
										ValidateParameterType(t.GetElementType(), out runtimeType, out nativeType);
										runtimeType = runtimeType.MakeByRefType();
										nativeType = nativeType.MakeByRefType();
									}
									else {
										runtimeType = t;
										nativeType = t;
									}
								}
								ValidateParameterType(pType, out var rpType, out var npType);
								if(rpType == null) {
									method = GetActualMethod(method, target);
									if(method != null) {
										declaredMembers[method] = null;
									}
									flag = false;
									break;
								}
								else {
									parameters[i] = new FakeParameter(parameters[i], rpType);
									paramTypes[i] = npType;
									flag = true;
								}
							}
							else {
								paramTypes[i] = pType;
							}
						}
						if(flag) {
							method = target.GetMethod(method.Name, flags, null, paramTypes, null);
							if(method == null) {
								method = GetActualMethod(member as MethodInfo, target);
								if(method != null) {
									declaredMembers[method] = null;
								}
								break;
							}
							var m = new FakeMethod(this, method, methodType, parameters);
							declaredMembers[method] = m;
							//bool valid = true;
							//for(int i = 0; i < parameters.Length; i++) {
							//	if(parameters[i].ParameterType is FakeType && ReflectionUtils.IsNativeType(parameters[i].ParameterType) == false) {
							//		valid = false;
							//		break;
							//	}
							//}
							//if(valid) {
							//	var m = new FakeMethod(this, method, methodType, parameters);
							//	declaredMembers[method] = m;
							//}
							//else {
							//	declaredMembers[method] = null;
							//}
						}
						break;
					}
					case MemberTypes.Constructor: {
						var ctor = member as ConstructorInfo;
						var original = ctor.GetParameters();
						var parameters = new ParameterInfo[original.Length];
						Array.Copy(original, parameters, original.Length);
						Type[] paramTypes = new Type[parameters.Length];
						for(int i = 0; i < parameters.Length; i++) {
							var pType = parameters[i].ParameterType;
							if(pType.IsGenericParameter) {
								parameters[i] = new FakeParameter(parameters[i], genericParameters[IndexOf(gArgs, p => p.Name == pType.Name)]);
								paramTypes[i] = GetActualNativeType(parameters[i].ParameterType);
							}
							else if(pType.ContainsGenericParameters) {
								void ValidateParameterType(Type t, out Type runtimeType, out Type nativeType) {
									if(t.IsGenericType) {
										var gTypes = t.GetGenericArguments();
										var nativeTypes = new Type[gTypes.Length];
										for(int x = 0; x < gTypes.Length; x++) {
											if(gTypes[x].IsGenericParameter) {
												int idx = IndexOf(gArgs, p => p.Name == gTypes[x].Name);
												if(idx >= 0) {
													gTypes[x] = genericParameters[idx];
													nativeTypes[x] = GetActualNativeType(genericParameters[idx]);
												}
												else {
													runtimeType = null;
													nativeType = null;
													return;
												}
											}
											else if(gTypes[x].ContainsGenericParameters) {
												ValidateParameterType(gTypes[x], out var rType, out var nType);
												if(rType == null) {
													runtimeType = null;
													nativeType = null;
													return;
												}
												gTypes[x] = rType;
												nativeTypes[x] = nType;
											}
											else {
												nativeTypes[x] = t;
											}
										}
										if(t.IsConstructedGenericType) {
											t = t.GetGenericTypeDefinition();
										}
										runtimeType = ReflectionFaker.FakeGenericType(t, gTypes);
										nativeType = t.MakeGenericType(nativeTypes);
									}
									else if(t.IsArray) {
										if(t.GetArrayRank() == 1) {
											var elementType = t.GetElementType();
											Type nElementType;
											if(elementType.IsGenericParameter) {
												int idx = IndexOf(gArgs, p => p.Name == elementType.Name);
												if(idx >= 0) {
													elementType = genericParameters[idx];
													nElementType = GetActualNativeType(genericParameters[idx]);
												}
												else {
													runtimeType = null;
													nativeType = null;
													return;
												}
											}
											else if(elementType.ContainsGenericParameters) {
												ValidateParameterType(elementType, out var rType, out var nType);
												if(rType == null) {
													runtimeType = null;
													nativeType = null;
													return;
												}
												elementType = rType;
												nElementType = nType;
											}
											else {
												nElementType = t;
											}
											runtimeType = ReflectionFaker.FakeArrayType(elementType);
											nativeType = nElementType.MakeArrayType();
										}
										else {
											runtimeType = null;
											nativeType = null;
										}
									}
									else {
										runtimeType = t;
										nativeType = t;
									}
								}
								ValidateParameterType(pType, out var rpType, out var npType);
								if(rpType == null) {
									ctor = GetActualConstructor(ctor, target);
									if(ctor != null) {
										declaredMembers[ctor] = null;
									}
									break;
								}
								else {
									parameters[i] = new FakeParameter(parameters[i], rpType);
									paramTypes[i] = npType;
								}
							}
							else {
								paramTypes[i] = pType;
							}
						}
						ctor = target.GetConstructor(flags, null, paramTypes, null);
						if(ctor == null) {
							ctor = GetActualConstructor(member as ConstructorInfo, target);
							if(ctor != null) {
								declaredMembers[ctor] = null;
							}
							break;
						}
						var m = new FakeConstructor(this, ctor, parameters);
						declaredMembers[ctor] = m;
						//bool valid = true;
						//for(int i = 0; i < parameters.Length; i++) {
						//	if(parameters[i].ParameterType is FakeType) {
						//		valid = false;
						//		break;
						//	}
						//}
						//if(valid) {
						//	var m = new FakeConstructor(this, ctor, parameters);
						//	declaredMembers[ctor] = m;
						//}
						//else {
						//	declaredMembers[ctor] = null;
						//}
						break;
					}
					case MemberTypes.NestedType: {
						var nestedType = target.GetNestedType(member.Name, flags);
						if(nestedType != null) {
							declaredMembers[nestedType] = null;
						}
						break;
					}
					case MemberTypes.Event: {
						var evt = target.GetEvent(member.Name, flags);
						if(evt != null) {
							//TODO: support for event with generic parameters
							declaredMembers[evt] = null;
						}
						break;
					}
				}
			}
		}

		#region Others
		private static Type GetActualGenericType(Type type, Type[] typeArguments) {
			if(type.IsGenericTypeDefinition) {
				var arguments = type.GetGenericArguments();
				var param = new Type[typeArguments.Length];
				for(int i = 0; i < param.Length; i++) {
					if(typeArguments[i] is MissingType) {
						//A missing type cannot be constructed into a native generic type; keep the generic type definition instead of logging an error.
						return type;
					}
					param[i] = ReflectionUtils.GetNativeFallbackType(typeArguments[i]);
					if(param[i] == null) {
						//Fail to get default constraint, so return the original type instead
						return type;
					}
				}
				try {
					return type.MakeGenericType(param);
				}
				catch(Exception ex) {
					UnityEngine.Debug.LogError("Error on getting generic type: " + type + 
						$"\nArgs: {string.Join(", ", param.Select(t => t.FullName))}" + 
						$"\nGeneric Args: {string.Join(", ", arguments.Select(t => t.FullName))}" + 
						$"\nPassed Args: {string.Join(", ", typeArguments.Select(t => t.FullName))}\n" + 
						ex.Message);
				}
			}
			return type;
		}

		static int IndexOf<TSource>(IEnumerable<TSource> source, Func<TSource, bool> predicate) {
			var index = 0;
			foreach(var item in source) {
				if(predicate.Invoke(item)) {
					return index;
				}
				index++;
			}
			return -1;
		}

		Type GetActualType(Type type) {
			return ReflectionUtils.GetNativeType(type) ?? typeof(IRuntimeClass);
#if false
			if(type is INativeMember) {
				var nativeType = (type as INativeMember).GetNativeMember() as Type;
				if(nativeType != null) {
					return nativeType;
				}
				else {
					return typeof(IRuntimeClass);
				}
			}
			else if(type is IFakeType fakeType) {
				return fakeType.GetNativeType();
			}
			else if(type is IRuntimeType runtimeType) {
				return runtimeType.GetNativeType();
			}
			else if(type.IsGenericParameter) {
				return typeof(IRuntimeClass);
			}
			else if(type.ContainsGenericParameters) {
				if(type.IsGenericType) {
					var types = type.GetGenericArguments();
					for(int i = 0; i < types.Length; i++) {
						types[i] = GetActualType(types[i]);
						if(types[i] == null) {
							return null;
						}
					}
					if(type.IsConstructedGenericType) {
						type = type.GetGenericTypeDefinition();
					}
					return type.MakeGenericType(types);
				}
				else if(type.IsArray) {
					var elementType = GetActualType(type.GetElementType());
					return elementType.MakeArrayType(type.GetArrayRank());
				}
			}
			return type;
#endif
		}

		ConstructorInfo GetActualConstructor(ConstructorInfo ctor, Type type) {
			var mParams = ctor.GetParameters();
			Type[] mpTypes = new Type[mParams.Length];
			for(int i = 0; i < mpTypes.Length; i++) {
				mpTypes[i] = GetActualType(mParams[i].ParameterType);
				if(mpTypes[i] == null)
					return null;
			}
			return type.GetConstructor(flags, null, mpTypes, null);
		}

		MethodInfo GetActualMethod(MethodInfo method, Type type) {
			var mParams = method.GetParameters();
			Type[] mpTypes = new Type[mParams.Length];
			for(int i = 0; i < mpTypes.Length; i++) {
				mpTypes[i] = GetActualType(mParams[i].ParameterType);
				if(mpTypes[i] == null)
					return null;
			}
			return type.GetMethod(method.Name, flags, null, mpTypes, null);
		}
		#endregion
	}
}