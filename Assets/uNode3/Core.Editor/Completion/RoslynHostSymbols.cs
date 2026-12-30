using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using MaxyGames.UNode;

namespace MaxyGames.UNode.Editors {
	/// <summary>
	/// Describes uNode graph symbols for the synthetic Roslyn host document and maps them back to CompletionInfo.
	/// </summary>
	public sealed class RoslynHostSymbols {
		public const string ReceiverFieldName = "__uNodeReceiver";
		public Type hostBaseType = typeof(object);
		public List<string> memberDeclarations = new List<string>();
		public List<string> parameterDeclarations = new List<string>();
		public List<string> localDeclarations = new List<string>();
		public List<CompletionInfo> uNodeCompletions = new List<CompletionInfo>();

		private readonly Dictionary<string, CompletionInfo> fieldMap = new Dictionary<string, CompletionInfo>();
		private readonly Dictionary<string, CompletionInfo> propertyMap = new Dictionary<string, CompletionInfo>();
		private readonly Dictionary<string, CompletionInfo> functionMap = new Dictionary<string, CompletionInfo>();
		private readonly Dictionary<string, CompletionInfo> localMap = new Dictionary<string, CompletionInfo>();
		private readonly Dictionary<string, CompletionInfo> parameterMap = new Dictionary<string, CompletionInfo>();
		private readonly HashSet<string> memberNames = new HashSet<string>();
		private readonly HashSet<string> localNames = new HashSet<string>();
		private readonly HashSet<string> parameterNames = new HashSet<string>();
		public List<string> typeParameterDeclarations = new List<string>();
		public List<string> typeParameterConstraints = new List<string>();
		private readonly HashSet<string> typeParameterNames = new HashSet<string>();

		/// <summary>
		/// Renders a <see cref="Type"/> as a global-qualified C# type name for synthetic host declarations.
		/// </summary>
		public static string GetTypeName(Type type) {
			if(type == null) {
				return "global::System.Object";
			}
			if(type.IsByRef) {
				type = type.GetElementType();
			}
			if(type == typeof(void)) {
				return "void";
			}
			if(type.IsArray) {
				var elementType = type.GetElementType();
				int rank = type.GetArrayRank();
				if(rank == 1 && type == elementType.MakeArrayType()) {
					return GetTypeName(elementType) + "[]";
				}
				return GetTypeName(elementType) + "[" + new string(',', rank - 1) + "]";
			}
			if(type.IsConstructedGenericType && !type.IsGenericTypeDefinition) {
				var builder = new StringBuilder();
				builder.Append(GetTypeName(type.GetGenericTypeDefinition()));
				builder.Append('<');
				var arguments = type.GetGenericArguments();
				for(int i = 0; i < arguments.Length; i++) {
					if(i > 0) {
						builder.Append(", ");
					}
					builder.Append(GetTypeName(arguments[i]));
				}
				builder.Append('>');
				return builder.ToString();
			}
			if(type.IsGenericParameter) {
				string parameterName = EscapeIdentifier(type.Name);
				return parameterName ?? "global::System.Object";
			}
			if(string.IsNullOrEmpty(type.Name) || type.Name.IndexOf('`') >= 0 || !IsValidIdentifier(type.Name)) {
				return "global::System.Object";
			}
			if(type.IsNested && type.DeclaringType != null) {
				return GetTypeName(type.DeclaringType) + "." + type.Name;
			}
			if(string.IsNullOrEmpty(type.Namespace)) {
				return "global::" + type.Name;
			}
			return "global::" + type.Namespace + "." + type.Name;
		}

		private void CollectGenericParameters(Type type) {
			if(type == null) {
				return;
			}
			try {
				if(type.IsByRef) {
					CollectGenericParameters(type.GetElementType());
					return;
				}
				if(type.IsArray) {
					CollectGenericParameters(type.GetElementType());
					return;
				}
				if(type.IsGenericParameter) {
					RegisterGenericParameter(type);
					return;
				}
				if(type.IsConstructedGenericType) {
					foreach(var argument in type.GetGenericArguments()) {
						CollectGenericParameters(argument);
					}
				}
				if(type.IsNested && type.DeclaringType != null) {
					CollectGenericParameters(type.DeclaringType);
				}
			} catch { }
		}

