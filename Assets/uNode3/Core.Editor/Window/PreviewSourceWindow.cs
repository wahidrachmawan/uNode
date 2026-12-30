using UnityEngine;
using UnityEditor;
using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;

namespace MaxyGames.UNode.Editors {
	public class PreviewSourceWindow : EditorWindow {
		private static PreviewSourceWindow window;

		public ScriptInformation[] informations;

		protected ScriptInformation[] selectedInfos;

		static GUIStyle m_RichLabel;
		public static GUIStyle RichLabel {
			get {
				if(m_RichLabel == null) {
					m_RichLabel = new GUIStyle(GUI.skin.label);
					m_RichLabel.richText = true;
					m_RichLabel.padding = new RectOffset(0, 0, 0, 0);
				}
				return m_RichLabel;
			}
		}

		static GUIStyle m_Lines;
		public static GUIStyle LinesStyle {
			get {
				if(m_Lines == null) {
					m_Lines = new GUIStyle(GUI.skin.label);
					m_Lines.richText = true;
					m_Lines.padding = new RectOffset(0, 0, 0, 0);
					m_Lines.alignment = TextAnchor.UpperRight;
				}
				return m_Lines;
			}
		}

		static Texture2D m_LineBackground;
		public static Texture2D LineBackground {
			get {
				if(m_LineBackground == null) {
					m_LineBackground = uNodeEditorUtility.MakeTexture(1, 1, Color.gray);
				}
				return m_LineBackground;
			}
		}

		static Texture2D m_selectionTexture;
		protected static Texture selectionTexture {
			get {
				if(m_selectionTexture == null) {
					m_selectionTexture = uNodeEditorUtility.MakeTexture(1, 1, new Color(0, 0.5f, 1, 0.3f));
				}
				return m_selectionTexture;
			}
		}

		static Texture2D m_backgroundTexture;
		protected static Texture backgroundTexture {
			get {
				if(m_backgroundTexture == null) {
					m_backgroundTexture = uNodeEditorUtility.MakeTexture(1, 1, EditorGUIUtility.isProSkin ? new Color(.2f, .2f, .2f) : new Color(.85f, .85f, .85f));
				}
				return m_backgroundTexture;
			}
		}

		private string[] oldSelections = Array.Empty<string>();
		protected bool focus, selectionChanged;
		[SerializeField]
		protected string[] lines;
		[SerializeField]
		protected string[] pureLines;
		[SerializeField]
		protected string script;
		[SerializeField]
		protected string filePath;
		[SerializeField]
		protected Vector2 scrollPos;
		protected CompileResult compileResult;
		private static HashSet<int> errorLines = new HashSet<int>();

		public static PreviewSourceWindow ShowWindow(string highlightedScript, string originalScript) {
			window = GetWindow(typeof(PreviewSourceWindow)) as PreviewSourceWindow;
			window.minSize = new Vector2(500, 400);
			window.focus = true;
			{
				window.lines = highlightedScript.Split('\n');
				window.pureLines = originalScript.Split('\n');
				window.script = originalScript;
				window.compileResult = null;
				window.filePath = null;
			}
			window.titleContent = new GUIContent("C# Preview (Snapshot)");
			window.autoRepaintOnSceneChange = true;
			window.Show();
			return window;
		}

		protected virtual void OnEnable() {
			window = this;
			uNodeEditor.onSelectionChanged -= OnChanged;
			uNodeEditor.onSelectionChanged += OnChanged;
		}

		protected virtual void OnDisable() {
			uNodeEditor.onSelectionChanged -= OnChanged;
		}

		public void SetScriptFilePath(string path) {
			filePath = path;
		}

		public void OnChanged(GraphEditorData editorData) {
			if(informations != null) {
				if(editorData.hasSelection) {
					var ids = editorData.selecteds.Select(n => n is UGraphElement element ? element.id.ToString() : string.Empty);
					selectedInfos = informations.Where(info => ids.Contains(info.id)).ToArray();

					var selections = ids.ToArray();
					if(selections.Length == oldSelections.Length) {
						for(int i = 0; i < selections.Length; i++) {
							if(selections[i] != oldSelections[i]) {
								oldSelections = selections;
								selectionChanged = true;
								break;
							}
						}
					}
					else {
						oldSelections = selections;
						selectionChanged = true;
					}
				}

				var cachedScriptData = GenerationUtility.GetGraphData(editorData.owner);
				if(cachedScriptData != null) {
					filePath = cachedScriptData.path;
					if(string.IsNullOrEmpty(filePath)) {
						//In case it is not yet generated.
						if(editorData.RootOwner is IScriptGraph) {
							filePath = Path.ChangeExtension(AssetDatabase.GetAssetPath(editorData.RootOwner), ".cs");
						}
					}
				}

				Repaint();
			}
		}

