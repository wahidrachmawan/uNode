using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using MaxyGames.UNode.Nodes;
using UnityEditor;
using UnityEngine;

namespace MaxyGames.UNode.Editors {
	public class NodeHelpPortInfo {
		public string name;
		public Type type;
		public string typeName;
		public string description;
		public bool isFlow;
		public bool isInput;
		public bool isConnected;
	}

	public class NodeHelpInfo {
		public string title;
		public string category;
		public string description;
		public bool isFallbackDescription;
		public string comment;
		public string codeSnippet;
		public bool codeFromLastGeneration;
		public readonly List<NodeHelpPortInfo> inputs = new List<NodeHelpPortInfo>();
		public readonly List<NodeHelpPortInfo> outputs = new List<NodeHelpPortInfo>();
		public bool hasPorts => inputs.Count > 0 || outputs.Count > 0;
	}

	/// <summary>
	/// Resolves the inline help for nodes and ports: description, category, port details and the generated C# snippet.
	/// </summary>
	public static class NodeHelpUtility {
		public const string FallbackDescription = "No description is written for this node yet.";

		private class GeneratedCode {
			public string script;
			public ScriptInformation[] informations;
			public bool fromLastGeneration;
		}

		private struct DescriptionResult {
			public string description;
			public bool isFallback;
		}

		private static readonly Dictionary<Type, DescriptionResult> descriptionCache = new Dictionary<Type, DescriptionResult>();
		private static readonly Dictionary<UnityEngine.Object, GeneratedCode> codeCache = new Dictionary<UnityEngine.Object, GeneratedCode>();
		private static bool subscribedToEditor;

		public static void InvalidateCodeCache() {
			codeCache.Clear();
		}

		private static void EnsureSubscribed() {
			if(subscribedToEditor)
				return;
			subscribedToEditor = true;
			uNodeEditor.onChanged += InvalidateCodeCache;
			uNodeEditor.onClearCache += InvalidateCodeCache;
		}

		public static NodeHelpInfo GetNodeHelp(NodeObject nodeObject, UnityEngine.Object owner = null, bool includeCode = true) {
			if(nodeObject == null || !nodeObject.IsValid)
				return null;
			var info = new NodeHelpInfo();
			var node = nodeObject.IsValid ? nodeObject.node : null;
			try {
				info.title = uNodeEditorUtility.RemoveHTMLTag(nodeObject.GetTitle());
			}
			catch {
				info.title = nodeObject.name;
			}
			info.category = GetNodeCategory(node);
			info.comment = nodeObject.comment;
			bool isFallback;
			info.description = GetNodeDescription(node, out isFallback);
			info.isFallbackDescription = isFallback;
			AddPorts(info.inputs, nodeObject.FlowInputs, true, true);
			AddPorts(info.inputs, nodeObject.ValueInputs, false, true);
			AddPorts(info.outputs, nodeObject.FlowOutputs, true, false);
			AddPorts(info.outputs, nodeObject.ValueOutputs, false, false);
			if(includeCode) {
				bool fromLastGeneration;
				var graphOwner = owner != null ? owner : nodeObject.graphContainer as UnityEngine.Object;
				info.codeSnippet = GetCodeSnippet(graphOwner, nodeObject, out fromLastGeneration);
				info.codeFromLastGeneration = fromLastGeneration;
			}
			return info;
		}

		private static void AddPorts<T>(List<NodeHelpPortInfo> list, IEnumerable<T> ports, bool isFlow, bool isInput) where T : UPort {
			if(ports == null)
				return;
			foreach(var port in ports) {
				if(port == null)
					continue;
				var portInfo = new NodeHelpPortInfo();
				string rawName = port.title;
				if(string.IsNullOrEmpty(rawName))
					rawName = port.name;
				if(string.IsNullOrEmpty(rawName)) {
					portInfo.name = isFlow ? (isInput ? "Input" : "Output") : "Value";
				}
				else {
					portInfo.name = ObjectNames.NicifyVariableName(rawName);
				}
				portInfo.isFlow = isFlow;
				portInfo.isInput = isInput;
				portInfo.isConnected = port.hasValidConnections;
				if(port is ValuePort valuePort) {
					try {
						portInfo.type = valuePort.type;
					}
					catch {
						portInfo.type = null;
					}
					portInfo.typeName = portInfo.type != null ? portInfo.type.PrettyName(true) : "Value";
				}
				else {
					portInfo.typeName = "flow";
				}
				portInfo.description = GetPortDescription(port, portInfo.type, isFlow, isInput);
				list.Add(portInfo);
			}
		}