		private void RegisterGenericParameter(Type type) {
			if(type == null || !IsValidIdentifier(type.Name)) {
				return;
			}
			string parameterName = EscapeIdentifier(type.Name);
			if(parameterName == null || !typeParameterNames.Add(type.Name)) {
				return;
			}
			typeParameterDeclarations.Add(parameterName);
			var constraints = new List<string>();
			try {
				var attributes = type.GenericParameterAttributes;
				bool isValueType = (attributes & GenericParameterAttributes.NotNullableValueTypeConstraint) != 0;
				bool isReferenceType = (attributes & GenericParameterAttributes.ReferenceTypeConstraint) != 0;
				bool hasNewConstraint = (attributes & GenericParameterAttributes.DefaultConstructorConstraint) != 0;
				if(isValueType) {
					constraints.Add("struct");
				} else if(isReferenceType) {
					constraints.Add("class");
				}
				foreach(var constraint in type.GetGenericParameterConstraints()) {
					if(constraint == null || constraint == typeof(ValueType) || constraint == typeof(object)) {
						continue;
					}
					CollectGenericParameters(constraint);
					string constraintName = GetTypeName(constraint);
					if(!string.IsNullOrEmpty(constraintName) && !constraints.Contains(constraintName)) {
						constraints.Add(constraintName);
					}
				}
				if(hasNewConstraint && !isValueType) {
					constraints.Add("new()");
				}
			} catch { }
			if(constraints.Count > 0) {
				typeParameterConstraints.Add("where " + parameterName + " : " + string.Join(", ", constraints));
			}
		}

		/// <summary>
		/// Returns true when the name can be used as a C# identifier or keyword in a completion prefix.
		/// </summary>
		public static bool IsValidIdentifier(string name) {
			if(string.IsNullOrEmpty(name)) {
				return false;
			}
			if(!(char.IsLetter(name[0]) || name[0] == '_')) {
				return false;
			}
			for(int i = 1; i < name.Length; i++) {
				if(!(char.IsLetterOrDigit(name[i]) || name[i] == '_')) {
					return false;
				}
			}
			return true;
		}

		private static string EscapeIdentifier(string name) {
			if(string.IsNullOrEmpty(name) || !IsValidIdentifier(name)) {
				return null;
			}
			if(SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None) {
				return "@" + name;
			}
			return name;
		}

		public static CompletionInfo CloneCompletion(CompletionInfo source) {
			if(source == null) {
				return null;
			}
			return new CompletionInfo() {
				name = source.name,
				member = source.member,
				kind = source.kind,
				keywordKind = source.keywordKind,
				targetObject = source.targetObject,
				targetOwner = source.targetOwner,
				isResolved = source.isResolved,
				genericArity = source.genericArity,
				isIndexer = source.isIndexer,
			};
		}

		/// <summary>
		/// Adds a caller-supplied symbol (for example node inputs as parameters) to the synthetic host.
		/// Invalid or duplicate names are skipped; the first declaration wins.
		/// </summary>
		public void AddCustomSymbol(CompletionInfo symbol, UnityEngine.Object unityObject) {
			if(symbol == null || string.IsNullOrEmpty(symbol.name) || !IsValidIdentifier(symbol.name)) {
				return;
			}
			string declarationName = EscapeIdentifier(symbol.name);
			if(declarationName == null) {
				return;
			}
			Type type = symbol.member as Type;
			if(type == null) {
				type = typeof(object);
			}
			CollectGenericParameters(type);
			var info = CloneCompletion(symbol);
			info.member = type;
			if(info.kind == CompletionKind.None) {
				info.kind = CompletionKind.uNodeParameter;
			}
			if(info.targetOwner == null) {
				info.targetOwner = unityObject;
			}
			info.isResolved = true;
			switch(info.kind) {
				case CompletionKind.uNodeVariable:
					if(parameterNames.Contains(declarationName) || localNames.Contains(declarationName) || !memberNames.Add(declarationName)) {
						return;
					}
					memberDeclarations.Add("public " + GetTypeName(type) + " " + declarationName + ";");
					if(!fieldMap.ContainsKey(info.name)) {
						fieldMap[info.name] = info;
					}
					break;
				case CompletionKind.uNodeLocalVariable:
					if(parameterNames.Contains(declarationName) || !localNames.Add(declarationName)) {
						return;
					}
					localDeclarations.Add(GetTypeName(type) + " " + declarationName + " = default;");
					if(!localMap.ContainsKey(info.name)) {
						localMap[info.name] = info;
					}
					break;
				default:
					info.kind = CompletionKind.uNodeParameter;
					if(localNames.Contains(declarationName) || !parameterNames.Add(declarationName)) {
						return;
					}
					parameterDeclarations.Add(GetTypeName(type) + " " + declarationName);
					if(!parameterMap.ContainsKey(info.name)) {
						parameterMap[info.name] = info;
					}
					break;
			}
			uNodeCompletions.Add(info);
		}

