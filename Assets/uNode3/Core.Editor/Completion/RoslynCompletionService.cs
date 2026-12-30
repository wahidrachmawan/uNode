using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;

namespace MaxyGames.UNode.Editors {
	/// <summary>
	/// Data that must be captured on the main thread for Roslyn completion.
	/// </summary>
	public sealed class RoslynCompletionData {
		public IReadOnlyList<MetadataReference> references;
		public CSharpParseOptions parseOptions;

		/// <summary>
		/// Returns a semantic model for the synthetic source, reusing the last few compilations.
		/// </summary>
		public SemanticModel GetSemanticModel(string source, out CSharpCompilation compilation) {
			return RoslynCompletionService.GetCachedSemanticModel(source, this, out compilation);
		}

		/// <summary>
		/// Captures metadata references and preprocessor symbols on the main thread.
		/// </summary>
		public static RoslynCompletionData Capture() {
			var data = new RoslynCompletionData();
			data.references = RoslynUtility.GetMetadataReferences().ToList();
			data.parseOptions = RoslynUtility.CreateParseOptions();
			return data;
		}
	}

	/// <summary>
	/// Roslyn based completion service.
	/// </summary>
	public static class RoslynCompletionService {
		public const string HostClassName = "__UNodeAutoCompleteHost";
		private const string HostFieldName = "__uNodeField";
		public const string HostMethodName = "__UNodeAutoCompleteMethod";
		private const string HostLocalName = "__uNodeAutoCompleteValue";

		private sealed class CachedCompilation {
			public CSharpCompilation compilation;
			public SyntaxTree tree;
			public SemanticModel model;
		}

		private static readonly object compilationCacheLock = new object();
		private static readonly Dictionary<string, CachedCompilation> compilationCache = new Dictionary<string, CachedCompilation>();
		private static readonly Queue<string> compilationCacheOrder = new Queue<string>();

