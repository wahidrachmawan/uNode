using UnityEngine;
using UnityEditor;
using System;
using System.Linq;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;

namespace MaxyGames.UNode.Editors {
	public static class EditorReflectionUtility {
		private static Dictionary<Type, FieldInfo[]> fieldsInfoMap = new Dictionary<Type, FieldInfo[]>();
		private static Dictionary<(Type, BindingFlags), FieldInfo[]> fieldsInfoMap2 = new();
		private static Dictionary<MemberInfo, object[]> attributesMap = new Dictionary<MemberInfo, object[]>();
		private static Dictionary<Assembly, HashSet<string>> assemblyNamespaces = new Dictionary<Assembly, HashSet<string>>();
		private static Dictionary<Assembly, List<MethodInfo>> extensionsMap = new Dictionary<Assembly, List<MethodInfo>>();
		private static Dictionary<Assembly, List<MethodInfo>> operatorsMap = new Dictionary<Assembly, List<MethodInfo>>();
		private static HashSet<string> namespaces;
		//private static object lockObject = new object();
		private static Type[] generalTypes;
		private static readonly HashSet<string> editorAssemblyNames;

		static EditorReflectionUtility() {
			editorAssemblyNames = new HashSet<string> {
				"Assembly-CSharp-Editor",
				"Assembly-UnityScript-Editor",
				"Assembly-Boo-Editor",
				"Assembly-CSharp-Editor-firstpass",
				"Assembly-UnityScript-Editor-firstpass",
				"Assembly-Boo-Editor-firstpass",
				typeof(Editor).Assembly.GetName().Name,
				typeof(uNodeEditor).Assembly.GetName().Name
			};
		}

		public static Type[] GetCommonType() {
			if(generalTypes == null) {
				generalTypes = new Type[] {
					typeof(string),
					typeof(bool),
					typeof(int),
					typeof(float),
					typeof(Vector2),
					typeof(Vector3),
					typeof(Color),
					typeof(Transform),
					typeof(GameObject),
				};
			}
			return generalTypes;
		}

		private static RuntimeType[] _runtimeTypes;
		private static RuntimeType[] m_allRuntimeTypes;
		private static HashSet<string> m_partialClaimedNames;
		//True while BuildRuntimeTypes runs, so reflection type getters triggered by the build
		//fall back to their raw instance instead of asking for the partial type again.
		private static bool m_buildingRuntimeTypes;

		private class RuntimeTypeEntry {
			public RuntimeType type;
			public UnityEngine.Object owner;
		}

		/// <summary>
		/// Rebuild runtime types.
		/// The result is canonical: when several partial graphs (or a graph and its other half)
		/// share one full name, only the first reflection type is listed, so every picker shows
		/// a single entry for the class. The complete list is kept aside for merging siblings.
		/// </summary>
		public static void BuildRuntimeTypes() {
			m_buildingRuntimeTypes = true;
			try {
				_runtimeTypes = Array.Empty<RuntimeType>();
				m_allRuntimeTypes = Array.Empty<RuntimeType>();
				m_partialClaimedNames = new HashSet<string>();
				var assets = GraphEditorUtility.FindAllGraphAssets();
				var collected = new List<RuntimeTypeEntry>();
				foreach(var asset in assets) {
					if(asset == null)
						continue;
					if(asset is IReflectionType reflectionType) {
						var type = reflectionType.ReflectionType;
						if(type != null) {
							collected.Add(new RuntimeTypeEntry() { type = type, owner = asset });
						}
					}
					else if(asset is IScriptGraph scriptGraph) {
						var scriptTypes = scriptGraph.TypeList.references;
						foreach(var reference in scriptTypes) {
							if(reference != null && reference is IReflectionType reflection) {
								var type = reflection.ReflectionType;
								if(type != null) {
									collected.Add(new RuntimeTypeEntry() { type = type, owner = asset });
								}
							}
						}
					}
				}
				var all = new List<RuntimeType>();
				var canonical = new List<RuntimeType>();
				var seenNames = new HashSet<string>();
				var partialOwners = new Dictionary<string, List<GraphAsset>>();
				foreach(var entry in collected) {
					if(!entry.type.IsValid())
						continue;
					all.Add(entry.type);
					var fullName = entry.type.FullName;
					if(fullName != null && seenNames.Add(fullName)) {
						canonical.Add(entry.type);
					}
					if(IsPartialGraph(entry.type)) {
						m_partialClaimedNames.Add(fullName);
						//Track every live owner of each combined type so the registry can
						//keep its half list current and re-point after deletions.
						if(!partialOwners.TryGetValue(fullName, out var owners)) {
							owners = new List<GraphAsset>();
							partialOwners[fullName] = owners;
						}
						owners.Add(entry.owner as GraphAsset);
					}
				}
				foreach(var pair in partialOwners) {
					var instance = GetOrCreateTrackedPartialType(pair.Key);
					instance?.SyncOwnerAssets(pair.Value);
				}
				m_allRuntimeTypes = all.ToArray();
				_runtimeTypes = canonical.ToArray();
			}
			finally {
				m_buildingRuntimeTypes = false;
			}
		}

		/// <summary>
		/// True when the given runtime type presents a partial graph class. Combined
		/// <see cref="RuntimePartialGraphType"/> instances are partial by definition; raw
		/// wrappers fall back to probing the owning asset's class modifier.
		/// </summary>
		internal static bool IsPartialGraph(RuntimeType type) {
			if(type is IPartialGraphType)
				return true;
			var owner = PartialGraphMembers.GetOwnerAsset(type);
			if(owner is IClassModifier modifier) {
				return modifier.GetModifier()?.Partial == true;
			}
			return false;
		}

		private static readonly Dictionary<string, RuntimePartialGraphType> m_partialTypes = new Dictionary<string, RuntimePartialGraphType>();

		private static RuntimePartialGraphType GetOrCreateTrackedPartialType(string fullName) {
			return m_partialTypes.TryGetValue(fullName, out var existing) ? existing : null;
		}

		/// <summary>
		/// The one combined <see cref="RuntimePartialGraphType"/> of the partial class under
		/// the given graph's full name. It is created from the first raw instance that asks
		/// and reused by every half afterwards, so all ReflectionType getters resolve to the
		/// same object and consumers always see a single combined type.
		/// Returns null while the runtime types are being built or when nothing matches.
		/// Callers are main-thread only (pickers, generation), hence no locking.
		/// </summary>
		public static RuntimeType GetOrCreatePartialType(IGraph self, RuntimeType own) {
			if(m_buildingRuntimeTypes || self == null)
				return null;
			var fullName = self.GetReflectionTypeName();
			if(string.IsNullOrEmpty(fullName))
				return null;
			if(m_partialTypes.TryGetValue(fullName, out var existing)) {
				return existing;
			}
			var target = PartialGraphMembers.GetOwnerAsset(own);
			if(target == null)
				return null;
			var created = new RuntimePartialGraphType(target);
			m_partialTypes[fullName] = created;
			return created;
		}

		/// <summary>
		/// True when a `partial` graph claims this full name, meaning the plain CLR type of the
		/// same name is just one half of it and is presented through the graph's merged type.
		/// </summary>
		public static bool IsClaimedByPartialGraph(string fullName) {
			if(string.IsNullOrEmpty(fullName))
				return false;
			if(m_partialClaimedNames == null) {
				BuildRuntimeTypes();
			}
			return m_partialClaimedNames.Contains(fullName);
		}

		/// <summary>
		/// The full names claimed by `partial` graphs, for read-only filtering. Call this on the
		/// main thread before handing the set to a worker, since building it uses the
		/// AssetDatabase.
		/// </summary>
		public static HashSet<string> GetPartialClaimedNamesSnapshot() {
			if(m_partialClaimedNames == null) {
				BuildRuntimeTypes();
			}
			return m_partialClaimedNames;
		}

		/// <summary>
		/// The other `partial` halves of the same class: every partial reflection type whose
		/// full name equals the given graph's, the graph itself excluded. Used to merge sibling
		/// members into the browsed type so all halves appear as one class.
		/// </summary>
		public static IList<RuntimeType> FindSiblingRuntimeTypes(GraphAsset graph) {
			if(graph == null) {
				return Array.Empty<RuntimeType>();
			}
			var modifier = graph as IClassModifier;
			if(modifier == null || modifier.GetModifier()?.Partial == false) {
				return Array.Empty<RuntimeType>();
			}
			var fullName = graph.GetFullGraphName();
			if(string.IsNullOrEmpty(fullName)) {
				return Array.Empty<RuntimeType>();
			}
			if(m_allRuntimeTypes == null) {
				BuildRuntimeTypes();
			}
			List<RuntimeType> result = null;
			RuntimeType seen = null;
			foreach(var type in m_allRuntimeTypes) {
				//Every half resolves to the same combined instance, so one hit is enough.
				if(seen != null && ReferenceEquals(type, seen))
					continue;
				var owner = PartialGraphMembers.GetOwnerAsset(type);
				if(owner == null)
					continue;
				//The graph's own entry never counts as its sibling.
				if(ReferenceEquals(owner, graph))
					continue;
				if(owner.GetFullGraphName() != fullName)
					continue;
				if(!IsPartialGraph(type)) {
					continue;
				}
				seen = type;
				if(result == null) {
					result = new List<RuntimeType>();
				}
				result.Add(type);
			}
			if(result == null) {
				return Array.Empty<RuntimeType>();
			}
			return result.ToArray();
		}

