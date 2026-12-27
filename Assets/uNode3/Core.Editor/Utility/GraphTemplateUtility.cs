using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor;
using Object = UnityEngine.Object;

namespace MaxyGames.UNode.Editors {
	public class GraphTemplateInfo {
		public string name;
		public string path;
		public string graphKind;
		public string graphKindDisplay;
	}

	/// <summary>
	/// Export and apply graph templates made from existing graphs.
	/// Templates are stored as binary files in ProjectSettings/uNodeTemplates so they stay
	/// outside the Assets folder and are never compiled or imported as assets.
	/// </summary>
	public static class GraphTemplateUtility {
		private const string TemplateExtension = "bytes";
		private static List<GraphTemplateInfo> cachedTemplates;
		private static string cachedSignature;
		private static readonly Dictionary<string, Type> resolvedKindTypes = new Dictionary<string, Type>();
		private static readonly Dictionary<string, bool> kindCompatibilityCache = new Dictionary<string, bool>();

		/// <summary>
		/// Absolute path to the project template folder.
		/// </summary>
		public static string TemplateFolder {
			get {
				return Path.GetFullPath(Path.Combine(Application.dataPath, "../ProjectSettings/uNodeTemplates"));
			}
		}

		/// <summary>
		/// Kind identifier of a graph (full type name of the IGraph implementation).
		/// </summary>
		public static string GetGraphKind(IGraph graph) {
			return graph != null ? graph.GetType().FullName : string.Empty;
		}

		/// <summary>
		/// Human readable label for a graph kind.
		/// </summary>
		public static string GetGraphKindDisplay(IGraph graph) {
			return GetGraphKindDisplay(graph != null ? graph.GetType() : null);
		}

		public static string GetGraphKindDisplay(Type type) {
			if(type == null)
				return "Unknown";
			if(type == typeof(ClassDefinition))
				return "Class Definition";
			if(type == typeof(ClassScript))
				return "C# Script";
			if(type == typeof(MacroGraph))
				return "Macro Graph";
			if(type == typeof(GraphSingleton))
				return "Singleton Graph";
			if(type == typeof(GraphInterface))
				return "Graph Interface";
			return ObjectNames.NicifyVariableName(type.Name);
		}

		private static Type ResolveGraphKindType(string fullName) {
			if(string.IsNullOrEmpty(fullName))
				return null;
			if(resolvedKindTypes.TryGetValue(fullName, out var resolved))
				return resolved;
			Type result = null;
			foreach(var assembly in AppDomain.CurrentDomain.GetAssemblies()) {
				try {
					result = assembly.GetType(fullName, false);
				}
				catch {
					result = null;
				}
				if(result != null)
					break;
			}
			resolvedKindTypes[fullName] = result;
			return result;
		}

		/// <summary>
		/// Capabilities that determine whether graph contents can be moved between graph kinds.
		/// </summary>
		private static string GetCapabilitySignature(Type type) {
			bool isClassGraph = typeof(IClassGraph).IsAssignableFrom(type);
			bool isMacroGraph = typeof(IMacroGraph).IsAssignableFrom(type);
			bool hasVariables = typeof(IGraphWithVariables).IsAssignableFrom(type);
			bool hasProperties = typeof(IGraphWithProperties).IsAssignableFrom(type);
			bool hasFunctions = typeof(IGraphWithFunctions).IsAssignableFrom(type);
			bool hasEventGraph = typeof(IGraphWithEventGraph).IsAssignableFrom(type);
			bool hasStateGraph = typeof(IStateGraph).IsAssignableFrom(type);
			bool customMainGraph = typeof(ICustomMainGraph).IsAssignableFrom(type);
			return $"{isClassGraph}|{isMacroGraph}|{hasVariables}|{hasProperties}|{hasFunctions}|{hasEventGraph}|{hasStateGraph}|{customMainGraph}";
		}

		/// <summary>
		/// True when two graph kinds are compatible. Identical kinds are always compatible;
		/// class-based graph kinds (e.g. Class Definition and C# Script) are compatible when
		/// they support the same graph features.
		/// </summary>
		public static bool AreKindsCompatible(string kindA, string kindB) {
			if(string.IsNullOrEmpty(kindA) || string.IsNullOrEmpty(kindB))
				return true;
			if(string.Equals(kindA, kindB, StringComparison.Ordinal))
				return true;
			string cacheKey = kindA + "|" + kindB;
			if(kindCompatibilityCache.TryGetValue(cacheKey, out var cached))
				return cached;
			bool result = false;
			var typeA = ResolveGraphKindType(kindA);
			var typeB = ResolveGraphKindType(kindB);
			if(typeA != null && typeB != null &&
				typeof(IGraph).IsAssignableFrom(typeA) && typeof(IGraph).IsAssignableFrom(typeB) &&
				typeof(IClassGraph).IsAssignableFrom(typeA) && typeof(IClassGraph).IsAssignableFrom(typeB)) {
				result = string.Equals(GetCapabilitySignature(typeA), GetCapabilitySignature(typeB), StringComparison.Ordinal);
			}
			kindCompatibilityCache[cacheKey] = result;
			return result;
		}

		/// <summary>
		/// True when a template kind can be applied to the target graph type.
		/// </summary>
		public static bool IsKindCompatible(string templateKind, Type targetGraphType) {
			if(targetGraphType == null)
				return true;
			if(string.IsNullOrEmpty(templateKind))
				return true;
			return AreKindsCompatible(templateKind, targetGraphType.FullName);
		}

