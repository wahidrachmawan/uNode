using Microsoft.CodeAnalysis;
using System;
using System.Collections.Generic;
using System.Reflection;

namespace MaxyGames.UNode.Editors {
	/// <summary>
	/// Maps Roslyn symbols to <see cref="CompletionInfo"/> entries.
	/// </summary>
	public static class RoslynSymbolMapper {
		private static readonly Dictionary<string, Type> typeKeywords = new Dictionary<string, Type>() {
			{"bool", typeof(bool) },
			{"byte", typeof(byte) },
			{"char", typeof(char) },
			{"decimal", typeof(decimal) },
			{"double", typeof(double) },
			{"float", typeof(float) },
			{"int", typeof(int) },
			{"long", typeof(long) },
			{"object", typeof(object) },
			{"sbyte", typeof(sbyte) },
			{"short", typeof(short) },
			{"string", typeof(string) },
			{"uint", typeof(uint) },
			{"ulong", typeof(ulong) },
			{"ushort", typeof(ushort) },
			{"void", typeof(void) },
		};

		private static readonly string[] valueKeywordNames = new string[] {
			"false",
			"true",
			"null",
		};

		private static readonly string[] symbolKeywordNames = new string[] {
			"as",
			"break",
			"catch",
			"continue",
			"default",
			"delegate",
			"do",
			"for",
			"foreach",
			"if",
			"is",
			"lock",
			"return",
			"switch",
			"this",
			"throw",
			"try",
			"typeof",
			"using",
			"while",
			"await",
		};

		private static readonly Dictionary<string, KeywordKind> keywordKinds = CreateKeywordKinds();

		private static Dictionary<string, KeywordKind> CreateKeywordKinds() {
			var result = new Dictionary<string, KeywordKind>();
			foreach(var name in Enum.GetNames(typeof(KeywordKind))) {
				result[name.ToLowerInvariant()] = (KeywordKind)Enum.Parse(typeof(KeywordKind), name);
			}
			return result;
		}

		public static KeywordKind GetKeywordKind(string name) {
			if(name != null && keywordKinds.TryGetValue(name.ToLowerInvariant(), out var kind)) {
				return kind;
			}
			return KeywordKind.None;
		}

		/// <summary>
		/// Returns true when the name is a generated member name that must be hidden.
		/// </summary>
		public static bool IsGeneratedMemberName(string name) {
			if(string.IsNullOrEmpty(name)) {
				return true;
			}
			return name.StartsWith("set_") ||
				name.StartsWith("get_") ||
				name.StartsWith("op_") ||
				name.StartsWith("add_") ||
				name.StartsWith("remove_");
		}

		/// <summary>
		/// Maps a type or namespace symbol to a <see cref="CompletionInfo"/>.
		/// </summary>
		public static bool TryMapTypeOrNamespace(ISymbol symbol, out CompletionInfo info) {
			info = null;
			if(symbol is INamespaceSymbol namespaceSymbol) {
				if(namespaceSymbol.IsGlobalNamespace || !RoslynHostSymbols.IsValidIdentifier(namespaceSymbol.Name)) {
					return false;
				}
				info = new CompletionInfo() {
					name = namespaceSymbol.Name,
					kind = CompletionKind.Namespace,
					isResolved = true,
				};
				return true;
			}
			if(symbol is INamedTypeSymbol typeSymbol) {
				if(!IsCompletableType(typeSymbol)) {
					return false;
				}
				Type type = null;
				try {
					type = RoslynUtility.GetReflectionTypeFromSymbol(typeSymbol);
				}
				catch { }
				if(type == null) {
					return false;
				}
				info = new CompletionInfo() {
					name = typeSymbol.Name,
					member = type,
					kind = CompletionKind.Type,
					isResolved = true,
					genericArity = typeSymbol.Arity > 0 && typeSymbol.IsDefinition ? typeSymbol.Arity : 0,
				};
				return true;
			}
			return false;
		}

