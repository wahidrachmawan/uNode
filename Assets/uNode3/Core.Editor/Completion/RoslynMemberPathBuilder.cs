using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MaxyGames.UNode.Editors {
	/// <summary>
	/// Builds the token path (<see cref="CompletionEvaluator.memberPaths"/>) from a Roslyn analysis.
	/// </summary>
	public static class RoslynMemberPathBuilder {
		/// <summary>
		/// Type completion has no member chain to build.
		/// </summary>
		public static List<CompletionInfo> BuildForTypeContext() {
			return new List<CompletionInfo>();
		}

		/// <summary>
		/// Flattens the user expression around the caret placeholder into the old token layout.
		/// </summary>
		public static List<CompletionInfo> Build(SyntaxTree tree, SemanticModel model, IdentifierNameSyntax placeholder, CompletionTextContext context, RoslynHostSymbols host, CompletionEvaluator.CompletionSetting setting) {
			var result = new List<CompletionInfo>();
			if(placeholder == null) {
				result.Add(CreateNone(context, setting));
				return result;
			}
			SyntaxNode root = FindRoot(placeholder);
			if(root != null) {
				Append(root, result, model, placeholder, context, host, setting);
			}
			int noneIndex = result.FindIndex(item => item.kind == CompletionKind.None);
			if(noneIndex >= 0) {
				result.RemoveRange(noneIndex, result.Count - noneIndex);
			}
			result.Add(CreateNone(context, setting));
			return result;
		}

		private static SyntaxNode FindRoot(IdentifierNameSyntax placeholder) {
			LocalDeclarationStatementSyntax localDeclaration = null;
			foreach(var ancestor in placeholder.Ancestors()) {
				if(ancestor is LocalDeclarationStatementSyntax local) {
					localDeclaration = local;
					break;
				}
			}
			if(localDeclaration != null && localDeclaration.Declaration != null) {
				var declarator = localDeclaration.Declaration.Variables.Count > 0 ? localDeclaration.Declaration.Variables[0] : null;
				if(declarator != null && declarator.Initializer != null && ContainsPlaceholder(declarator.Initializer, placeholder)) {
					return declarator.Initializer.Value;
				}
				if(ContainsPlaceholder(localDeclaration.Declaration.Type, placeholder)) {
					return placeholder;
				}
			}
			foreach(var ancestor in placeholder.Ancestors()) {
				if(ancestor is StatementSyntax statement && !(statement is BlockSyntax)) {
					return statement;
				}
			}
			ExpressionSyntax expression = placeholder;
			while(expression.Parent is ExpressionSyntax parentExpression) {
				expression = parentExpression;
			}
			return expression;
		}

		private static bool ContainsPlaceholder(SyntaxNode node, IdentifierNameSyntax placeholder) {
			return node != null && node.Span.Contains(placeholder.Span);
		}

		private static bool IsPlaceholder(IdentifierNameSyntax node, IdentifierNameSyntax placeholder) {
			return node != null && node.Span == placeholder.Span;
		}

		private static bool IsSyntheticAfterCaret(SyntaxToken token, IdentifierNameSyntax placeholder) {
			return token.SpanStart >= placeholder.Span.End;
		}

		private static void Append(SyntaxNode node, List<CompletionInfo> result, SemanticModel model, IdentifierNameSyntax placeholder, CompletionTextContext context, RoslynHostSymbols host, CompletionEvaluator.CompletionSetting setting) {
			if(node == null) {
				return;
			}
			if(node is IdentifierNameSyntax placeholderCheck && IsPlaceholder(placeholderCheck, placeholder)) {
				result.Add(CreateNone(context, setting));
				return;
			}
			switch(node) {
				case ParenthesizedExpressionSyntax parenthesized:
					result.Add(CreateSymbol("(", setting));
					Append(parenthesized.Expression, result, model, placeholder, context, host, setting);
					if(!IsSyntheticAfterCaret(parenthesized.CloseParenToken, placeholder)) {
						result.Add(CreateSymbol(")", setting));
					}
					break;
				case MemberAccessExpressionSyntax memberAccess:
					Append(memberAccess.Expression, result, model, placeholder, context, host, setting);
					AppendName(memberAccess.Name, result, model, placeholder, context, host, setting);
					break;
				case ConditionalAccessExpressionSyntax conditionalAccess:
					Append(conditionalAccess.Expression, result, model, placeholder, context, host, setting);
					if(conditionalAccess.WhenNotNull != null) {
						Append(conditionalAccess.WhenNotNull, result, model, placeholder, context, host, setting);
					}
					break;
				case MemberBindingExpressionSyntax memberBinding:
					AppendName(memberBinding.Name, result, model, placeholder, context, host, setting);
					break;
				case ElementBindingExpressionSyntax elementBinding:
					result.Add(CreateSymbol("[", setting));
					AppendArguments(elementBinding.ArgumentList.Arguments, result, model, placeholder, context, host, setting);
					if(!IsSyntheticAfterCaret(elementBinding.ArgumentList.CloseBracketToken, placeholder)) {
						result.Add(CreateSymbol("]", setting));
					}
					break;
				case TupleExpressionSyntax tupleExpression:
					result.Add(CreateSymbol("(", setting));
					for(int i = 0; i < tupleExpression.Arguments.Count; i++) {
						if(i > 0) {
							result.Add(CreateSymbol(",", setting));
						}
						Append(tupleExpression.Arguments[i].Expression, result, model, placeholder, context, host, setting);
					}
					if(!IsSyntheticAfterCaret(tupleExpression.CloseParenToken, placeholder)) {
						result.Add(CreateSymbol(")", setting));
					}
					break;
				case IsPatternExpressionSyntax isPatternExpression:
					Append(isPatternExpression.Expression, result, model, placeholder, context, host, setting);
					result.Add(CreateKeyword("is", KeywordKind.Is, setting));
					AppendPattern(isPatternExpression.Pattern, result, model, placeholder, context, host, setting);
					break;
				case InvocationExpressionSyntax invocation:
					Append(invocation.Expression, result, model, placeholder, context, host, setting);
					result.Add(CreateSymbol("(", setting));
					if(invocation.ArgumentList != null) {
						AppendArguments(invocation.ArgumentList.Arguments, result, model, placeholder, context, host, setting);
						if(!IsSyntheticAfterCaret(invocation.ArgumentList.CloseParenToken, placeholder)) {
							result.Add(CreateSymbol(")", setting));
						}
					}
					break;
				case ElementAccessExpressionSyntax elementAccess:
					Append(elementAccess.Expression, result, model, placeholder, context, host, setting);
					result.Add(CreateSymbol("[", setting));
					if(elementAccess.ArgumentList != null) {
						AppendArguments(elementAccess.ArgumentList.Arguments, result, model, placeholder, context, host, setting);
						if(!IsSyntheticAfterCaret(elementAccess.ArgumentList.CloseBracketToken, placeholder)) {
							result.Add(CreateSymbol("]", setting));
						}
					}
					break;
				case GenericNameSyntax genericName:
					AddAndAppendGenericName(genericName, result, model, placeholder, context, host, setting);
					break;
				case IdentifierNameSyntax identifierName:
					AddIdentifier(identifierName, result, model, placeholder, context, host, setting);
					break;
				case PredefinedTypeSyntax predefinedType:
					AddPredefinedType(predefinedType, result, setting);
					break;
				case LiteralExpressionSyntax literal:
					AddLiteral(literal, result, model, setting);
					break;
				case ThisExpressionSyntax _:
					result.Add(new CompletionInfo() {
						name = "this",
						kind = CompletionKind.Keyword,
						keywordKind = KeywordKind.This,
						targetObject = setting != null ? setting.owner : null,
						targetOwner = setting != null ? setting.UnityObject : null,
					});
					break;
				case BaseExpressionSyntax _:
					result.Add(new CompletionInfo() {
						name = "base",
						kind = CompletionKind.Keyword,
						keywordKind = KeywordKind.None,
						targetObject = setting != null ? setting.owner : null,
						targetOwner = setting != null ? setting.UnityObject : null,
					});
					break;
				case BinaryExpressionSyntax binary:
					Append(binary.Left, result, model, placeholder, context, host, setting);
					if(binary.Kind() == SyntaxKind.AsExpression) {
						result.Add(CreateKeyword("as", KeywordKind.As, setting));
					}
					else if(binary.Kind() == SyntaxKind.IsExpression) {
						result.Add(CreateKeyword("is", KeywordKind.Is, setting));
					}
					else {
						result.Add(CreateSymbol(binary.OperatorToken.Text, setting));
					}
					Append(binary.Right, result, model, placeholder, context, host, setting);
					break;
				case AssignmentExpressionSyntax assignment:
					Append(assignment.Left, result, model, placeholder, context, host, setting);
					result.Add(CreateSymbol(assignment.OperatorToken.Text, setting));
					Append(assignment.Right, result, model, placeholder, context, host, setting);
					break;
				case PrefixUnaryExpressionSyntax prefixUnary:
					result.Add(CreateSymbol(prefixUnary.OperatorToken.Text, setting));
					Append(prefixUnary.Operand, result, model, placeholder, context, host, setting);
					break;
				case PostfixUnaryExpressionSyntax postfixUnary:
					Append(postfixUnary.Operand, result, model, placeholder, context, host, setting);
					result.Add(CreateSymbol(postfixUnary.OperatorToken.Text, setting));
					break;
				case SimpleLambdaExpressionSyntax simpleLambda:
					result.Add(CreateSymbol("=>", setting));
					if(simpleLambda.Body != null && ContainsPlaceholder(simpleLambda.Body, placeholder)) {
						Append(simpleLambda.Body, result, model, placeholder, context, host, setting);
					}
					break;
				case ParenthesizedLambdaExpressionSyntax parenthesizedLambda:
					result.Add(CreateSymbol("(", setting));
					for(int i = 0; i < parenthesizedLambda.ParameterList.Parameters.Count; i++) {
						if(i > 0) {
							result.Add(CreateSymbol(",", setting));
						}
						var parameter = parenthesizedLambda.ParameterList.Parameters[i];
						if(parameter.Type != null) {
							AppendType(parameter.Type, result, model, placeholder, context, host, setting);
						}
					}
					result.Add(CreateSymbol(")", setting));
					result.Add(CreateSymbol("=>", setting));
					if(parenthesizedLambda.ExpressionBody != null && ContainsPlaceholder(parenthesizedLambda.ExpressionBody, placeholder)) {
						Append(parenthesizedLambda.ExpressionBody, result, model, placeholder, context, host, setting);
					}
					else if(parenthesizedLambda.Block != null && ContainsPlaceholder(parenthesizedLambda.Block, placeholder)) {
						Append(parenthesizedLambda.Block, result, model, placeholder, context, host, setting);
					}
					break;
				case AwaitExpressionSyntax awaitExpression:
					result.Add(CreateKeyword("await", KeywordKind.Await, setting));
					Append(awaitExpression.Expression, result, model, placeholder, context, host, setting);
					break;
				case ImplicitStackAllocArrayCreationExpressionSyntax stackAllocExpression:
					result.Add(CreateKeyword("stackalloc", KeywordKind.Stackalloc, setting));
					result.Add(CreateSymbol("[", setting));
					result.Add(CreateSymbol("]", setting));
					if(stackAllocExpression.Initializer != null) {
						Append(stackAllocExpression.Initializer, result, model, placeholder, context, host, setting);
					}
					break;
				case QueryExpressionSyntax queryExpression:
					Append(queryExpression.FromClause, result, model, placeholder, context, host, setting);
					if(queryExpression.Body != null) {
						Append(queryExpression.Body, result, model, placeholder, context, host, setting);
					}
					break;
				case QueryBodySyntax queryBody:
					for(int i = 0; i < queryBody.Clauses.Count; i++) {
						Append(queryBody.Clauses[i], result, model, placeholder, context, host, setting);
					}
					if(queryBody.Continuation != null && ContainsPlaceholder(queryBody.Continuation, placeholder)) {
						Append(queryBody.Continuation, result, model, placeholder, context, host, setting);
					}
					break;
				case FromClauseSyntax fromClause:
					result.Add(CreateKeyword("from", KeywordKind.None, setting));
					result.Add(CreateSymbol(fromClause.Identifier.ValueText, setting));
					result.Add(CreateKeyword("in", KeywordKind.In, setting));
					Append(fromClause.Expression, result, model, placeholder, context, host, setting);
					break;
				case LetClauseSyntax letClause:
					result.Add(CreateKeyword("let", KeywordKind.None, setting));
					result.Add(CreateSymbol(letClause.Identifier.ValueText, setting));
					result.Add(CreateSymbol("=", setting));
					Append(letClause.Expression, result, model, placeholder, context, host, setting);
					break;
				case WhereClauseSyntax whereClause:
					result.Add(CreateKeyword("where", KeywordKind.None, setting));
					Append(whereClause.Condition, result, model, placeholder, context, host, setting);
					break;
				case JoinClauseSyntax joinClause:
					result.Add(CreateKeyword("join", KeywordKind.None, setting));
					result.Add(CreateSymbol(joinClause.Identifier.ValueText, setting));
					result.Add(CreateKeyword("in", KeywordKind.In, setting));
					Append(joinClause.InExpression, result, model, placeholder, context, host, setting);
					result.Add(CreateKeyword("on", KeywordKind.None, setting));
					Append(joinClause.LeftExpression, result, model, placeholder, context, host, setting);
					result.Add(CreateKeyword("equals", KeywordKind.None, setting));
					Append(joinClause.RightExpression, result, model, placeholder, context, host, setting);
					if(joinClause.Into != null && ContainsPlaceholder(joinClause.Into, placeholder)) {
						result.Add(CreateKeyword("into", KeywordKind.None, setting));
						result.Add(CreateSymbol(joinClause.Into.Identifier.ValueText, setting));
					}
					break;
				case OrderByClauseSyntax orderByClause:
					result.Add(CreateKeyword("orderby", KeywordKind.None, setting));
					for(int i = 0; i < orderByClause.Orderings.Count; i++) {
						if(i > 0) {
							result.Add(CreateSymbol(",", setting));
						}
						var ordering = orderByClause.Orderings[i];
						Append(ordering.Expression, result, model, placeholder, context, host, setting);
						if(!ordering.AscendingOrDescendingKeyword.IsMissing && ordering.AscendingOrDescendingKeyword.Span.Length > 0) {
							result.Add(CreateKeyword(ordering.AscendingOrDescendingKeyword.Text, KeywordKind.None, setting));
						}
					}
					break;
				case SelectClauseSyntax selectClause:
					result.Add(CreateKeyword("select", KeywordKind.None, setting));
					Append(selectClause.Expression, result, model, placeholder, context, host, setting);
					break;
				case GroupClauseSyntax groupClause:
					result.Add(CreateKeyword("group", KeywordKind.None, setting));
					Append(groupClause.GroupExpression, result, model, placeholder, context, host, setting);
					result.Add(CreateKeyword("by", KeywordKind.None, setting));
					Append(groupClause.ByExpression, result, model, placeholder, context, host, setting);
					break;
				case QueryContinuationSyntax queryContinuation:
					result.Add(CreateKeyword("into", KeywordKind.None, setting));
					result.Add(CreateSymbol(queryContinuation.Identifier.ValueText, setting));
					Append(queryContinuation.Body, result, model, placeholder, context, host, setting);
					break;
				case ConditionalExpressionSyntax conditional:
					Append(conditional.Condition, result, model, placeholder, context, host, setting);
					result.Add(CreateSymbol("?", setting));
					Append(conditional.WhenTrue, result, model, placeholder, context, host, setting);
					result.Add(CreateSymbol(":", setting));
					Append(conditional.WhenFalse, result, model, placeholder, context, host, setting);
					break;
				case ObjectCreationExpressionSyntax creation:
					result.Add(CreateKeyword("new", KeywordKind.New, setting));
					AppendType(creation.Type, result, model, placeholder, context, host, setting);
					try {
						IMethodSymbol ctorSymbol = model.GetSymbolInfo(creation).Symbol as IMethodSymbol;
						if(ctorSymbol == null) {
							var createdType = model.GetTypeInfo(creation.Type).Type as INamedTypeSymbol;
							if(createdType != null) {
								foreach(var ctor in createdType.InstanceConstructors) {
									if(!ctor.IsImplicitlyDeclared) {
										ctorSymbol = ctor;
										break;
									}
								}
							}
						}
						if(ctorSymbol != null && ctorSymbol.MethodKind == MethodKind.Constructor && RoslynSymbolMapper.TryMapMember(ctorSymbol, out var ctorInfo)) {
							result.Add(ctorInfo);
						}
					} catch { }
					if(creation.ArgumentList != null && !creation.ArgumentList.OpenParenToken.IsMissing && !IsSyntheticAfterCaret(creation.ArgumentList.OpenParenToken, placeholder)) {
						result.Add(CreateSymbol("(", setting));
						AppendArguments(creation.ArgumentList.Arguments, result, model, placeholder, context, host, setting);
						if(!IsSyntheticAfterCaret(creation.ArgumentList.CloseParenToken, placeholder)) {
							result.Add(CreateSymbol(")", setting));
						}
					}
					if(creation.Initializer != null) {
						Append(creation.Initializer, result, model, placeholder, context, host, setting);
					}
					break;
				case AnonymousObjectCreationExpressionSyntax anonymousObject:
					result.Add(CreateKeyword("new", KeywordKind.New, setting));
					result.Add(CreateSymbol("{", setting));
					for(int i = 0; i < anonymousObject.Initializers.Count; i++) {
						if(i > 0) {
							result.Add(CreateSymbol(",", setting));
						}
						var declarator = anonymousObject.Initializers[i];
						if(declarator.NameEquals != null) {
							result.Add(CreateSymbol(declarator.NameEquals.Name.Identifier.ValueText, setting));
							result.Add(CreateSymbol("=", setting));
						}
						Append(declarator.Expression, result, model, placeholder, context, host, setting);
					}
					if(!IsSyntheticAfterCaret(anonymousObject.CloseBraceToken, placeholder)) {
						result.Add(CreateSymbol("}", setting));
					}
					break;
				case SwitchExpressionSyntax switchExpression:
					Append(switchExpression.GoverningExpression, result, model, placeholder, context, host, setting);
					result.Add(CreateKeyword("switch", KeywordKind.Switch, setting));
					result.Add(CreateSymbol("{", setting));
					for(int i = 0; i < switchExpression.Arms.Count; i++) {
						if(i > 0) {
							result.Add(CreateSymbol(",", setting));
						}
						var arm = switchExpression.Arms[i];
						AppendPattern(arm.Pattern, result, model, placeholder, context, host, setting);
						if(arm.WhenClause != null && ContainsPlaceholder(arm.WhenClause, placeholder)) {
							result.Add(CreateKeyword("when", KeywordKind.None, setting));
							Append(arm.WhenClause.Condition, result, model, placeholder, context, host, setting);
						}
						result.Add(CreateSymbol("=>", setting));
						Append(arm.Expression, result, model, placeholder, context, host, setting);
					}
					if(!IsSyntheticAfterCaret(switchExpression.CloseBraceToken, placeholder)) {
						result.Add(CreateSymbol("}", setting));
					}
					break;
				case ImplicitObjectCreationExpressionSyntax implicitCreation:
					result.Add(CreateKeyword("new", KeywordKind.New, setting));
					if(implicitCreation.ArgumentList != null && !implicitCreation.ArgumentList.OpenParenToken.IsMissing && !IsSyntheticAfterCaret(implicitCreation.ArgumentList.OpenParenToken, placeholder)) {
						result.Add(CreateSymbol("(", setting));
						AppendArguments(implicitCreation.ArgumentList.Arguments, result, model, placeholder, context, host, setting);
						if(!IsSyntheticAfterCaret(implicitCreation.ArgumentList.CloseParenToken, placeholder)) {
							result.Add(CreateSymbol(")", setting));
						}
					}
					break;
				case ArrayCreationExpressionSyntax arrayCreation:
					result.Add(CreateKeyword("new", KeywordKind.New, setting));
					AppendType(arrayCreation.Type, result, model, placeholder, context, host, setting);
					break;
				case ImplicitArrayCreationExpressionSyntax implicitArrayCreation:
					result.Add(CreateKeyword("new", KeywordKind.New, setting));
					result.Add(CreateSymbol("[", setting));
					result.Add(CreateSymbol("]", setting));
					if(implicitArrayCreation.Initializer != null) {
						Append(implicitArrayCreation.Initializer, result, model, placeholder, context, host, setting);
					}
					break;
				case InitializerExpressionSyntax initializer:
					result.Add(CreateSymbol("{", setting));
					for(int i = 0; i < initializer.Expressions.Count; i++) {
						if(i > 0) {
							result.Add(CreateSymbol(",", setting));
						}
						Append(initializer.Expressions[i], result, model, placeholder, context, host, setting);
					}
					if(!IsSyntheticAfterCaret(initializer.CloseBraceToken, placeholder)) {
						result.Add(CreateSymbol("}", setting));
					}
					break;
				case TypeOfExpressionSyntax typeOfExpression:
					result.Add(CreateKeyword("typeof", KeywordKind.Typeof, setting));
					result.Add(CreateSymbol("(", setting));
					AppendType(typeOfExpression.Type, result, model, placeholder, context, host, setting);
					if(!IsSyntheticAfterCaret(typeOfExpression.CloseParenToken, placeholder)) {
						result.Add(CreateSymbol(")", setting));
					}
					break;
				case CastExpressionSyntax cast:
					result.Add(CreateSymbol("(", setting));
					AppendType(cast.Type, result, model, placeholder, context, host, setting);
					result.Add(CreateSymbol(")", setting));
					Append(cast.Expression, result, model, placeholder, context, host, setting);
					break;
				case DefaultExpressionSyntax defaultExpression:
					result.Add(CreateKeyword("default", KeywordKind.Default, setting));
					result.Add(CreateSymbol("(", setting));
					AppendType(defaultExpression.Type, result, model, placeholder, context, host, setting);
					if(!IsSyntheticAfterCaret(defaultExpression.CloseParenToken, placeholder)) {
						result.Add(CreateSymbol(")", setting));
					}
					break;
				case QualifiedNameSyntax qualifiedName:
					AppendType(qualifiedName, result, model, placeholder, context, host, setting);
					break;
				case IfStatementSyntax ifStatement:
					result.Add(CreateKeyword("if", KeywordKind.If, setting));
					result.Add(CreateSymbol("(", setting));
					if(ifStatement.Condition != null) {
						Append(ifStatement.Condition, result, model, placeholder, context, host, setting);
					}
					if(!IsSyntheticAfterCaret(ifStatement.CloseParenToken, placeholder)) {
						result.Add(CreateSymbol(")", setting));
					}
					if(ifStatement.Statement != null && ContainsPlaceholder(ifStatement.Statement, placeholder)) {
						Append(ifStatement.Statement, result, model, placeholder, context, host, setting);
					}
					break;
				case ReturnStatementSyntax returnStatement:
					result.Add(CreateKeyword("return", KeywordKind.Return, setting));
					if(returnStatement.Expression != null && ContainsPlaceholder(returnStatement.Expression, placeholder)) {
						Append(returnStatement.Expression, result, model, placeholder, context, host, setting);
					}
					else if(ContainsPlaceholder(returnStatement, placeholder)) {
						result.Add(CreateNone(context, setting));
					}
					break;
				case ThrowStatementSyntax throwStatement:
					result.Add(CreateKeyword("throw", KeywordKind.Throw, setting));
					if(throwStatement.Expression != null && ContainsPlaceholder(throwStatement.Expression, placeholder)) {
						Append(throwStatement.Expression, result, model, placeholder, context, host, setting);
					}
					else if(ContainsPlaceholder(throwStatement, placeholder)) {
						result.Add(CreateNone(context, setting));
					}
					break;
				case ExpressionStatementSyntax expressionStatement:
					Append(expressionStatement.Expression, result, model, placeholder, context, host, setting);
					break;
				case WhileStatementSyntax whileStatement:
					result.Add(CreateKeyword("while", KeywordKind.While, setting));
					result.Add(CreateSymbol("(", setting));
					if(whileStatement.Condition != null) {
						Append(whileStatement.Condition, result, model, placeholder, context, host, setting);
					}
					if(!IsSyntheticAfterCaret(whileStatement.CloseParenToken, placeholder)) {
						result.Add(CreateSymbol(")", setting));
					}
					if(whileStatement.Statement != null && ContainsPlaceholder(whileStatement.Statement, placeholder)) {
						Append(whileStatement.Statement, result, model, placeholder, context, host, setting);
					}
					break;
				case ForStatementSyntax forStatement:
					result.Add(CreateKeyword("for", KeywordKind.For, setting));
					result.Add(CreateSymbol("(", setting));
					if(forStatement.Condition != null && ContainsPlaceholder(forStatement.Condition, placeholder)) {
						Append(forStatement.Condition, result, model, placeholder, context, host, setting);
					}
					if(forStatement.Declaration != null && ContainsPlaceholder(forStatement.Declaration, placeholder)) {
						Append(forStatement.Declaration, result, model, placeholder, context, host, setting);
					}
					foreach(var initializer in forStatement.Initializers) {
						if(ContainsPlaceholder(initializer, placeholder)) {
							Append(initializer, result, model, placeholder, context, host, setting);
						}
					}
					foreach(var incrementor in forStatement.Incrementors) {
						if(ContainsPlaceholder(incrementor, placeholder)) {
							Append(incrementor, result, model, placeholder, context, host, setting);
						}
					}
					if(!IsSyntheticAfterCaret(forStatement.CloseParenToken, placeholder)) {
						result.Add(CreateSymbol(")", setting));
					}
					if(forStatement.Statement != null && ContainsPlaceholder(forStatement.Statement, placeholder)) {
						Append(forStatement.Statement, result, model, placeholder, context, host, setting);
					}
					break;
				case ForEachStatementSyntax forEachStatement:
					result.Add(CreateKeyword("foreach", KeywordKind.Foreach, setting));
					result.Add(CreateSymbol("(", setting));
					if(forEachStatement.Expression != null) {
						Append(forEachStatement.Expression, result, model, placeholder, context, host, setting);
					}
					if(!IsSyntheticAfterCaret(forEachStatement.CloseParenToken, placeholder)) {
						result.Add(CreateSymbol(")", setting));
					}
					if(forEachStatement.Statement != null && ContainsPlaceholder(forEachStatement.Statement, placeholder)) {
						Append(forEachStatement.Statement, result, model, placeholder, context, host, setting);
					}
					break;
				case SwitchStatementSyntax switchStatement:
					result.Add(CreateKeyword("switch", KeywordKind.Switch, setting));
					result.Add(CreateSymbol("(", setting));
					if(switchStatement.Expression != null) {
						Append(switchStatement.Expression, result, model, placeholder, context, host, setting);
					}
					if(!IsSyntheticAfterCaret(switchStatement.CloseParenToken, placeholder)) {
						result.Add(CreateSymbol(")", setting));
					}
					break;
				case LockStatementSyntax lockStatement:
					result.Add(CreateKeyword("lock", KeywordKind.Lock, setting));
					result.Add(CreateSymbol("(", setting));
					if(lockStatement.Expression != null) {
						Append(lockStatement.Expression, result, model, placeholder, context, host, setting);
					}
					if(!IsSyntheticAfterCaret(lockStatement.CloseParenToken, placeholder)) {
						result.Add(CreateSymbol(")", setting));
					}
					if(lockStatement.Statement != null && ContainsPlaceholder(lockStatement.Statement, placeholder)) {
						Append(lockStatement.Statement, result, model, placeholder, context, host, setting);
					}
					break;
				case UsingStatementSyntax usingStatement:
					result.Add(CreateKeyword("using", KeywordKind.Using, setting));
					result.Add(CreateSymbol("(", setting));
					if(usingStatement.Expression != null && ContainsPlaceholder(usingStatement.Expression, placeholder)) {
						Append(usingStatement.Expression, result, model, placeholder, context, host, setting);
					}
					if(!IsSyntheticAfterCaret(usingStatement.CloseParenToken, placeholder)) {
						result.Add(CreateSymbol(")", setting));
					}
					if(usingStatement.Statement != null && ContainsPlaceholder(usingStatement.Statement, placeholder)) {
						Append(usingStatement.Statement, result, model, placeholder, context, host, setting);
					}
					break;
				case TryStatementSyntax _:
					result.Add(CreateKeyword("try", KeywordKind.Try, setting));
					break;
				case DoStatementSyntax doStatement:
					result.Add(CreateKeyword("do", KeywordKind.Do, setting));
					if(doStatement.Statement != null && ContainsPlaceholder(doStatement.Statement, placeholder)) {
						Append(doStatement.Statement, result, model, placeholder, context, host, setting);
					}
					break;
				case ArrayTypeSyntax arrayType:
					AppendType(arrayType.ElementType, result, model, placeholder, context, host, setting);
					result.Add(CreateSymbol("[", setting));
					result.Add(CreateSymbol("]", setting));
					break;
				case NullableTypeSyntax nullableType:
					AppendType(nullableType.ElementType, result, model, placeholder, context, host, setting);
					result.Add(CreateSymbol("?", setting));
					break;
				default:
					foreach(var child in node.ChildNodes()) {
						if(ContainsPlaceholder(child, placeholder)) {
							Append(child, result, model, placeholder, context, host, setting);
							return;
						}
					}
					break;
			}
		}

		private static void AppendArguments(SeparatedSyntaxList<ArgumentSyntax> arguments, List<CompletionInfo> result, SemanticModel model, IdentifierNameSyntax placeholder, CompletionTextContext context, RoslynHostSymbols host, CompletionEvaluator.CompletionSetting setting) {
			for(int i = 0; i < arguments.Count; i++) {
				if(i > 0) {
					result.Add(CreateSymbol(",", setting));
				}
				var argument = arguments[i];
				if(argument.Expression != null) {
					Append(argument.Expression, result, model, placeholder, context, host, setting);
				}
				else {
					foreach(var child in argument.ChildNodes()) {
						if(ContainsPlaceholder(child, placeholder)) {
							Append(child, result, model, placeholder, context, host, setting);
							break;
						}
					}
				}
			}
		}

		private static void AppendName(SimpleNameSyntax name, List<CompletionInfo> result, SemanticModel model, IdentifierNameSyntax placeholder, CompletionTextContext context, RoslynHostSymbols host, CompletionEvaluator.CompletionSetting setting) {
			if(name == null) {
				return;
			}
			if(name is IdentifierNameSyntax identifierName) {
				AddIdentifier(identifierName, result, model, placeholder, context, host, setting);
			}
			else if(name is GenericNameSyntax genericName) {
				AddAndAppendGenericName(genericName, result, model, placeholder, context, host, setting);
			}
			else {
				result.Add(CreateNone(context, setting));
			}
		}

		private static void AddAndAppendGenericName(GenericNameSyntax genericName, List<CompletionInfo> result, SemanticModel model, IdentifierNameSyntax placeholder, CompletionTextContext context, RoslynHostSymbols host, CompletionEvaluator.CompletionSetting setting) {
			ISymbol symbol = null;
			try {
				symbol = model.GetSymbolInfo(genericName).Symbol;
			}
			catch { }
			bool added = false;
			if(host != null && symbol != null && host.TryGetMapping(symbol, out var hostInfo)) {
				result.Add(hostInfo);
				added = true;
			}
			else if(symbol != null && RoslynSymbolMapper.TryMapMember(symbol, out var memberInfo, true)) {
				result.Add(memberInfo);
				added = true;
			}
			if(!added) {
				var typeInfo = model.GetTypeInfo(genericName).Type;
				if(typeInfo != null && !(typeInfo is IErrorTypeSymbol) && RoslynSymbolMapper.TryMapMember(typeInfo, out var typeMemberInfo, true)) {
					result.Add(typeMemberInfo);
				}
				else {
					result.Add(CreateNone(context, setting));
				}
			}
			if(genericName.TypeArgumentList != null) {
				AppendTypeArguments(genericName.TypeArgumentList, result, model, placeholder, context, host, setting);
			}
		}

		private static void AppendTypeArguments(TypeArgumentListSyntax typeArguments, List<CompletionInfo> result, SemanticModel model, IdentifierNameSyntax placeholder, CompletionTextContext context, RoslynHostSymbols host, CompletionEvaluator.CompletionSetting setting) {
			result.Add(CreateSymbol("<", setting));
			for(int i = 0; i < typeArguments.Arguments.Count; i++) {
				if(i > 0) {
					result.Add(CreateSymbol(",", setting));
				}
				AppendType(typeArguments.Arguments[i], result, model, placeholder, context, host, setting);
			}
			if(!IsSyntheticAfterCaret(typeArguments.GreaterThanToken, placeholder)) {
				result.Add(CreateSymbol(">", setting));
			}
		}

		private static void AddIdentifier(IdentifierNameSyntax identifierName, List<CompletionInfo> result, SemanticModel model, IdentifierNameSyntax placeholder, CompletionTextContext context, RoslynHostSymbols host, CompletionEvaluator.CompletionSetting setting) {
			if(IsPlaceholder(identifierName, placeholder)) {
				result.Add(CreateNone(context, setting));
				return;
			}
			ISymbol symbol = null;
			SymbolInfo symbolInfo = default;
			try {
				symbolInfo = model.GetSymbolInfo(identifierName);
				symbol = symbolInfo.Symbol;
			}
			catch { }
			if(symbol is IAliasSymbol alias) {
				symbol = alias.Target;
			}
			if(symbol == null) {
				if(TryAddCandidateSymbols(symbolInfo.CandidateSymbols, result, host)) {
					return;
				}
				if(identifierName.Parent is MemberAccessExpressionSyntax memberAccess && memberAccess.Name == identifierName) {
					try {
						var accessInfo = model.GetSymbolInfo(memberAccess);
						if(TryAddCandidateSymbols(accessInfo.CandidateSymbols, result, host)) {
							return;
						}
					}
					catch { }
				}
				if(RoslynSymbolMapper.TryCreateTypeKeyword(identifierName.Identifier.ValueText, out var keyword)) {
					result.Add(keyword);
					return;
				}
				result.Add(CreateNone(context, setting));
				return;
			}
			if(TryAddMappedSymbol(symbol, result, host)) {
				return;
			}
			result.Add(CreateNone(context, setting));
		}

		private static bool TryAddMappedSymbol(ISymbol symbol, List<CompletionInfo> result, RoslynHostSymbols host) {
			if(symbol is IAliasSymbol alias) {
				symbol = alias.Target;
			}
			if(symbol == null) {
				return false;
			}
			if(host != null && host.TryGetMapping(symbol, out var hostInfo)) {
				result.Add(hostInfo);
				return true;
			}
			if(RoslynSymbolMapper.TryMapTypeOrNamespace(symbol, out var typeInfo)) {
				result.Add(typeInfo);
				return true;
			}
			if(RoslynSymbolMapper.TryMapMember(symbol, out var memberInfo, true)) {
				result.Add(memberInfo);
				return true;
			}
			return false;
		}

		private static bool TryAddCandidateSymbols(System.Collections.Immutable.ImmutableArray<ISymbol> candidates, List<CompletionInfo> result, RoslynHostSymbols host) {
			if(candidates.IsDefaultOrEmpty) {
				return false;
			}
			foreach(var candidate in candidates) {
				if(candidate == null || candidate is IErrorTypeSymbol) {
					continue;
				}
				if(TryAddMappedSymbol(candidate, result, host)) {
					return true;
				}
			}
			return false;
		}

		private static void AppendPattern(PatternSyntax pattern, List<CompletionInfo> result, SemanticModel model, IdentifierNameSyntax placeholder, CompletionTextContext context, RoslynHostSymbols host, CompletionEvaluator.CompletionSetting setting) {
			if(pattern == null || !ContainsPlaceholder(pattern, placeholder)) {
				return;
			}
			switch(pattern) {
				case TypePatternSyntax typePattern:
					AppendType(typePattern.Type, result, model, placeholder, context, host, setting);
					break;
				case DeclarationPatternSyntax declarationPattern:
					AppendType(declarationPattern.Type, result, model, placeholder, context, host, setting);
					if(declarationPattern.Designation is SingleVariableDesignationSyntax singleDesignation && ContainsPlaceholder(singleDesignation, placeholder)) {
						result.Add(new CompletionInfo() {
							name = singleDesignation.Identifier.ValueText,
							kind = CompletionKind.None,
							targetObject = setting != null ? setting.owner : null,
							targetOwner = setting != null ? setting.UnityObject : null,
						});
					}
					break;
				case ConstantPatternSyntax constantPattern:
					Append(constantPattern.Expression, result, model, placeholder, context, host, setting);
					break;
				case BinaryPatternSyntax binaryPattern:
					AppendPattern(binaryPattern.Left, result, model, placeholder, context, host, setting);
					result.Add(CreateKeyword(binaryPattern.OperatorToken.Text, KeywordKind.None, setting));
					AppendPattern(binaryPattern.Right, result, model, placeholder, context, host, setting);
					break;
				case ParenthesizedPatternSyntax parenthesizedPattern:
					result.Add(CreateSymbol("(", setting));
					AppendPattern(parenthesizedPattern.Pattern, result, model, placeholder, context, host, setting);
					if(!IsSyntheticAfterCaret(parenthesizedPattern.CloseParenToken, placeholder)) {
						result.Add(CreateSymbol(")", setting));
					}
					break;
				case RelationalPatternSyntax relationalPattern:
					result.Add(CreateSymbol(relationalPattern.OperatorToken.Text, setting));
					Append(relationalPattern.Expression, result, model, placeholder, context, host, setting);
					break;
				case ListPatternSyntax listPattern:
					result.Add(CreateSymbol("[", setting));
					for(int i = 0; i < listPattern.Patterns.Count; i++) {
						if(i > 0) {
							result.Add(CreateSymbol(",", setting));
						}
						AppendPattern(listPattern.Patterns[i], result, model, placeholder, context, host, setting);
					}
					if(!IsSyntheticAfterCaret(listPattern.CloseBracketToken, placeholder)) {
						result.Add(CreateSymbol("]", setting));
					}
					break;
				case SlicePatternSyntax slicePattern:
					result.Add(CreateSymbol("..", setting));
					if(slicePattern.Pattern != null) {
						AppendPattern(slicePattern.Pattern, result, model, placeholder, context, host, setting);
					}
					break;
				case RecursivePatternSyntax recursivePattern:
					if(recursivePattern.Type != null && ContainsPlaceholder(recursivePattern.Type, placeholder)) {
						AppendType(recursivePattern.Type, result, model, placeholder, context, host, setting);
					}
					if(recursivePattern.PositionalPatternClause != null && ContainsPlaceholder(recursivePattern.PositionalPatternClause, placeholder)) {
						result.Add(CreateSymbol("(", setting));
						var positional = recursivePattern.PositionalPatternClause.Subpatterns;
						for(int i = 0; i < positional.Count; i++) {
							if(i > 0) {
								result.Add(CreateSymbol(",", setting));
							}
							AppendPattern(positional[i].Pattern, result, model, placeholder, context, host, setting);
						}
						result.Add(CreateSymbol(")", setting));
					}
					if(recursivePattern.PropertyPatternClause != null && ContainsPlaceholder(recursivePattern.PropertyPatternClause, placeholder)) {
						result.Add(CreateSymbol("{", setting));
						var properties = recursivePattern.PropertyPatternClause.Subpatterns;
						for(int i = 0; i < properties.Count; i++) {
							if(i > 0) {
								result.Add(CreateSymbol(",", setting));
							}
							var subpattern = properties[i];
							if(subpattern.NameColon != null) {
								result.Add(new CompletionInfo() {
									name = subpattern.NameColon.Name.Identifier.ValueText,
									kind = CompletionKind.None,
									targetObject = setting != null ? setting.owner : null,
									targetOwner = setting != null ? setting.UnityObject : null,
								});
								result.Add(CreateSymbol(":", setting));
							}
							AppendPattern(subpattern.Pattern, result, model, placeholder, context, host, setting);
						}
						result.Add(CreateSymbol("}", setting));
					}
					break;
				default:
					foreach(var child in pattern.ChildNodes()) {
						if(ContainsPlaceholder(child, placeholder)) {
							Append(child, result, model, placeholder, context, host, setting);
							return;
						}
					}
					break;
			}
		}

		private static void AppendType(TypeSyntax type, List<CompletionInfo> result, SemanticModel model, IdentifierNameSyntax placeholder, CompletionTextContext context, RoslynHostSymbols host, CompletionEvaluator.CompletionSetting setting) {
			if(type == null) {
				return;
			}
			if(type is IdentifierNameSyntax identifierName) {
				if(IsPlaceholder(identifierName, placeholder)) {
					result.Add(CreateNone(context, setting));
					return;
				}
				if(RoslynSymbolMapper.TryCreateTypeKeyword(identifierName.Identifier.ValueText, out var keyword)) {
					result.Add(keyword);
					return;
				}
				AddIdentifier(identifierName, result, model, placeholder, context, host, setting);
			}
			else if(type is PredefinedTypeSyntax predefinedType) {
				AddPredefinedType(predefinedType, result, setting);
			}
			else if(type is QualifiedNameSyntax qualifiedName) {
				ISymbol qualifiedSymbol = null;
				try {
					qualifiedSymbol = model.GetSymbolInfo(qualifiedName).Symbol;
				}
				catch { }
				bool added = false;
				if(qualifiedSymbol is ITypeSymbol qualifiedType && RoslynSymbolMapper.TryMapMember(qualifiedType, out var qualifiedTypeInfo, true)) {
					result.Add(qualifiedTypeInfo);
					added = true;
				}
				else if(qualifiedSymbol is INamespaceSymbol && RoslynSymbolMapper.TryMapTypeOrNamespace(qualifiedSymbol, out var qualifiedNamespaceInfo)) {
					result.Add(qualifiedNamespaceInfo);
					added = true;
				}
				if(!added) {
					AppendType(qualifiedName.Left, result, model, placeholder, context, host, setting);
					AppendType(qualifiedName.Right, result, model, placeholder, context, host, setting);
				}
			}
			else if(type is AliasQualifiedNameSyntax aliasQualified) {
				AppendType(aliasQualified.Name, result, model, placeholder, context, host, setting);
			}
			else if(type is GenericNameSyntax genericName) {
				if(genericName.Identifier.SpanStart == placeholder.SpanStart && genericName.Identifier.Span.End == placeholder.Span.End) {
					result.Add(CreateNone(context, setting));
				}
				else {
					ISymbol symbol = null;
					try {
						symbol = model.GetSymbolInfo(genericName).Symbol;
					}
					catch { }
					ITypeSymbol typeSymbol = symbol as ITypeSymbol ?? model.GetTypeInfo(genericName).Type;
					bool added = false;
					if(typeSymbol != null && !(typeSymbol is IErrorTypeSymbol) && RoslynSymbolMapper.TryMapMember(typeSymbol, out var info, true)) {
						result.Add(info);
						added = true;
					}
					if(!added) {
						result.Add(CreateNone(context, setting));
					}
				}
				if(genericName.TypeArgumentList != null) {
					AppendTypeArguments(genericName.TypeArgumentList, result, model, placeholder, context, host, setting);
				}
			}
			else if(type is ArrayTypeSyntax arrayType) {
				AppendType(arrayType.ElementType, result, model, placeholder, context, host, setting);
				result.Add(CreateSymbol("[", setting));
				result.Add(CreateSymbol("]", setting));
			}
			else if(type is NullableTypeSyntax nullableType) {
				AppendType(nullableType.ElementType, result, model, placeholder, context, host, setting);
				result.Add(CreateSymbol("?", setting));
			}
			else if(type is PointerTypeSyntax pointerType) {
				AppendType(pointerType.ElementType, result, model, placeholder, context, host, setting);
				result.Add(CreateSymbol("*", setting));
			}
			else if(type is RefTypeSyntax refType) {
				AppendType(refType.Type, result, model, placeholder, context, host, setting);
			}
			else if(type is TupleTypeSyntax tupleType) {
				result.Add(CreateSymbol("(", setting));
				for(int i = 0; i < tupleType.Elements.Count; i++) {
					if(i > 0) {
						result.Add(CreateSymbol(",", setting));
					}
					AppendType(tupleType.Elements[i].Type, result, model, placeholder, context, host, setting);
				}
				result.Add(CreateSymbol(")", setting));
			}
		}

		private static void AddPredefinedType(PredefinedTypeSyntax predefinedType, List<CompletionInfo> result, CompletionEvaluator.CompletionSetting setting) {
			string text = predefinedType.Keyword.ValueText;
			if(RoslynSymbolMapper.TryCreateTypeKeyword(text, out var keyword)) {
				result.Add(keyword);
			}
			else {
				result.Add(new CompletionInfo() {
					name = text,
					kind = CompletionKind.Keyword,
					keywordKind = RoslynSymbolMapper.GetKeywordKind(text),
					targetOwner = setting != null ? setting.UnityObject : null,
				});
			}
		}

		private static void AddLiteral(LiteralExpressionSyntax literal, List<CompletionInfo> result, SemanticModel model, CompletionEvaluator.CompletionSetting setting) {
			ITypeSymbol literalType = null;
			Type type = null;
			try {
				literalType = model.GetTypeInfo(literal).Type;
			}
			catch { }
			if(literalType == null) {
				switch(literal.Kind()) {
					case SyntaxKind.StringLiteralExpression:
						type = typeof(string);
						break;
					case SyntaxKind.CharacterLiteralExpression:
						type = typeof(char);
						break;
					case SyntaxKind.TrueLiteralExpression:
					case SyntaxKind.FalseLiteralExpression:
						type = typeof(bool);
						break;
					default:
						type = typeof(int);
						break;
				}
			}
			else if(literalType.TypeKind != TypeKind.Error) {
				try {
					type = RoslynUtility.GetTypeFromTypeSymbol(literalType);
				}
				catch { }
			}
			result.Add(new CompletionInfo() {
				name = literal.Token.Text,
				kind = CompletionKind.Literal,
				member = type,
				targetOwner = setting != null ? setting.UnityObject : null,
			});
		}

		private static CompletionInfo CreateNone(CompletionTextContext context, CompletionEvaluator.CompletionSetting setting) {
			return new CompletionInfo() {
				name = context != null ? (context.prefix ?? string.Empty) : string.Empty,
				kind = CompletionKind.None,
				targetObject = setting != null ? setting.owner : null,
				targetOwner = setting != null ? setting.UnityObject : null,
			};
		}

		private static CompletionInfo CreateSymbol(string name, CompletionEvaluator.CompletionSetting setting) {
			return new CompletionInfo() {
				name = name,
				kind = CompletionKind.Symbol,
				targetObject = setting != null ? setting.owner : null,
				targetOwner = setting != null ? setting.UnityObject : null,
			};
		}

		private static CompletionInfo CreateKeyword(string name, KeywordKind keywordKind, CompletionEvaluator.CompletionSetting setting) {
			return new CompletionInfo() {
				name = name,
				kind = CompletionKind.Keyword,
				keywordKind = keywordKind,
				targetObject = setting != null ? setting.owner : null,
				targetOwner = setting != null ? setting.UnityObject : null,
			};
		}
	}
}