		public static string GetPortDescription(UPort port, Type portType, bool isFlow, bool isInput) {
			if(port != null && !string.IsNullOrEmpty(port.tooltip))
				return port.tooltip.Trim();
			if(isFlow) {
				var node = port != null ? port.node : null;
				if(node != null) {
					if(isInput && ReferenceEquals(node.primaryFlowInput, port))
						return "Input flow to execute this node";
					if(!isInput && ReferenceEquals(node.primaryFlowOutput, port))
						return "Flow to execute on finish";
				}
				return isInput ? "Flow input" : "Flow output";
			}
			if(port is ValueInput valueInput && valueInput.filter != null && valueInput.filter.Types != null && valueInput.filter.Types.Count > 1) {
				var filterTooltip = valueInput.filter.Tooltip;
				if(!string.IsNullOrEmpty(filterTooltip))
					return filterTooltip;
			}
			if(!isInput && port != null && port.node != null && ReferenceEquals(port.node.primaryValueOutput, port))
				return "The result value";
			return portType != null ? portType.PrettyName(true) : "Value";
		}

		public static string GetNodeDescription(Node node) {
			return GetNodeDescription(node, out _);
		}

		public static string GetNodeDescription(Node node, out bool isFallback) {
			if(node == null) {
				isFallback = true;
				return FallbackDescription;
			}
			if(node is MultipurposeNode multipurpose) {
				var memberDescription = GetMultipurposeDescription(multipurpose);
				if(!string.IsNullOrEmpty(memberDescription)) {
					isFallback = false;
					return memberDescription;
				}
			}
			var type = node.GetType();
			if(!descriptionCache.TryGetValue(type, out var cached)) {
				string text = GetTypeDescription(type);
				cached = string.IsNullOrEmpty(text) ?
					new DescriptionResult() { description = FallbackDescription, isFallback = true } :
					new DescriptionResult() { description = text, isFallback = false };
				descriptionCache[type] = cached;
			}
			isFallback = cached.isFallback;
			return cached.description;
		}

		private static string GetTypeDescription(Type type) {
			if(type == null)
				return null;
			try {
				var descriptions = type.GetCustomAttributes(typeof(MaxyGames.UNode.DescriptionAttribute), false);
				if(descriptions.Length > 0 && descriptions[0] is MaxyGames.UNode.DescriptionAttribute description && !string.IsNullOrEmpty(description.description)) {
					return NormalizeText(description.description);
				}
				var menus = type.GetCustomAttributes(typeof(NodeMenu), false);
				if(menus.Length > 0 && menus[0] is NodeMenu menu && !string.IsNullOrEmpty(menu.tooltip)) {
					return NormalizeText(menu.tooltip);
				}
			}
			catch {
				// ignore reflection failures on dynamic types
			}
			return null;
		}

		private static string GetNodeCategory(Node node) {
			if(node == null)
				return null;
			try {
				var menus = node.GetType().GetCustomAttributes(typeof(NodeMenu), false);
				if(menus.Length > 0 && menus[0] is NodeMenu menu && !string.IsNullOrEmpty(menu.category)) {
					return menu.category;
				}
				if(node is MultipurposeNode multipurpose) {
					var target = multipurpose.member != null ? multipurpose.member.target : null;
					if(target != null && target.isAssigned) {
						if(target.startType != null)
							return target.startType.PrettyName(true);
						return "Member";
					}
				}
			}
			catch {
				// ignore reflection failures on dynamic types
			}
			return null;
		}

