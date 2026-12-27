using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor;

namespace MaxyGames.UNode.Editors {
	/// <summary>
	/// Stores compilation (Roslyn / generated script) diagnostics and maps them back to graph elements.
	/// Kept separate from the analyzer error store because the periodic analyzer refresh
	/// (uNodeEditor.CheckErrors) clears that store every second.
	/// </summary>
	public static class CompileErrorUtility {
		private static readonly Dictionary<IGraph, Dictionary<UGraphElement, List<ErrorMessage>>> compileErrors =
			new Dictionary<IGraph, Dictionary<UGraphElement, List<ErrorMessage>>>();

		/// <summary>
		/// Raised when compile diagnostics changed.
		/// </summary>
		public static event Action onChanged;

		public static void Clear() {
			if(compileErrors.Count > 0) {
				compileErrors.Clear();
				NotifyChanged();
			}
		}

		public static void Clear(IGraph graph) {
			if(graph != null && compileErrors.Remove(graph)) {
				NotifyChanged();
			}
		}

		public static IEnumerable<ErrorMessage> GetErrors(UGraphElement element) {
			if(element == null)
				return Enumerable.Empty<ErrorMessage>();
			var graph = element.graphContainer;
			if(graph == null)
				return Enumerable.Empty<ErrorMessage>();
			if(compileErrors.TryGetValue(graph, out var map) && map.TryGetValue(element, out var list)) {
				return list;
			}
			return Enumerable.Empty<ErrorMessage>();
		}

		public static IEnumerable<KeyValuePair<UGraphElement, List<ErrorMessage>>> GetErrors(IGraph graph) {
			if(graph != null && compileErrors.TryGetValue(graph, out var map)) {
				return map;
			}
			return Enumerable.Empty<KeyValuePair<UGraphElement, List<ErrorMessage>>>();
		}

		public static int GetErrorCount(IGraph graph) {
			if(graph != null && compileErrors.TryGetValue(graph, out var map)) {
				int count = 0;
				foreach(var pair in map) {
					count += pair.Value.Count(e => e.type == InfoType.Error);
				}
				return count;
			}
			return 0;
		}

		public static int GetTotalErrorCount() {
			int count = 0;
			foreach(var pair in compileErrors) {
				foreach(var pair2 in pair.Value) {
					count += pair2.Value.Count(e => e.type == InfoType.Error);
				}
			}
			return count;
		}

		public static IEnumerable<KeyValuePair<UGraphElement, ErrorMessage>> GetAllErrors() {
			foreach(var graphPair in compileErrors) {
				foreach(var elementPair in graphPair.Value) {
					foreach(var error in elementPair.Value) {
						yield return new KeyValuePair<UGraphElement, ErrorMessage>(elementPair.Key, error);
					}
				}
			}
		}

		/// <summary>
		/// Register all errors from a Roslyn compile result, mapping them to graph elements via the registered script infos.
		/// </summary>
		public static void RegisterErrors(CompileResult result) {
			if(result == null || result.errors == null)
				return;
			bool changed = false;
			foreach(var error in result.errors) {
				if(error == null) continue;
				var element = ResolveElement(error);
				if(element == null) continue;
				if(RegisterElementError(element, error)) {
					changed = true;
				}
			}
			if(changed) {
				NotifyChanged();
			}
		}

		/// <summary>
		/// Register errors directly against a known graph and its script infos (used by single-graph compile).
		/// </summary>
		public static void RegisterErrors(IGraph graph, IEnumerable<ScriptInformation> informations, CompileResult result, int lineOffset = 1) {
			if(graph == null || informations == null || result == null || result.errors == null)
				return;
			bool changed = false;
			foreach(var error in result.errors) {
				if(error == null) continue;
				UGraphElement element = null;
				// Try by file path first so multi-file compiles map to the right graph.
				if(!string.IsNullOrEmpty(error.fileName)) {
					var resolved = ResolveElement(error);
					if(resolved != null && resolved.graphContainer == graph) {
						element = resolved;
					}
				}
				if(element == null) {
					int line = Math.Max(0, error.errorLine - lineOffset);
					int column = Math.Max(-1, error.errorColumn - 1);
					element = uNodeEditor.GetElementFromScript(graph, informations, line, column);
				}
				if(element == null) {
					element = graph.GraphData;
				}
				if(element != null && RegisterElementError(element, error)) {
					changed = true;
				}
			}
			if(changed) {
				NotifyChanged();
			}
		}