		/// <summary>
		/// Update Runtime Type sub members eg: fields, properties, methods.
		/// </summary>
		/// <param name="element"></param>
		public static void UpdateRuntimeType(UGraphElement element) {
			if(element != null) {
				UpdateRuntimeType(element.graphContainer);
			}
		}

		/// <summary>
		/// Update Runtime Type sub members eg: fields, properties, methods.
		/// </summary>
		/// <param name="graph"></param>
		public static void UpdateRuntimeType(IGraph graph) {
			if(graph is IReflectionType reflectionType) {
				UpdateRuntimeType(reflectionType.ReflectionType);
			}
		}

		/// <summary>
		/// Update Runtime Type sub members eg: fields, properties, methods.
		/// </summary>
		/// <param name="type"></param>
		public static void UpdateRuntimeType(RuntimeType type) {
			type?.Update();
		}

		/// <summary>
		/// Update Runtime Types sub members eg: fields, properties, methods.
		/// Every half of one partial class resolves to the same combined instance, so each
		/// distinct type object is updated exactly once.
		/// </summary>
		public static void UpdateRuntimeTypes() {
			if(_runtimeTypes == null) {
				BuildRuntimeTypes();
			}
			var types = m_allRuntimeTypes;
			RuntimeType lastUpdated = null;
			foreach(var type in types) {
				if(lastUpdated != null && ReferenceEquals(type, lastUpdated))
					continue;
				try {
					type.Update();
					lastUpdated = type;
				}
				catch(Exception ex) {
					Debug.LogException(ex);
				}
			}
		}

		/// <summary>
		/// Return true if the type is the editor-only type
		/// </summary>
		/// <param name="type"></param>
		/// <returns></returns>
		public static bool IsInEditorAssembly(Type type) {
			if(type.IsGenericType) {
				var types = type.GetGenericArguments();
				foreach(var t in types) {
					if(IsInEditorAssembly(t)) {
						return true;
					}
				}
			}
			return IsInEditorAssembly(type.Assembly);
		}

		/// <summary>
		/// Return true if the assembly is the editor-only assembly
		/// </summary>
		/// <param name="assembly"></param>
		/// <returns></returns>
		public static bool IsInEditorAssembly(Assembly assembly) {
			return editorAssemblyNames.Contains(assembly.GetName().Name);
		}

		/// <summary>
		/// Get all in runtime type that exist in the editor.
		/// </summary>
		/// <returns></returns>
		public static IEnumerable<RuntimeType> GetRuntimeTypes() {
			//if(_runtimeTypes == null) {
			//	BuildRuntimeTypes();
			//}
			BuildRuntimeTypes();
			return _runtimeTypes;
		}

		/// <summary>
		/// Get all available assemblies.
		/// </summary>
		/// <returns></returns>
		public static Assembly[] GetAssemblies() {
			return ReflectionUtils.GetStaticAssemblies();
		}

		/// <summary>
		/// Get all type available in assembly
		/// </summary>
		/// <param name="assembly"></param>
		/// <returns></returns>
		public static Type[] GetAssemblyTypes(Assembly assembly) {
			return ReflectionUtils.GetAssemblyTypes(assembly);
		}

		/// <summary>
		/// Get all namaspace available in the assembly
		/// </summary>
		/// <param name="assembly"></param>
		/// <returns></returns>
		public static HashSet<string> GetAssemblyNamespaces(Assembly assembly) {
			HashSet<string> hash;
			if(!assemblyNamespaces.TryGetValue(assembly, out hash)) {
				Type[] types = GetAssemblyTypes(assembly);
				hash = new HashSet<string>(types.Select(item => item.Namespace).Distinct());
				//for(int i = 0; i < types.Length; i++) {
				//	string ns = types[i].Namespace;

				//}
				assemblyNamespaces[assembly] = hash;
			}
			//Type[] result = new Type[types.Length];
			//Array.Copy(types, result, types.Length);
			return hash;
		}

		/// <summary>
		/// Get all available namespace in all assemblies
		/// </summary>
		/// <returns></returns>
		public static HashSet<string> GetNamespaces() {
			if(namespaces != null)
				return namespaces;
			namespaces = new HashSet<string>();
			var assemblies = GetAssemblies();
			foreach(var ass in assemblies) {
				var ns = GetAssemblyNamespaces(ass);
				foreach(var n in ns) {
					if(ns == null)
						continue;
					if(!namespaces.Contains(n)) {
						namespaces.Add(n);
					}
				}
			}
			return namespaces;
		}

		class TypeComparer : IEqualityComparer<Type> {
			public bool Equals(Type x, Type y) {
				if(x == null) {
					return y == null;
				}
				else if(y == null) {
					return x == null;
				}
				return x.GetHashCode() == y.GetHashCode();
			}

			public int GetHashCode(Type obj) {
				return obj.GetHashCode();
			}
		}

		static Dictionary<Type, Dictionary<BindingFlags, MemberInfo[]>> _sortedTypeList;
		public static MemberInfo[] GetSortedMembers(Type type, BindingFlags flags) {
			if(_sortedTypeList == null) {
				_sortedTypeList = new Dictionary<Type, Dictionary<BindingFlags, MemberInfo[]>>(new TypeComparer());
			}
			if(!_sortedTypeList.TryGetValue(type, out var dic)) {
				dic = new Dictionary<BindingFlags, MemberInfo[]>();
				_sortedTypeList[type] = dic;
			}
			if(!dic.TryGetValue(flags, out var map)) {
				map = type.GetMembers(flags);
				Array.Sort(map, (x, y) => string.Compare(x.Name, y.Name, StringComparison.OrdinalIgnoreCase));
				dic.Add(flags, map);
			}
			return map;
		}

		public static List<MethodInfo> GetExtensionMethods(Assembly assembly, Type extendedType = null, Func<MemberInfo, bool> validation = null) {
			List<MethodInfo> methods;
			if(!extensionsMap.TryGetValue(assembly, out methods)) {
				methods = new List<MethodInfo>();
				foreach(Type t in GetAssemblyTypes(assembly)) {
					if(t.IsPublic && t.IsSealed && t.IsDefined(typeof(System.Runtime.CompilerServices.ExtensionAttribute), false)) {
						foreach(MethodInfo mi in t.GetMethods(BindingFlags.Static | BindingFlags.Public)) {
							if(mi.IsDefined(typeof(System.Runtime.CompilerServices.ExtensionAttribute), false)) {
								methods.Add(mi);
							}
						}
					}
				}
				extensionsMap[assembly] = methods;
			}
			if(methods.Count > 0 && (extendedType != null || validation != null)) {
				List<MethodInfo> infos = new List<MethodInfo>(methods.Count);

				//This for caching purpose, so we don't fetch value multiple times
				Type elementType = null;
				Type GetElementType() {
					if(elementType == null) {
						elementType = extendedType;
						if(extendedType != null) {
							//If the type is array or IEnumerable types
							if(extendedType.IsArray || extendedType.HasImplementInterface(typeof(IEnumerable<>))) {
								elementType = extendedType.ElementType();
							}
						}
					}
					return elementType;
				}

				//This for caching purpose, so we don't fetch value multiple times 
				Dictionary<Type, Type> m_validTypes = null;
				Dictionary<Type, Type> GetInterfaceGenericTypeMap() {
					if(m_validTypes == null && extendedType != null) {
						m_validTypes = new Dictionary<Type, Type>();

						var interfaces = extendedType.GetInterfaces();

						foreach(var itf in interfaces) {
							if(itf.IsGenericType) {
								if(itf.GenericTypeArguments.Length == 1) {
									m_validTypes.Add(itf.GetGenericTypeDefinition(), itf.GenericTypeArguments[0]);
								}
							}
						}
					}
					return m_validTypes;
				}

				foreach(MethodInfo mi in methods) {
					try {
						MethodInfo method = mi;
						if(extendedType != null) {
							if(method.IsGenericMethodDefinition) {
								if(validation != null && !validation(method)) {
									//Validate the unconstructed method
									continue;
								}
								var genericArguments = method.GetGenericArguments();
								var firstArgument = genericArguments[0];
								{
									var validType =
										ReflectionUtils.GetDefaultConstraint(firstArgument, extendedType) ??
										ReflectionUtils.GetDefaultConstraint(firstArgument, GetElementType());
									if(validType == null) {
										var gTypes = GetInterfaceGenericTypeMap();
										var ps = method.GetParameters();

										if(ps[0].ParameterType.IsGenericType && gTypes.TryGetValue(ps[0].ParameterType.GetGenericTypeDefinition(), out var et)) {
											var rt = ReflectionUtils.GetDefaultConstraint(firstArgument, et);
											if(rt != null) {
												validType = rt;
											}
										}
									}
									if(validType == null) {
										continue;
									}
									genericArguments[0] = validType;
								}
								for(int i = 1; i < genericArguments.Length; i++) {
									var validType = ReflectionUtils.GetDefaultConstraint(genericArguments[i]);
									if(validType == null) {
										continue;
									}
									genericArguments[i] = validType;
								}
								if(genericArguments.Length > 0) {
									var m = ReflectionUtils.MakeGenericMethod(method, genericArguments);
									if(extendedType.IsCastableTo(m.GetParameters()[0].ParameterType)) {
										method = m;
									}
									else {
										var validType = ReflectionUtils.GetDefaultConstraint(firstArgument, GetElementType());
										if(validType == null) {
											continue;
										}
										genericArguments[0] = validType;
										method = ReflectionUtils.MakeGenericMethod(method, genericArguments);
										if(!extendedType.IsCastableTo(method.GetParameters()[0].ParameterType)) {
											continue;
										}
									}
								}
							}
							else {
								if(!extendedType.IsCastableTo(method.GetParameters()[0].ParameterType)) {
									continue;
								}
							}
						}
						if(validation == null || validation(method)) {
							//Validate the constructed method
							infos.Add(method);
						}
					}
					catch { }
					;
				}
				return infos;
			}
			return methods;
		}