		private static string GetMultipurposeDescription(MultipurposeNode node) {
			try {
				var target = node.member != null ? node.member.target : null;
				if(target == null || !target.isAssigned)
					return null;
				if(target.startItem != null) {
					var referenceValue = target.startItem.GetReferenceValue();
					if(referenceValue is ISummary summary) {
						var text = summary.GetSummary();
						if(!string.IsNullOrEmpty(text))
							return NormalizeText(text);
					}
				}
				var members = target.GetMembers(false);
				if(members != null) {
					for(int i = members.Length - 1; i >= 0; i--) {
						var text = GetMemberSummary(members[i]);
						if(!string.IsNullOrEmpty(text))
							return text;
					}
				}
			}
			catch {
				// ignore invalid member targets
			}
			return null;
		}

		private static string GetMemberSummary(MemberInfo member) {
			if(member == null)
				return null;
			try {
				if(member is ISummary summary) {
					var text = summary.GetSummary();
					if(!string.IsNullOrEmpty(text))
						return NormalizeText(text);
				}
				var description = member.GetCustomAttribute<MaxyGames.UNode.DescriptionAttribute>(false);
				if(description != null && !string.IsNullOrEmpty(description.description))
					return NormalizeText(description.description);
				var tooltip = member.GetCustomAttribute<TooltipAttribute>(false);
				if(tooltip != null && !string.IsNullOrEmpty(tooltip.tooltip))
					return NormalizeText(tooltip.tooltip);
				if(XmlDoc.hasLoadDoc) {
					var documentation = XmlDoc.XMLFromMember(member);
					var summaryNode = documentation != null ? documentation["summary"] : null;
					if(summaryNode != null) {
						var text = NormalizeText(summaryNode.InnerText);
						if(!string.IsNullOrEmpty(text))
							return text;
					}
				}
			}
			catch {
				// ignore reflection and xml failures
			}
			return null;
		}

		private static string NormalizeText(string text) {
			if(string.IsNullOrEmpty(text))
				return null;
			return Regex.Replace(text.Trim(), @"\s+", " ");
		}

		public static string GetCodeSnippet(UnityEngine.Object owner, UGraphElement element, out bool fromLastGeneration) {
			fromLastGeneration = false;
			if(owner == null || element == null)
				return null;
			var generated = GetGeneratedCode(owner);
			if(generated == null || string.IsNullOrEmpty(generated.script) || generated.informations == null)
				return null;
			var snippet = ExtractSnippet(generated.script, generated.informations, element.id.ToString());
			if(string.IsNullOrEmpty(snippet))
				return null;
			fromLastGeneration = generated.fromLastGeneration;
			return snippet;
		}

		private static GeneratedCode GetGeneratedCode(UnityEngine.Object owner) {
			if(owner == null)
				return null;
			EnsureSubscribed();
			if(codeCache.TryGetValue(owner, out var cached))
				return cached;
			GeneratedCode result = null;
			try {
				if(owner is IScriptGraph || owner is IGraph) {
					var generatorData = uNodePreference.preferenceData.generatorData;
					var generated = CG.Generate(new CG.GeneratorSetting(owner) {
						isPreview = true,
						isAsync = false,
						includeGraphInformation = true,
						debugScript = false,
						debugValueNode = false,
						fullTypeName = generatorData.fullTypeName,
						fullComment = false,
						dontIncludeSummary = true,
						generationMode = generatorData.generationMode,
					});
					if(generated != null && !generated.hasError) {
						List<ScriptInformation> informations;
						string script = generated.ToScript(out informations);
						if(!string.IsNullOrEmpty(script) && informations != null && informations.Count > 0) {
							result = new GeneratedCode() {
								script = script,
								informations = informations.ToArray(),
								fromLastGeneration = false,
							};
						}
					}
				}
			}
			catch {
				result = null;
			}
			if(result == null) {
				result = LoadLastGeneratedCode(owner);
			}
			codeCache[owner] = result;
			return result;
		}