		public static bool RegisterError(UGraphElement element, ErrorMessage error) {
			if(element == null || error == null)
				return false;
			var graph = element.graphContainer;
			if(graph == null)
				return false;
			if(!compileErrors.TryGetValue(graph, out var map)) {
				map = new Dictionary<UGraphElement, List<ErrorMessage>>();
				compileErrors[graph] = map;
			}
			if(!map.TryGetValue(element, out var list)) {
				list = new List<ErrorMessage>();
				map[element] = list;
			}
			if(list.Any(e => e.message == error.message))
				return false;
			list.Add(error);
			return true;
		}

		private static bool RegisterElementError(UGraphElement element, CompileResult.CompileError error) {
			var graph = element.graphContainer;
			if(graph == null)
				return false;
			if(!compileErrors.TryGetValue(graph, out var map)) {
				map = new Dictionary<UGraphElement, List<ErrorMessage>>();
				compileErrors[graph] = map;
			}
			if(!map.TryGetValue(element, out var list)) {
				list = new List<ErrorMessage>();
				map[element] = list;
			}
			var message = new ErrorMessage() {
				message = FormatMessage(error),
				type = error.isWarning ? InfoType.Warning : InfoType.Error,
			};
			// Avoid duplicate identical messages on the same element.
			if(list.Any(e => e.message == message.message))
				return false;
			list.Add(message);
			return true;
		}

		public static string FormatMessage(CompileResult.CompileError error) {
			string str = error.errorText;
			if(!string.IsNullOrEmpty(error.errorNumber)) {
				str += $" ({error.errorNumber})";
			}
			return str;
		}

		private static UGraphElement ResolveElement(CompileResult.CompileError error) {
			if(string.IsNullOrEmpty(error.fileName))
				return null;
			string fileName = NormalizePath(error.fileName);
			foreach(var info in uNodeEditor.SavedData.scriptInformations) {
				if(info == null || string.IsNullOrEmpty(info.path))
					continue;
				string infoPath = NormalizePath(info.path);
				if(string.Equals(infoPath, fileName, StringComparison.OrdinalIgnoreCase) ||
					Path.GetFileName(infoPath).Equals(Path.GetFileName(fileName), StringComparison.OrdinalIgnoreCase)) {
					int line = Math.Max(0, error.errorLine - 1);
					int column = Math.Max(-1, error.errorColumn - 1);
					var element = uNodeEditor.GetElementFromScript(info, line, column);
					if(element != null) {
						return element;
					}
					// Fall back to the graph root when the line cannot be mapped.
					var graph = ResolveGraph(info);
					return graph?.GraphData;
				}
			}
			return null;
		}

		private static IGraph ResolveGraph(uNodeEditor.EditorScriptInfo info) {
			if(info == null || string.IsNullOrEmpty(info.guid))
				return null;
			var path = AssetDatabase.GUIDToAssetPath(info.guid);
			if(string.IsNullOrEmpty(path))
				return null;
			var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
			if(asset is IGraph graph) {
				return graph;
			}
			return null;
		}

		private static string NormalizePath(string path) {
			if(string.IsNullOrEmpty(path))
				return string.Empty;
			try {
				return Path.GetFullPath(path).Replace('\\', '/');
			}
			catch {
				return path.Replace('\\', '/');
			}
		}

		public static void NotifyChanged() {
			onChanged?.Invoke();
			try {
				foreach(var w in uNodeEditor.openWindows) {
					if(w == null)
						continue;
					w.graphEditor?.OnErrorUpdated();
					w.Repaint();
				}
				ErrorCheckWindow.UpdateErrorMessages();
			}
			catch {
				// UI may not be ready yet (e.g. during asset import).
			}
		}
	}
}