		public static IEnumerable<MethodInfo> GetOperators(Type type, OperatorKind kind) {
			const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
			switch(kind) {
				case OperatorKind.Addition: {
					foreach(MethodInfo mi in type.GetMethods(flags)) {
						if(mi.Name == "op_Addition") {
							yield return mi;
						}
					}
					yield break;
				}
				case OperatorKind.Subtraction: {
					foreach(MethodInfo mi in type.GetMethods(flags)) {
						if(mi.Name == "op_Subtraction") {
							yield return mi;
						}
					}
					yield break;
				}
				case OperatorKind.Division: {
					foreach(MethodInfo mi in type.GetMethods(flags)) {
						if(mi.Name == "op_Division") {
							yield return mi;
						}
					}
					yield break;
				}
				case OperatorKind.Multiply: {
					foreach(MethodInfo mi in type.GetMethods(flags)) {
						if(mi.Name == "op_Multiply") {
							yield return mi;
						}
					}
					yield break;
				}
				case OperatorKind.Modulus: {
					foreach(MethodInfo mi in type.GetMethods(flags)) {
						if(mi.Name == "op_Modulus") {
							yield return mi;
						}
					}
					yield break;
				}
			}
		}

		public static IEnumerable<MethodInfo> GetOperators(Assembly assembly, Func<MemberInfo, bool> validation = null) {
			List<MethodInfo> methods;
			if(!operatorsMap.TryGetValue(assembly, out methods)) {
				methods = new List<MethodInfo>();
				foreach(Type t in GetAssemblyTypes(assembly)) {
					if(t.IsValueType || t.IsClass) {
						foreach(MethodInfo mi in t.GetMethods(BindingFlags.Public | BindingFlags.Static)) {
							if(mi.Name.StartsWith("op_", StringComparison.Ordinal)) {
								methods.Add(mi);
							}
						}
					}
				}
				operatorsMap[assembly] = methods;
			}
			if(validation == null) {
				return methods;
			}
			IEnumerable<MethodInfo> Validate() {
				foreach(MethodInfo mi in methods) {
					MethodInfo method = mi;
					if(validation(method)) {
						yield return method;
					}
				}
			}
			return Validate();
		}

		//public static Type[] GetAssemblyTypes(Assembly assembly, string ns) {
		//	Dictionary<string, Type[]> map;
		//	if(!assemblyTypeMap2.TryGetValue(assembly, out map)) {
		//		map = new Dictionary<string, Type[]>();
		//		assemblyTypeMap2[assembly] = map;
		//	}
		//	Type[] types;
		//	if(!map.TryGetValue(ns, out types)) {
		//		types = GetAssemblyTypes(assembly);
		//		List<Type> t = new List<Type>();
		//		for(int i = 0; i < types.Length; i++) {
		//			if(types[i].Namespace.Equals(ns)) {
		//				t.Add(types[i]);
		//			}
		//		}
		//		types = t.ToArray();
		//		map[ns] = types;
		//	}
		//	return types;
		//}

		/// <summary>
		/// Return all sub classes of Type <typeparamref name="T"/>
		/// </summary>
		/// <typeparam name="T"></typeparam>
		/// <returns></returns>
		public static IEnumerable<Type> GetSubClassesOfType<T>() where T : class {
			foreach(var assembly in GetAssemblies()) {
				foreach(var type in GetAssemblyTypes(assembly).Where(t => t.IsClass && !t.IsAbstract && (typeof(T).IsAssignableFrom(t)))) {
					yield return type;
				}
			}
		}

		/// <summary>
		/// Return all type that defined attribute <typeparamref name="T"/>
		/// </summary>
		/// <typeparam name="T">The attribute type</typeparam>
		/// <param name="inherit"></param>
		/// <returns></returns>
		public static IEnumerable<Type> GetDefinedTypes<T>(bool inherit = false) where T : Attribute {
			foreach(var assembly in GetAssemblies()) {
				foreach(var type in GetAssemblyTypes(assembly)) {
					if(type.IsDefined(typeof(T), inherit)) {
						yield return type;
					}
				}
			}
		}

		/// <summary>
		/// Return list object of Type <typeparamref name="T"/>.
		/// This method will create a new instance of <typeparamref name="T"/> so only valid for non-abstacted type
		/// </summary>
		/// <typeparam name="T"></typeparam>
		/// <returns></returns>
		public static List<T> GetListOfType<T>() where T : class {
			List<T> objects = new List<T>();
			foreach(var assembly in GetAssemblies()) {
				foreach(var type in assembly.GetTypes().Where(t => t.IsClass && !t.IsAbstract && (typeof(T).IsAssignableFrom(t)))) {
					objects.Add((T)Activator.CreateInstance(type));
				}
			}
			return objects;
		}

		public static FieldInfo[] GetFields(Type type) {
			if(type == null)
				return null;
			FieldInfo[] fields;
			if(fieldsInfoMap.TryGetValue(type, out fields)) {
				return fields;
			}
			fields = type.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.FlattenHierarchy);
			if(fields.Length > 1) {
				Array.Sort(fields, (x, y) => {
					if(x.DeclaringType != y.DeclaringType) {
						return string.Compare(x.DeclaringType.IsSubclassOf(y.DeclaringType).ToString(), y.DeclaringType.IsSubclassOf(x.DeclaringType).ToString(), StringComparison.OrdinalIgnoreCase);
					}
					return string.Compare(x.MetadataToken.ToString(), y.MetadataToken.ToString(), StringComparison.OrdinalIgnoreCase);
				});
			}
			fieldsInfoMap[type] = fields;
			return fields;
		}

		public static FieldInfo[] GetFields(Type type, BindingFlags flags) {
			if(type == null)
				return null;
			FieldInfo[] fields;
			if(fieldsInfoMap2.TryGetValue((type, flags), out fields)) {
				return fields;
			}
			fields = type.GetFields(flags);
			if(fields.Length > 1) {
				Array.Sort(fields, (x, y) => {
					if(x.DeclaringType != y.DeclaringType) {
						return string.Compare(x.DeclaringType.IsSubclassOf(y.DeclaringType).ToString(), y.DeclaringType.IsSubclassOf(x.DeclaringType).ToString(), StringComparison.OrdinalIgnoreCase);
					}
					return string.Compare(x.MetadataToken.ToString(), y.MetadataToken.ToString(), StringComparison.OrdinalIgnoreCase);
				});
			}
			fieldsInfoMap2[(type, flags)] = fields;
			return fields;
		}

		public static object[] GetAttributes(MemberInfo member) {
			if(member == null)
				return null;
			object[] attributes = null;
			if(attributesMap.TryGetValue(member, out attributes)) {
				return attributes;
			}
			attributes = member.GetCustomAttributes(true);
			attributesMap[member] = attributes;
			return attributes;
		}

		public static MemberInfo[] GetMemberInfo(string path, object start) {
			if(string.IsNullOrEmpty(path)) {
				throw new System.Exception();
			}

			Type type = start.GetType();
			string[] paths = path.Split('.');
			List<string> pathsList = paths.ToList();

			PropertyInfo pinfo = null;
			FieldInfo finfo = null;
			List<MemberInfo> members = new List<MemberInfo>();

			for(int i = 0; i < pathsList.Count; i++) {
				string subpath = pathsList[i];
				int arrayIndex = -1;
				if(i + 2 < pathsList.Count) {
					if(pathsList[i + 1] == "Array") {
						arrayIndex = System.Convert.ToInt32(new string(pathsList[i + 2].Where(c => char.IsDigit(c)).ToArray()));
						pathsList.RemoveAt(i + 2);
						pathsList.RemoveAt(i + 1);
					}
				}
				pinfo = type.GetProperty(subpath);
				if(pinfo == null) {
					finfo = type.GetField(subpath);
					if(finfo == null) {
						return null;
					}
					members.Add(finfo);
				}
				else {
					members.Add(pinfo);
				}
				if(i < pathsList.Count) {
					Type obj = pinfo == null ? finfo.FieldType : pinfo.PropertyType;
					if(obj != null) {
						if(obj.IsArray && arrayIndex >= 0) {
							type = obj.GetElementType();
						}
						else if(obj.IsGenericType && arrayIndex >= 0) {
							type = obj.GetGenericArguments()[0];
						}
						else {
							type = obj;
						}
					}
				}
			}
			return members.ToArray();
		}