		/// <summary>
		/// Maps a Roslyn symbol from the synthetic host back to the uNode CompletionInfo.
		/// </summary>
		public bool TryGetMapping(ISymbol symbol, out CompletionInfo info) {
			info = null;
			if(symbol == null) {
				return false;
			}
			CompletionInfo found;
			switch(symbol) {
				case IFieldSymbol field:
					if(!IsHostType(field.ContainingType)) {
						return false;
					}
					fieldMap.TryGetValue(field.Name, out found);
					break;
				case IPropertySymbol property:
					if(!IsHostType(property.ContainingType)) {
						return false;
					}
					propertyMap.TryGetValue(property.Name, out found);
					break;
				case IMethodSymbol method:
					if(!IsHostType(method.ContainingType) || method.MethodKind != MethodKind.Ordinary) {
						return false;
					}
					functionMap.TryGetValue(method.Name, out found);
					break;
				case ILocalSymbol local:
					if(!(local.ContainingSymbol is IMethodSymbol localMethod) || localMethod.Name != RoslynCompletionService.HostMethodName) {
						return false;
					}
					localMap.TryGetValue(local.Name, out found);
					break;
				case IParameterSymbol parameter:
					if(!(parameter.ContainingSymbol is IMethodSymbol parameterMethod) || parameterMethod.Name != RoslynCompletionService.HostMethodName) {
						return false;
					}
					parameterMap.TryGetValue(parameter.Name, out found);
					break;
				default:
					found = null;
					break;
			}
			if(found == null) {
				return false;
			}
			info = CloneCompletion(found);
			return true;
		}

		private static bool IsHostType(INamedTypeSymbol type) {
			return type != null && type.Name == RoslynCompletionService.HostClassName;
		}