		protected void HandleEvents() {
			if(Event.current.type == EventType.MouseDown && Event.current.button == 1) {
				GenericMenu menu = new GenericMenu();
				menu.AddItem(new GUIContent("Copy"), false, () => {
					uNodeEditorUtility.CopyToClipboard(script);
				});
				if(selectedInfos != null && selectedInfos.Length == 1) {
					menu.AddItem(new GUIContent("Copy Selected"), false, () => {
						var info = selectedInfos[0];
						string result = null;
						for(int i = info.startLine; i <= info.endLine; i++) {
							string str = pureLines[i];
							if(i == info.startLine) {
								if(i == info.endLine) {
									for(int x = info.startColumn; x < info.endColumn; x++) {
										result += pureLines[info.startLine][x];
									}
								}
								else {
									for(int x = info.startColumn; x < str.Length; x++) {
										result += str[x];
									}
								}
							}
							else if(i == info.endLine) {
								for(int x = 0; x < info.endColumn; x++) {
									result += str[x];
								}
							}
							else {
								result += str;
							}
							if(i != info.endLine) {
								result += "\n";
							}
						}
						uNodeEditorUtility.CopyToClipboard(result);
					});
				}
				menu.ShowAsContext();
			}
		}

		void OnGUI() {
			if(Event.current.type == EventType.Repaint) {
				GUI.DrawTexture(new Rect(-10, -10, position.width + 100, position.height + 100), backgroundTexture);
			}
			DrawToolbar();
			scrollPos = EditorGUILayout.BeginScrollView(scrollPos);
			ShowPreviewSource(lines, pureLines, informations, ref selectedInfos);
			EditorGUILayout.EndScrollView();
			DrawErrors();
			HandleEvents();
			if(!focus) {
				GUI.FocusControl(null);
				EditorGUI.FocusTextInControl(null);
				focus = true;
			}
		}

		protected void DrawToolbar() {
			using(new EditorGUILayout.HorizontalScope()) {
				if(GUILayout.Button("Copy To Clipboard", EditorStyles.toolbarButton)) {
					uNodeEditorUtility.CopyToClipboard(script);
				}
				GUILayout.Label(new GUIContent(string.IsNullOrEmpty(filePath) ? "(not saved yet)" : filePath, string.IsNullOrEmpty(filePath) ? "Generated script path" : filePath), EditorStyles.miniLabel);
				using(new EditorGUI.DisabledScope(string.IsNullOrEmpty(filePath) || !File.Exists(filePath))) {
					if(GUILayout.Button("Reveal", EditorStyles.toolbarButton)) {
						if(filePath.StartsWith("Assets")) {
							var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(filePath);
							if(asset != null) {
								EditorGUIUtility.PingObject(asset);
							} else {
								EditorUtility.RevealInFinder(filePath);
							}
						} else {
							EditorUtility.RevealInFinder(filePath);
						}
					}
				}
				if(GUILayout.Button("Check Errors", EditorStyles.toolbarButton)) {
					try {
						EditorUtility.DisplayProgressBar("Loading", "Compiling Scripts", 1);
						if(!string.IsNullOrEmpty(filePath)) {
							var assembly = RoslynUtility.GetCompilationAssemblyFromScriptPath(filePath) ?? RoslynUtility.AssemblyCSharp;
							var tmpPath = GenerationUtility.tempFolder + "/TempScript_Preview.cs";
							File.WriteAllText(tmpPath, script);
							compileResult = RoslynUtility.CompileFiles(
								assembly.sourceFiles.Where(p => p != filePath).Append(tmpPath).Distinct(),
								RoslynUtility.GetMetadataReferences(assembly.allReferences)
							);
						}
						else {
							compileResult = GenerationUtility.CompileScript(script);
						}
						if(compileResult.errors != null &&
							uNodePreference.preferenceData.generatorData.compilationMethod == CompilationMethod.Roslyn &&
							System.IO.File.Exists(GenerationUtility.tempAssemblyPath)) {
							var errors = compileResult.errors.ToList();
							if(errors.Count > 0) {
								if(System.IO.Directory.Exists(GenerationUtility.projectScriptPath)) {
									errors.Insert(0, new CompileResult.CompileError() {
										isWarning = true,
										errorText = $"Warning: You're using Roslyn Compilation method but there's a generated script located on: '{GenerationUtility.projectScriptPath}' folder, please delete it to ensure 'Check Errors' is working correctly.\nIf you're not delete the folder the 'Check Errors' will have error like a Type is exist in 2 assembly."
									});
								}
								compileResult.errors = errors;
							}
						}
					}
					finally {
						EditorUtility.ClearProgressBar();
					}
					// Track which preview lines hold an error so we can mark them inline.
					errorLines.Clear();
					if(compileResult != null && compileResult.errors != null) {
						foreach(var error in compileResult.errors) {
							if(error != null && !error.isWarning && error.errorLine > 0) {
								errorLines.Add(error.errorLine);
							}
						}
					}
				}
			}
		}