		public static bool GetPropertyOrField(string path, object start, out PropertyInfo pinfo, out FieldInfo finfo, out object source) {
			if(string.IsNullOrEmpty(path)) {
				throw new System.Exception();
			}

			Type type = start.GetType();
			string[] paths = path.Split('.');
			List<string> pathsList = paths.ToList();

			source = start;
			pinfo = null;
			finfo = null;

			for(int i = 0; i < pathsList.Count; i++) {
				string subpath = pathsList[i];
				int arrayIndex = -1;
				if(i + 2 < pathsList.Count) {
					if(pathsList[i + 1] == "Array") {
						arrayIndex = System.Convert.ToInt32(new string(pathsList[i + 2].Where(c => char.IsDigit(c)).ToArray()));
						pathsList.RemoveAt(i + 2);
						pathsList.RemoveAt(i + 1);
					}
				}
				pinfo = type.GetProperty(subpath);
				if(pinfo == null) {
					finfo = type.GetField(subpath);
					if(finfo == null)
						return false;
				}
				if(i < pathsList.Count) {
					object obj = pinfo == null ? finfo.GetValue(source) : pinfo.GetValue(source);
					if(obj != null) {
						if(obj.GetType().IsArray && arrayIndex >= 0) {
							object[] array = (object[])(pinfo == null ? finfo.GetValue(source) : pinfo.GetValue(source));
							if(array != null && array.Length != 0 && array.Length > arrayIndex) {
								source = array[arrayIndex];
								type = source.GetType();
							}
						}
						else if(obj.GetType().IsGenericType && arrayIndex >= 0) {
							var array = (IEnumerable)(pinfo == null ? finfo.GetValue(source) : pinfo.GetValue(source));
							array.Cast<object>().ToList();
							List<object> objList = array.Cast<object>().ToList();
							if(objList != null && objList.Count >= arrayIndex) {
								source = objList[arrayIndex];
								type = source.GetType();
							}
						}
						else {
							source = obj;
							type = source.GetType();
						}
					}
				}
			}
			return true;
		}

		public static bool GetPropertyOrField(string path, object start, out PropertyInfo pinfo, out FieldInfo finfo, out object[] result) {
			if(string.IsNullOrEmpty(path)) {
				throw new System.Exception();
			}

			Type type = start.GetType();
			string[] paths = path.Split('.');
			List<string> pathsList = paths.ToList();

			object source = start;
			List<object> results = new List<object>();
			result = null;
			pinfo = null;
			finfo = null;

			for(int i = 0; i < pathsList.Count; i++) {
				string subpath = pathsList[i];
				int arrayIndex = -1;
				if(i + 2 < pathsList.Count) {
					if(pathsList[i + 1] == "Array") {
						arrayIndex = System.Convert.ToInt32(new string(pathsList[i + 2].Where(c => char.IsDigit(c)).ToArray()));
						pathsList.RemoveAt(i + 2);
						pathsList.RemoveAt(i + 1);
					}
				}
				pinfo = type.GetProperty(subpath);
				if(pinfo == null) {
					finfo = type.GetField(subpath);
					if(finfo == null)
						return false;
				}
				if(i < pathsList.Count) {
					object obj = pinfo == null ? finfo.GetValue(source) : pinfo.GetValue(source);
					if(obj != null) {
						results.Add(obj);
						if(obj.GetType().IsArray && arrayIndex >= 0) {
							object[] array = (object[])(pinfo == null ? finfo.GetValue(source) : pinfo.GetValue(source));
							if(array != null && array.Length != 0 && array.Length > arrayIndex) {
								source = array[arrayIndex];
								type = source.GetType();
								if(i + 1 < pathsList.Count) {
									results.Add(source);
								}
							}
							else {
								source = obj;
								type = source.GetType();
							}
						}
						else if(obj.GetType().IsGenericType && arrayIndex >= 0) {
							var array = (IEnumerable)(pinfo == null ? finfo.GetValue(source) : pinfo.GetValue(source));
							array.Cast<object>().ToList();
							List<object> objList = array.Cast<object>().ToList();
							if(objList != null && objList.Count > arrayIndex) {
								source = objList[arrayIndex];
								type = source.GetType();
								if(i + 1 < pathsList.Count) {
									results.Add(source);
								}
							}
							else {
								source = obj;
								type = source.GetType();
							}
						}
						else {
							source = obj;
							type = source.GetType();
						}
					}
				}
			}
			result = results.ToArray();
			return true;
		}

		#region Member
		public static bool ValidateMember(MemberInfo member, FilterAttribute filter) {
			if(!uNodePreference.GetPreference().showObsoleteItem) {
				if(member.IsDefinedAttribute(typeof(ObsoleteAttribute)) || member.IsDefinedAttribute(typeof(System.ComponentModel.EditorBrowsableAttribute))) {
					return false;
				}
			}
			if(filter != null) {
				bool valid = filter.IsValidType(ReflectionUtils.GetMemberType(member));
				if(!valid) {
					return false;
				}
				bool flag = filter.ValidTargetType != MemberData.TargetType.None;
				bool flag2 = filter.InvalidTargetType != MemberData.TargetType.None;
				if(flag || flag2) {
					switch(member.MemberType) {
						case MemberTypes.Field:
							if(flag2 && filter.InvalidTargetType.HasFlags(MemberData.TargetType.Field)) {
								return false;
							}
							if(flag && !filter.ValidTargetType.HasFlags(MemberData.TargetType.Field)) {
								return false;
							}
							break;
						case MemberTypes.Property:
							if(flag2 && filter.InvalidTargetType.HasFlags(MemberData.TargetType.Property)) {
								return false;
							}
							if(flag && !filter.ValidTargetType.HasFlags(MemberData.TargetType.Property)) {
								return false;
							}
							break;
						case MemberTypes.Method:
							if(flag2 && filter.InvalidTargetType.HasFlags(MemberData.TargetType.Method)) {
								return false;
							}
							if(flag && !filter.ValidTargetType.HasFlags(MemberData.TargetType.Method)) {
								return false;
							}
							break;
						case MemberTypes.Event:
							if(flag2 && filter.InvalidTargetType.HasFlags(MemberData.TargetType.Event)) {
								return false;
							}
							if(flag && !filter.ValidTargetType.HasFlags(MemberData.TargetType.Event)) {
								return false;
							}
							break;
						case MemberTypes.Constructor:
							if(flag2 && filter.InvalidTargetType.HasFlags(MemberData.TargetType.Constructor)) {
								return false;
							}
							if(flag && !filter.ValidTargetType.HasFlags(MemberData.TargetType.Constructor)) {
								return false;
							}
							break;
						case MemberTypes.NestedType:
							if(flag2 && filter.InvalidTargetType.HasFlags(MemberData.TargetType.Type)) {
								return false;
							}
							if(flag && !filter.ValidTargetType.HasFlags(MemberData.TargetType.Type)) {
								return false;
							}
							break;
					}
				}
				if(filter.NonPublic && !filter.Private && !ReflectionUtils.IsPublicMember(member) && !ReflectionUtils.IsProtectedMember(member)) {
					return false;
				}
				if(filter.SetMember && !ReflectionUtils.CanSetMemberValue(member)) {
					return false;
				}
			}
			switch(member.MemberType) {
				case MemberTypes.Method: {
					MethodInfo info = member as MethodInfo;
					int minMethodParam = 0;
					int maxMethodParam = 0;
					if(filter != null) {
						minMethodParam = filter.MinMethodParam;
						maxMethodParam = filter.MaxMethodParam;
					}
					if(!ReflectionUtils.IsValidMethod(info, maxMethodParam, minMethodParam, filter)) {
						return false;
					}
					if(member.Name.StartsWith("get_", StringComparison.Ordinal) ||
						member.Name.StartsWith("set_", StringComparison.Ordinal) ||
						member.Name.StartsWith("add_", StringComparison.Ordinal) ||
						member.Name.StartsWith("remove_", StringComparison.Ordinal)) {
						if(!member.Name.StartsWith("get_Item", StringComparison.Ordinal) && !member.Name.StartsWith("set_Item", StringComparison.Ordinal)) {
							return false;
						}
					}
					else if(member.Name.StartsWith("op_", StringComparison.Ordinal)) {
						switch(member.Name) {
							case "op_Addition":
							case "op_Subtraction":
							case "op_Multiply":
							case "op_Division":
								break;
							default:
								return false;
						}
					}
				}
				break;
				case MemberTypes.Property: {
					PropertyInfo info = member as PropertyInfo;
					if(info != null) {
						ParameterInfo[] pInfo = info.GetIndexParameters();
						if(pInfo != null && pInfo.Length > 0) {
							return false;
						}
					}
				}
				break;
				case MemberTypes.Custom:
				case MemberTypes.TypeInfo:
					return false;
				case MemberTypes.NestedType:
					if(!filter.Static || !filter.NestedType) {
						return false;
					}
					break;
			}
			if(!filter.Boxing) {
				return !member.DeclaringType.IsValueType;
			}
			return filter.ValidMemberType.HasFlags(member.MemberType);
		}