		/// <summary>
		/// Returns a cached semantic model for the synthetic source, shared across completion windows.
		/// </summary>
		public static SemanticModel GetCachedSemanticModel(string source, RoslynCompletionData data, out CSharpCompilation compilation) {
			lock(compilationCacheLock) {
				if(compilationCache.TryGetValue(source, out var cached)) {
					compilation = cached.compilation;
					return cached.model;
				}
				var tree = CSharpSyntaxTree.ParseText(source, data.parseOptions);
				var createdCompilation = CSharpCompilation.Create(
					"UNodeAutoComplete",
					new[] { tree },
					data.references,
					new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
				var createdModel = createdCompilation.GetSemanticModel(tree);
				compilationCache[source] = new CachedCompilation() {
					compilation = createdCompilation,
					tree = tree,
					model = createdModel,
				};
				compilationCacheOrder.Enqueue(source);
				while(compilationCacheOrder.Count > 16) {
					var oldest = compilationCacheOrder.Dequeue();
					compilationCache.Remove(oldest);
				}
				compilation = createdCompilation;
				return createdModel;
			}
		}

		/// <summary>
		/// Returns true when the setting asks only for types, namespaces and keywords.
		/// </summary>
		public static bool IsTypeOnlySetting(CompletionEvaluator.CompletionSetting setting) {
			if(setting == null) {
				return false;
			}
			if(setting.allowExpression || setting.allowStatement) {
				return false;
			}
			var kinds = setting.validCompletionKind;
			if(kinds == CompletionKind.None) {
				return false;
			}
			var allowed = CompletionKind.Type | CompletionKind.Namespace | CompletionKind.Keyword;
			if((kinds & ~allowed) != 0) {
				return false;
			}
			return kinds.HasFlags(CompletionKind.Type) || kinds.HasFlags(CompletionKind.Namespace);
		}

		/// <summary>
		/// Completes type names, namespace names and type keywords.
		/// </summary>
		public static CompletionInfo[] CompleteType(string input, CompletionEvaluator.CompletionSetting setting, RoslynCompletionData data, int caretIndex, CancellationToken cancellationToken, out List<CompletionInfo> memberPaths) {
			memberPaths = RoslynMemberPathBuilder.BuildForTypeContext();
			if(setting == null || data == null || data.references == null || string.IsNullOrEmpty(input)) {
				return Array.Empty<CompletionInfo>();
			}
			try {
				cancellationToken.ThrowIfCancellationRequested();
				var context = CompletionTextContext.ForTypeContext(input, caretIndex);
				if(context.prefix.Length > 0 && !RoslynHostSymbols.IsValidIdentifier(context.prefix)) {
					return Array.Empty<CompletionInfo>();
				}
				if(context.qualifier.Length > 0 && !IsValidQualifier(context.qualifier)) {
					return Array.Empty<CompletionInfo>();
				}
				var result = new List<CompletionInfo>();
				var names = new HashSet<string>();
				AddKeywordCompletions(context.prefix, setting, result, names);
				if(setting.validCompletionKind.HasFlags(CompletionKind.Type) || setting.validCompletionKind.HasFlags(CompletionKind.Namespace)) {
					var source = BuildTypeSource(context, setting);
					var model = data.GetSemanticModel(source, out _);
					cancellationToken.ThrowIfCancellationRequested();
					var placeholder = model.SyntaxTree.GetRoot().DescendantNodes().OfType<IdentifierNameSyntax>()
						.FirstOrDefault(n => n.Identifier.ValueText == CompletionTextContext.CaretPlaceholder);
					if(placeholder != null && TryGetTypeContainer(model, placeholder, out var container)) {
						AddLookupCompletions(model, placeholder.SpanStart, container, context.prefix, setting, result, names, true, cancellationToken);
					}
				}
				SortCompletions(result, context.prefix);
				return result.ToArray();
			}
			catch(Exception ex) {
				CompletionDiagnostics.LogOnce("CompleteType", ex);
				return Array.Empty<CompletionInfo>();
			}
		}

		/// <summary>
		/// Completes member access and expression/statement input with synthetic host synthesis.
		/// </summary>
		public static CompletionInfo[] Complete(string input, CompletionEvaluator.CompletionSetting setting, RoslynCompletionData data, RoslynHostSymbols hostSymbols, int caretIndex, CancellationToken cancellationToken, out List<CompletionInfo> memberPaths) {
			memberPaths = new List<CompletionInfo>();
			if(setting == null || data == null || data.references == null) {
				return Array.Empty<CompletionInfo>();
			}
			if(setting.receiverType != null) {
				return CompleteReceiverMembers(input, setting, data, hostSymbols, caretIndex, cancellationToken, out memberPaths);
			}
			if(string.IsNullOrEmpty(input)) {
				return Array.Empty<CompletionInfo>();
			}
			if(IsTypeOnlySetting(setting)) {
				return CompleteType(input, setting, data, caretIndex, cancellationToken, out memberPaths);
			}
			try {
				cancellationToken.ThrowIfCancellationRequested();
				var context = CompletionTextContext.ForExpressionContext(input, setting, caretIndex);
				if(string.IsNullOrEmpty(context.trailingLiteral) && context.prefix.Length > 0 && !RoslynHostSymbols.IsValidIdentifier(context.prefix)) {
					return Array.Empty<CompletionInfo>();
				}
				string source = BuildExpressionSource(context, setting, hostSymbols);
				var model = data.GetSemanticModel(source, out var compilation);
				cancellationToken.ThrowIfCancellationRequested();
				var placeholder = model.SyntaxTree.GetRoot().DescendantNodes().OfType<IdentifierNameSyntax>()
					.FirstOrDefault(n => n.Identifier.ValueText == CompletionTextContext.CaretPlaceholder);
				if(placeholder == null) {
					return Array.Empty<CompletionInfo>();
				}
				memberPaths = RoslynMemberPathBuilder.Build(model.SyntaxTree, model, placeholder, context, hostSymbols, setting);
				if(!string.IsNullOrEmpty(context.trailingLiteral)) {
					var literalCompletion = CreateLiteralCompletion(context.trailingLiteral, setting);
					if(literalCompletion != null) {
						return new[] { literalCompletion };
					}
					return Array.Empty<CompletionInfo>();
				}
				List<CompletionInfo> result;
				if(IsTypePosition(placeholder)) {
					result = CompleteTypePosition(model, placeholder, context, setting, cancellationToken);
				}
				else if(placeholder.Parent is MemberAccessExpressionSyntax memberAccess && memberAccess.Name.Span == placeholder.Span) {
					result = CompleteMembers(model, compilation, memberAccess.Expression, context, setting, hostSymbols, cancellationToken);
				}
				else if(placeholder.Parent is MemberBindingExpressionSyntax memberBinding && memberBinding.Name.Span == placeholder.Span && memberBinding.Parent is ConditionalAccessExpressionSyntax conditionalAccess) {
					result = CompleteMembers(model, compilation, conditionalAccess.Expression, context, setting, hostSymbols, cancellationToken);
				}
				else {
					result = CompleteScope(model, placeholder, context, setting, hostSymbols, cancellationToken);
				}
				return result.ToArray();
			}
			catch(Exception ex) {
				CompletionDiagnostics.LogOnce("Complete", ex);
				memberPaths = new List<CompletionInfo>();
				return Array.Empty<CompletionInfo>();
			}
		}

		private static CompletionInfo[] CompleteReceiverMembers(string input, CompletionEvaluator.CompletionSetting setting, RoslynCompletionData data, RoslynHostSymbols host, int caretIndex, CancellationToken cancellationToken, out List<CompletionInfo> memberPaths) {
			memberPaths = new List<CompletionInfo>();
			try {
				cancellationToken.ThrowIfCancellationRequested();
				string text = input ?? string.Empty;
				var context = CompletionTextContext.ForExpressionContext(text, setting, caretIndex);
				string prefix = context.prefix ?? string.Empty;
				if(prefix.Length > 0 && !RoslynHostSymbols.IsValidIdentifier(prefix)) {
					return Array.Empty<CompletionInfo>();
				}
				string receiverExpression = RoslynHostSymbols.IsStaticClass(setting.receiverType)
					? RoslynHostSymbols.GetTypeName(setting.receiverType)
					: RoslynHostSymbols.ReceiverFieldName;
				var receiverContext = new CompletionTextContext() {
					input = text,
					caretIndex = context.caretIndex,
					prefix = prefix,
					body = receiverExpression + ".",
					trailingText = string.Empty,
				};
				string source = BuildExpressionSource(receiverContext, setting, host);
				var model = data.GetSemanticModel(source, out var compilation);
				cancellationToken.ThrowIfCancellationRequested();
				var placeholder = model.SyntaxTree.GetRoot().DescendantNodes().OfType<IdentifierNameSyntax>()
					.FirstOrDefault(n => n.Identifier.ValueText == CompletionTextContext.CaretPlaceholder);
				if(placeholder == null || !(placeholder.Parent is MemberAccessExpressionSyntax memberAccess)) {
					return Array.Empty<CompletionInfo>();
				}
				var result = CompleteReceiverTypeMembers(model, compilation, memberAccess.Expression, prefix, setting, host, cancellationToken);
				return result.ToArray();
			}
			catch(Exception ex) {
				CompletionDiagnostics.LogOnce("CompleteReceiverMembers", ex);
				return Array.Empty<CompletionInfo>();
			}
		}

		private static ITypeSymbol ResolveReceiverType(SemanticModel model, CSharpCompilation compilation, ExpressionSyntax receiver, out ISymbol symbol) {
			symbol = null;
			try {
				symbol = model.GetSymbolInfo(receiver).Symbol;
			}
			catch { }
			if(symbol is IAliasSymbol alias) {
				symbol = alias.Target;
			}
			if(symbol == null && receiver is PredefinedTypeSyntax) {
				try {
					symbol = model.GetTypeInfo(receiver).Type;
				}
				catch { }
			}
			ITypeSymbol type = symbol as ITypeSymbol;
			if(type == null) {
				try {
					type = model.GetTypeInfo(receiver).Type;
				}
				catch { }
			}
			if(type is IArrayTypeSymbol) {
				type = compilation.GetSpecialType(SpecialType.System_Array);
			}
			return type;
		}

		private static List<CompletionInfo> CompleteReceiverTypeMembers(SemanticModel model, CSharpCompilation compilation, ExpressionSyntax receiver, string prefix, CompletionEvaluator.CompletionSetting setting, RoslynHostSymbols host, CancellationToken cancellationToken) {
			var result = new List<CompletionInfo>();
			var names = new HashSet<string>();
			var type = ResolveReceiverType(model, compilation, receiver, out _);
			if(type == null || type is IErrorTypeSymbol || type.TypeKind == TypeKind.Error) {
				return result;
			}
			INamedTypeSymbol withinType = null;
			try {
				withinType = compilation.GetTypeByMetadataName(HostClassName);
			}
			catch { }
			bool isStaticReceiver = RoslynHostSymbols.IsStaticClass(setting.receiverType);
			if(!isStaticReceiver && setting.allowInstanceMembers) {
				AddTypeMembers(type, prefix, false, false, compilation, withinType, setting, host, result, names, cancellationToken);
			}
			if(setting.allowStaticMembers) {
				AddTypeMembers(type, prefix, true, false, compilation, withinType, setting, host, result, names, cancellationToken);
			}
			if(!isStaticReceiver && setting.allowInstanceMembers) {
				AddConstructors(type, prefix, compilation, withinType, setting, result, names, cancellationToken);
				AddExtensionMethods(compilation, type, prefix, setting, result, names, cancellationToken);
			}
			SortCompletions(result, prefix);
			return result;
		}

		private static void AddConstructors(ITypeSymbol type, string prefix, CSharpCompilation compilation, INamedTypeSymbol withinType, CompletionEvaluator.CompletionSetting setting, List<CompletionInfo> result, HashSet<string> names, CancellationToken cancellationToken) {
			if(!IsMemberTypeAllowed(setting, MemberTypes.Constructor) || !(type is INamedTypeSymbol namedType)) {
				return;
			}
			if(namedType.IsAbstract || namedType.IsStatic || namedType.TypeKind == TypeKind.Interface || namedType.TypeKind == TypeKind.Enum || namedType.TypeKind == TypeKind.Delegate) {
				return;
			}
			if(!namedType.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) {
				return;
			}
			foreach(var ctor in namedType.InstanceConstructors) {
				cancellationToken.ThrowIfCancellationRequested();
				if(ctor == null || ctor.MethodKind != MethodKind.Constructor) {
					continue;
				}
				if(!IsMemberAccessible(ctor, false, compilation, withinType)) {
					continue;
				}
				if(RoslynSymbolMapper.TryMapMember(ctor, out var ctorInfo) && IsKindAllowed(ctorInfo.kind, setting)) {
					if(names.Add(ctorInfo.name)) {
						result.Add(ctorInfo);
					}
				}
			}
		}

		private static bool IsMemberTypeAllowed(CompletionEvaluator.CompletionSetting setting, MemberTypes memberType) {
			if(setting == null) {
				return true;
			}
			return (setting.validMemberType & memberType) != 0;
		}

		private static CompletionInfo CreateLiteralCompletion(string text, CompletionEvaluator.CompletionSetting setting) {
			if(setting == null || !setting.allowLiteral || !setting.validCompletionKind.HasFlags(CompletionKind.Literal) || string.IsNullOrEmpty(text)) {
				return null;
			}
			Type type;
			string lower = text.ToLowerInvariant();
			if(text[0] == '"' || text.StartsWith("@\"", StringComparison.Ordinal)) {
				type = typeof(string);
			}
			else if(lower.StartsWith("0x", StringComparison.Ordinal) || lower.StartsWith("0b", StringComparison.Ordinal)) {
				char suffix = lower[lower.Length - 1];
				type = suffix == 'u' ? typeof(uint) : suffix == 'l' ? typeof(long) : typeof(int);
			}
			else {
				type = typeof(int);
				char last = lower[lower.Length - 1];
				switch(last) {
					case 'f':
						type = typeof(float);
						break;
					case 'd':
						type = typeof(double);
						break;
					case 'm':
						type = typeof(decimal);
						break;
					case 'u':
						type = typeof(uint);
						break;
					case 'l':
						type = typeof(long);
						break;
					default:
						if(text.IndexOf('.') >= 0 || text.IndexOf('e') >= 0 || text.IndexOf('E') >= 0) {
							type = typeof(double);
						}
						break;
				}
			}
			return new CompletionInfo() {
				name = text,
				kind = CompletionKind.Literal,
				member = type,
				targetOwner = setting.UnityObject,
			};
		}

		private static string BuildExpressionSource(CompletionTextContext context, CompletionEvaluator.CompletionSetting setting, RoslynHostSymbols host) {
			var builder = new StringBuilder();
			foreach(var ns in GetNamespaces(setting)) {
				builder.Append("using global::").Append(ns).AppendLine(";");
			}
			string baseName = host != null ? RoslynHostSymbols.GetTypeName(host.hostBaseType) : "global::System.Object";
			builder.Append("class ").Append(HostClassName);
			if(host != null && host.typeParameterDeclarations.Count > 0) {
				builder.Append('<').Append(string.Join(", ", host.typeParameterDeclarations)).Append('>');
			}
			if(!string.IsNullOrEmpty(baseName) && baseName != "global::System.Object") {
				builder.Append(" : ").Append(baseName);
			}
			if(host != null) {
				foreach(var constraint in host.typeParameterConstraints) {
					builder.Append(' ').Append(constraint);
				}
			}
			builder.AppendLine(" {");
			if(host != null) {
				foreach(var declaration in host.memberDeclarations) {
					builder.Append("    ").AppendLine(declaration);
				}
			}
			builder.Append("    void ").Append(HostMethodName).Append('(');
			if(host != null && host.parameterDeclarations.Count > 0) {
				builder.Append(string.Join(", ", host.parameterDeclarations));
			}
			builder.AppendLine(") {");
			if(host != null) {
				foreach(var declaration in host.localDeclarations) {
					builder.Append("        ").AppendLine(declaration);
				}
			}
			string body = context.body ?? string.Empty;
			string closing = context.GetClosingSuffix();
			string trailing = context.trailingText ?? string.Empty;
			if(context.useStatementWrapper) {
				builder.Append("        ").Append(body).Append(CompletionTextContext.CaretPlaceholder).Append(trailing).Append(closing).AppendLine();
			}
			else {
				builder.Append("        var ").Append(HostLocalName).Append(" = ").Append(body).Append(CompletionTextContext.CaretPlaceholder).Append(trailing).Append(closing).AppendLine(";");
			}
			builder.AppendLine("    }");
			builder.AppendLine("}");
			return builder.ToString();
		}

		private static bool IsTypePosition(IdentifierNameSyntax placeholder) {
			SyntaxNode current = placeholder;
			while(current.Parent is QualifiedNameSyntax qualified && qualified.Right == current) {
				current = qualified;
			}
			var parent = current.Parent;
			if(parent == null) {
				return false;
			}
			switch(parent) {
				case TypeArgumentListSyntax _:
					return true;
				case ObjectCreationExpressionSyntax creation when creation.Type == current:
					return true;
				case TypeOfExpressionSyntax typeOf when typeOf.Type == current:
					return true;
				case DefaultExpressionSyntax defaultExpression when defaultExpression.Type == current:
					return true;
				case CastExpressionSyntax cast when cast.Type == current:
					return true;
				case BinaryExpressionSyntax binary when(binary.Kind() == SyntaxKind.AsExpression || binary.Kind() == SyntaxKind.IsExpression) && binary.Right == current:
					return true;
				case VariableDeclarationSyntax variable when variable.Type == current:
					return true;
				case ParameterSyntax parameter when parameter.Type == current:
					return true;
				case ArrayTypeSyntax array when array.ElementType == current:
					return true;
				case NullableTypeSyntax nullable when nullable.ElementType == current:
					return true;
				case AliasQualifiedNameSyntax _:
					return true;
			}
			return false;
		}

		private static List<CompletionInfo> CompleteTypePosition(SemanticModel model, IdentifierNameSyntax placeholder, CompletionTextContext context, CompletionEvaluator.CompletionSetting setting, CancellationToken cancellationToken) {
			var result = new List<CompletionInfo>();
			var names = new HashSet<string>();
			string prefix = context.prefix ?? string.Empty;
			AddKeywordCompletions(prefix, setting, result, names);
			if(setting.validCompletionKind.HasFlags(CompletionKind.Type) || setting.validCompletionKind.HasFlags(CompletionKind.Namespace)) {
				if(TryGetTypeContainer(model, placeholder, out var container)) {
					AddLookupCompletions(model, placeholder.SpanStart, container, prefix, setting, result, names, true, cancellationToken);
				}
			}
			SortCompletions(result, prefix);
			return result;
		}

		private static List<CompletionInfo> CompleteScope(SemanticModel model, IdentifierNameSyntax placeholder, CompletionTextContext context, CompletionEvaluator.CompletionSetting setting, RoslynHostSymbols host, CancellationToken cancellationToken) {
			var result = new List<CompletionInfo>();
			var names = new HashSet<string>();
			string prefix = context.prefix ?? string.Empty;
			int position = placeholder.SpanStart;
			AddKeywordCompletions(prefix, setting, result, names);
			if(host != null) {
				foreach(var item in host.uNodeCompletions) {
					if(item == null || string.IsNullOrEmpty(item.name)) {
						continue;
					}
					if(!item.name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) {
						continue;
					}
					if(!IsKindAllowed(item.kind, setting)) {
						continue;
					}
					if(names.Add(item.name)) {
						result.Add(RoslynHostSymbols.CloneCompletion(item));
					}
				}
			}
			try {
				foreach(var symbol in model.LookupSymbols(position)) {
					cancellationToken.ThrowIfCancellationRequested();
					if(symbol == null || string.IsNullOrEmpty(symbol.Name) || symbol.IsImplicitlyDeclared) {
						continue;
					}
					if(!symbol.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) {
						continue;
					}
					if(symbol.Kind == SymbolKind.ErrorType) {
						continue;
					}
					if(host != null && host.TryGetMapping(symbol, out var mapped)) {
						if(IsKindAllowed(mapped.kind, setting) && names.Add(mapped.name)) {
							result.Add(mapped);
						}
						continue;
					}
					var resolvedSymbol = symbol;
					if(resolvedSymbol is IAliasSymbol alias) {
						resolvedSymbol = alias.Target;
					}
					if(resolvedSymbol is INamedTypeSymbol namedType) {
						if(!setting.validCompletionKind.HasFlags(CompletionKind.Type)) {
							continue;
						}
						if(!RoslynSymbolMapper.IsCompletableType(namedType)) {
							continue;
						}
						if(RoslynSymbolMapper.TryMapTypeOrNamespace(namedType, out var typeInfo) && names.Add(GetCompletionKey(typeInfo))) {
							result.Add(typeInfo);
						}
					}
					else if(resolvedSymbol is INamespaceSymbol namespaceSymbol) {
						if(!setting.validCompletionKind.HasFlags(CompletionKind.Namespace)) {
							continue;
						}
						if(RoslynSymbolMapper.TryMapTypeOrNamespace(namespaceSymbol, out var namespaceInfo) && names.Add(namespaceInfo.name)) {
							result.Add(namespaceInfo);
						}
					}
					else if(resolvedSymbol is IFieldSymbol || resolvedSymbol is IPropertySymbol || resolvedSymbol is IMethodSymbol) {
						if(resolvedSymbol is IMethodSymbol methodSymbol && methodSymbol.MethodKind != MethodKind.Ordinary) {
							continue;
						}

						if(RoslynSymbolMapper.TryMapMember(resolvedSymbol, out var memberInfo) && IsKindAllowed(memberInfo.kind, setting) && names.Add(memberInfo.name)) {
							result.Add(memberInfo);
						}
					}
				}
			}
			catch { }
			try {
				if(setting.validCompletionKind.HasFlags(CompletionKind.Type) || setting.validCompletionKind.HasFlags(CompletionKind.Namespace)) {
					AddLookupCompletions(model, position, null, prefix, setting, result, names, true, cancellationToken);
				}
			}
			catch { }
			SortCompletions(result, prefix);
			return result;
		}

		private static List<CompletionInfo> CompleteMembers(SemanticModel model, CSharpCompilation compilation, ExpressionSyntax receiver, CompletionTextContext context, CompletionEvaluator.CompletionSetting setting, RoslynHostSymbols host, CancellationToken cancellationToken) {
			var result = new List<CompletionInfo>();
			var names = new HashSet<string>();
			string prefix = context.prefix ?? string.Empty;
			var type = ResolveReceiverType(model, compilation, receiver, out var symbol);
			if(symbol is INamespaceSymbol namespaceSymbol) {
				AddNamespaceMembers(namespaceSymbol, prefix, setting, result, names, cancellationToken);
				SortCompletions(result, prefix);
				return result;
			}
			bool isTypeReceiver = symbol is ITypeSymbol || receiver is PredefinedTypeSyntax;
			if(type == null || type is IErrorTypeSymbol || type.TypeKind == TypeKind.Error) {
				return result;
			}
			bool includeProtected = !isTypeReceiver && (receiver is ThisExpressionSyntax || receiver is BaseExpressionSyntax);
			INamedTypeSymbol withinType = null;
			try {
				withinType = compilation.GetTypeByMetadataName(HostClassName);
			} catch { }
			if(isTypeReceiver) {
				AddTypeMembers(type, prefix, true, false, compilation, withinType, setting, host, result, names, cancellationToken);
			}
			else {
				AddTypeMembers(type, prefix, false, includeProtected, compilation, withinType, setting, host, result, names, cancellationToken);
				AddExtensionMethods(compilation, type, prefix, setting, result, names, cancellationToken);
			}
			SortCompletions(result, prefix);
			return result;
		}

		private static void AddTypeMembers(ITypeSymbol type, string prefix, bool staticOnly, bool includeProtected, CSharpCompilation compilation, INamedTypeSymbol withinType, CompletionEvaluator.CompletionSetting setting, RoslynHostSymbols host, List<CompletionInfo> result, HashSet<string> names, CancellationToken cancellationToken) {
			if(type == null) {
				return;
			}
			if(setting != null) {
				if(staticOnly && !setting.allowStaticMembers) {
					return;
				}
				if(!staticOnly && !setting.allowInstanceMembers) {
					return;
				}
			}
			var visited = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
			var queue = new Queue<ITypeSymbol>();
			queue.Enqueue(type);
			while(queue.Count > 0) {
				var current = queue.Dequeue();
				if(current == null || !visited.Add(current)) {
					continue;
				}
				if(current is ITypeParameterSymbol typeParameter) {
					foreach(var constraint in typeParameter.ConstraintTypes) {
						queue.Enqueue(constraint);
					}
					continue;
				}
				foreach(var member in GetSafeMembers(current)) {
					cancellationToken.ThrowIfCancellationRequested();
					if(member == null || member.IsImplicitlyDeclared) {
						continue;
					}
					if(!member.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) {
						continue;
					}
					if(names.Contains(member.Name)) {
						continue;
					}
					if(!staticOnly && host != null && host.TryGetMapping(member, out var hostInfo)) {
						if(IsKindAllowed(hostInfo.kind, setting)) {
							names.Add(hostInfo.name);
							result.Add(hostInfo);
						}
						continue;
					}
					switch(member) {
						case IFieldSymbol field:
							if(!IsMemberTypeAllowed(setting, MemberTypes.Field)) continue;
							if(field.IsStatic != staticOnly) continue;
							if(!IsMemberAccessible(field, includeProtected, compilation, withinType) || field.AssociatedSymbol != null) continue;
							if(RoslynSymbolMapper.IsGeneratedMemberName(field.Name)) continue;
							if(RoslynSymbolMapper.TryMapMember(field, out var fieldInfo) && IsKindAllowed(fieldInfo.kind, setting)) {
								names.Add(fieldInfo.name);
								result.Add(fieldInfo);
							}
							break;
						case IPropertySymbol property:
							if(!IsMemberTypeAllowed(setting, MemberTypes.Property)) continue;
							if(property.IsStatic != staticOnly) continue;
							if(!IsMemberAccessible(property, includeProtected, compilation, withinType)) continue;
							if(RoslynSymbolMapper.IsGeneratedMemberName(property.Name)) continue;
							if(RoslynSymbolMapper.TryMapMember(property, out var propertyInfo) && IsKindAllowed(propertyInfo.kind, setting)) {
								names.Add(propertyInfo.name);
								result.Add(propertyInfo);
							}
							break;
						case IMethodSymbol method:
							if(!IsMemberTypeAllowed(setting, MemberTypes.Method)) continue;
							if(method.MethodKind != MethodKind.Ordinary) continue;
							if(method.IsStatic != staticOnly) continue;
							if(!IsMemberAccessible(method, includeProtected, compilation, withinType)) continue;
							if(RoslynSymbolMapper.IsGeneratedMemberName(method.Name)) continue;
							if(RoslynSymbolMapper.TryMapMember(method, out var methodInfo) && IsKindAllowed(methodInfo.kind, setting)) {
								names.Add(methodInfo.name);
								result.Add(methodInfo);
							}
							break;
						case IEventSymbol ev:
							if(!IsMemberTypeAllowed(setting, MemberTypes.Event)) continue;
							if(ev.IsStatic != staticOnly) continue;
							if(!IsMemberAccessible(ev, includeProtected, compilation, withinType)) continue;
							if(RoslynSymbolMapper.TryMapMember(ev, out var eventInfo) && IsKindAllowed(eventInfo.kind, setting)) {
								names.Add(eventInfo.name);
								result.Add(eventInfo);
							}
							break;
						case INamedTypeSymbol nestedType:
							if(!IsMemberTypeAllowed(setting, MemberTypes.NestedType)) continue;
							if(!staticOnly) continue;
							if(!RoslynSymbolMapper.IsCompletableType(nestedType)) continue;
							if(RoslynSymbolMapper.TryMapTypeOrNamespace(nestedType, out var nestedInfo) && IsKindAllowed(nestedInfo.kind, setting)) {
								names.Add(nestedInfo.name);
								result.Add(nestedInfo);
							}
							break;
					}
				}
				if(current is INamedTypeSymbol namedType) {
					if(namedType.BaseType != null) {
						queue.Enqueue(namedType.BaseType);
					}
					foreach(var iface in namedType.Interfaces) {
						queue.Enqueue(iface);
					}
					foreach(var iface in namedType.AllInterfaces) {
						queue.Enqueue(iface);
					}
				}
			}
		}

		private static IEnumerable<ISymbol> GetSafeMembers(ITypeSymbol type) {
			try {
				return type.GetMembers();
			}
			catch {
				return Array.Empty<ISymbol>();
			}
		}

		private static bool IsMemberAccessible(ISymbol member, bool includeProtected, CSharpCompilation compilation, INamedTypeSymbol withinType) {
			if(member == null) {
				return false;
			}
			if(member.DeclaredAccessibility == Accessibility.Public) {
				return true;
			}
			if(compilation != null && withinType != null) {
				try {
					return compilation.IsSymbolAccessibleWithin(member, withinType);
				} catch { }
			}
			if(!includeProtected) {
				return false;
			}
			return member.DeclaredAccessibility == Accessibility.Protected ||
				member.DeclaredAccessibility == Accessibility.ProtectedOrInternal;
		}

		private static string GetCompletionKey(CompletionInfo info) {
			if(info.kind == CompletionKind.Type && info.genericArity > 0) {
				return info.name + "`" + info.genericArity;
			}
			return info.name;
		}

		private static void SortCompletions(List<CompletionInfo> result, string prefix) {
			prefix = prefix ?? string.Empty;
			result.Sort((x, y) => {
				int cmp = GetCompletionRank(x, prefix).CompareTo(GetCompletionRank(y, prefix));
				if(cmp != 0) {
					return cmp;
				}
				cmp = string.Compare(x.name, y.name, StringComparison.OrdinalIgnoreCase);
				if(cmp != 0) {
					return cmp;
				}
				int kindCompare = x.kind.CompareTo(y.kind);
				if(kindCompare != 0) {
					return kindCompare;
				}
				return x.genericArity.CompareTo(y.genericArity);
			});
		}

		private static int GetCompletionRank(CompletionInfo info, string prefix) {
			int matchRank;
			if(prefix.Length > 0 && string.Equals(info.name, prefix, StringComparison.Ordinal)) {
				matchRank = 0;
			}
			else if(prefix.Length > 0 && info.name.StartsWith(prefix, StringComparison.Ordinal)) {
				matchRank = 1;
			}
			else if(info.name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) {
				matchRank = 2;
			}
			else {
				matchRank = 3;
			}
			bool isUNode = ((int)(info.kind & (CompletionKind.uNodeVariable |
				CompletionKind.uNodeProperty |
				CompletionKind.uNodeFunction |
				CompletionKind.uNodeLocalVariable |
				CompletionKind.uNodeParameter))) != 0;
			return matchRank * 4 + (isUNode ? 0 : 1);
		}

		private static void AddNamespaceMembers(INamespaceSymbol namespaceSymbol, string prefix, CompletionEvaluator.CompletionSetting setting, List<CompletionInfo> result, HashSet<string> names, CancellationToken cancellationToken) {
			foreach(var member in namespaceSymbol.GetMembers()) {
				cancellationToken.ThrowIfCancellationRequested();
				if(member == null || string.IsNullOrEmpty(member.Name)) {
					continue;
				}
				if(!member.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) {
					continue;
				}
				if(member is INamespaceSymbol childNamespace) {
					if(!setting.validCompletionKind.HasFlags(CompletionKind.Namespace)) {
						continue;
					}
					if(RoslynSymbolMapper.TryMapTypeOrNamespace(childNamespace, out var namespaceInfo) && names.Add(namespaceInfo.name)) {
						result.Add(namespaceInfo);
					}
				}
				else if(member is INamedTypeSymbol namedType) {
					if(!setting.validCompletionKind.HasFlags(CompletionKind.Type)) {
						continue;
					}
					if(!RoslynSymbolMapper.IsCompletableType(namedType)) {
						continue;
					}
					if(RoslynSymbolMapper.TryMapTypeOrNamespace(namedType, out var typeInfo) && names.Add(GetCompletionKey(typeInfo))) {
						result.Add(typeInfo);
					}
				}
			}
		}

		private static void AddExtensionMethods(CSharpCompilation compilation, ITypeSymbol receiverType, string prefix, CompletionEvaluator.CompletionSetting setting, List<CompletionInfo> result, HashSet<string> names, CancellationToken cancellationToken) {
			if(setting == null || !setting.validCompletionKind.HasFlags(CompletionKind.Method)) {
				return;
			}
			try {
				foreach(var ns in GetNamespaces(setting)) {
					var namespaceSymbol = ResolveNamespace(compilation, ns);
					if(namespaceSymbol == null) {
						continue;
					}
					foreach(var typeSymbol in namespaceSymbol.GetTypeMembers()) {
						cancellationToken.ThrowIfCancellationRequested();
						if(!typeSymbol.IsStatic || typeSymbol.DeclaredAccessibility != Accessibility.Public) {
							continue;
						}
						foreach(var member in GetSafeMembers(typeSymbol)) {
							if(!(member is IMethodSymbol method) || !method.IsExtensionMethod || !method.IsStatic) {
								continue;
							}
							if(method.DeclaredAccessibility != Accessibility.Public) {
								continue;
							}
							if(!method.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) {
								continue;
							}
							if(names.Contains(method.Name)) {
								continue;
							}
							if(method.Parameters.Length == 0) {
								continue;
							}
							try {
								if(!compilation.ClassifyConversion(receiverType, method.Parameters[0].Type).IsImplicit) {
									continue;
								}
							}
							catch {
								continue;
							}
							if(RoslynSymbolMapper.TryMapMember(method, out var methodInfo) && IsKindAllowed(methodInfo.kind, setting)) {
								names.Add(methodInfo.name);
								result.Add(methodInfo);
							}
						}
					}
				}
			}
			catch { }
		}

		private static INamespaceSymbol ResolveNamespace(Compilation compilation, string name) {
			if(string.IsNullOrEmpty(name)) {
				return null;
			}
			INamespaceSymbol current = compilation.GlobalNamespace;
			foreach(var part in name.Split('.')) {
				INamespaceSymbol next = null;
				foreach(var member in current.GetNamespaceMembers()) {
					if(member.Name == part) {
						next = member;
						break;
					}
				}
				if(next == null) {
					return null;
				}
				current = next;
			}
			return current;
		}

		private static bool IsKindAllowed(CompletionKind kind, CompletionEvaluator.CompletionSetting setting) {
			return kind != CompletionKind.None && (setting.validCompletionKind & kind) == kind;
		}

		private static void AddKeywordCompletions(string prefix, CompletionEvaluator.CompletionSetting setting, List<CompletionInfo> result, HashSet<string> names) {
			if(string.IsNullOrEmpty(prefix) || !setting.validCompletionKind.HasFlags(CompletionKind.Keyword)) {
				return;
			}
			foreach(var keyword in RoslynSymbolMapper.GetKeywordCompletions(prefix.ToLowerInvariant(), setting)) {
				if(names.Add(keyword.name)) {
					result.Add(keyword);
				}
			}
		}

		private static bool TryGetTypeContainer(SemanticModel model, IdentifierNameSyntax placeholder, out INamespaceOrTypeSymbol container) {
			container = null;
			if(!(placeholder.Parent is QualifiedNameSyntax qualifiedName) || qualifiedName.Right != placeholder) {
				return true;
			}
			var left = qualifiedName.Left;
			var symbol = model.GetSymbolInfo(left).Symbol ?? model.GetTypeInfo(left).Type;
			if(symbol is IAliasSymbol alias) {
				symbol = alias.Target;
			}
			container = symbol as INamespaceOrTypeSymbol;
			return container != null;
		}

		private static void AddLookupCompletions(SemanticModel model, int position, INamespaceOrTypeSymbol container, string prefix, CompletionEvaluator.CompletionSetting setting, List<CompletionInfo> result, HashSet<string> names, bool allowGenericTypeDefinitions = false, CancellationToken cancellationToken = default(CancellationToken)) {
			var types = new List<CompletionInfo>();
			var namespaces = new List<CompletionInfo>();
			bool allowType = setting.validCompletionKind.HasFlags(CompletionKind.Type);
			bool allowNamespace = setting.validCompletionKind.HasFlags(CompletionKind.Namespace);
			foreach(var symbol in model.LookupNamespacesAndTypes(position, container)) {
				cancellationToken.ThrowIfCancellationRequested();
				if(symbol is INamedTypeSymbol typeSymbol) {
					if(!allowType) {
						continue;
					}
					if(!allowGenericTypeDefinitions && typeSymbol.Arity > 0) {
						continue;
					}
					if(!typeSymbol.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) {
						continue;
					}
					string typeKey = typeSymbol.Arity > 0 ? typeSymbol.Name + "`" + typeSymbol.Arity : typeSymbol.Name;
					if(names.Contains(typeKey)) {
						continue;
					}
					if(RoslynSymbolMapper.TryMapTypeOrNamespace(typeSymbol, out var info)) {
						names.Add(typeKey);
						types.Add(info);
					}
				}
				else if(symbol is INamespaceSymbol namespaceSymbol) {
					if(!allowNamespace) {
						continue;
					}
					if(!namespaceSymbol.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) {
						continue;
					}
					if(names.Contains(namespaceSymbol.Name)) {
						continue;
					}
					if(RoslynSymbolMapper.TryMapTypeOrNamespace(namespaceSymbol, out var info)) {
						names.Add(info.name);
						namespaces.Add(info);
					}
				}
			}
			result.AddRange(types);
			result.AddRange(namespaces);
		}

		private static string BuildTypeSource(CompletionTextContext context, CompletionEvaluator.CompletionSetting setting) {
			var builder = new StringBuilder();
			foreach(var ns in GetNamespaces(setting)) {
				builder.Append("using global::").Append(ns).AppendLine(";");
			}
			builder.Append("class ").Append(HostClassName).AppendLine(" {");
			builder.Append("    ");
			if(context.qualifier.Length > 0) {
				builder.Append(context.qualifier).Append('.');
			}
			builder.Append(CompletionTextContext.CaretPlaceholder).Append(' ').Append(HostFieldName).AppendLine(";");
			builder.AppendLine("}");
			return builder.ToString();
		}

		private static IEnumerable<string> GetNamespaces(CompletionEvaluator.CompletionSetting setting) {
			IEnumerable<string> namespaces = setting.namespaces;
			if(namespaces == null) {
				namespaces = new[] { "UnityEngine" };
			}
			foreach(var ns in namespaces) {
				if(!string.IsNullOrEmpty(ns) && IsValidQualifier(ns)) {
					yield return ns;
				}
			}
		}

		private static bool IsValidQualifier(string qualifier) {
			if(string.IsNullOrEmpty(qualifier)) {
				return false;
			}
			foreach(var segment in qualifier.Split('.')) {
				if(!RoslynHostSymbols.IsValidIdentifier(segment)) {
					return false;
				}
			}
			return true;
		}
	}
}