		private static GeneratedCode LoadLastGeneratedCode(UnityEngine.Object owner) {
			try {
				string assetPath = AssetDatabase.GetAssetPath(owner);
				if(string.IsNullOrEmpty(assetPath))
					return null;
				string guid = AssetDatabase.AssetPathToGUID(assetPath);
				if(string.IsNullOrEmpty(guid))
					return null;
				var scriptInfo = uNodeEditor.SavedData.scriptInformations.FirstOrDefault(g => g != null && g.guid == guid);
				if(scriptInfo == null || scriptInfo.informations == null || string.IsNullOrEmpty(scriptInfo.path) || !File.Exists(scriptInfo.path))
					return null;
				string script = File.ReadAllText(scriptInfo.path);
				if(string.IsNullOrEmpty(script))
					return null;
				return new GeneratedCode() {
					script = script,
					informations = scriptInfo.informations,
					fromLastGeneration = true,
				};
			}
			catch {
				return null;
			}
		}

		private static string ExtractSnippet(string script, ScriptInformation[] informations, string elementId) {
			if(string.IsNullOrEmpty(elementId) || informations == null)
				return null;
			ScriptInformation best = null;
			for(int i = 0; i < informations.Length; i++) {
				var info = informations[i];
				if(info == null || info.id != elementId)
					continue;
				if(best == null ||
					info.lineRange > best.lineRange ||
					(info.lineRange == best.lineRange && info.columnRange > best.columnRange)) {
					best = info;
				}
			}
			if(best == null)
				return null;
			var lines = script.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
			if(lines.Length == 0)
				return null;
			int startLine = Mathf.Clamp(best.startLine, 0, lines.Length - 1);
			int startColumn = Mathf.Clamp(best.startColumn, 0, lines[startLine].Length);
			int endLine;
			int endColumn;
			if(best.endColumn <= 0 && best.endLine > best.startLine) {
				// The end token was alone on its own line which is removed from the generated script,
				// so the recorded end line points to the line after the wrapped code.
				endLine = Mathf.Clamp(best.endLine - 1, startLine, lines.Length - 1);
				endColumn = lines[endLine].Length;
			}
			else {
				endLine = Mathf.Clamp(best.endLine, startLine, lines.Length - 1);
				endColumn = Mathf.Clamp(best.endColumn, 0, lines[endLine].Length);
			}
			if(endLine == startLine && endColumn <= startColumn) {
				// Missing column data: fall back to the whole line.
				startColumn = 0;
				endColumn = lines[endLine].Length;
			}
			int originIndent = 0;
			string firstLine = lines[startLine];
			while(originIndent < firstLine.Length && (firstLine[originIndent] == ' ' || firstLine[originIndent] == '\t'))
				originIndent++;
			var snippetLines = new List<string>(endLine - startLine + 1);
			for(int i = startLine; i <= endLine; i++) {
				string line;
				if(startLine == endLine) {
					line = lines[i].Substring(startColumn, endColumn - startColumn);
				}
				else if(i == startLine) {
					line = lines[i].Substring(startColumn);
				}
				else if(i == endLine) {
					line = lines[i].Substring(0, endColumn);
				}
				else {
					line = lines[i];
				}
				if(i != startLine || startColumn == 0) {
					int strip = 0;
					while(strip < originIndent && strip < line.Length && (line[strip] == ' ' || line[strip] == '\t'))
						strip++;
					line = line.Substring(strip);
				}
				snippetLines.Add(line.TrimEnd());
			}
			while(snippetLines.Count > 0 && string.IsNullOrWhiteSpace(snippetLines[0]))
				snippetLines.RemoveAt(0);
			while(snippetLines.Count > 0 && string.IsNullOrWhiteSpace(snippetLines[snippetLines.Count - 1]))
				snippetLines.RemoveAt(snippetLines.Count - 1);
			if(snippetLines.Count == 0)
				return null;
			const int MaxLines = 14;
			bool truncated = snippetLines.Count > MaxLines;
			if(truncated)
				snippetLines.RemoveRange(MaxLines, snippetLines.Count - MaxLines);
			var builder = new StringBuilder();
			for(int i = 0; i < snippetLines.Count; i++) {
				if(i > 0)
					builder.Append('\n');
				builder.Append(snippetLines[i]);
			}
			if(truncated)
				builder.Append("\n// ...");
			return builder.ToString();
		}
	}
}