		public static bool ValidateNextMember(MemberInfo member, FilterAttribute filter) {
			if(!uNodePreference.GetPreference().showObsoleteItem) {
				if(member.IsDefinedAttribute(typeof(ObsoleteAttribute)) || member.IsDefinedAttribute(typeof(System.ComponentModel.EditorBrowsableAttribute))) {
					return false;
				}
			}
			bool flag = filter.ValidTargetType != MemberData.TargetType.None;
			bool flag2 = filter.InvalidTargetType != MemberData.TargetType.None;
			if(flag || flag2) {
				switch(member.MemberType) {
					case MemberTypes.Field:
						if(flag2 && filter.InvalidTargetType.HasFlags(MemberData.TargetType.Field)) {
							return false;
						}
						if(flag && !filter.ValidTargetType.HasFlags(MemberData.TargetType.Field)) {
							return false;
						}
						break;
					case MemberTypes.Property:
						if(flag2 && filter.InvalidTargetType.HasFlags(MemberData.TargetType.Property)) {
							return false;
						}
						if(flag && !filter.ValidTargetType.HasFlags(MemberData.TargetType.Property)) {
							return false;
						}
						break;
					case MemberTypes.Method:
						if(flag2 && filter.InvalidTargetType.HasFlags(MemberData.TargetType.Method)) {
							return false;
						}
						if(flag && !filter.ValidTargetType.HasFlags(MemberData.TargetType.Method)) {
							return false;
						}
						break;
					case MemberTypes.NestedType:
						if(flag2 && filter.InvalidTargetType.HasFlags(MemberData.TargetType.Type)) {
							return false;
						}
						if(flag && !filter.ValidTargetType.HasFlags(MemberData.TargetType.Type)) {
							return false;
						}
						break;
					default:
						return false;
				}
			}
			if(filter.NonPublic && !filter.Private && !ReflectionUtils.IsPublicMember(member) && !ReflectionUtils.IsProtectedMember(member)) {
				return false;
			}
			switch(member.MemberType) {
				case MemberTypes.Method: {
					MethodInfo info = member as MethodInfo;
					int minMethodParam = 0;
					int maxMethodParam = 0;
					if(filter != null) {
						minMethodParam = filter.MinMethodParam;
						maxMethodParam = filter.MaxMethodParam;
					}
					if(!ReflectionUtils.IsValidMethod(info, maxMethodParam, minMethodParam, filter)) {
						return false;
					}
					if(((MethodInfo)member).ReturnType == typeof(void)) {
						return false;
					}
					if((member.Name.StartsWith("get_", StringComparison.Ordinal) || member.Name.StartsWith("set_", StringComparison.Ordinal)) &&
						info.GetParameters().Length == 0 || member.Name.StartsWith("op_", StringComparison.Ordinal)) {
						if(!member.Name.StartsWith("get_Item", StringComparison.Ordinal) && !member.Name.StartsWith("set_Item", StringComparison.Ordinal)) {
							return false;
						}
					}
				}
				break;
				case MemberTypes.Property: {
					PropertyInfo info = member as PropertyInfo;
					if(info != null) {
						ParameterInfo[] pInfo = info.GetIndexParameters();
						if(pInfo != null && pInfo.Length > 0) {
							return false;
						}
					}
				}
				break;
				case MemberTypes.NestedType:
				case MemberTypes.TypeInfo:
					if((member as Type).IsEnum) {
						return false;
					}
					break;
				case MemberTypes.Custom:
				case MemberTypes.Constructor:
				case MemberTypes.Event:
					return false;
			}
			if(!filter.Boxing || filter.SetMember) {
				return !member.DeclaringType.IsValueType;
			}
			return filter.ValidNextMemberTypes.HasFlags(member.MemberType);
		}

		public static List<ReflectionItem> AddAssemblyItems(Assembly assembly, FilterAttribute filter, Func<Type, bool> typeValidation = null) {
			List<ReflectionItem> Items = new List<ReflectionItem>();
			Type[] types = GetAssemblyTypes(assembly);
			bool showObsolete = uNodePreference.GetPreference().showObsoleteItem;
			var ignoredTypes = uNodePreference.GetIgnoredTypes();
			if(filter.Types != null && filter.Types.Count == 1 && filter.Types[0].IsGenericType && filter.Types[0].IsInterface) {
				var genericArgument = filter.Types[0].GetGenericArguments();
				List<Type> typesList = new List<Type>();
				foreach(var type in types) {
					if(type.IsGenericTypeDefinition) {
						if(type.GetGenericArguments().Length == genericArgument.Length) {
							try {
								typesList.Add(ReflectionUtils.MakeGenericType(type, genericArgument));
							}
							catch { }
						}
					}
					typesList.Add(type);
				}
				foreach(Type type in typesList) {
					if(typeValidation != null && !typeValidation(type)) {
						continue;
					}
					if(!type.IsVisible ||
						!showObsolete && (type.IsDefinedAttribute(typeof(ObsoleteAttribute)) || type.IsDefinedAttribute(typeof(System.ComponentModel.EditorBrowsableAttribute))) ||
						!filter.DisplayGenericType && type.IsGenericType) {
						continue;
					}
					Items.Add(new ReflectionItem() {
						memberInfo = type,
						hasNextItems = !type.IsEnum,
						canSelectItems =
							filter.CanSelectType && filter.IsValidType(type) ||
							filter.IsValidTarget(MemberData.TargetType.Values) && filter.IsValidTypeForValueConstant(type),
						memberType = type,
						//childItems = GetChildItems(type, filter, subMemberValidation) 
					});
				}
			}
			else {
				foreach(Type type in types) {
					if(typeValidation != null && !typeValidation(type)) {
						continue;
					}
					if(!type.IsVisible || !showObsolete && type.IsDefinedAttribute(typeof(ObsoleteAttribute)) || !filter.DisplayGenericType && type.IsGenericType) {
						continue;
					}
					Items.Add(new ReflectionItem() {
						memberInfo = type,
						hasNextItems = !type.IsEnum,
						canSelectItems =
							filter.CanSelectType && filter.IsValidType(type) ||
							filter.IsValidTarget(MemberData.TargetType.Values) && filter.IsValidTypeForValueConstant(type) ||
							filter.Types?.Count == 1 && filter.Types[0] == typeof(Type) && !(type is RuntimeType),
						memberType = type,
						//childItems = GetChildItems(type, filter, subMemberValidation) 
					});
				}
			}
			return Items;
		}

		public static List<ReflectionItem> AddGeneralReflectionItems(Type memberType, FilterAttribute filter, Func<ReflectionItem, bool> validation = null) {
			if(memberType != null) {
				return GetReflectionItems(memberType, filter.validBindingFlags, filter, validation);
			}
			return null;
		}

		public static List<ReflectionItem> AddGeneralReflectionItems(Type memberType, IEnumerable<MemberInfo> members, FilterAttribute filter, Func<ReflectionItem, bool> validation = null) {
			return GetReflectionItems(memberType, members, filter.validBindingFlags, filter, validation);
		}