		/// <summary>
		/// Maps a field, property, method, constructor or type symbol to a <see cref="CompletionInfo"/>.
		/// </summary>
		public static bool TryMapMember(ISymbol symbol, out CompletionInfo info, bool allowConstructedGenericTypes = false) {
			info = null;
			if(symbol == null) {
				return false;
			}
			if(symbol is IAliasSymbol alias) {
				symbol = alias.Target;
			}
			switch(symbol) {
				case IFieldSymbol field: {
					if(field.IsImplicitlyDeclared || field.AssociatedSymbol != null) {
						return false;
					}
					MemberInfo member = null;
					try {
						member = RoslynUtility.GetReflectionMember(field);
					}
					catch { }
					if(member == null) {
						return false;
					}
					info = new CompletionInfo() {
						name = field.Name,
						member = member,
						kind = CompletionKind.Field,
						isResolved = true,
					};
					return true;
				}
				case IPropertySymbol property: {
					if(property.IsImplicitlyDeclared) {
						return false;
					}
					MemberInfo member = null;
					try {
						member = RoslynUtility.GetReflectionMember(property);
					}
					catch { }
					if(member == null) {
						return false;
					}
					info = new CompletionInfo() {
						name = property.IsIndexer ? "this" : property.Name,
						member = member,
						kind = CompletionKind.Property,
						isResolved = true,
						isIndexer = property.IsIndexer,
					};
					return true;
				}
				case IEventSymbol ev: {
					if(ev.IsImplicitlyDeclared) {
						return false;
					}
					MemberInfo member = null;
					try {
						member = RoslynUtility.GetReflectionMember(ev);
					}
					catch { }
					if(member == null) {
						return false;
					}
					info = new CompletionInfo() {
						name = ev.Name,
						member = member,
						kind = CompletionKind.Event,
						isResolved = true,
					};
					return true;
				}
				case IMethodSymbol method: {
					if(method.IsImplicitlyDeclared) {
						return false;
					}
					if(method.MethodKind == MethodKind.Constructor) {
						MemberInfo ctor = null;
						try {
							ctor = RoslynUtility.GetReflectionMember(method);
						}
						catch { }
						if(ctor == null) {
							return false;
						}
						info = new CompletionInfo() {
							name = method.ContainingType != null ? method.ContainingType.Name : method.Name,
							member = ctor,
							kind = CompletionKind.Constructor,
							isResolved = true,
						};
						return true;
					}
					if(method.MethodKind != MethodKind.Ordinary) {
						return false;
					}
					if(method.ReducedFrom != null) {
						method = method.ReducedFrom;
					}
					MemberInfo member = null;
					try {
						member = RoslynUtility.GetReflectionMember(method);
					}
					catch { }
					if(member == null) {
						return false;
					}
					info = new CompletionInfo() {
						name = method.Name,
						member = member,
						kind = CompletionKind.Method,
						isResolved = true,
					};
					return true;
				}
				case INamedTypeSymbol typeSymbol: {
					if(typeSymbol.TypeKind == TypeKind.Error || typeSymbol.IsAnonymousType || typeSymbol.IsImplicitlyDeclared) {
						return false;
					}
					if(!allowConstructedGenericTypes) {
						if(!IsCompletableType(typeSymbol)) {
							return false;
						}
					}
					else {
						if(!IsPublicType(typeSymbol)) {
							return false;
						}
						if(typeSymbol.Arity > 0 && typeSymbol.IsDefinition) {
							return false;
						}
					}
					Type type = null;
					try {
						type = RoslynUtility.GetReflectionTypeFromSymbol(typeSymbol);
					}
					catch { }
					if(type == null) {
						return false;
					}
					info = new CompletionInfo() {
						name = typeSymbol.Name,
						member = type,
						kind = CompletionKind.Type,
						isResolved = true,
						genericArity = typeSymbol.Arity > 0 && typeSymbol.IsDefinition ? typeSymbol.Arity : 0,
					};
					return true;
				}
				case INamespaceSymbol namespaceSymbol:
					return TryMapTypeOrNamespace(namespaceSymbol, out info);
			}
			return false;
		}

		/// <summary>
		/// Returns true when the type can be offered in type-name completion.
		/// </summary>
		public static bool IsCompletableType(INamedTypeSymbol typeSymbol) {
			if(typeSymbol == null) {
				return false;
			}
			if(typeSymbol.TypeKind == TypeKind.Error || typeSymbol.TypeKind == TypeKind.Module) {
				return false;
			}
			if(typeSymbol.IsAnonymousType || typeSymbol.IsImplicitlyDeclared) {
				return false;
			}
			if(!RoslynHostSymbols.IsValidIdentifier(typeSymbol.Name)) {
				return false;
			}
			return IsPublicType(typeSymbol);
		}

		private static bool IsPublicType(INamedTypeSymbol typeSymbol) {
			for(var current = typeSymbol; current != null; current = current.ContainingType) {
				if(current.DeclaredAccessibility != Accessibility.Public) {
					return false;
				}
			}
			return true;
		}

		/// <summary>
		/// Creates a keyword CompletionInfo for a predefined type keyword like int or string.
		/// </summary>
		public static bool TryCreateTypeKeyword(string text, out CompletionInfo info) {
			info = null;
			if(string.IsNullOrEmpty(text)) {
				return false;
			}
			string lower = text.ToLowerInvariant();
			if(!typeKeywords.TryGetValue(lower, out var type)) {
				return false;
			}
			info = new CompletionInfo() {
				name = lower,
				kind = CompletionKind.Keyword,
				keywordKind = GetKeywordKind(lower),
				member = type,
				isResolved = true,
			};
			return true;
		}

		/// <summary>
		/// Returns keyword completions allowed by the setting that start with the lower-case prefix.
		/// </summary>
		public static List<CompletionInfo> GetKeywordCompletions(string prefixLower, CompletionEvaluator.CompletionSetting setting) {
			var result = new List<CompletionInfo>();
			if(setting == null || !setting.validCompletionKind.HasFlags(CompletionKind.Keyword)) {
				return result;
			}
			if(setting.allowTypeKeyword) {
				foreach(var pair in typeKeywords) {
					if(pair.Key.StartsWith(prefixLower, StringComparison.Ordinal)) {
						result.Add(new CompletionInfo() {
							name = pair.Key,
							kind = CompletionKind.Keyword,
							keywordKind = GetKeywordKind(pair.Key),
							member = pair.Value,
						});
					}
				}
			}
			if(setting.allowSymbolKeyword) {
				foreach(var key in symbolKeywordNames) {
					if(key.StartsWith(prefixLower, StringComparison.Ordinal)) {
						result.Add(new CompletionInfo() {
							name = key,
							kind = CompletionKind.Keyword,
							keywordKind = GetKeywordKind(key),
							targetObject = setting.owner,
							targetOwner = setting.UnityObject,
						});
					}
				}
			}
			if(setting.allowValueKeyword) {
				foreach(var key in valueKeywordNames) {
					if(key.StartsWith(prefixLower, StringComparison.Ordinal)) {
						var keywordKind = GetKeywordKind(key);
						result.Add(new CompletionInfo() {
							name = key,
							kind = CompletionKind.Keyword,
							keywordKind = keywordKind,
							member = keywordKind == KeywordKind.False || keywordKind == KeywordKind.True ? typeof(bool) : null,
						});
					}
				}
			}
			return result;
		}
	}
}
