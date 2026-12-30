using System;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace MaxyGames.UNode.Editors {
	/// <summary>
	/// The text context of completion input, split into qualifier/prefix and host wrapper information.
	/// </summary>
	public class CompletionTextContext {
		/// <summary>
		/// Placeholder identifier placed at the caret in the synthetic source.
		/// </summary>
		public const string CaretPlaceholder = "__UNodeAutoCompleteCaret";

		public string input;
		public int caretIndex = -1;
		/// <summary>
		/// The namespace or type qualifier before the last '.', or empty.
		/// </summary>
		public string qualifier;
		/// <summary>
		/// The partial identifier being typed.
		/// </summary>
		public string prefix;
		// Expression context data.
		/// <summary>
		/// The user text before the caret without the trailing partial identifier.
		/// </summary>
		public string body;
		/// <summary>
		/// Text after the caret, with any continuation of the current identifier removed.
		/// </summary>
		public string trailingText = string.Empty;
		/// <summary>
		/// True when the text is a statement that must be wrapped directly in a method body.
		/// </summary>
		public bool useStatementWrapper;
		public int openParens;
		public int openBrackets;
		public int openBraces;
		public int openAngles;
		/// <summary>
		/// The complete literal token at the end of the text, if any.
		/// </summary>
		public string trailingLiteral;

		/// <summary>
		/// Builds a type completion context from the input text.
		/// </summary>
		public static CompletionTextContext ForTypeContext(string input, int caretIndex = -1) {
			var context = new CompletionTextContext();
			context.input = input ?? string.Empty;
			context.caretIndex = ClampCaretIndex(context.input, caretIndex);
			string text = context.input.Substring(0, context.caretIndex).Trim();
			if(text.IndexOf("global::", StringComparison.Ordinal) >= 0) {
				text = text.Replace("global::", string.Empty);
			}
			int depth = 0;
			int segmentStart = 0;
			bool insideString = false;
			bool insideChar = false;
			for(int i = 0; i < text.Length; i++) {
				char c = text[i];
				if(insideString) {
					if(c == '"')
						insideString = false;
					continue;
				}
				if(insideChar) {
					if(c == '\'')
						insideChar = false;
					continue;
				}
				if(c == '"') {
					insideString = true;
					continue;
				}
				if(c == '\'') {
					insideChar = true;
					continue;
				}
				if(c == '<') {
					depth++;
					segmentStart = i + 1;
				} else if(c == '>') {
					if(depth > 0) {
						depth--;
					}
					segmentStart = i + 1;
				} else if(c == ',' && depth > 0) {
					segmentStart = i + 1;
				}
			}
			string segment = text.Substring(segmentStart).Trim();
			int dotIndex = segment.LastIndexOf('.');
			if(dotIndex >= 0) {
				context.qualifier = segment.Substring(0, dotIndex).Trim();
				context.prefix = segment.Substring(dotIndex + 1).Trim();
			} else {
				context.qualifier = string.Empty;
				context.prefix = segment;
			}
			if(context.qualifier.StartsWith("global::", StringComparison.Ordinal)) {
				context.qualifier = context.qualifier.Substring("global::".Length);
			}
			return context;
		}

		/// <summary>
		/// Builds an expression or statement completion context from the input text.
		/// </summary>
		public static CompletionTextContext ForExpressionContext(string input, CompletionEvaluator.CompletionSetting setting, int caretIndex = -1) {
			var context = new CompletionTextContext();
			context.input = input ?? string.Empty;
			context.caretIndex = ClampCaretIndex(context.input, caretIndex);
			string before = context.input.Substring(0, context.caretIndex);
			string after = context.input.Substring(context.caretIndex);
			int holeStart = FindInterpolatedHoleStart(before);
			bool insideInterpolationHole = holeStart >= 0;
			string expressionBefore = insideInterpolationHole ? before.Substring(holeStart) : before;
			int start = GetTrailingIdentifierStart(expressionBefore);
			if(start < expressionBefore.Length) {
				context.prefix = expressionBefore.Substring(start);
				context.body = expressionBefore.Substring(0, start);
			} else {
				context.prefix = string.Empty;
				context.body = expressionBefore;
			}
			int afterStart = 0;
			while(afterStart < after.Length && (char.IsLetterOrDigit(after[afterStart]) || after[afterStart] == '_')) {
				afterStart++;
			}
			context.trailingText = insideInterpolationHole ? string.Empty : after.Substring(afterStart);
			if(context.prefix.Length == 0 && after.Length == 0) {
				string literal = TryGetTrailingLiteral(expressionBefore);
				if(literal != null) {
					context.trailingLiteral = literal;
					context.prefix = literal;
					context.body = expressionBefore.Substring(0, expressionBefore.Length - literal.Length);
				}
			}
			bool allowStatement = setting != null && setting.allowStatement;
			bool allowExpression = setting == null || setting.allowExpression;
			if(allowStatement) {
				if(!allowExpression) {
					context.useStatementWrapper = true;
				} else if(StartsWithStatementKeyword(before.TrimStart())) {
					context.useStatementWrapper = true;
				}
			}
			if(!insideInterpolationHole && IsIncompleteQueryExpression(expressionBefore)) {
				context.trailingText += " select x";
			}
			if(!insideInterpolationHole && expressionBefore.TrimStart().StartsWith("[", StringComparison.Ordinal)) {
				int bracketIndex = context.body.IndexOf('[');
				if(bracketIndex >= 0) {
					context.body = context.body.Substring(0, bracketIndex) + "new[] { " + context.body.Substring(bracketIndex + 1);
				}
				int closingIndex = context.trailingText.IndexOf(']');
				if(closingIndex >= 0) {
					context.trailingText = context.trailingText.Remove(closingIndex, 1);
				}
			}
			CountOpenDelimiters(context.body + context.trailingText, context);
			return context;
		}

		private static bool IsIncompleteQueryExpression(string text) {
			string trimmed = text.TrimStart();
			if(!trimmed.StartsWith("from ", StringComparison.Ordinal) && !trimmed.StartsWith("from\t", StringComparison.Ordinal)) {
				return false;
			}
			return !ContainsQueryTerminator(trimmed);
		}

		private static bool ContainsQueryTerminator(string text) {
			bool inString = false;
			bool escape = false;
			for(int i = 0; i < text.Length; i++) {
				char c = text[i];
				if(inString) {
					if(escape) {
						escape = false;
					} else if(c == '\\') {
						escape = true;
					} else if(c == '"') {
						inString = false;
					}
					continue;
				}
				if(c == '"') {
					inString = true;
					continue;
				}
				if(IsWordAt(text, i, "select") || IsWordAt(text, i, "group")) {
					return true;
				}
			}
			return false;
		}

		private static bool IsWordAt(string text, int index, string word) {
			if(index + word.Length > text.Length) {
				return false;
			}
			if(string.CompareOrdinal(text, index, word, 0, word.Length) != 0) {
				return false;
			}
			if(index > 0 && (char.IsLetterOrDigit(text[index - 1]) || text[index - 1] == '_')) {
				return false;
			}
			if(index + word.Length < text.Length && (char.IsLetterOrDigit(text[index + word.Length]) || text[index + word.Length] == '_')) {
				return false;
			}
			return true;
		}

		private static int FindInterpolatedHoleStart(string text) {
			if(string.IsNullOrEmpty(text)) {
				return -1;
			}
			const int ModeOutside = 0;
			const int ModeString = 1;
			const int ModeChar = 2;
			const int ModeInterpString = 3;
			const int ModeHole = 4;
			const int ModeRawString = 5;
			const int ModeInterpRawString = 6;
			int mode = ModeOutside;
			bool verbatim = false;
			bool escape = false;
			int holeDepth = 0;
			int holeStart = -1;
			int holeReturnMode = ModeInterpString;
			int rawQuoteCount = 0;
			int rawDollarCount = 1;
			for(int i = 0; i < text.Length; i++) {
				char c = text[i];
				if(mode == ModeOutside) {
					if(c == '$') {
						int dollarCount = CountRun(text, i, '$');
						int qIndex = i + dollarCount;
						if(qIndex < text.Length && text[qIndex] == '@') {
							qIndex++;
						}
						if(qIndex < text.Length && text[qIndex] == '"') {
							int quoteCount = CountRun(text, qIndex, '"');
							if(quoteCount >= 3) {
								mode = ModeInterpRawString;
								rawQuoteCount = quoteCount;
								rawDollarCount = dollarCount;
								i = qIndex + quoteCount - 1;
								continue;
							}
							if(dollarCount == 1 && quoteCount == 1) {
								verbatim = qIndex > i + 1 && text[qIndex - 1] == '@';
								mode = ModeInterpString;
								i = qIndex;
								continue;
							}
						}
					} else if(c == '@' && i + 2 < text.Length && text[i + 1] == '$' && text[i + 2] == '"') {
						int quoteCount = CountRun(text, i + 2, '"');
						if(quoteCount >= 3) {
							mode = ModeInterpRawString;
							rawQuoteCount = quoteCount;
							rawDollarCount = 1;
							i = i + 2 + quoteCount - 1;
							continue;
						}
						verbatim = true;
						mode = ModeInterpString;
						i += 2;
						continue;
					} else if(c == '@' && i + 1 < text.Length && text[i + 1] == '"') {
						int quoteCount = CountRun(text, i + 1, '"');
						if(quoteCount >= 3) {
							mode = ModeRawString;
							rawQuoteCount = quoteCount;
							i = i + 1 + quoteCount - 1;
							continue;
						}
						verbatim = true;
						mode = ModeString;
						i++;
						continue;
					} else if(c == '"') {
						int quoteCount = CountRun(text, i, '"');
						if(quoteCount >= 3) {
							mode = ModeRawString;
							rawQuoteCount = quoteCount;
							i += quoteCount - 1;
							continue;
						}
						verbatim = false;
						mode = ModeString;
						continue;
					} else if(c == '\'') {
						mode = ModeChar;
						continue;
					}
					continue;
				}
				if(mode == ModeString) {
					if(escape) {
						escape = false;
					} else if(c == '\\' && !verbatim) {
						escape = true;
					} else if(c == '"') {
						if(verbatim && i + 1 < text.Length && text[i + 1] == '"') {
							i++;
						} else {
							mode = ModeOutside;
						}
					}
					continue;
				}
				if(mode == ModeChar) {
					if(escape) {
						escape = false;
					} else if(c == '\\') {
						escape = true;
					} else if(c == '\'') {
						mode = ModeOutside;
					}
					continue;
				}
				if(mode == ModeRawString) {
					if(c == '"') {
						int quoteCount = CountRun(text, i, '"');
						if(quoteCount >= rawQuoteCount) {
							i += quoteCount - 1;
							mode = ModeOutside;
						}
					}
					continue;
				}
				if(mode == ModeInterpString) {
					if(escape) {
						escape = false;
					} else if(c == '\\' && !verbatim) {
						escape = true;
					} else if(c == '"') {
						if(verbatim && i + 1 < text.Length && text[i + 1] == '"') {
							i++;
						} else {
							mode = ModeOutside;
						}
					} else if(c == '{') {
						if(i + 1 < text.Length && text[i + 1] == '{') {
							i++;
						} else {
							mode = ModeHole;
							holeReturnMode = ModeInterpString;
							holeDepth = 0;
							holeStart = i + 1;
						}
					} else if(c == '}' && i + 1 < text.Length && text[i + 1] == '}') {
						i++;
					}
					continue;
				}
				if(mode == ModeInterpRawString) {
					if(c == '"') {
						int quoteCount = CountRun(text, i, '"');
						if(quoteCount >= rawQuoteCount) {
							i += quoteCount - 1;
							mode = ModeOutside;
						}
					} else if(c == '{') {
						int braceCount = CountRun(text, i, '{');
						if(braceCount >= rawDollarCount) {
							mode = ModeHole;
							holeReturnMode = ModeInterpRawString;
							holeDepth = 0;
							holeStart = i + braceCount;
							i += braceCount - 1;
						}
					}
					continue;
				}
				//ModeHole
				if(c == '"') {
					i = SkipNestedString(text, i, false);
				} else if(c == '@' && i + 1 < text.Length && text[i + 1] == '"') {
					i = SkipNestedString(text, i + 1, true);
				} else if(c == '\'') {
					i = SkipNestedChar(text, i);
				} else if(c == '{') {
					holeDepth++;
				} else if(c == '}') {
					if(holeDepth > 0) {
						holeDepth--;
					} else {
						mode = holeReturnMode;
						holeStart = -1;
					}
				}
			}
			return mode == ModeHole ? holeStart : -1;
		}

		private static int CountRun(string text, int start, char c) {
			int count = 0;
			while(start + count < text.Length && text[start + count] == c) {
				count++;
			}
			return count;
		}

		private static int SkipNestedString(string text, int quoteIndex, bool verbatim) {
			for(int i = quoteIndex + 1; i < text.Length; i++) {
				char c = text[i];
				if(c == '\\' && !verbatim) {
					i++;
				} else if(c == '"') {
					if(verbatim && i + 1 < text.Length && text[i + 1] == '"') {
						i++;
					} else {
						return i;
					}
				}
			}
			return text.Length - 1;
		}

		private static int SkipNestedChar(string text, int quoteIndex) {
			for(int i = quoteIndex + 1; i < text.Length; i++) {
				if(text[i] == '\\') {
					i++;
				} else if(text[i] == '\'') {
					return i;
				}
			}
			return text.Length - 1;
		}

		private static int ClampCaretIndex(string text, int caretIndex) {
			if(caretIndex < 0 || caretIndex > text.Length) {
				return text.Length;
			}
			return caretIndex;
		}

		/// <summary>
		/// Returns the start index of the trailing identifier in the text, or the text length when none exists.
		/// </summary>
		public static int GetTrailingIdentifierStart(string text) {
			return GetTrailingIdentifierStart(text, text != null ? text.Length : 0);
		}

		/// <summary>
		/// Returns the start index of the identifier ending at or before <paramref name="endIndex"/>.
		/// </summary>
		public static int GetTrailingIdentifierStart(string text, int endIndex) {
			if(string.IsNullOrEmpty(text)) {
				return 0;
			}
			if(endIndex < 0 || endIndex > text.Length) {
				endIndex = text.Length;
			}
			int start = endIndex;
			while(start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] == '_')) {
				start--;
			}
			if(start < endIndex && (char.IsLetter(text[start]) || text[start] == '_')) {
				return start;
			}
			return endIndex;
		}

		/// <summary>
		/// Returns the closing suffix needed to balance open delimiters in the body text.
		/// </summary>
		public string GetClosingSuffix() {
			return new string('>', openAngles) +
				new string(']', openBrackets) +
				new string(')', openParens) +
				new string('}', openBraces);
		}

		private static string TryGetTrailingLiteral(string text) {
			if(string.IsNullOrEmpty(text)) {
				return null;
			}
			try {
				SyntaxToken lastToken = default(SyntaxToken);
				foreach(var token in SyntaxFactory.ParseTokens(text)) {
					if(token.Span.Length > 0) {
						lastToken = token;
					}
				}
				if(lastToken.RawKind == 0 || lastToken.Span.End != text.Length) {
					return null;
				}
				if(lastToken.IsKind(SyntaxKind.NumericLiteralToken)) {
					return lastToken.Text;
				}
				if(lastToken.IsKind(SyntaxKind.StringLiteralToken)) {
					if(lastToken.Text.Length < 2 || lastToken.Text[lastToken.Text.Length - 1] != '"') {
						return null;
					}
					return lastToken.Text;
				}
			} catch { }
			return null;
		}

		private static bool StartsWithStatementKeyword(string text) {
			if(string.IsNullOrEmpty(text)) {
				return false;
			}
			int i = 0;
			while(i < text.Length && (char.IsLetter(text[i]) || text[i] == '_')) {
				i++;
			}
			string word = text.Substring(0, i);
			bool hasFollowing = i < text.Length && (char.IsWhiteSpace(text[i]) || text[i] == '(' || text[i] == '{');
			if(!hasFollowing) {
				return false;
			}
			switch(word) {
				case "if":
				case "return":
				case "for":
				case "foreach":
				case "while":
				case "switch":
				case "lock":
				case "using":
				case "try":
				case "throw":
				case "do":
				case "else":
				case "var":
				case "const":
				case "await":
				case "yield":
				case "bool":
				case "byte":
				case "char":
				case "decimal":
				case "double":
				case "float":
				case "int":
				case "long":
				case "object":
				case "sbyte":
				case "short":
				case "string":
				case "uint":
				case "ulong":
				case "ushort":
					return true;
			}
			return false;
		}

		private static void CountOpenDelimiters(string body, CompletionTextContext context) {
			int parens = 0;
			int brackets = 0;
			int braces = 0;
			int angles = 0;
			bool inString = false;
			bool inChar = false;
			bool escape = false;
			for(int i = 0; i < body.Length; i++) {
				char c = body[i];
				if(inString) {
					if(escape) {
						escape = false;
					} else if(c == '\\') {
						escape = true;
					} else if(c == '"') {
						inString = false;
					}
					continue;
				}
				if(inChar) {
					if(escape) {
						escape = false;
					} else if(c == '\\') {
						escape = true;
					} else if(c == '\'') {
						inChar = false;
					}
					continue;
				}
				if(c == '"') {
					inString = true;
					continue;
				}
				if(c == '\'') {
					inChar = true;
					continue;
				}
				switch(c) {
					case '(':
						parens++;
						break;
					case ')':
						if(parens > 0) parens--;
						break;
					case '[':
						brackets++;
						break;
					case ']':
						if(brackets > 0) brackets--;
						break;
					case '{':
						braces++;
						break;
					case '}':
						if(braces > 0) braces--;
						break;
					case '<':
						if(i > 0 && (char.IsLetterOrDigit(body[i - 1]) || body[i - 1] == '_')) {
							angles++;
						}
						break;
					case '>':
						if(angles > 0) angles--;
						break;
				}
			}
			context.openParens = parens;
			context.openBrackets = brackets;
			context.openBraces = braces;
			context.openAngles = angles;
		}
	}
}