		public static ReflectionItem GetReflectionItems(MemberInfo info,
			FilterAttribute filter = null,
			Func<ReflectionItem, bool> validation = null,
			Func<MemberInfo, bool> memberValidation = null) {
			if(memberValidation != null && !memberValidation(info))
				return null;
			if(filter == null)
				filter = FilterAttribute.Default;
			if(info is Type) {
				Type type = info as Type;
				return new ReflectionItem() {
					memberInfo = type,
					hasNextItems = !type.IsEnum,
					canSelectItems =
						filter.CanSelectType && filter.IsValidType(type) ||
						filter.IsValidTarget(MemberData.TargetType.Values) && filter.IsValidTypeForValueConstant(type) ||
						filter.Types?.Count == 1 && filter.Types[0] == typeof(Type) && !(type is RuntimeType),
					memberType = type,
					//childItems = GetChildItems(type, filter, subMemberValidation) 
				};
			}
			if(info.DeclaringType.IsGenericTypeDefinition)
				return null;
			bool canSelect = filter.ValidMemberType.HasFlags(info.MemberType);
			if(canSelect) {
				canSelect = ValidateMember(info, filter);
				//if(!canSelect && info.MemberType == MemberTypes.Method && filter.Types != null && filter.Types.Count == 1) {
				//	MethodInfo method = info as MethodInfo;
				//	var genericType = method.GetGenericArguments();
				//	if(method.IsGenericMethodDefinition && genericType.Length == 1) {
				//		try {
				//			info = method.MakeGenericMethod(filter.Types[0]);
				//			canSelect = ValidateMember(info, filter, bindingFlags);
				//		} catch { }
				//	}
				//}
			}
			if(canSelect && filter.ValidMemberType.HasFlags(info.MemberType)) {
				bool flag = filter.SetMember ? ReflectionUtils.CanSetMemberValue(info) : ReflectionUtils.CanGetMember(info, filter);
				if(flag) {
					bool hasNextItem = ValidateNextMember(info, filter);
					if(info.MemberType == MemberTypes.Field ||
						info.MemberType == MemberTypes.Property ||
						info.MemberType == MemberTypes.Event ||
						info.MemberType == MemberTypes.NestedType) {
						ReflectionItem item = new ReflectionItem() {
							hasNextItems = hasNextItem,
							memberInfo = info,
							canSelectItems = true,
						};
						if(validation != null && !validation(item)) {
							return null;
						}
						return item;
					}
					else if(info.MemberType == MemberTypes.Method) {
						MethodInfo method = info as MethodInfo;
						if(ReflectionUtils.IsValidMethod(method, filter.MaxMethodParam, filter.MinMethodParam, filter)) {
							ReflectionItem item = new ReflectionItem() {
								hasNextItems = hasNextItem,
								memberInfo = info,
								canSelectItems = true,
							};
							if(validation != null && !validation(item)) {
								return null;
							}
							return item;
						}
					}
					else if(info.MemberType == MemberTypes.Constructor) {
						ConstructorInfo ctor = info as ConstructorInfo;
						if(ReflectionUtils.IsValidConstructor(ctor, filter.MaxMethodParam, filter.MinMethodParam)) {
							ReflectionItem item = new ReflectionItem() {
								hasNextItems = hasNextItem,
								memberInfo = info,
								canSelectItems = true,
							};
							if(validation != null && !validation(item)) {
								return null;
							}
							return item;
						}
					}
				}
				else if(info.MemberType != MemberTypes.Constructor) {
					bool canGet = ReflectionUtils.CanGetMember(info, filter);
					if(canGet) {
						ReflectionItem item = new ReflectionItem() {
							hasNextItems = true,
							memberInfo = info,
						};
						if(validation != null && !validation(item)) {
							return null;
						}
						return item;
					}
				}
			}
			else if(ValidateNextMember(info, filter)) {
				bool flag = ReflectionUtils.CanGetMember(info, filter);
				if(flag) {
					ReflectionItem item = new ReflectionItem() {
						hasNextItems = true,
						memberInfo = info,
					};
					if(validation != null && !validation(item)) {
						return null;
					}
					return item;
				}
			}
			return null;
		}

		public static List<ReflectionItem> GetReflectionItems(Type type,
			BindingFlags bindingFlags,
			FilterAttribute filter = null,
			Func<ReflectionItem, bool> validation = null,
			Func<MemberInfo, bool> memberValidation = null) {
			if(filter == null) {
				filter = new FilterAttribute();
			}
			IEnumerable<MemberInfo> members;
			if(type.IsInterface) {
				members = ReflectionUtils.GetMembers(type, bindingFlags).Distinct();
			}
			else {
				members = type.GetMembers(bindingFlags);
			}
			List<ReflectionItem> Items = new List<ReflectionItem>();
			if(filter.Static && !filter.SetMember && filter.ValidMemberType.HasFlags(MemberTypes.Constructor) && !type.IsCastableTo(typeof(Delegate))) {
				BindingFlags flag = BindingFlags.Public | BindingFlags.Instance;
				if(type.IsValueType && type.IsPrimitive == false && type != typeof(void)) {
					//flag |= BindingFlags.Static | BindingFlags.NonPublic;
					var item = GetReflectionItems(ReflectionUtils.GetDefaultConstructor(type), filter, validation, memberValidation);
					if(item != null) {
						Items.Add(item);
					}
				}
				ConstructorInfo[] ctor = type.GetConstructors(flag);
				for(int i = ctor.Length - 1; i >= 0; i--) {
					ReflectionItem item = GetReflectionItems(ctor[i], filter, validation, memberValidation);
					if(item != null) {
						Items.Add(item);
					}
				}
			}
			foreach(var m in members) {
				ReflectionItem item = GetReflectionItems(m, filter, validation, memberValidation);
				if(item != null && (item.memberInfo == null || item.memberInfo.MemberType != MemberTypes.Constructor)) {
					Items.Add(item);
				}
			}
			return Items;
		}

		public static List<ReflectionItem> GetReflectionItems(Type type, IEnumerable<MemberInfo> members, BindingFlags bindingFlags,
			FilterAttribute filter = null,
			Func<ReflectionItem, bool> validation = null,
			Func<MemberInfo, bool> memberValidation = null) {
			if(filter == null) {
				filter = new FilterAttribute();
			}
			List<ReflectionItem> Items = new List<ReflectionItem>();
			foreach(var member in members) {
				if(ReflectionUtils.IsValidMember(member, bindingFlags) == false) continue;
				ReflectionItem item = GetReflectionItems(member, filter, validation, memberValidation);
				if(item != null && (item.memberInfo == null || item.memberInfo.MemberType != MemberTypes.Constructor)) {
					Items.Add(item);
				}
			}
			return Items;
		}

		#region Pretty Names
		public static string GetMemberName(MemberInfo member) {
			switch(member.MemberType) {
				case MemberTypes.Constructor:
					return member.DeclaringType.PrettyName();
				case MemberTypes.TypeInfo:
				case MemberTypes.NestedType:
					return (member as Type).PrettyName();
			}
			return member.Name;
		}

		public static string GetPrettyMemberName(MemberInfo member) {
			switch(member.MemberType) {
				case MemberTypes.Method:
					return EditorReflectionUtility.GetPrettyMethodName(member as MethodInfo, false);
				case MemberTypes.Constructor:
					return EditorReflectionUtility.GetPrettyConstructorName(member as ConstructorInfo);
				case MemberTypes.TypeInfo:
				case MemberTypes.NestedType:
					return (member as Type).PrettyName();
			}
			return member.Name;
		}

		public static string GetRichMemberName(MemberInfo member) {
			Type type = member as Type;
			if(type != null) {
				if(type.IsEnum) {
					return uNodeUtility.WrapTextWithColor(type.PrettyName(), uNodePreference.GetPreference().itemEnumColor, false);
				}
				else if(type.IsInterface) {
					return uNodeUtility.WrapTextWithColor(type.PrettyName(), uNodePreference.GetPreference().itemInterfaceColor, false);
				}
				return uNodeUtility.WrapTextWithColor(type.PrettyName(), uNodePreference.GetPreference().itemTypeColor, false);
			}
			switch(member.MemberType) {
				case MemberTypes.Method:
					return GetRichMethodName(member as MethodInfo, false);
				case MemberTypes.Constructor:
					return GetRichConstructorNames(member as ConstructorInfo);
			}
			return member.Name;
		}

		public static string GetRichConstructorNames(ConstructorInfo ctor) {
			ParameterInfo[] info = ctor.GetParameters();
			string mConstructur = "(";
			for(int i = 0; i < info.Length; i++) {
				var type = info[i].ParameterType;
				if(type.IsEnum) {
					mConstructur += uNodeUtility.WrapTextWithColor(type.PrettyName(false, info[i]).Split('.').Last(), uNodePreference.GetPreference().itemEnumColor, false);
				}
				else if(type.IsInterface) {
					mConstructur += uNodeUtility.WrapTextWithColor(type.PrettyName(false, info[i]).Split('.').Last(), uNodePreference.GetPreference().itemInterfaceColor, false);
				}
				else {
					mConstructur += uNodeUtility.WrapTextWithColor(type.PrettyName(false, info[i]).Split('.').Last(), uNodePreference.GetPreference().itemTypeColor, false);
				}
				mConstructur += " " + info[i].Name;
				if(i + 1 < info.Length) {
					mConstructur += ", ";
				}
			}
			mConstructur += ")";
			return uNodeUtility.WrapTextWithColor("new ", uNodePreference.GetPreference().itemKeywordColor, false) + GetRichMemberName(ctor.DeclaringType) + mConstructur;
		}

		public static string GetRichMethodName(MethodInfo method, bool includeReturnType = true) {
			ParameterInfo[] info = method.GetParameters();
			string mConstructur = null;
			if(method.IsGenericMethod) {
				foreach(Type arg in method.GetGenericArguments()) {
					if(string.IsNullOrEmpty(mConstructur)) {
						mConstructur += "<" + arg.ToString();
						continue;
					}
					mConstructur += "," + arg.ToString();
				}
				mConstructur += ">";
			}
			mConstructur += "(";
			for(int i = 0; i < info.Length; i++) {
				var type = info[i].ParameterType;
				if(type.IsEnum) {
					mConstructur += uNodeUtility.WrapTextWithColor(type.PrettyName(false, info[i]).Split('.').Last(), uNodePreference.GetPreference().itemEnumColor, false);
				}
				else if(type.IsInterface) {
					mConstructur += uNodeUtility.WrapTextWithColor(type.PrettyName(false, info[i]).Split('.').Last(), uNodePreference.GetPreference().itemInterfaceColor, false);
				}
				else {
					mConstructur += uNodeUtility.WrapTextWithColor(type.PrettyName(false, info[i]).Split('.').Last(), uNodePreference.GetPreference().itemTypeColor, false);
				}
				mConstructur += " " + info[i].Name;
				if(i + 1 < info.Length) {
					mConstructur += ", ";
				}
			}
			mConstructur += ")";
			//string name = method.Name;
			//switch(name) {
			//	case "op_Addition":
			//		name = "Add";
			//		break;
			//	case "op_Subtraction":
			//		name = "Subtract";
			//		break;
			//	case "op_Multiply":
			//		name = "Multiply";
			//		break;
			//	case "op_Division":
			//		name = "Divide";
			//		break;
			//}
			if(includeReturnType) {
				return GetRichMemberName(method.ReturnType) + " " + method.Name + mConstructur;
			}
			else {
				return method.Name + mConstructur;
			}
		}