		Vector2 errorScroolPos;
		protected void DrawErrors() {
			if(compileResult == null || compileResult.errors == null) return;
			GUILayout.FlexibleSpace();
			errorScroolPos = EditorGUILayout.BeginScrollView(errorScroolPos);
			foreach(var error in compileResult.errors) {
				Rect position = EditorGUILayout.BeginVertical();
				EditorGUILayout.HelpBox(error.errorMessage, error.isWarning ? MessageType.Warning : MessageType.Error);
				EditorGUILayout.EndVertical();
				if(Event.current.type == EventType.MouseDown && position.Contains(Event.current.mousePosition)) {
					var element = uNodeEditor.GetElementFromScript(null, informations, error.errorLine - 1, error.errorColumn - 1);
					if(element != null) {
						uNodeEditor.Highlight(element);
						uNodeEditor.window?.ChangeEditorSelection(element);
					}
					//uNodeEditor.Highlight(informations, error.errorLine - 1, error.errorColumn - 1);
					// Debug.Log(error.errorMessage);
					// Debug.Log(pureLines[error.errorLine - 1]);
					// Debug.Log(pureLines[error.errorLine - 1][error.errorColumn - 1]);
				}
			}
			EditorGUILayout.EndScrollView();
		}

		private static float tabWidth, spaceWidth;
		private static string[] StripLineBreaks(string[] lines) {
			if(lines == null) return null;
			var result = new string[lines.Length];
			for(int i = 0; i < lines.Length; i++) {
				result[i] = lines[i]?.Replace("\r", string.Empty).Replace("\n", string.Empty) ?? string.Empty;
			}
			return result;
		}
		public static void ShowPreviewSource(string[] lines, string[] pureLines, ScriptInformation[] infos, ref ScriptInformation[] selectedInfos) {
			if(lines == null || lines.Length == 0) {
				return;
			}
			if(pureLines == null || pureLines.Length != lines.Length) {
				pureLines = lines;
			}
			lines = StripLineBreaks(lines);
			pureLines = StripLineBreaks(pureLines);
			if(uNodeUtility.IsProVersion == false) {
				EditorGUILayout.HelpBox("You are using community version, c# preview feature are limited. Required pro version to open all features.", MessageType.Info);
			}
			tabWidth = RichLabel.CalcSize(new GUIContent("\t")).x;
			spaceWidth = RichLabel.CalcSize(new GUIContent(" ")).x;
			var lineWidth = LinesStyle.CalcSize(new GUIContent(lines.Length.ToString())).x;
			float lineHeight = RichLabel.CalcSize(new GUIContent("Ag")).y;
			if(lineHeight <= 0f) {
				lineHeight = EditorGUIUtility.singleLineHeight;
			}
			Rect area = EditorGUILayout.BeginVertical();
			ScriptInformation clickedInfo = null;
			for(int i = 0; i < lines.Length; i++) {
				Rect rect = GUILayoutUtility.GetRect(10f, lineHeight, GUILayout.ExpandWidth(true));
				EditorGUI.LabelField(new Rect(rect.x, rect.y, lineWidth, rect.height), (i + 1).ToString(), LinesStyle);
				rect.x += lineWidth + 6;
				rect.width -= lineWidth + 6;
				if(Event.current.type == EventType.Repaint) {
					if(errorLines.Contains(i + 1)) {
						EditorGUI.DrawRect(rect, new Color(1f, 0.15f, 0.15f, 0.15f));
					}
					string label = lines[i].Replace("\t", "      ");
					// string label = lines[i];
					RichLabel.Draw(rect, label, false, false, false, false);
#if UNODE_PRO
					if(selectedInfos == null) continue;
					CalculatePosition(rect, pureLines[i], i, selectedInfos, (position, info) => {
						if(window != null && window.selectionChanged) {
							window.selectionChanged = false;
							window.scrollPos.y = Mathf.Clamp(rect.y - 200, 0, int.MaxValue);
							window.Repaint();
						}
						GUI.DrawTexture(position, selectionTexture);
					});
#endif
				}
				else if(Event.current.type == EventType.MouseDown) {
					if(infos == null) continue;
					CalculatePosition(rect, pureLines[i], i, infos, (position, info) => {
						if(position.Contains(Event.current.mousePosition)) {
							if(clickedInfo != null) {
								if(clickedInfo.lineRange > info.lineRange || clickedInfo.lineRange == info.lineRange && clickedInfo.columnRange >= info.columnRange) {
									clickedInfo = info;
								}
							}
							else {
								clickedInfo = info;
							}
						}
					});
				}
			}
#if UNODE_PRO
			if(clickedInfo != null) {
				if(int.TryParse(clickedInfo.id, out var id)) {
#if UNITY_6000_4_OR_NEWER
					var obj = EditorUtility.EntityIdToObject(EntityId.FromULong((ulong)clickedInfo.ownerID));
#else
					var obj = EditorUtility.InstanceIDToObject(clickedInfo.ownerID);
#endif
					if(obj is IGraph graph) {
						var element = graph.GetGraphElement(id);
						if(element == null && int.TryParse(clickedInfo.ghostID, out var gID)) {
							element = graph.GetGraphElement(gID);
						}
						if(element is NodeObject) {
							uNodeEditor.Highlight(element as NodeObject);
						}
						else if(element is NodeContainerWithEntry nodeContainer && nodeContainer.Entry != null) {
							uNodeEditor.Highlight(nodeContainer.Entry);
						}
					}
				}
				selectedInfos = new ScriptInformation[] { clickedInfo };
				window?.Repaint();
			}
#endif
			EditorGUILayout.EndVertical();
			GUI.Box(new Rect(area.x + lineWidth, area.y, 2, area.height), "");
		}