		/// <summary>
		/// Captures uNode symbols on the main thread for host synthesis.
		/// </summary>
		public static RoslynHostSymbols Capture(CompletionEvaluator.CompletionSetting setting) {
			var symbols = new RoslynHostSymbols();
			if(setting == null) {
				return symbols;
			}
			if(setting.receiverType != null) {
				try {
					symbols.CollectGenericParameters(setting.receiverType);
					symbols.AddReceiver(setting.receiverType);
				}
				catch { }
			}
			object owner = setting.owner;
			UnityEngine.Object unityObject = setting.UnityObject;
			IGraph graph = unityObject as IGraph ?? owner as IGraph;

			if(setting.customSymbols != null) {
				try {
					for(int i = 0; i < setting.customSymbols.Count; i++) {
						var customSymbol = setting.customSymbols[i];
						if(customSymbol != null) {
							symbols.AddCustomSymbol(customSymbol, unityObject);
						}
					}
				}
				catch { }
			}

			Type baseType = null;
			try {
				if(owner is INodeRoot ownerRoot) {
					baseType = ownerRoot.GetInheritType();
				}
				if(baseType == null && unityObject is INodeRoot unityRoot) {
					baseType = unityRoot.GetInheritType();
				}
				if(baseType == null && graph != null) {
					try {
						var inheritType = graph.GetGraphInheritType();
						if(inheritType != null && inheritType != typeof(object)) {
							baseType = inheritType;
						}
					}
					catch { }
				}
				if(baseType == null && graph == null && owner != null && !(owner is UGraphElement)) {
					baseType = owner.GetType();
				}
			}
			catch { }
			symbols.hostBaseType = baseType ?? typeof(object);

			if(graph != null) {
				try {
					var variables = graph.GetAllVariables();
					if(variables != null) {
						foreach(var variable in variables) {
							if(variable != null) {
								symbols.AddVariable(variable, false, unityObject);
							}
						}
					}
				}
				catch { }
				try {
					var properties = graph.GetProperties();
					if(properties != null) {
						foreach(var property in properties) {
							if(property != null) {
								symbols.AddProperty(property, unityObject);
							}
						}
					}
				}
				catch { }
				try {
					var functions = graph.GetFunctions();
					if(functions != null) {
						foreach(var function in functions) {
							if(function != null) {
								symbols.AddFunction(function, unityObject);
							}
						}
					}
				}
				catch { }
			}
			if(owner is ILocalVariableSystem localVariableSystem) {
				try {
					var localVariables = localVariableSystem.LocalVariables;
					if(localVariables != null) {
						foreach(var variable in localVariables) {
							if(variable != null) {
								symbols.AddVariable(variable, true, unityObject);
							}
						}
					}
				}
				catch { }
			}
			if(owner is IParameterSystem parameterSystem) {
				try {
					var parameters = parameterSystem.Parameters;
					if(parameters != null) {
						foreach(var parameter in parameters) {
							if(parameter != null) {
								symbols.AddParameter(parameterSystem, parameter, unityObject);
							}
						}
					}
				}
				catch { }
			}
			if(owner is UGraphElement ownerElement) {
				try {
					var ancestor = ownerElement.parent;
					int guard = 0;
					while(ancestor != null && guard++ < 64) {
						if(ancestor is ILocalVariableSystem ancestorLocals) {
							try {
								var localVariables = ancestorLocals.LocalVariables;
								if(localVariables != null) {
									foreach(var variable in localVariables) {
										if(variable != null) {
											symbols.AddVariable(variable, true, unityObject);
										}
									}
								}
							}
							catch { }
						}
						if(ancestor is IParameterSystem ancestorParameters) {
							try {
								var parameters = ancestorParameters.Parameters;
								if(parameters != null) {
									foreach(var parameter in parameters) {
										if(parameter != null) {
											symbols.AddParameter(ancestorParameters, parameter, unityObject);
										}
									}
								}
							}
							catch { }
						}
						ancestor = ancestor.parent;
					}
				}
				catch { }
			}
			return symbols;
		}

		/// <summary>
		/// Returns true when the type is a static class and cannot be used as a field/parameter type.
		/// </summary>
		public static bool IsStaticClass(Type type) {
			return type != null && type.IsClass && type.IsAbstract && type.IsSealed;
		}

		private void AddReceiver(Type type) {
			if(type == null || IsStaticClass(type)) {
				return;
			}
			string typeName = GetTypeName(type);
			if(string.IsNullOrEmpty(typeName) || typeName == "void") {
				return;
			}
			memberDeclarations.Add("public " + typeName + " " + ReceiverFieldName + ";");
		}

		private void AddVariable(Variable variable, bool isLocal, UnityEngine.Object unityObject) {
			string name = variable.name;
			if(string.IsNullOrEmpty(name)) {
				return;
			}
			Type type = null;
			try {
				type = variable.type;
			}
			catch { }
			if(type == null) {
				type = typeof(object);
			}
			CollectGenericParameters(type);
			var info = new CompletionInfo() {
				name = name,
				kind = isLocal ? CompletionKind.uNodeLocalVariable : CompletionKind.uNodeVariable,
				member = type,
				targetObject = variable,
				targetOwner = unityObject,
				isResolved = true,
			};
			uNodeCompletions.Add(info);
			string declarationName = EscapeIdentifier(name);
			if(declarationName == null) {
				return;
			}
			if(isLocal) {
				if(parameterNames.Contains(declarationName) || !localNames.Add(declarationName)) {
					return;
				}
				localDeclarations.Add(GetTypeName(type) + " " + declarationName + " = default;");
				if(!localMap.ContainsKey(name)) {
					localMap[name] = info;
				}
			}
			else {
				if(!memberNames.Add(declarationName)) {
					return;
				}
				memberDeclarations.Add("public " + GetTypeName(type) + " " + declarationName + ";");
				if(!fieldMap.ContainsKey(name)) {
					fieldMap[name] = info;
				}
			}
		}