		public static string GetPrettyMethodName(MethodBase method) {
			if(method is MethodInfo) {
				return GetPrettyMethodName(method as MethodInfo, false);
			}
			else if(method is ConstructorInfo) {
				return GetConstructorPrettyName(method as ConstructorInfo);
			}
			else {
				throw new Exception();
			}
		}

		public static string GetPrettyExtensionMethodName(MethodInfo method, bool includeReturnType = false) {
			ParameterInfo[] info = method.GetParameters();
			string mConstructur = null;
			if(method.IsGenericMethodDefinition) {
				foreach(Type arg in method.GetGenericArguments()) {
					if(string.IsNullOrEmpty(mConstructur)) {
						mConstructur += "<" + arg.PrettyName();
						continue;
					}
					mConstructur += "," + arg.PrettyName();
				}
				mConstructur += ">";
			}
			mConstructur += "(";
			for(int i = 1; i < info.Length; i++) {
				mConstructur += info[i].ParameterType.PrettyName(false, info[i]).Split('.').Last() + " " + info[i].Name;
				if(i + 1 < info.Length) {
					mConstructur += ", ";
				}
			}
			mConstructur += ")";
			if(includeReturnType) {
				return method.ReturnType.PrettyName() + " " + method.Name + mConstructur;
			}
			else {
				return method.Name + mConstructur;
			}
		}

		public static string GetPrettyMethodName(MethodInfo method, bool includeReturnType = true) {
			ParameterInfo[] info = method.GetParameters();
			string mConstructur = null;
			if(method.IsGenericMethod) {
				foreach(Type arg in method.GetGenericArguments()) {
					if(string.IsNullOrEmpty(mConstructur)) {
						mConstructur += "<" + arg.PrettyName();
						continue;
					}
					mConstructur += "," + arg.PrettyName();
				}
				mConstructur += ">";
			}
			mConstructur += "(";
			for(int i = 0; i < info.Length; i++) {
				mConstructur += info[i].ParameterType.PrettyName(false, info[i]).Split('.').Last() + " " + info[i].Name;
				if(i + 1 < info.Length) {
					mConstructur += ", ";
				}
			}
			mConstructur += ")";
			//string name = method.Name;
			//switch(name) {
			//	case "op_Addition":
			//		name = "Add";
			//		break;
			//	case "op_Subtraction":
			//		name = "Subtract";
			//		break;
			//	case "op_Multiply":
			//		name = "Multiply";
			//		break;
			//	case "op_Division":
			//		name = "Divide";
			//		break;
			//}
			if(includeReturnType) {
				return method.ReturnType.PrettyName() + " " + method.Name + mConstructur;
			}
			else {
				return method.Name + mConstructur;
			}
		}

		public static string GetPrettyFunctionName(Function function, bool includeReturnType = true) {
			var info = function.parameters;
			string mConstructur = null;
			if(function.genericParameters.Length > 0) {
				foreach(var arg in function.genericParameters) {
					if(string.IsNullOrEmpty(mConstructur)) {
						mConstructur += "<" + arg.name;
						continue;
					}
					mConstructur += "," + arg.name;
				}
				mConstructur += ">";
			}
			mConstructur += "(";
			for(int i = 0; i < info.Count; i++) {
				mConstructur += info[i].Type.PrettyName(false, info[i].refKind).Split('.').Last() + " " + info[i].name;
				if(i + 1 < info.Count) {
					mConstructur += ", ";
				}
			}
			mConstructur += ")";
			if(includeReturnType) {
				return function.ReturnType().PrettyName() + " " + function.name + mConstructur;
			}
			else {
				return function.name + mConstructur;
			}
		}

		public static string GetPrettyConstructorName(ConstructorInfo ctor) {
			ParameterInfo[] info = ctor.GetParameters();
			string mConstructur = "(";
			for(int i = 0; i < info.Length; i++) {
				mConstructur += info[i].ParameterType.PrettyName(false, info[i]).Split('.').Last() + " " + info[i].Name;
				if(i + 1 < info.Length) {
					mConstructur += ", ";
				}
			}
			mConstructur += ")";
			return "new " + ctor.DeclaringType.PrettyName() + mConstructur;
		}

		private static string GetConstructorPrettyName(ConstructorInfo ctor) {
			ParameterInfo[] info = ctor.GetParameters();
			string mConstructur = "(";
			for(int i = 0; i < info.Length; i++) {
				mConstructur += info[i].Name;
				if(i + 1 < info.Length) {
					mConstructur += ", ";
				}
			}
			mConstructur += ")";
			return ctor.DeclaringType.PrettyName() + mConstructur;
		}
		#endregion

		public static List<MemberInfo> GetOverrideMembers(Type type) {
			var result = new List<MemberInfo>();
			result.AddRange(type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Where(info => {
				var method = info.GetGetMethod() ?? info.GetSetMethod();
				if(method != null) {
					if(!method.IsAbstract && !method.IsVirtual)
						return false;
					if(method.IsStatic)
						return false;
					if(info.IsSpecialName)
						return false;
					if(method.IsPrivate)
						return false;
					if(method.IsConstructor)
						return false;
					if(method.ContainsGenericParameters)
						return false;
					if(!method.IsPublic && !method.IsFamily)
						return false;
					if(method.IsFamilyAndAssembly)
						return false;
					if(info.IsDefinedAttribute(typeof(ObsoleteAttribute)))
						return false;
					if(info.IsDefinedAttribute(typeof(System.Runtime.ConstrainedExecution.ReliabilityContractAttribute))) {
						return false;
					}
				}
				return true;
			}));
			result.AddRange(type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Where(delegate (MethodInfo info) {
				if(!info.IsAbstract && !info.IsVirtual)
					return false;
				if(info.IsStatic)
					return false;
				if(info.IsSpecialName)
					return false;
				if(info.IsPrivate)
					return false;
				if(info.IsConstructor)
					return false;
				if(info.Name.StartsWith("get_", StringComparison.Ordinal))
					return false;
				if(info.Name.StartsWith("set_", StringComparison.Ordinal))
					return false;
				if(info.ContainsGenericParameters)
					return false;
				if(!info.IsPublic && !info.IsFamily)
					return false;
				if(info.IsFamilyAndAssembly)
					return false;
				if(info.IsDefinedAttribute(typeof(ObsoleteAttribute)))
					return false;
				if(info.IsDefinedAttribute(typeof(System.Runtime.ConstrainedExecution.ReliabilityContractAttribute))) {
					return false;
				}
				return true;
			}));
			return result;
		}
		#endregion

		public static bool AnalizeSerializedObject(object obj, Func<object, bool> validation, Action<object> doAction = null, HashSet<object> analizedHash = null) {
			if(object.ReferenceEquals(obj, null) || validation == null)
				return false;
			bool freeHash = false;
			try {
				if(analizedHash == null) {
					analizedHash = StaticHashPool<object>.Allocate();
					StaticHashPool<object>.Free(analizedHash);
					freeHash = true;
				}
				if(analizedHash.Contains(obj)) {
					return false;
				}
				else {
					analizedHash.Add(obj);
				}
				if(!(obj is UnityEngine.Object) && validation(obj)) {
					if(doAction != null)
						doAction(obj);
					if(obj is MemberData) {
						var mInstane = (obj as MemberData).instance;
						if(mInstane != null && !(mInstane is UnityEngine.Object)) {
							if(AnalizeSerializedObject(mInstane, validation, doAction, analizedHash)) {
								//This make sure to serialize the data.
								(obj as MemberData).instance = mInstane;
							}
						}
					}
					return true;
				}
				if(obj is MemberData) {
					MemberData mData = obj as MemberData;
					if(mData != null && mData.instance != null && !(mData.instance is UnityEngine.Object)) {
						bool flag = AnalizeSerializedObject(mData.instance, validation, doAction, analizedHash);
						if(flag) {
							//This make sure to serialize the data.
							mData.instance = mData.instance;
						}
						flag |= AnalizeSerializedObject(mData.StartSerializedType, validation, doAction, analizedHash);
						flag |= AnalizeSerializedObject(mData.TargetSerializedType, validation, doAction, analizedHash);
						flag |= AnalizeSerializedObject(mData.Items, validation, doAction, analizedHash);
						if(mData.serializedInstance != null) {
							flag |= AnalizeSerializedObject(mData.serializedInstance.serializedType, validation, doAction, analizedHash);
						}
						if(flag) {
							mData.ResetCache();
						}
						return flag;
					}
					return false;
				}
				bool changed = false;
				if(obj is IList) {
					IList list = obj as IList;
					for(int i = 0; i < list.Count; i++) {
						object element = list[i];
						if(element == null)
							continue;
						if(element is UnityEngine.Object) {
							if(validation(element)) {
								if(doAction != null)
									doAction(element);
								changed = true;
							}
							continue;
						}
						changed = AnalizeSerializedObject(element, validation, doAction, analizedHash) || changed;
					}
					return changed;
				}
				FieldInfo[] fieldInfo = GetFields(obj.GetType(), BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.FlattenHierarchy);
				foreach(FieldInfo field in fieldInfo) {
					Type fieldType = field.FieldType;
					if(!fieldType.IsClass || !fieldType.IsSerializable)
						continue;
					if(!field.IsPublic && !field.IsDefinedAttribute<SerializeField>() && !field.IsDefinedAttribute<SerializeReference>())
						continue;
					object value = field.GetValueOptimized(obj);
					if(object.ReferenceEquals(value, null))
						continue;
					if(value is UnityEngine.Object) {
						if(validation(value)) {
							if(doAction != null)
								doAction(value);
							changed = true;
						}
						continue;
					}
					changed = AnalizeSerializedObject(value, validation, doAction, analizedHash) || changed;
				}
				return changed;
			}
			finally {
				if(freeHash) {
					StaticHashPool<object>.Free(analizedHash);
				}
			}
		}