		private static void CalculatePosition(Rect rect, string pureLabel, int currentLine, ScriptInformation[] infos, Action<Rect, ScriptInformation> action) {
			foreach(var info in infos) {
				if(info != null && info.startLine <= currentLine && info.endLine >= currentLine) {
					var position = rect;
					int startColumn = 0;
					int endColumn = pureLabel.Length - 1;
					position.width = RichLabel.CalcSize(new GUIContent(pureLabel)).x;
					if(info.startLine == currentLine || info.endLine == currentLine) {
						if(info.startLine == currentLine) {
							startColumn = info.startColumn;
						}
						if(info.endLine == currentLine) {
							endColumn = info.endColumn;
							if(endColumn + 1 > pureLabel.Length) {
								endColumn = pureLabel.Length - 1;
							}
						}
					}
					{//For correcting the position and width, because we replace tab with space
						int tabCount = pureLabel.Count(l => l == '\t');
						int offset = Mathf.Min(tabCount, startColumn);
						position.x -= tabWidth * offset;
						position.x += spaceWidth * 6 * offset;
						if(tabCount > startColumn) {
							position.width -= tabWidth * (tabCount - startColumn);
							position.width += spaceWidth * 6 * (tabCount - startColumn);
						}
					}
					if(info.startLine == currentLine) {
						if(startColumn > 0 && pureLabel.Length > startColumn) {
							float width = RichLabel.CalcSize(new GUIContent(pureLabel.Substring(0, startColumn))).x;
							position.x += width;
							position.width -= width;
						}
					}
					if(info.endLine == currentLine) {
						if(endColumn + 1 < pureLabel.Length && pureLabel.Length - endColumn > 0) {
							float width = RichLabel.CalcSize(new GUIContent(pureLabel.Substring(endColumn, pureLabel.Length - endColumn))).x;
							position.width -= width;
						}
					}
					action(position, info);
				}
			}
		}
	}
}