		/// <summary>
		/// List available templates sorted by name. Results are cached until a template file changes.
		/// </summary>
		public static List<GraphTemplateInfo> FindTemplates(bool forceRefresh = false) {
			var result = new List<GraphTemplateInfo>();
			try {
				var folder = TemplateFolder;
				if(!Directory.Exists(folder)) {
					cachedTemplates = result;
					cachedSignature = string.Empty;
					return result;
				}
				var files = Directory.GetFiles(folder, "*." + TemplateExtension);
				Array.Sort(files, StringComparer.OrdinalIgnoreCase);
				var signatureBuilder = new System.Text.StringBuilder();
				foreach(var file in files) {
					signatureBuilder.Append(file).Append(':').Append(File.GetLastWriteTimeUtc(file).Ticks).Append('|');
				}
				var signature = signatureBuilder.ToString();
				if(!forceRefresh && cachedTemplates != null && cachedSignature == signature) {
					return cachedTemplates;
				}
				foreach(var file in files) {
					var template = GraphTemplateFile.Load(file);
					if(template == null)
						continue;
					result.Add(new GraphTemplateInfo() {
						name = Path.GetFileNameWithoutExtension(file),
						path = file.Replace('\\', '/'),
						graphKind = template.graphKind,
						graphKindDisplay = template.graphKindDisplay,
					});
				}
				result.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
				cachedTemplates = result;
				cachedSignature = signature;
			}
			catch(Exception ex) {
				Debug.LogWarning("Failed to list uNode graph templates: " + ex.Message);
			}
			return result;
		}

		/// <summary>
		/// True when the template kind matches the given target graph type.
		/// </summary>
		public static bool IsTemplateCompatible(string templatePath, Type targetGraphType) {
			if(targetGraphType == null)
				return true;
			var template = GraphTemplateFile.Load(templatePath);
			if(template == null)
				return false;
			return IsKindCompatible(template.graphKind, targetGraphType);
		}

		public static void ExportCurrentGraph(IGraph graph = null) {
			var graphData = uNodeEditor.window?.graphData;
			if(graph == null) {
				graph = graphData?.graph;
			}
			if(graph == null) {
				uNodeEditorUtility.DisplayMessage("Export Template", "Open a graph first.");
				return;
			}
			string defaultName = "Graph";
			if(graphData != null && graphData.owner != null) {
				defaultName = graphData.owner.name;
			}
			else if(graph is Object obj && obj != null) {
				defaultName = obj.name;
			}
			var folder = TemplateFolder;
			try {
				Directory.CreateDirectory(folder);
			}
			catch(Exception ex) {
				Debug.LogException(ex);
			}
			string path = EditorUtility.SaveFilePanel("Export Graph as Template", folder, SanitizeFileName(defaultName), TemplateExtension);
			if(string.IsNullOrEmpty(path))
				return;
			if(ExportTemplate(graph, path)) {
				uNodeEditorUtility.DisplayMessage("Export Template", "Template exported to:\n" + path);
			}
			else {
				uNodeEditorUtility.DisplayErrorMessage("Failed to export graph template. See the Console for details.");
			}
		}

		/// <summary>
		/// Save the graph data of <paramref name="graph"/> as a binary template file.
		/// </summary>
		public static bool ExportTemplate(IGraph graph, string filePath) {
			if(graph == null || graph.GraphData == null) {
				return false;
			}
			try {
				var template = GraphTemplateFile.Create(graph);
				if(template == null)
					return false;
				template.Save(filePath);
				// Invalidate cached template list so the new file appears immediately.
				cachedTemplates = null;
				cachedSignature = null;
				return File.Exists(filePath);
			}
			catch(Exception ex) {
				Debug.LogException(ex);
				return false;
			}
		}

		/// <summary>
		/// Apply a saved template to a newly created graph asset.
		/// Supports GraphAsset targets and ScriptGraph assets (uses the first graph type).
		/// Returns false when the target graph kind does not match the template kind.
		/// </summary>
		public static bool TryApplyTemplate(Object createdAsset, string templatePath) {
			if(createdAsset == null || string.IsNullOrEmpty(templatePath) || !File.Exists(templatePath)) {
				return false;
			}
			IGraph target = createdAsset as IGraph;
			if(target == null && createdAsset is IScriptGraph scriptGraph) {
				if(scriptGraph.TypeList != null && scriptGraph.TypeList.references != null) {
					target = scriptGraph.TypeList.references.OfType<IGraph>().FirstOrDefault();
				}
			}
			if(target == null) {
				return false;
			}
			var template = GraphTemplateFile.Load(templatePath);
			if(template == null) {
				return false;
			}
			var targetKind = GetGraphKind(target);
			if(!AreKindsCompatible(template.graphKind, targetKind)) {
				Debug.LogWarning($"Graph template is not compatible with '{GetGraphKindDisplay(target.GetType())}'. Template kind: '{template.graphKind}', target kind: '{targetKind}'.");
				return false;
			}
			Graph templateGraph = null;
			try {
				templateGraph = template.LoadGraph();
			}
			catch(Exception ex) {
				Debug.LogException(ex);
			}
			if(templateGraph == null) {
				return false;
			}
			try {
				GraphEditorUtility.CopyPaste.PasteTemplate(templateGraph, target);
				return true;
			}
			catch(Exception ex) {
				Debug.LogException(ex);
				return false;
			}
		}

		[MenuItem("Tools/uNode/Open Graph Templates Folder")]
		public static void OpenTemplatesFolder() {
			var folder = TemplateFolder;
			if(!Directory.Exists(folder)) {
				Directory.CreateDirectory(folder);
			}
			EditorUtility.RevealInFinder(folder);
		}

		private static string SanitizeFileName(string name) {
			if(string.IsNullOrEmpty(name))
				return "Graph";
			foreach(var c in Path.GetInvalidFileNameChars()) {
				name = name.Replace(c, '_');
			}
			return name;
		}
	}
}