		public class ReflectionItem {
			public object instance;
			public MemberInfo memberInfo;

			private bool? m_isStatic;
			public bool isStatic {
				get {
					if(m_isStatic == null) {
						m_isStatic = memberInfo != null && ReflectionUtils.GetMemberIsStatic(memberInfo);
					}
					return m_isStatic == true;
				}
			}

			public bool hasNextItems;
			public bool canSelectItems;

			private Type _memberType;
			public Type memberType {
				get {
					if(_memberType == null && memberInfo != null) {
						_memberType = ReflectionUtils.GetMemberType(memberInfo);
					}
					return _memberType;
				}
				set {
					_memberType = value;
				}
			}

			public MemberData.TargetType targetType {
				get {
					if(memberInfo != null) {
						switch(memberInfo.MemberType) {
							case MemberTypes.Constructor:
								return MemberData.TargetType.Constructor;
							case MemberTypes.Event:
								return MemberData.TargetType.Event;
							case MemberTypes.Field:
								return MemberData.TargetType.Field;
							case MemberTypes.Method:
								return MemberData.TargetType.Method;
							case MemberTypes.NestedType:
							case MemberTypes.TypeInfo:
								return MemberData.TargetType.Type;
							case MemberTypes.Property:
								return MemberData.TargetType.Property;
						}
					}
					else if(instance is MemberData mData) {
						return mData.targetType;
					}
					throw null;
				}
			}

			private string _name;
			public string name {
				get {
					if(_name == null) {
						if(memberInfo != null) {
							_name = memberInfo.Name;
						}
						else {
							_name = displayName;
						}
					}
					return _name;
				}
			}

			private string _displayName;
			public string displayName {
				get {
					if(_displayName == null) {
						if(memberInfo != null) {
							switch(memberInfo.MemberType) {
								case MemberTypes.Constructor:
									_displayName = GetPrettyConstructorName(memberInfo as ConstructorInfo);
									break;
								case MemberTypes.Method:
									_displayName = GetPrettyMethodName(memberInfo as MethodInfo, false);
									break;
								case MemberTypes.NestedType:
								case MemberTypes.TypeInfo:
									_displayName = (memberInfo as Type).PrettyName();
									break;
								default:
									_displayName = memberInfo.Name;
									break;
							}
						}
						else if(instance is MemberData mData) {
							switch(mData.targetType) {
								case MemberData.TargetType.Type:
									if(memberType != null) {
										_displayName = memberType.PrettyName();
									}
									else {
										_displayName = mData.startType.PrettyName();
									}
									break;
								case MemberData.TargetType.Self:
									_displayName = "this";
									break;
								default:
									_displayName = mData.startName;
									break;
							}
						}
						else if(memberType != null) {
							_displayName = memberType.PrettyName();
						}
					}
					return _displayName;
				}
			}

			public ReflectionItem() { }
		}

		public static class GenericResolver {
			public static MethodInfo Resolve(MethodInfo method, Type outputType, Type[] inputTypes) {
				if(!method.IsGenericMethodDefinition)
					return method;

				var ctx = new GenericContext();

				// 1. Infer from OUTPUT
				if(outputType != null) {
					if(!TypeMatcher.Match(method.ReturnType, outputType, ctx))
						return null;
				}

				if(inputTypes != null) {
					// 2. Infer from INPUTS
					var parameters = method.GetParameters();

					for(int i = 0; i < parameters.Length && i < inputTypes.Length; i++) {
						var pType = parameters[i].ParameterType;
						var aType = inputTypes[i];

						if(aType == null)
							continue;

						if(!TypeMatcher.Match(pType, aType, ctx))
							return null;
					}
				}

				// 3. Build generic arguments (PARTIAL SUPPORT)
				var genericParams = method.GetGenericArguments();
				var finalTypes = new Type[genericParams.Length];

				for(int i = 0; i < genericParams.Length; i++) {
					var resolved = ctx.Get(genericParams[i].Name);

					if(resolved == null) {
						// Partial inference allowed → fallback
						resolved = typeof(object);
					}

					finalTypes[i] = resolved;
				}

				// 4. Validate constraints
				if(!ConstraintValidator.Validate(method, ctx))
					return null;

				// 5. Create method
				try {
					return method.MakeGenericMethod(finalTypes);
				}
				catch {
					return null;
				}
			}

			static class ConstraintValidator {
				public static bool Validate(MethodInfo method, GenericContext ctx) {
					var genericParams = method.GetGenericArguments();

					foreach(var gp in genericParams) {
						var actual = ctx.Get(gp.Name);
						if(actual == null)
							continue; // allow partial

						actual = TypeUtils.UnwrapNullable(actual);

						var attrs = gp.GenericParameterAttributes;

						if(attrs.HasFlag(GenericParameterAttributes.ReferenceTypeConstraint) && actual.IsValueType)
							return false;

						if(attrs.HasFlag(GenericParameterAttributes.NotNullableValueTypeConstraint) && !actual.IsValueType)
							return false;

						foreach(var constraint in gp.GetGenericParameterConstraints()) {
							Type resolvedConstraint = constraint;

							if(constraint.IsGenericParameter) {
								resolvedConstraint = ctx.Get(constraint.Name);
								if(resolvedConstraint == null)
									continue;
							}

							if(!resolvedConstraint.IsAssignableFrom(actual))
								return false;
						}
					}

					return true;
				}
			}

			class GenericContext {
				private readonly Dictionary<string, Type> map = new();

				public bool TrySet(string name, Type type) {
					if(type == null)
						return true;

					if(map.TryGetValue(name, out var existing)) {
						var merged = TypeUtils.FindCommonType(existing, type);
						if(merged == null)
							return false;

						map[name] = merged;
						return true;
					}

					map[name] = type;
					return true;
				}

				public Type Get(string name) {
					map.TryGetValue(name, out var t);
					return t;
				}

				public bool Has(string name) => map.ContainsKey(name);

				public Dictionary<string, Type> GetAll() => map;
			}

			static class TypeMatcher {
				public static bool Match(Type pattern, Type actual, GenericContext ctx) {
					if(pattern == null || actual == null)
						return false;

					pattern = TypeUtils.UnwrapNullable(pattern);
					actual = TypeUtils.UnwrapNullable(actual);

					// Generic parameter (T)
					if(pattern.IsGenericParameter) {
						return ctx.TrySet(pattern.Name, actual);
					}

					// Array
					if(pattern.IsArray && actual.IsArray) {
						return Match(pattern.GetElementType(), actual.GetElementType(), ctx);
					}

					// Try direct generic match
					if(pattern.IsGenericType) {
						foreach(var candidate in TypeUtils.GetAllTypes(actual)) {
							if(!candidate.IsGenericType)
								continue;

							if(candidate.GetGenericTypeDefinition() != pattern.GetGenericTypeDefinition())
								continue;

							var pArgs = pattern.GetGenericArguments();
							var aArgs = candidate.GetGenericArguments();

							for(int i = 0; i < pArgs.Length; i++) {
								if(!Match(pArgs[i], aArgs[i], ctx))
									return false;
							}

							return true;
						}
					}

					// Fallback assignable
					return pattern.IsAssignableFrom(actual);
				}
			}

			static class TypeUtils {
				public static Type FindCommonType(Type a, Type b) {
					if(a == b) return a;

					if(a.IsAssignableFrom(b)) return a;
					if(b.IsAssignableFrom(a)) return b;

					// Walk base types
					var current = a;
					while(current != null) {
						if(current.IsAssignableFrom(b))
							return current;

						current = current.BaseType;
					}

					return typeof(object); // fallback
				}

				public static IEnumerable<Type> GetAllTypes(Type type) {
					if(type == null) yield break;

					yield return type;

					foreach(var i in type.GetInterfaces())
						yield return i;

					var current = type.BaseType;
					while(current != null) {
						yield return current;
						current = current.BaseType;
					}
				}

				public static Type UnwrapNullable(Type t) {
					return Nullable.GetUnderlyingType(t) ?? t;
				}
			}
		}
	}
}