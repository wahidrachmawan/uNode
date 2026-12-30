using System;

namespace MaxyGames.UNode.Editors {
	/// <summary>
	/// Result of applying a completion item to a text buffer.
	/// </summary>
	public struct CompletionInsertionResult {
		public string text;
		public int caretIndex;
		public bool changed;
	}

	/// <summary>
	/// Pure text insertion helper shared by the completion window and external fields.
	/// </summary>
	public static class CompletionInsertion {
		/// <summary>
		/// Applies <paramref name="completion"/> to <paramref name="text"/> at <paramref name="caretIndex"/>.
		/// Replaces the trailing identifier around the caret, preserves suffix text after the identifier,
		/// inserts generic type arguments/indexers with the caret inside them, and never duplicates literals.
		/// </summary>
		public static CompletionInsertionResult Apply(string text, int caretIndex, CompletionInfo completion) {
			text = text ?? string.Empty;
			int caret = ClampCaret(caretIndex, text.Length);
			var result = new CompletionInsertionResult() {
				text = text,
				caretIndex = caret,
				changed = false,
			};
			if(completion == null) {
				return result;
			}
			string oldText = text;
			string completionName = completion.name ?? string.Empty;
			string insertionName = completionName;
			int genericCaretOffset = -1;
			if(completion.kind == CompletionKind.Type && completion.genericArity > 0) {
				insertionName += "<" + new string(',', completion.genericArity - 1) + ">";
				genericCaretOffset = completionName.Length + 1;
			}
			int prefixStart = CompletionTextContext.GetTrailingIdentifierStart(text, caret);
			int prefixEnd = caret;
			while(prefixEnd < text.Length && (char.IsLetterOrDigit(text[prefixEnd]) || text[prefixEnd] == '_')) {
				prefixEnd++;
			}
			if(completion.isIndexer) {
				int dotIndex = prefixStart - 1;
				while(dotIndex >= 0 && char.IsWhiteSpace(text[dotIndex])) {
					dotIndex--;
				}
				if(dotIndex >= 0 && text[dotIndex] == '.') {
					prefixStart = dotIndex;
				}
				insertionName = "[]";
				genericCaretOffset = 1;
			}
			int insertionStart = prefixStart;
			if(completion.kind == CompletionKind.Literal &&
				completion.name != null &&
				text.EndsWith(completion.name, StringComparison.Ordinal) &&
				prefixStart == prefixEnd) {
				//The text is already the literal completion.
			}
			else {
				text = text.Substring(0, prefixStart) + insertionName + text.Substring(prefixEnd);
			}
			int newCaret = insertionStart + (genericCaretOffset >= 0 ? genericCaretOffset : insertionName.Length);
			result.text = text;
			result.caretIndex = ClampCaret(newCaret, text.Length);
			result.changed = !oldText.Equals(text);
			return result;
		}

		private static int ClampCaret(int caret, int length) {
			if(caret < 0 || caret > length) {
				return length;
			}
			return caret;
		}
	}
}