		private void AddProperty(Property property, UnityEngine.Object unityObject) {
			string name = property.name;
			if(string.IsNullOrEmpty(name)) {
				return;
			}
			Type type = null;
			try {
				type = property.ReturnType();
			}
			catch { }
			if(type == null) {
				type = typeof(object);
			}
			CollectGenericParameters(type);
			var info = new CompletionInfo() {
				name = name,
				kind = CompletionKind.uNodeProperty,
				member = type,
				targetObject = property,
				targetOwner = unityObject,
				isResolved = true,
			};
			uNodeCompletions.Add(info);
			string declarationName = EscapeIdentifier(name);
			if(declarationName == null) {
				return;
			}
			if(!memberNames.Add(declarationName)) {
				return;
			}
			memberDeclarations.Add("public " + GetTypeName(type) + " " + declarationName + " { get; set; }");
			if(!propertyMap.ContainsKey(name)) {
				propertyMap[name] = info;
			}
		}

		private void AddFunction(Function function, UnityEngine.Object unityObject) {
			string name = function.name;
			if(string.IsNullOrEmpty(name)) {
				return;
			}
			Type returnType = null;
			try {
				returnType = function.ReturnType();
			}
			catch { }
			if(returnType == null) {
				returnType = typeof(void);
			}
			CollectGenericParameters(returnType);
			var info = new CompletionInfo() {
				name = name,
				kind = CompletionKind.uNodeFunction,
				member = returnType,
				targetObject = function,
				targetOwner = unityObject,
				isResolved = true,
			};
			uNodeCompletions.Add(info);
			string declarationName = EscapeIdentifier(name);
			if(declarationName == null) {
				return;
			}
			if(!memberNames.Add(declarationName)) {
				return;
			}
			var parameters = new List<string>();
			try {
				if(function.Parameters != null) {
					int index = 0;
					foreach(var parameter in function.Parameters) {
						if(parameter == null) {
							continue;
						}
						index++;
						string parameterName = EscapeIdentifier(parameter.name);
						if(parameterName == null) {
							parameterName = "__p" + index;
						}
						Type parameterType = null;
						try {
							parameterType = parameter.Type;
						}
						catch { }
						parameters.Add(GetRefPrefix(parameter.refKind, parameter.isByRef) + GetTypeName(parameterType ?? typeof(object)) + " " + parameterName);
					}
				}
			}
			catch { }
			memberDeclarations.Add("public " + GetTypeName(returnType) + " " + declarationName + "(" + string.Join(", ", parameters) + ") { throw null; }");
			if(!functionMap.ContainsKey(name)) {
				functionMap[name] = info;
			}
		}

		private static string GetRefPrefix(RefKind refKind, bool isByRef) {
			if(refKind == RefKind.Out) {
				return "out ";
			}
			if(refKind == RefKind.Ref) {
				return "ref ";
			}
			if(refKind == RefKind.In) {
				return "in ";
			}
			return isByRef ? "ref " : string.Empty;
		}

		private void AddParameter(IParameterSystem parameterSystem, ParameterData parameter, UnityEngine.Object unityObject) {
			string name = parameter.name;
			if(string.IsNullOrEmpty(name)) {
				return;
			}
			Type type = null;
			try {
				type = parameter.Type;
			}
			catch { }
			if(type == null) {
				type = typeof(object);
			}
			CollectGenericParameters(type);
			var info = new CompletionInfo() {
				name = name,
				kind = CompletionKind.uNodeParameter,
				member = type,
				targetOwner = unityObject,
				isResolved = true,
			};
			if(parameterSystem is UGraphElement element) {
				try {
					info.targetObject = new ParameterRef(element, parameter);
				}
				catch { }
			}
			uNodeCompletions.Add(info);
			string declarationName = EscapeIdentifier(name);
			if(declarationName == null) {
				return;
			}
			if(localNames.Contains(declarationName) || !parameterNames.Add(declarationName)) {
				return;
			}
			string refPrefix = GetRefPrefix(parameter.refKind, parameter.isByRef);
			parameterDeclarations.Add(refPrefix + GetTypeName(type) + " " + declarationName);
			if(!parameterMap.ContainsKey(name)) {
				parameterMap[name] = info;
			}
		}
	}
}
