using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using MaxyGames.UNode;


namespace MaxyGames.UNode.Editors {
	public enum PanelPosition {
		Left,
		Right,
	}

	public partial class uNodeEditor : EditorWindow {
		#region Const
		internal const string MESSAGE_PATCH_WARNING = "Patching should be done in 'Compatibility' generation mode or there will be visible/invisible errors, please use 'Compatibility' mode when trying to make live changes to compiled code.";
		#endregion

		#region Classes
		[Serializable]
		public class EditorTabDatas {
			public int selectedIndex;
			public TabData main = new TabData();
			public List<TabData> datas = new List<TabData>();
			//Remembered window position/size so it restores across domain reload and restarts.
			public Rect windowPosition;

			[System.Runtime.Serialization.OnDeserialized]
			void OnDeserialized() {
				if(datas == null)
					datas = new List<TabData>();
				if(main == null)
					main = new TabData();
			}
		}
		[SerializeField]
		public EditorTabDatas tabList;

		[Serializable]
		public class TabData {
			/// <summary>
			/// When true, Open from another tool does not switch this tab away.
			/// </summary>
			public bool locked;
			public List<GraphEditorData> graphDatas = new List<GraphEditorData>();

			[SerializeField]
			private int selectedIndex;
			[SerializeField]
			private UnityEngine.Object _owner;

			[System.Runtime.Serialization.OnDeserialized]
			void OnDeserialized() {
				if(graphDatas == null)
					graphDatas = new List<GraphEditorData>();
			}

			internal void RemoveIncorrectDatas() {
				var selectedData = selectedGraphData;
				for(int y = 0; y < graphDatas.Count; y++) {
					if(graphDatas[y] != selectedData && !graphDatas[y].IsValidGraph) {
						graphDatas.RemoveAt(y);
						y--;
					}
				}
				selectedGraphData = selectedData;
			}

			/// <summary>
			/// The current selected graph editor data
			/// </summary>
			/// <value></value>
			public GraphEditorData selectedGraphData {
				get {
					if(graphDatas.Count == 0 || selectedIndex >= graphDatas.Count || selectedIndex < 0) {
						graphDatas.Add(new GraphEditorData());
						selectedIndex = graphDatas.Count - 1;
						return graphDatas[selectedIndex];
					}
					return graphDatas[selectedIndex];
				}
				set {
					if(value == null) {
						selectedIndex = -1;
						return;
					}
					for(int i = 0; i < graphDatas.Count; i++) {
						if(graphDatas[i] == value) {
							selectedIndex = i;
							return;
						}
					}
					graphDatas.Add(value);
					selectedIndex = graphDatas.Count - 1;
				}
			}

			public string displayName {
				get {
					if(graph != null) {
						if(graph is IScriptGraphType scriptType) {
							return scriptType.GetDisplayTypeName();
						}
						return graph.GetGraphName();
					}
					try {
						if(_owner == null || !_owner) {
							_owner = null;
							return "";
						}
						return _owner.name;
					}
					catch {
						//To fix sometime error at editor startup.
						_owner = null;
						return "";
					}
				}
			}

			/// <summary>
			/// This is the persistence graph
			/// </summary>
			/// <value></value>
			public IGraph graph {
				get {
					if(_owner == null || !_owner) {
						foreach(var d in graphDatas) {
							if(d.owner != null) {
								_owner = d.owner;
							}
						}
					}
					return _owner as IGraph;
				}
				set {
					_owner = value as UnityEngine.Object;
				}
			}

			public UnityEngine.Object owner {
				get => _owner;
				set => _owner = value;
			}

			public TabData() { }

			public TabData(UnityEngine.Object owner) {
				if(owner is IScriptGraphType || owner is not IGraph && owner is not IScriptGraph)
					throw new InvalidOperationException();
				this.owner = owner;
				if(owner is IScriptGraph) {
					var scriptGraph = owner as IScriptGraph;
					if(scriptGraph != null && scriptGraph.TypeList != null) {
						foreach(var type in scriptGraph.TypeList.references) {
							if(type is IGraph) {
								graphDatas.Add(new GraphEditorData(type));
								break;
							}
						}
					}
				}
				else if(owner is IGraph) {
					graphDatas.Add(new GraphEditorData(owner));
				}
			}
		}

		[System.Serializable]
		public class uNodeEditorData {
			public List<EditorScriptInfo> scriptInformations = new List<EditorScriptInfo>();

			/// <summary>
			/// Are the left panel is visible?
			/// </summary>
			public bool leftVisibility = true;
			/// <summary>
			/// Are the right panel is visible?
			/// </summary>
			public bool rightVisibility = false;
			/// <summary>
			/// The position of the graph panel (left or right).
			/// </summary>
			public PanelPosition graphPanelPosition = PanelPosition.Left;

			#region Panel
			[SerializeField]
			private float _rightPanelWidth = 300;
			[SerializeField]
			private float _leftPanelWidth = 250;
			public List<string> lastOpenedFile;

			/// <summary>
			/// The width of right panel.
			/// </summary>
			public float rightPanelWidth {
				get {
					if(!rightVisibility)
						return 0;
					return _rightPanelWidth;
				}
				set {
					_rightPanelWidth = value;
				}
			}

			/// <summary>
			/// The width of left panel.
			/// </summary>
			public float leftPanelWidth {
				get {
					if(!leftVisibility)
						return 0;
					return _leftPanelWidth;
				}
				set {
					if(value < 100) {
						value = 100;
					}
					_leftPanelWidth = value;
				}
			}
			#endregion

			#region Recent
			[Serializable]
			public class RecentItem {
				[SerializeField]
				private MemberData memberData;

				private MemberInfo _info;
				public MemberInfo info {
					get {
						if(_info == null && memberData != null) {
							switch(memberData.targetType) {
								case MemberData.TargetType.Type:
								case MemberData.TargetType.uNodeType:
									_info = memberData.startType;
									break;
								case MemberData.TargetType.Field:
								case MemberData.TargetType.Constructor:
								case MemberData.TargetType.Event:
								case MemberData.TargetType.Method:
								case MemberData.TargetType.Property:
									try {
										var members = memberData.GetMembers(false);
										if(members != null && members.Length > 0) {
											_info = members[members.Length - 1];
										}
									}
									catch {
										_info = null;
									}
									break;
							}
						}
						return _info;
					}
					set {
						_info = value;
						memberData = MemberData.CreateFromMember(_info);
					}
				}
				public bool isStatic {
					get {
						if(info == null)
							return false;
						return ReflectionUtils.GetMemberIsStatic(info);
					}
				}
			}

			/// <summary>
			/// The recent items data.
			/// </summary>
			public List<RecentItem> recentItems = new List<RecentItem>();

			public void AddRecentItem(RecentItem recentItem) {
				//TODO: configurable saved recent items
				if(recentItem == null)
					return;
				var info = recentItem.info;
				if(info == null)
					return;
				while(recentItems.Count >= 100) {
					recentItems.RemoveAt(recentItems.Count - 1);
				}
				recentItems.RemoveAll(item => {
					if(item == null)
						return true;
					try {
						var itemInfo = item.info;
						return itemInfo == null || itemInfo == info;
					}
					catch {
						return true;
					}
				});
				recentItems.Insert(0, recentItem);
				SaveOptions();
			}
			#endregion

			#region Favorites
			[SerializeField]
			Dictionary<string, Dictionary<string, object>> customFavoriteDatas;

			public List<RecentItem> favoriteItems;

			public void AddFavorite(MemberInfo member) {
				if(favoriteItems == null)
					favoriteItems = new List<RecentItem>();
				if(!HasFavorite(member)) {
					favoriteItems.Add(new RecentItem() {
						info = member
					});
					SaveOptions();
				}
			}

			public void AddFavorite(string kind, string guid, object data = null) {
				if(customFavoriteDatas == null)
					customFavoriteDatas = new Dictionary<string, Dictionary<string, object>>();
				if(!customFavoriteDatas.TryGetValue(kind, out var map)) {
					map = new Dictionary<string, object>();
					customFavoriteDatas[kind] = map;
				}
				map[guid] = data;
			}

			public void RemoveFavorite(string kind, string guid) {
				if(customFavoriteDatas == null)
					return;
				if(customFavoriteDatas.TryGetValue(kind, out var map)) {
					map.Remove(guid);
				}
			}

			public bool HasFavorite(string kind, string guid) {
				if(customFavoriteDatas == null)
					return false;
				if(customFavoriteDatas.TryGetValue(kind, out var map)) {
					return map.ContainsKey(guid);
				}
				return false;
			}

			public bool HasFavorite(string kind) {
				if(customFavoriteDatas == null) return false;
				if(customFavoriteDatas.TryGetValue(kind, out var map)) {
					return map.Count > 0;
				}
				return false;
			}

			public IEnumerable<string> GetFavoriteKeys(string kind) {
				if(customFavoriteDatas == null) yield break;
				if(customFavoriteDatas.TryGetValue(kind, out var map)) {
					foreach(var pair in map) {
						yield return pair.Key;
					}
				}
			}

			public int GetFavoriteCount(string kind) {
				if(customFavoriteDatas == null) return 0;
				if(customFavoriteDatas.TryGetValue(kind, out var map)) {
					return map.Count;
				}
				return 0;
			}

			public void RemoveFavorite(string kind) {
				if(customFavoriteDatas == null) return;
				customFavoriteDatas.Remove(kind);
			}

			public void RemoveFavorite(MemberInfo member) {
				if(favoriteItems == null)
					return;
				if(HasFavorite(member)) {
					favoriteItems.Remove(favoriteItems.First(item => item != null && item.info == member));
					SaveOptions();
				}
			}

			public bool HasFavorite(MemberInfo member) {
				if(favoriteItems == null)
					return false;
				return favoriteItems.Any(item => item != null && item.info == member);
			}

			public bool HasFavoriteNode(string typeFullName) {
				if(customFavoriteDatas == null) return false;
				if(!customFavoriteDatas.TryGetValue("NODES", out var map)) return false;
				return map.ContainsKey(typeFullName);
			}

			[SerializeField]
			HashSet<string> _favoriteNamespaces;
			public HashSet<string> favoriteNamespaces {
				get {
					if(_favoriteNamespaces == null) {
						_favoriteNamespaces = new HashSet<string>() {
							"System",
							"System.Collections",
							"UnityEngine.AI",
							"UnityEngine.Events",
							"UnityEngine.EventSystems",
							"UnityEngine.SceneManagement",
							"UnityEngine.UI",
							"UnityEngine.UIElements",
						};				}
				return _favoriteNamespaces;
			}
			}

			#endregion

			#region Graph Infos
			public void RegisterGraphInfos(IEnumerable<ScriptInformation> informations, UnityEngine.Object owner, string scriptPath) {
				if(informations != null) {
					EditorScriptInfo scriptInfo = new EditorScriptInfo() {
						guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(owner)),
						path = scriptPath,
					};
					scriptInfo.informations = informations.ToArray();
					var prevInfo = scriptInformations.FirstOrDefault(g => g.guid == scriptInfo.guid);
					if(prevInfo != null) {
						scriptInformations.Remove(prevInfo);
					}
					scriptInformations.Add(scriptInfo);
					uNodeThreadUtility.ExecuteOnce(uNodeEditor.SaveOptions, "unode_save_informations");
				}
			}

			public bool UnregisterGraphInfo(UnityEngine.Object owner) {
				var guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(owner));
				var prevInfo = scriptInformations.FirstOrDefault(g => g.guid == guid);
				if(prevInfo != null) {
					return scriptInformations.Remove(prevInfo);
				}
				uNodeThreadUtility.ExecuteOnce(uNodeEditor.SaveOptions, "unode_save_informations");
				return false;
			}
			#endregion
		}

		[Serializable]
		public class EditorScriptInfo {
			public string guid;
			public string path;
			public ScriptInformation[] informations;
		}

		class CachedData {
			public GameObject oldTarget = null;
			internal int errorRefreshTime;
		}
		private CachedData cached = new CachedData();

		public static class EditorDataSerializer {
			[Serializable]
			class Data {
				public byte[] data;
				public DataReference[] references;
				public string type;

				public OdinSerializedData Load() {
					var data = new OdinSerializedData();
					data.data = this.data;
					data.serializedType = type;
					data.references = new List<UnityEngine.Object>();
					for(int i = 0; i < references.Length; i++) {
						data.references.Add(references[i].GetObject());
					}
					return data;
				}

				public static Data Create(OdinSerializedData serializedData) {
					var data = new Data();
					data.data = serializedData.data;
					data.type = serializedData.serializedType;
					data.references = new DataReference[serializedData.references.Count];
					for(int i = 0; i < data.references.Length; i++) {
						data.references[i] = DataReference.Create(serializedData.references[i]);
					}
					return data;
				}
			}

			[Serializable]
			class DataReference {
				public string path;
				public string guid;
				public int uid;

				public UnityEngine.Object GetObject() {
					if(string.IsNullOrEmpty(guid) == false) {
						var tempPath = AssetDatabase.GUIDToAssetPath(guid);
						if(string.IsNullOrEmpty(tempPath) == false) {
							path = tempPath;
						}
					}
					var obj = AssetDatabase.LoadAssetAtPath(path, typeof(UnityEngine.Object));
					if(obj == null)
						return null;
					guid = AssetDatabase.AssetPathToGUID(path);
					if(uNodeUtility.GetObjectID(obj) == uid) {
						return obj;
					}
					else {
						var objs = AssetDatabase.LoadAllAssetsAtPath(path);
						if(objs != null) {
							for(int i = 0; i < objs.Length; i++) {
								if(uNodeUtility.GetObjectID(objs[i]) == uid) {
									return objs[i];
								}
							}
						}
						//if(obj is GameObject gameObject) {
						//	var comps = gameObject.GetComponentsInChildren<Component>(true);
						//	for(int i=0;i<comps.Length;i++) {
						//		if(uNodeUtility.GetObjectID(comps[i]) == uid) {
						//			return comps[i];
						//		}
						//	}
						//}
					}
					return null;
				}

				public static DataReference Create(UnityEngine.Object obj) {
					if(obj == null)
						return null;
					var path = AssetDatabase.GetAssetPath(obj);
					if(!string.IsNullOrEmpty(path)) {
						DataReference data = new DataReference();
						data.path = path;
						data.guid = AssetDatabase.AssetPathToGUID(path);
						data.uid = uNodeUtility.GetObjectID(obj);
						return data;
					}
					return null;
				}
			}

			public static void Save<T>(T value, string filePath) {
				File.WriteAllText(filePath, JsonUtility.ToJson(Data.Create(SerializerUtility.SerializeValue(value))));
			}

			public static T Load<T>(string filePath) {
				string path = filePath;
				try {
					if(File.Exists(path)) {
						var data = JsonUtility.FromJson<Data>(File.ReadAllText(path));
						if(data != null) {
							return SerializerUtility.Deserialize<T>(data.Load());
						}
					}
				}
				catch(Exception ex) {
					Debug.LogException(ex);
				}
				return default;
			}

			public static void SavePreference<T>(T value, string filePath) {
				Directory.CreateDirectory(uNodePreference.preferenceDirectory);
				char separator = Path.DirectorySeparatorChar;
				string path = uNodePreference.preferenceDirectory + separator + filePath + ".json";
				Save<T>(value, path);
			}

			public static T LoadPreference<T>(string filePath) {
				char separator = Path.DirectorySeparatorChar;
				string path = uNodePreference.preferenceDirectory + separator + filePath + ".json";
				return Load<T>(path);
			}
		}
		#endregion

		#region Variables
		/// <summary>
		/// The focused uNode editor window
		/// </summary>
		public static uNodeEditor window;

		private static readonly List<uNodeEditor> _openWindows = new List<uNodeEditor>();

		/// <summary>
		/// All open uNode editor windows.
		/// </summary>
		public static IReadOnlyList<uNodeEditor> openWindows {
			get {
				_openWindows.RemoveAll(w => w == null);
				return _openWindows;
			}
		}

		[SerializeField]
		private int m_windowId;

		internal const string EDITOR_DATA_KEY = "GraphEditorData";
		private const string WINDOW_DATABASE_KEY = "GraphEditorWindowDatabase";

		[Serializable]
		class EditorWindowDatabase {
			public int nextWindowId = 1;
			public bool legacyDataMigrated;
			public int lastClosedWindowId;
		}
		#endregion

		#region Properties
		private GraphEditor _graphEditor;

		/// <summary>
		/// The graph editor owned by this window.
		/// </summary>
		public GraphEditor graphEditor {
			get {
				return _graphEditor;
			}
		}

		static uNodePreference.PreferenceData _preferenceData;
		/// <summary>
		/// The preference data.
		/// </summary>
		public static uNodePreference.PreferenceData preferenceData {
			get {
				if(_preferenceData != uNodePreference.GetPreference()) {
					_preferenceData = uNodePreference.GetPreference();
				}
				return _preferenceData;
			}
		}
		#endregion

		#region Events
		/// <summary>
		/// An event to be called on GUIChanged.
		/// </summary>
		public static event Action onChanged;
		/// <summary>
		/// An event to be called on Selection is changed.
		/// </summary>
		public static event Action<GraphEditorData> onSelectionChanged;
		/// <summary>
		/// Called for clear any cached values.
		/// </summary>
		public static event Action onClearCache;

		/// <summary>
		/// Do clear the cached values
		/// </summary>
		public static void ClearCache() {
			try {
				onClearCache?.Invoke();
			}
			catch(Exception ex) {
				Debug.LogException(ex);
			}
			uNodeEditor.RefreshEditor(true);
		}

		public static void OnBreakPointHit(object owner, int graphID, int nodeID) {
			IGraph graph = null;
			foreach(var g in GraphEditorUtility.FindAllGraphAssets()) {
				if(g is IGraph gGraph && uNodeUtility.GetObjectID(g) == graphID) {
					graph = gGraph;
					break;
				}
			}
			if(graph != null) {
				var element = graph.GraphData.GetElementByID(nodeID);
				if(element != null) {
					Highlight(element);
					var target = window;
					if(target != null) {
						target.graphData?.SetAutoDebugTarget(owner);
						target.graphEditor?.Repaint();
					}
					GraphDebugWindow.NotifyBreakpointHit(element, owner);
					if(element.graphContainer is UnityEngine.Object graphOwner) {
						RefreshEditorsFor(graphOwner);
					}
				}
			}
		}
		#endregion

		#region Save & Load Setting
		private static uNodeEditorData _savedData;
		public static uNodeEditorData SavedData {
			get {
				if(_savedData == null) {
					LoadOptions();
					if(_savedData == null) {
						_savedData = new uNodeEditorData();
					}
				}
				return _savedData;
			}
			set {
				_savedData = value;
			}
		}

		/// <summary>
		/// Save the current graph
		/// Note: this function will not work on playmode use SaveCurrentGraph if need to save either on editor or in playmode.
		/// </summary>
		public static void AutoSaveCurrentGraph() {
			if(Application.isPlaying)
				return;
			SaveCurrentGraph();
		}

		/// <summary>
		/// Save the current graph
		/// </summary>
		public static void SaveCurrentGraph() {
			if(window == null)
				return;
			if(window.selectedTab != null && window.selectedTab.owner != null) {
				GraphEditorUtility.SaveGraph(window.selectedTab.owner);
			}
			//else if(Application.isPlaying && window.graphData.graph is uNodeRuntime runtime && runtime.originalGraph != null) {
			//	GraphEditorUtility.SaveRuntimeGraph(runtime);
			//}
		}

		/// <summary>
		/// Save the selected graph of every open editor window.
		/// </summary>
		public static void SaveAllOpenGraphs() {
			var saved = new HashSet<UnityEngine.Object>();
			foreach(var w in openWindows) {
				if(w == null)
					continue;
				foreach(var tab in w.tabDatas) {
					if(tab != null && tab.owner != null && saved.Add(tab.owner)) {
						GraphEditorUtility.SaveGraph(tab.owner);
					}
				}
				var selected = w.selectedTab;
				if(selected != null && selected.owner != null && saved.Add(selected.owner)) {
					GraphEditorUtility.SaveGraph(selected.owner);
				}
			}
		}

		/// <summary>
		/// Save the selected graph of every open editor window when not in play mode.
		/// </summary>
		public static void AutoSaveAllOpenGraphs() {
			if(Application.isPlaying)
				return;
			SaveAllOpenGraphs();
		}

		public static void SaveOptions() {
			EditorDataSerializer.SavePreference(_savedData, "EditorData");
		}

		public static void LoadOptions() {
			_savedData = EditorDataSerializer.LoadPreference<uNodeEditorData>("EditorData");
			if(_savedData == null) {
				_savedData = new uNodeEditorData();
				SaveOptions();
			}
		}
		#endregion

		#region EditorData
		/// <summary>
		/// The graph editor data
		/// </summary>
		public GraphEditorData graphData {
			get {
				return selectedTab.selectedGraphData;
			}
		}

		public TabData mainTab { get => tabList.main; set => tabList.main = value; }
		public List<TabData> tabDatas => tabList.datas;

		public TabData selectedTab {
			get {
				if(tabList.selectedIndex > 0 && tabDatas.Count >= tabList.selectedIndex) {
					return tabDatas[tabList.selectedIndex - 1];
				}
				else {
					tabList.selectedIndex = 0;
				}
				return mainTab;
			}
			set {
				if(value != null && value != mainTab && tabDatas.Contains(value)) {
					tabList.selectedIndex = tabDatas.IndexOf(value) + 1;
				}
				else {
					tabList.selectedIndex = 0;
				}
			}
		}
		#endregion

		#region GUI
		private void OnEnable() {
			if(!_openWindows.Contains(this)) {
				_openWindows.Add(this);
			}
			window = this;
			EditorApplication.playModeStateChanged -= OnPlaymodeStateChanged;
			EditorApplication.playModeStateChanged += OnPlaymodeStateChanged;
			LoadEditorData();
			if(!hasLoad) {
				LoadOptions();
				hasLoad = true;
			}
			_graphEditor = uNodePreference.CreateGraphEditor();
			_graphEditor.window = this;
			_graphEditor.OnEnable();
			Refresh();
			UpdateAllWindowTitles();
		}

		private void OnFocus() {
			window = this;
			cached.errorRefreshTime = -1;
			UpdateWindowTitle();
			Repaint();
		}

		private void OnDestroy() {
			RemoveFromOpenWindows();
			UpdateAllWindowTitles();
		}

		void RemoveFromOpenWindows() {
			_openWindows.Remove(this);
			if(window == this) {
				window = null;
				for(int i = _openWindows.Count - 1; i >= 0; i--) {
					var w = _openWindows[i];
					if(w != null) {
						window = w;
						break;
					}
				}
			}
		}

		bool hasLoad = false;
		void OnDisable() {
			EditorApplication.playModeStateChanged -= OnPlaymodeStateChanged;
			SaveEditorData();
			if(m_windowId > 0) {
				var database = LoadWindowDatabase();
				database.lastClosedWindowId = m_windowId;
				SaveWindowDatabase(database);
			}
			if(!hasLoad) {
				LoadOptions();
				hasLoad = true;
			}
			SaveOptions();
			//Remove from the open-window list before disposing the graph editor so another window
			//that broadcasts a GUI change while this one is closing cannot reach a disposed view.
			RemoveFromOpenWindows();
			if(_graphEditor != null) {
				_graphEditor.OnDisable();
				_graphEditor = null;
			}
		}

		void OnGUI() {
			if(graphEditor != null) {
				if(graphData != null && selectedTab != mainTab) {
					graphEditor.DrawCanvas(this);
				}
				else {
					graphEditor.OnNoTarget();
					graphEditor.DrawMainTab(this);
				}
			}
			//One-line ECS compile status when an ECS graph is open.
			UpdateEcsStatusLabel();
		}

		private void Update() {
			if(Selection.activeGameObject != null && (cached.oldTarget != Selection.activeGameObject)) {
				OnSelectionChange();
				cached.oldTarget = Selection.activeGameObject;
			}
			if(preferenceData.enableErrorCheck) {
				int nowSecond = System.DateTime.Now.Second;
				//if(nowSecond % 2 != 0 && nowSecond != errorRefreshTime)
				if(nowSecond != cached.errorRefreshTime) {
					if(window == this || openWindows.Count <= 1) {
						CheckErrors();
						cached.errorRefreshTime = nowSecond;
					}
					//Repaint();
				}
			}
		}

		void OnSelectionChange() {
			if(selectedTab != mainTab) {
				if(Selection.activeObject != null && graphData.graph != null) {
					object selected = Selection.activeObject;
					if(graphData.debugAnyScript && Application.isPlaying) {
						var graph = graphData.graph;
						var type = uNodeEditorUtility.GetGeneratedScript(graph);
						if(type != null && type.IsSubclassOf(typeof(Component))) {
							if(selected is GameObject gameObject) {
								object obj;
								if(type is RuntimeType) {
									obj = gameObject.GetGeneratedComponent(type);
								}
								else {
									obj = gameObject.GetComponent(type);
								}
								if(obj != null) {
									selected = obj;
								}
							}
							else if(selected is IRuntimeClassContainer container) {
								if(container.IsInitialized && container.RuntimeClass?.GetType() == type) {
									selected = container.RuntimeClass;
								}
							}
							if(selected.GetType() == type) {
								graphData.SetAutoDebugTarget(selected);
							}
						}
						else {
							if(selected is GameObject gameObject && graph is IReflectionType reflectionType && reflectionType.ReflectionType != null) {
								type = reflectionType.ReflectionType;
								var comps = gameObject.GetComponents<IRuntimeClassContainer>();
								foreach(var container in comps) {
									if(container.IsInitialized && container.RuntimeClass != null && type.IsInstanceOfType(container.RuntimeClass)) {
										graphData.SetAutoDebugTarget(container.RuntimeClass);
									}
								}
							}
							else if(selected is IRuntimeClassContainer container) {
								if(container.IsInitialized && container.RuntimeClass?.GetType() == type) {
									selected = container.RuntimeClass;
								}
							}
							else if(selected is IInstancedGraph instanced) {
								if(instanced.OriginalGraph == graph) {
									graphData.SetAutoDebugTarget(instanced);
								}
							}
						}
					}
				}
			}
			if(selectedTab == mainTab) {
				GUIChanged();
			}
		}

		void OnPlaymodeStateChanged(PlayModeStateChange state) {
			switch(state) {
				case PlayModeStateChange.EnteredPlayMode:
					LoadEditorData();
					//GraphDebug.useDebug = _useDebug;
					Refresh();
					break;
				case PlayModeStateChange.EnteredEditMode:
					CustomInspector.ResetEditor();
					LoadEditorData();
					//GraphDebug.useDebug = _useDebug;
					break;
				case PlayModeStateChange.ExitingEditMode:
				case PlayModeStateChange.ExitingPlayMode:
					//_isCompiling = false;
					//_useDebug = GraphDebug.useDebug;
					SaveEditorData();
					if(state == PlayModeStateChange.ExitingEditMode) {
						SaveAllOpenGraphs();
					}
					break;
			}
		}


		static EditorWindowDatabase LoadWindowDatabase() {
			return uNodeEditorUtility.LoadEditorDataOnDatabase<EditorWindowDatabase>(WINDOW_DATABASE_KEY) ?? new EditorWindowDatabase();
		}

		static void SaveWindowDatabase(EditorWindowDatabase database) {
			uNodeEditorUtility.SaveEditorDataOnDatabase(database, WINDOW_DATABASE_KEY);
		}

		public void SaveEditorData() {
			if(m_windowId <= 0 || tabList == null) {
				return;
			}
			tabList.windowPosition = this.position;
			uNodeEditorUtility.SaveEditorDataOnDatabase(tabList, EDITOR_DATA_KEY + "_" + m_windowId);
		}

		void LoadEditorData() {
			bool migrateLegacy = false;
			if(m_windowId <= 0) {
				var database = LoadWindowDatabase();
				migrateLegacy = !database.legacyDataMigrated;
				database.legacyDataMigrated = true;
				if(!migrateLegacy && database.lastClosedWindowId > 0) {
					bool inUse = false;
					foreach(var w in _openWindows) {
						if(w != null && w != this && w.m_windowId == database.lastClosedWindowId) {
							inUse = true;
							break;
						}
					}
					if(!inUse) {
						m_windowId = database.lastClosedWindowId;
						database.lastClosedWindowId = 0;
					}
				}
				if(m_windowId <= 0) {
					m_windowId = database.nextWindowId++;
				}
				SaveWindowDatabase(database);
			}
			var key = migrateLegacy ? EDITOR_DATA_KEY : EDITOR_DATA_KEY + "_" + m_windowId;
			tabList = uNodeEditorUtility.LoadEditorDataOnDatabase<EditorTabDatas>(key) ?? new EditorTabDatas();
			if(migrateLegacy) {
				SaveEditorData();
			}
			if(tabList != null && tabList.windowPosition.width > 0 && tabList.windowPosition.height > 0) {
				var restored = tabList.windowPosition;
				EditorApplication.delayCall += () => {
					if(this != null) {
						this.position = restored;
					}
				};
			}
		}

		int GetWindowIndex() {
			int index = 0;
			foreach(var w in openWindows) {
				if(w == null)
					continue;
				index++;
				if(w == this)
					return index;
			}
			return 1;
		}

		void UpdateWindowTitle() {
			string title = "uNode Editor";
			if(selectedTab != null && selectedTab != mainTab) {
				var displayName = selectedTab.displayName;
				if(!string.IsNullOrEmpty(displayName)) {
					title = displayName + " - uNode Editor";
				}
			}
			if(openWindows.Count > 1) {
				title = "[" + GetWindowIndex() + "] " + title;
			}
			if(titleContent == null || titleContent.text != title) {
				titleContent = new GUIContent(title);
			}
			SetNativeWindowTitle(title);
		}

		/// <summary>
		/// Unity only copies titleContent to the native window title for some window layouts, and not for floating windows while they are unfocused.
		/// Set the ContainerWindow title directly so every window shows the right index right away.
		/// </summary>
		void SetNativeWindowTitle(string title) {
			try {
				var parentField = typeof(EditorWindow).GetField("m_Parent", BindingFlags.Instance | BindingFlags.NonPublic);
				var parent = parentField != null ? parentField.GetValue(this) : null;
				if(parent == null)
					return;
				var windowProp = parent.GetType().GetProperty("window", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
				var containerWindow = windowProp != null ? windowProp.GetValue(parent) : null;
				if(containerWindow == null)
					return;
				var titleProp = containerWindow.GetType().GetProperty("title", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
				if(titleProp == null || !titleProp.CanWrite)
					return;
				if(!string.Equals(titleProp.GetValue(containerWindow) as string, title)) {
					titleProp.SetValue(containerWindow, title);
				}
			}
			catch {
				// Keep the titleContent update when the Unity internals differ.
			}
		}

		internal static void UpdateAllWindowTitles() {
			foreach(var w in openWindows) {
				if(w != null) {
					w.UpdateWindowTitle();
					w.Repaint();
				}
			}
		}

		static void SetupWindow(uNodeEditor w) {
			w.minSize = new Vector2(300, 250);
			w.autoRepaintOnSceneChange = false;
			w.wantsMouseMove = true;
			if(w.titleContent == null || string.IsNullOrEmpty(w.titleContent.text)) {
				w.titleContent = new GUIContent("uNode Editor");
			}
		}

		/// <summary>
		/// Show the uNodeEditor.
		/// </summary>
		[MenuItem("Tools/uNode/uNode Editor", false, 0)]
		public static void ShowWindow() {
			window = (uNodeEditor)GetWindow(typeof(uNodeEditor), false);
			SetupWindow(window);
			window.Show();
			window.Focus();
			window.UpdateWindowTitle();
		}

		[MenuItem("Tools/uNode/uNode Editor (New Window)", false, 1)]
		static void MenuShowNewWindow() {
			ShowNewWindow();
		}

		/// <summary>
		/// Create and show a new independent uNode editor window.
		/// </summary>
		public static uNodeEditor ShowNewWindow() {
			var existing = window;
			var newWindow = CreateInstance<uNodeEditor>();
			SetupWindow(newWindow);
			if(existing != null) {
				var position = existing.position;
				newWindow.position = new Rect(position.x + 40, position.y + 40, position.width, position.height);
			}
			newWindow.Show();
			window = newWindow;
			newWindow.Focus();
			UpdateAllWindowTitles();
			return newWindow;
		}


		/// <summary>
		/// Move a tab from one window to another.
		/// </summary>
		public static void MoveTab(TabData tab, uNodeEditor from, uNodeEditor to) {
			if(tab == null || from == null || to == null || from == to)
				return;
			if(!from.tabDatas.Contains(tab))
				return;
			from.tabDatas.Remove(tab);
			if(!to.tabDatas.Contains(tab))
				to.tabDatas.Add(tab);
			var nextTab = from.selectedTab;
			if(nextTab == tab)
				nextTab = null;
			from.ChangeEditorTab(nextTab);
			to.ChangeEditorTab(tab);
			from.SaveEditorData();
			to.SaveEditorData();
			from.Refresh(true);
			to.Refresh(true);
		}


		public static void ForceRepaint() {
			if(openWindows.Count > 0) {
				GUIChanged();
			}
		}

		public static void GUIChanged(object obj, UIChangeType changeType) {
			foreach(var w in openWindows) {
				if(w == null || w.graphEditor == null)
					continue;
				try {
					w.graphEditor.GUIChanged(obj, changeType);
				}
				catch(Exception ex) {
					Debug.LogException(ex);
				}
			}
			GUIChanged();
		}

		public static void GUIChanged() {
			foreach(var w in openWindows) {
				if(w == null)
					continue;
				try {
					EditorUtility.SetDirty(w);
					if(w.selectedTab != null && w.selectedTab.owner != null) {
						EditorUtility.SetDirty(w.selectedTab.owner);
					}
					w.Repaint();
				}
				catch(Exception ex) {
					if(w.selectedTab != null) {
						w.selectedTab.owner = null;
					}
					Debug.LogException(ex);
				}
			}
			if(onChanged != null) {
				onChanged();
			}
		}

		private void OnMainTargetChange() {
			if(graphData == mainTab.selectedGraphData) {
				if(graphData.graph != null) {
					UpdatePosition();
					// editorData.selectedNodes.Clear();
				}
			}
		}

		public void ChangeEditorTab(TabData data) {
			bool needRefresh = data == null || selectedTab != data || selectedTab.selectedGraphData.currentCanvas != data.selectedGraphData.currentCanvas;
			selectedTab = data;
			OnMainTargetChange();
			UpdateWindowTitle();
			if(needRefresh) {
				Refresh();
			}
			UpdatePosition();
		}

		public void ChangeEditorSelection(UGraphElement value, bool addSelection = true) {
			if(value == null) {
				graphData.ClearSelection();
			}
			else {
				if(!addSelection) {
					graphData.ClearSelection();
				}
				graphData.AddToSelection(value);
			}
			EditorSelectionChanged();
		}

		public void ChangeEditorSelection(BaseReference reference) {
			if(reference == null) {
				graphData.ClearSelection();
			}
			else {
				graphData.AddToSelection(reference);
			}
			EditorSelectionChanged();
		}

		CustomInspector inspectorWrapper;
		internal void EditorSelectionChanged() {
			if(onSelectionChanged != null) {
				onSelectionChanged(graphData);
			}
			
			if(!uNodePreference.GetPreference().inspectorIntegration)
				return;
			//Only the focused window may change the shared inspector selection.
			if(window != null && window != this)
				return;
			if(HasOpenInstances<GraphInspectorWindow>() && GraphInspectorWindow.window?.hasFocus == true) {
				if(inspectorWrapper != null && Selection.activeObject == inspectorWrapper) {
					inspectorWrapper.editorData = null;
				}
				return;
			}
			if(!graphData.hasSelection && Selection.activeObject == inspectorWrapper) {
				if(inspectorWrapper != null) {
					inspectorWrapper.editorData = new GraphEditorData(graphData);
					CustomInspector.GetEditor(inspectorWrapper).Repaint();
				}
				return;
			}
			if(graphData.selectedCount == 1) {
				foreach(var selection in graphData.selecteds) {
					if(selection != null) {
						if(selection is NodeObject nodeObject && nodeObject.node != null) {
							Undo.SetCurrentGroupName($"Select node: {nodeObject.GetTitle()} ({nodeObject.node.GetType()})");
						}
						else if(selection is UGraphElement element) {
							Undo.SetCurrentGroupName($"Select: {element.name} ({selection.GetType()})");
						}
						else {
							Undo.SetCurrentGroupName($"Select: {selection} ({selection.GetType()})");
						}
						break;
					}
				}
			}
			else {
				if(graphData.selectedCount == 0) {
					Undo.SetCurrentGroupName($"Select graph");
				}
				else {
					Undo.SetCurrentGroupName($"Select nodes");
				}
			}
			if(SavedData.rightVisibility == false) {
				inspectorWrapper = ScriptableObject.CreateInstance<CustomInspector>();
				inspectorWrapper.editorData = new GraphEditorData(graphData);
#if UNITY_6000_4_OR_NEWER
				Selection.entityIds = new EntityId[] { inspectorWrapper.GetEntityId() };
#else
				Selection.instanceIDs = new int[] { inspectorWrapper.GetInstanceID() };
#endif
			}
			else if(inspectorWrapper != null && Selection.activeObject == inspectorWrapper) {
				inspectorWrapper.editorData = null;
			}
		}
		#endregion

		#region Functions
		/// <summary>
		/// Refresh uNode Editor
		/// </summary>
		public void Refresh() {
			Refresh(false);
		}

		/// <summary>
		/// Refresh uNode Editor
		/// </summary>
		public void Refresh(bool fullRefresh) {
			RefreshInternal(fullRefresh);
			SyncOtherWindowsShowingSameGraph(fullRefresh);
		}

		/// <summary>
		/// Refresh this window only, without notifying the other windows.
		/// </summary>
		internal void RefreshInternal(bool fullRefresh) {
			if(graphEditor == null)
				return;
			graphEditor.window = this;
			graphData?.Refresh();
			graphEditor.ReloadView(fullRefresh);
			graphEditor.CanvasChanged();
			UpdateWindowTitle();
			GUIChanged();
		}

		/// <summary>
		/// When one window reloads its view because the graph was edited, reload the views of every
		/// other window that is showing the same graph so both windows stay in sync.
		/// </summary>
		[NonSerialized]
		bool _pendingSyncOtherWindows;
		[NonSerialized]
		bool _pendingSyncFullRefresh;

		internal void SyncOtherWindowsShowingSameGraph(bool fullRefresh) {
			if(_isSyncingRefreshWindows || openWindows.Count <= 1)
				return;
			if(_pendingSyncOtherWindows) {
				_pendingSyncFullRefresh |= fullRefresh;
				return;
			}
			_pendingSyncOtherWindows = true;
			_pendingSyncFullRefresh = fullRefresh;
			var windowId = GetHashCode();
			uNodeThreadUtility.ExecuteOnce(() => {
				_pendingSyncOtherWindows = false;
				var isFullReload = _pendingSyncFullRefresh;
				_pendingSyncFullRefresh = false;
				SyncOtherWindowsShowingSameGraphInternal(isFullReload);
			}, "UNODE_SYNC_OTHER_WINDOWS:" + windowId);
		}

		void SyncOtherWindowsShowingSameGraphInternal(bool fullRefresh) {
			if(_isSyncingRefreshWindows || openWindows.Count <= 1)
				return;
			var owner = graphData?.RootOwner ?? graphData?.owner;
			if(owner == null)
				return;
			_isSyncingRefreshWindows = true;
			try {
				foreach(var w in openWindows) {
					if(w == null || w == this || w.graphEditor == null)
						continue;
					if(!w.IsShowingOwnerCurrently(owner))
						continue;
					//Only reload other windows that are displaying the same canvas.
					if(!ReferenceEquals(w.graphEditor.graphData?.currentCanvas, graphData?.currentCanvas))
						continue;
					try {
						w.graphEditor.window = w;
						w.graphEditor.ReloadView(fullRefresh);
						w.graphEditor.CanvasChanged();
						w.UpdateWindowTitle();
						w.Repaint();
					}
					catch(Exception ex) {
						Debug.LogException(ex);
					}
				}
			}
			finally {
				_isSyncingRefreshWindows = false;
			}
		}

		[NonSerialized]
		static bool _isSyncingRefreshWindows;

		public static void RefreshEditor(bool fullRefresh) {
			foreach(var w in openWindows) {
				if(w == null)
					continue;
				try {
					w.RefreshInternal(fullRefresh);
				}
				catch(Exception ex) {
					Debug.LogException(ex);
				}
			}
		}

		/// <summary>
		/// Refresh every window that shows the given graph owner.
		/// </summary>
		public static void RefreshEditorsFor(UnityEngine.Object owner) {
			if(owner == null) {
				RefreshEditor(false);
				return;
			}
			foreach(var w in openWindows) {
				if(w == null)
					continue;
				try {
					if(w.IsShowingOwner(owner)) {
						w.RefreshInternal(false);
					}
					else {
						w.Repaint();
					}
				}
				catch(Exception ex) {
					Debug.LogException(ex);
				}
			}
		}

		static bool IsOwner(GraphEditorData data, UnityEngine.Object owner) {
			return data != null && (data.owner == owner || data.RootOwner == owner || Equals(data.graph, owner));
		}

		bool IsShowingOwner(UnityEngine.Object owner) {
			if(owner == null)
				return false;
			foreach(var tab in tabDatas) {
				if(tab == null)
					continue;
				if(tab.owner == owner)
					return true;
				if(tab.graphDatas == null)
					continue;
				foreach(var d in tab.graphDatas) {
					if(IsOwner(d, owner))
						return true;
				}
			}
			return IsOwner(selectedTab?.selectedGraphData, owner);
		}

		/// <summary>
		/// True when this window's currently selected tab shows the given graph owner.
		/// </summary>
		bool IsShowingOwnerCurrently(UnityEngine.Object owner) {
			if(owner == null)
				return false;
			var tab = selectedTab;
			if(tab == null || tab == mainTab)
				return false;
			if(tab.owner == owner)
				return true;
			return IsOwner(tab.selectedGraphData, owner);
		}

		/// <summary>
		/// Update the graph panel position in every open window.
		/// </summary>
		public static void UpdatePanelPositionAllWindows() {
			foreach(var w in openWindows) {
				if(w != null && w.graphEditor is UIElementGraph uGraph) {
					uGraph.UpdateGraphPanelPosition();
				}
			}
		}

		/// <summary>
		/// Dispose and recreate the graph editor in every open window. Used after theme changes.
		/// </summary>
		public static void ReloadThemeAllWindows() {
			foreach(var w in openWindows) {
				if(w == null)
					continue;
				w.ReloadGraphEditor();
			}
		}

		internal void ReloadGraphEditor() {
			if(_graphEditor != null) {
				_graphEditor.window = this;
				_graphEditor.OnDisable();
			}
			_graphEditor = uNodePreference.CreateGraphEditor();
			_graphEditor.window = this;
			_graphEditor.OnEnable();
			Refresh();
		}

		internal void UndoRedoPerformed() {
			graphEditor?.UndoRedoPerformed();
			uNodeThreadUtility.ExecuteAfter(1, () => {
				RefreshInternal(true);
			});
			EditorReflectionUtility.UpdateRuntimeTypes();
		}

		public void UpdatePosition() {
			graphEditor.MoveCanvas(graphData.position);
		}

		private static List<UnityEngine.Object> cachedLastOpenedGraphs;

		public static List<UnityEngine.Object> FindLastOpenedGraphs() {
			if(cachedLastOpenedGraphs != null) {
				return cachedLastOpenedGraphs;
			}
			List<UnityEngine.Object> lastOpenedObjects = new List<UnityEngine.Object>();
			if(SavedData.lastOpenedFile == null) {
				cachedLastOpenedGraphs = lastOpenedObjects;
				return cachedLastOpenedGraphs;
			}
			for(int i = 0; i < SavedData.lastOpenedFile.Count; i++) {
				string path = SavedData.lastOpenedFile[i];
				if(!File.Exists(path))
					continue;
				if(path.EndsWith(".asset")) {
					GraphAsset asset = AssetDatabase.LoadAssetAtPath<GraphAsset>(path);
					if(asset != null) {
						lastOpenedObjects.Add(asset);
					}
					else {
						//var data = go.GetComponent<uNodeData>();
						//if(data != null) {
						//	lastOpenedObjects.Add(data);
						//}
					}
				}
				if(lastOpenedObjects.Count >= 10) {
					break;
				}
			}
			cachedLastOpenedGraphs = lastOpenedObjects;
			return cachedLastOpenedGraphs;
		}

		public static void ClearLastOpenedGraphs() {
			SavedData.lastOpenedFile = null;
			cachedLastOpenedGraphs = null;
			SaveOptions();
		}


		public void CheckErrors() {
			if(graphData == null)
				return;
#if UseProfiler
			Profiler.BeginSample("Check Errors");
#endif
			var analizer = GraphEditorUtility.ErrorChecker.defaultAnalizer;

			analizer.ClearErrors(graphData.graph);
			analizer.CheckErrors(graphData.graph);

			graphEditor.OnErrorUpdated();
			ErrorCheckWindow.UpdateErrorMessages();
#if UseProfiler
			Profiler.EndSample();
#endif
		}

		internal int ErrorsCount() {
			var analizer = GraphEditorUtility.ErrorChecker.defaultAnalizer;
			if(analizer.graphErrors != null) {
				int count = 0;
				foreach(var pair in analizer.graphErrors) {
					if(pair.Key != null && pair.Value != null) {
						var obj = pair.Key;
						if(obj == graphData.graph) {
							foreach(var pair2 in pair.Value) {
								count += pair2.Value.GetErrorCount(InfoType.Error);
							}
						}
						//if(ErrorCheckWindow.onlySelectedUNode) {
						//} else {
						//	count += pair.Value.Count;
						//}
					}
				}
				if(graphData.graph != null) {
					count += CompileErrorUtility.GetErrorCount(graphData.graph);
				}
				return count;
			}
			return 0;
		}

		/// <summary>
		/// Highlight the node for a second.
		/// </summary>
		/// <param name="element"></param>
		/// <exception cref="ArgumentNullException"></exception>
		public static void Highlight(UGraphElement element) {
			if(element == null)
				throw new ArgumentNullException(nameof(element));
			if(element.graphContainer is UnityEngine.Object uObject) {
				//For handling prefab instance
				if(uNodeEditorUtility.IsPrefabInstance(uObject)) {
					var source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(uObject);
					if(source is IGraph container) {
						var e = container.GetGraphElement(element.id);
						if(e is NodeObject) {
							Highlight(e as NodeObject);
						}
					}
					return;
				}
			}
			if(element is NodeObject node) {
				UGraphElement canvas = node;
				if(node.node is INodeWithCustomCanvas) {
					canvas = (node.node as INodeWithCustomCanvas).ParentCanvas;
				}
				else if(node.node is ISuperNode) {
					canvas = node.parent;
				}
				var target = Open(node.graphContainer, canvas);
				target?.graphEditor?.Highlight(node);
			}
			else {
				Open(element.graphContainer, element);
			}
		}

		/// <summary>
		/// Highlight the node from a c# file with the given line number and column number
		/// </summary>
		/// <param name="fullPath">The full path to the file</param>
		/// <param name="line"></param>
		/// <param name="column"></param>
		/// <returns></returns>
		public static bool Highlight(string fullPath, int line, int column = -1) {
			foreach(var info in uNodeEditor.SavedData.scriptInformations) {
				if(info.path == fullPath) {
					return Highlight(info, line, column);
				}
			}
			return false;
		}

		/// <summary>
		/// Highlight the node from a Script Information data with the given line number and column number
		/// </summary>
		/// <param name="scriptInfo"></param>
		/// <param name="line"></param>
		/// <param name="column"></param>
		/// <returns></returns>
		public static bool Highlight(EditorScriptInfo scriptInfo, int line, int column = -1) {
			if(scriptInfo == null)
				return false;
			if(scriptInfo.informations == null)
				return false;
			var path = AssetDatabase.GUIDToAssetPath(scriptInfo.guid);
			if(string.IsNullOrEmpty(path))
				return false;
			var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
			if(asset is IGraph) {
				return Highlight(asset as IGraph, scriptInfo.informations, line, column);
			}
			else if(asset is IScriptGraph scriptGraph) {
				foreach(var type in scriptGraph.TypeList) {
					if(type is IGraph) {
						if(GetElementFromScript(type as IGraph, scriptInfo.informations, line, column)) {
							return Highlight(type as IGraph, scriptInfo.informations, line, column);
						}
					}
				}
			}
			return false;
		}

		/// <summary>
		/// Highlight the node from a Script Information data with the given line number and column number
		/// </summary>
		/// <param name="informations"></param>
		/// <param name="line"></param>
		/// <param name="column"></param>
		/// <returns></returns>
		public static bool Highlight(IEnumerable<ScriptInformation> informations, int line, int column = -1) {
			return Highlight(null, informations, line, column);
		}

		/// <summary>
		/// Highlight the node from a Script Information data with the given line number and column number
		/// </summary>
		/// <param name="graph"></param>
		/// <param name="informations"></param>
		/// <param name="line"></param>
		/// <param name="column"></param>
		/// <returns></returns>
		public static bool Highlight(IGraph graph, IEnumerable<ScriptInformation> informations, int line, int column = -1) {
			if(informations == null)
				return false;
			List<ScriptInformation> information = new List<ScriptInformation>();
			foreach(var info in informations) {
				if(info == null)
					continue;
				if(info.startLine <= line && info.endLine >= line) {
					information.Add(info);
				}
			}
			if(column > 0) {
				information.Sort((x, y) => {
					int result = CompareUtility.Compare(x.lineRange, y.lineRange);
					if(result == 0) {
						int xColumn = int.MaxValue;
						if(x.startColumn <= column && x.endColumn >= column) {
							xColumn = x.columnRange;
						}
						int yColumn = int.MaxValue;
						if(y.startColumn <= column && y.endColumn >= column) {
							yColumn = y.columnRange;
						}
						return CompareUtility.Compare(xColumn, yColumn);
					}
					return result;
				});
			}
			else {
				information.Sort((x, y) => {
					int result = CompareUtility.Compare(x.lineRange, y.lineRange);
					if(result == 0) {
						return CompareUtility.Compare(y.columnRange, x.columnRange);
					}
					return result;
				});
			}
			foreach(var info in information) {
				if(info != null) {
					// Debug.Log(line + ":" + column);
					// Debug.Log(info.startLine + "-" + info.endLine);
					// Debug.Log(info.startColumn + "-" + info.endColumn);
					// Debug.Log(info.lineRange + ":" + info.columnRange);
					if(int.TryParse(info.id, out var id)) {
						UGraphElement element = null;
						if(graph != null) {
							element = graph.GetGraphElement(id);
							if(element == null && int.TryParse(info.ghostID, out var gID)) {
								element = graph.GetGraphElement(gID);
							}
						}
						else if(info.ownerID != 0) {
#if UNITY_6000_4_OR_NEWER
							var obj = EditorUtility.EntityIdToObject(EntityId.FromULong((ulong)info.ownerID));
#else
							var obj = EditorUtility.InstanceIDToObject(info.ownerID);
#endif
							if(obj is IGraph g) {
								element = g.GetGraphElement(id);
								if(element == null && int.TryParse(info.ghostID, out var gID)) {
									element = g.GetGraphElement(gID);
								}
							}
						}
						if(element != null) {
							if(element is NodeObject) {
								Highlight(element as NodeObject);
							}
							else if(element is NodeContainerWithEntry nodeContainer && nodeContainer.Entry != null) {
								Highlight(nodeContainer.Entry);
							}
							else {
								Open(element.graphContainer, element);
							}
							return true;
						}
					}
				}
			}
			return false;
		}

		public static UGraphElement GetElementFromScript(string fullPath, int line, int column = -1) {
			foreach(var info in uNodeEditor.SavedData.scriptInformations) {
				if(info.path == fullPath) {
					return GetElementFromScript(info, line, column);
				}
			}
			return null;
		}

		public static UGraphElement GetElementFromScript(EditorScriptInfo scriptInfo, int line, int column = -1) {
			if(scriptInfo == null)
				return null;
			if(scriptInfo.informations == null)
				return null;
			var path = AssetDatabase.GUIDToAssetPath(scriptInfo.guid);
			if(string.IsNullOrEmpty(path))
				return null;
			var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
			if(asset is IGraph graph) {
				return GetElementFromScript(graph, scriptInfo.informations, line, column);
			}
			else if(asset is IScriptGraph scriptGraph) {
				foreach(var typeGraph in scriptGraph.TypeList.OfType<IGraph>()) {
					var element = GetElementFromScript(typeGraph, scriptInfo.informations, line, column);
					if(element != null)
						return element;
				}
			}
			return null;
		}

		public static UGraphElement GetElementFromScript(IGraph graph, IEnumerable<ScriptInformation> informations, int line, int column = -1) {
			if(informations == null)
				return null;
			List<ScriptInformation> information = new List<ScriptInformation>();
			foreach(var info in informations) {
				if(info == null)
					continue;
				if(info.startLine <= line && info.endLine >= line) {
					information.Add(info);
				}
			}
			if(column > 0) {
				information.Sort((x, y) => {
					int result = CompareUtility.Compare(x.lineRange, y.lineRange);
					if(result == 0) {
						int xColumn = int.MaxValue;
						if(x.startColumn <= column && x.endColumn >= column) {
							xColumn = x.columnRange;
						}
						int yColumn = int.MaxValue;
						if(y.startColumn <= column && y.endColumn >= column) {
							yColumn = y.columnRange;
						}
						return CompareUtility.Compare(xColumn, yColumn);
					}
					return result;
				});
			}
			else {
				information.Sort((x, y) => {
					int result = CompareUtility.Compare(x.lineRange, y.lineRange);
					if(result == 0) {
						return CompareUtility.Compare(y.columnRange, x.columnRange);
					}
					return result;
				});
			}
			foreach(var info in information) {
				if(info != null) {
					if(int.TryParse(info.id, out var id)) {
						UGraphElement element = null;
						if(graph != null) {
							element = graph.GetGraphElement(id);
							if(element == null && int.TryParse(info.ghostID, out var gID)) {
								element = graph.GetGraphElement(gID);
							}
						}
						else if(info.ownerID != 0) {
#if UNITY_6000_4_OR_NEWER
							var obj = EditorUtility.EntityIdToObject(EntityId.FromULong((ulong)info.ownerID));
#else
							var obj = EditorUtility.InstanceIDToObject(info.ownerID);
#endif
							if(obj is IGraph g) {
								element = g.GetGraphElement(id);
								if(element == null && int.TryParse(info.ghostID, out var gID)) {
									element = g.GetGraphElement(gID);
								}
							}
						}
						if(element != null) {
							return element;
						}
					}
				}
			}
			return null;
		}

		static uNodeEditor FocusWindow(uNodeEditor w) {
			window = w;
			if(!w.hasFocus) {
				w.Focus();
			}
			return w;
		}

		static bool IsWindowLocked(uNodeEditor w) {
			return w != null && w.selectedTab != null && w.selectedTab.locked;
		}




		/// <summary>
		/// True when the user holds Shift while triggering Open, requesting a new window.
		/// </summary>
		static bool RequestNewWindow() {
			return Event.current != null && (Event.current.modifiers & EventModifiers.Shift) != 0;
		}

		static uNodeEditor PrepareTargetWindow(UnityEngine.Object owner, uNodeEditor targetWindow, bool forceNewWindow, out TabData cachedGraph) {
			cachedGraph = null;
			if(forceNewWindow) {
				return ShowNewWindow();
			}
			var target = targetWindow != null ? targetWindow : EditorWindow.focusedWindow as uNodeEditor;
			if(target == null) {
				target = window;
			}
			if(target == null) {
				ShowWindow();
				target = window;
			}
			//A locked window must not be switched away: pick an unlocked window or open a new one.
			if(IsWindowLocked(target) && target.FindCachedGraph(owner) == null) {
				var unlocked = openWindows.FirstOrDefault(w => w != null && w != target && !IsWindowLocked(w));
				if(unlocked != null) {
					target = unlocked;
				}
				else {
					return ShowNewWindow();
				}
			}
			var cached = target.FindCachedGraph(owner);
			if(cached != null) {
				cachedGraph = cached;
				return FocusWindow(target);
			}
			//If the graph is already open in another window, focus that window instead of duplicating it.
			foreach(var w in openWindows) {
				if(w == null || w == target)
					continue;
				var otherCached = w.FindCachedGraph(owner);
				if(otherCached != null) {
					cachedGraph = otherCached;
					return FocusWindow(w);
				}
			}
			return FocusWindow(target);
		}

		static uNodeEditor ShowGraphData(uNodeEditor target, TabData tab, GraphEditorData data, UGraphElement canvas = null, BaseReference selection = null) {
			target.selectedTab = tab;
			target.selectedTab.selectedGraphData = data;
			if(canvas != null) {
				target.selectedTab.selectedGraphData.currentCanvas = canvas;
			}
			RecordRecentGraph(tab.owner ?? data.owner);
			target.ChangeEditorSelection(selection);
			target.Refresh();
			target.UpdatePosition();
			return target;
		}

		static void RecordRecentGraph(UnityEngine.Object owner) {
			if(owner == null)
				return;
			string path = AssetDatabase.GetAssetPath(owner);
			if(string.IsNullOrEmpty(path))
				return;
			var files = SavedData.lastOpenedFile;
			if(files == null) {
				files = new List<string>();
				SavedData.lastOpenedFile = files;
			}
			if(files.Count > 0 && files[0] == path)
				return;
			files.Remove(path);
			files.Insert(0, path);
			if(files.Count > 10) {
				files.RemoveRange(10, files.Count - 10);
			}
			cachedLastOpenedGraphs = null;
			SaveOptions();
		}

		public static uNodeEditor Open(IScriptGraph scriptGraph) {
			return OpenScriptGraph(scriptGraph, null, RequestNewWindow());
		}

		public static uNodeEditor OpenInNewWindow(IScriptGraph scriptGraph) {
			return OpenScriptGraph(scriptGraph, null, true);
		}

		static uNodeEditor OpenScriptGraph(IScriptGraph scriptGraph, uNodeEditor targetWindow, bool newWindow) {
			if(scriptGraph == null)
				throw new ArgumentNullException(nameof(scriptGraph));
			var target = PrepareTargetWindow(scriptGraph as UnityEngine.Object, targetWindow, newWindow, out var cachedGraph);
			if(cachedGraph != null) {
				for(int i = 0; i < cachedGraph.graphDatas.Count; i++) {
					var d = cachedGraph.graphDatas[i];
					if(d.owner == null) {
						cachedGraph.graphDatas.RemoveAt(i);
						i--;
						continue;
					}
					return ShowGraphData(target, cachedGraph, d);
				}
				var ED = new GraphEditorData();
				cachedGraph.graphDatas.Add(ED);
				return ShowGraphData(target, cachedGraph, ED);
			}
			var tabData = new TabData(scriptGraph as UnityEngine.Object);
			target.tabDatas.Add(tabData);
			return ShowGraphData(target, tabData, tabData.selectedGraphData);
		}

		public static uNodeEditor Open(IScriptGraphType scriptGraphType) {
			return OpenScriptGraphType(scriptGraphType, null, RequestNewWindow());
		}

		public static uNodeEditor OpenInNewWindow(IScriptGraphType scriptGraphType) {
			return OpenScriptGraphType(scriptGraphType, null, true);
		}

		static uNodeEditor OpenScriptGraphType(IScriptGraphType scriptGraphType, uNodeEditor targetWindow, bool newWindow) {
			if(scriptGraphType == null)
				throw new ArgumentNullException(nameof(scriptGraphType));
			var owner = scriptGraphType.ScriptTypeData.scriptGraphReference;
			var target = PrepareTargetWindow(owner, targetWindow, newWindow, out var cachedGraph);
			if(cachedGraph != null) {
				for(int i = 0; i < cachedGraph.graphDatas.Count; i++) {
					var d = cachedGraph.graphDatas[i];
					if(!object.ReferenceEquals(d.owner, scriptGraphType))
						continue;
					if(d.owner == null) {
						cachedGraph.graphDatas.RemoveAt(i);
						i--;
						continue;
					}
					return ShowGraphData(target, cachedGraph, d);
				}
				var ED = new GraphEditorData(scriptGraphType as UnityEngine.Object);
				cachedGraph.graphDatas.Add(ED);
				return ShowGraphData(target, cachedGraph, ED);
			}
			var tabData = new TabData(owner);
			target.tabDatas.Add(tabData);
			return ShowGraphData(target, tabData, tabData.selectedGraphData);
		}

		public static uNodeEditor Open(IGraph graph, UGraphElement canvas = null) {
			return OpenGraph(graph, canvas, null, RequestNewWindow());
		}

		public static uNodeEditor OpenInNewWindow(IGraph graph, UGraphElement canvas = null) {
			return OpenGraph(graph, canvas, null, true);
		}

		public static uNodeEditor OpenInNewWindow(UnityEngine.Object owner) {
			if(owner is IScriptGraph scriptGraph) {
				return OpenInNewWindow(scriptGraph);
			}
			if(owner is IScriptGraphType scriptGraphType) {
				return OpenInNewWindow(scriptGraphType);
			}
			if(owner is IGraph graph) {
				return OpenInNewWindow(graph);
			}
			throw new ArgumentException("Cannot open this object in a new graph window: " + owner);
		}

		static uNodeEditor OpenGraph(IGraph graph, UGraphElement canvas, uNodeEditor targetWindow, bool newWindow) {
			if(graph == null)
				throw new ArgumentNullException(nameof(graph));
			if(canvas != null) {
				if(canvas.graphContainer != null && canvas.graphContainer != graph)
					throw new Exception("Invalid canvas");
				if(canvas is NodeContainer) {

				}
				else if(canvas is NodeObject) {
					UGraphElement current = canvas;
					while(current != null) {
						if(current is NodeContainer) {
							canvas = current;
							break;
						}
						else if(current is NodeObject node && node.node is ISuperNode) {
							canvas = current;
							break;
						}
						current = current.parent;
					}
					if(current == null)
						canvas = null;
				}
				//else {
				//	throw new Exception("Invalid canvas");
				//}
			}
			var owner = graph as UnityEngine.Object;
			if(uNodeEditorUtility.IsPrefabInstance(owner)) {
				throw new Exception("Cannot edit graph when the graph is PrefabInstance, edit original graph instead.");
			}
			if(graph is IScriptGraphType) {
				owner = (graph as IScriptGraphType).ScriptTypeData.scriptGraph as UnityEngine.Object;
			}
			BaseReference selection = null;
			if(canvas != null) {
				selection = BaseReference.FromValue(canvas);
			}
			var target = PrepareTargetWindow(owner, targetWindow, newWindow, out var cachedGraph);
			if(cachedGraph != null) {
				for(int i = 0; i < cachedGraph.graphDatas.Count; i++) {
					var d = cachedGraph.graphDatas[i];
					if(d.graph != graph)
						continue;
					if(d.owner == null) {
						cachedGraph.graphDatas.RemoveAt(i);
						i--;
						continue;
					}
					return ShowGraphData(target, cachedGraph, d, canvas, selection);
				}
				var ED = new GraphEditorData(graph as UnityEngine.Object);
				cachedGraph.graphDatas.Add(ED);
				return ShowGraphData(target, cachedGraph, ED, canvas, selection);
			}
			var tabData = new TabData(owner);
			target.tabDatas.Add(tabData);
			return ShowGraphData(target, tabData, tabData.selectedGraphData, canvas, selection);
		}

		public static void OpenFilePanel(bool openInNewWindow = false, uNodeEditor targetWindow = null) {
			var path = EditorUtility.OpenFilePanel("Open graph", "", "asset");
			if(string.IsNullOrEmpty(path) == false && File.Exists(path) && path.StartsWith(Application.dataPath)) {
				path = path.Remove(0, Application.dataPath.Length - "Assets".Length);
				var obj = AssetDatabase.LoadMainAssetAtPath(path);
				if(obj is IScriptGraph || obj is IScriptGraphType || obj is IGraph) {
					if(openInNewWindow) {
						OpenInNewWindow(obj);
					}
					else if(obj is IScriptGraph scriptGraph) {
						OpenScriptGraph(scriptGraph, targetWindow, false);
					}
					else if(obj is IScriptGraphType scriptGraphType) {
						OpenScriptGraphType(scriptGraphType, targetWindow, false);
					}
					else {
						OpenGraph(obj as IGraph, null, targetWindow, false);
					}
				}
				else {
					uNodeEditorUtility.DisplayErrorMessage("Invalid file");
				}
			}
		}

		TabData FindCachedGraph(UnityEngine.Object owner) {
			foreach(var data in tabDatas) {
				if(data == null)
					continue;
				if(data.owner == owner) {
					return data;
				}
			}
			return null;
		}
		#endregion

		#region Utilities
		public void GenerateSource() {
			GenerationUtility.CompileNativeGraph(selectedTab.owner);
		}

		public void PreviewSource() {
			Directory.CreateDirectory(GenerationUtility.tempFolder);
			char separator = Path.DirectorySeparatorChar;
			try {
				System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();
				watch.Start();
				var script = GenerationUtility.GenerateCSharpScript(selectedTab.owner, (progress, text) => {
					EditorUtility.DisplayProgressBar($"Generating C# Scripts", text, progress);
				});
				if(preferenceData.generatorData != null && preferenceData.generatorData.analyzeScript) {
					script.postScriptModifier += EditorBinding.AnalizeCode;
				}
				var generatedScript = script.ToScript(out var informations);
				string path = GenerationUtility.tempFolder + separator + script.fileName + ".cs";
				using(StreamWriter sw = new StreamWriter(path)) {
					sw.Write(generatedScript);
					sw.Close();
				}
				watch.Stop();
				string originalScript = generatedScript;
				EditorUtility.DisplayProgressBar($"Generating C# Scripts", "Analizing Generated C# Script", 1);
				//Debug.LogFormat("Generating C# took {0,8:N3} s.", watch.Elapsed.TotalSeconds);

				string highlight = EditorBinding.HighlightSyntax(generatedScript);
				if(!string.IsNullOrEmpty(highlight)) {
					generatedScript = highlight;
				}

				var previewWindow = PreviewSourceWindow.ShowWindow(generatedScript, originalScript);
				previewWindow.informations = informations?.ToArray();
				previewWindow.OnChanged(graphData);
				EditorUtility.ClearProgressBar();
#if UNODE_DEBUG || UNODE_DEV
				uNodeEditorUtility.CopyToClipboard(script.ToRawScript());
#endif
			}
			catch(Exception ex) {
				EditorUtility.ClearProgressBar();
				Debug.LogError("Aborting Generating C# Script because of errors.\nErrors: " + ex.ToString());
				throw;
			}
		}

		public static void PatchScript(Type scriptType, TabData tab) {
			if(tab.owner == null || EditorBinding.patchType == null)
				return;
			try {
				System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();
				watch.Start();
				var script = GenerationUtility.GenerateCSharpScript(tab.owner, (progress, text) => {
					EditorUtility.DisplayProgressBar($"Generating C# Scripts", text, progress);
				});
				var dir = "TempScript" + Path.DirectorySeparatorChar + "Patched";
				Directory.CreateDirectory(dir);
				var path = Path.GetFullPath(dir) + Path.DirectorySeparatorChar + script.fileName + ".cs";
				using(StreamWriter sw = new StreamWriter(path)) {
					var generatedScript = script.ToScript(out var informations, true);
					SavedData.UnregisterGraphInfo(script.graphOwner);
					if(informations != null) {
						SavedData.RegisterGraphInfos(informations, script.graphOwner, path);
					}
					sw.Write(generatedScript);
					sw.Close();
				}
				GraphEditorUtility.UpdateDatabase(new[] { script });
				//if(generatorSettings.convertLineEnding) {
				//	generatedScript = ConvertLineEnding(generatedScript,
				//		Application.platform != RuntimePlatform.WindowsEditor);
				//}
				EditorUtility.DisplayProgressBar("Compiling", "", 1);
				var assembly = GenerationUtility.CompileFromFile(path);
				if(assembly != null) {
					string typeName;
					if(tab.selectedGraphData?.graph is IScriptGraphType openedType) {
						typeName = openedType.GetReflectionFullName(script.Namespace);
					}
					else {
						typeName = script.Namespace.Add(".") + script.classNames.First().Value;
					}
					var type = assembly.GetType(typeName);
					if(type != null) {
						EditorUtility.DisplayProgressBar("Patching", "Patch generated c# into existing script.", 1);
						EditorBinding.patchType(scriptType, type);
						//ReflectionUtils.RegisterRuntimeAssembly(assembly);
						//ReflectionUtils.UpdateAssemblies();
						//ReflectionUtils.GetAssemblies();
						watch.Stop();
						Debug.LogFormat("Generating & Patching type: {1} took {0,8:N3} s.", watch.Elapsed.TotalSeconds, scriptType);
					}
					else {
						watch.Stop();
						Debug.LogError($"Error on patching script because type: {typeName} is not found.");
					}
				}
			}
			catch {
				Debug.LogError("Aborting Generating C# Script because have error.");
				throw;
			}
			finally {
				EditorUtility.ClearProgressBar();
			}
		}

		public static GraphDebug.DebugData GetDebugData(out object debugTarget) {
			if(uNodeUtility.isPlaying && window != null && window.graphData != null) {
				debugTarget = window.graphData.debugTarget;
				return GetDebugData(window.graphData);
			}
			debugTarget = null;
			return null;
		}

		public static GraphDebug.DebugData GetDebugData(GraphEditorData data) {
			object debugObject = data.debugTarget;
			if(uNodeUtility.isPlaying && debugObject != null) {
				if(debugObject is GraphDebug.DebugData) {
					return debugObject as GraphDebug.DebugData;
				}
				else if(GraphDebug.debugData.TryGetValue(data.graph.GetGraphID(), out var debugMap)) {
					debugMap.TryGetValue(debugObject, out var val);
					return val;
				}
				//var db = uNodeUtility.debugData;
				//var id = uNodeUtility.GetObjectID(editorData.graph);
			}
			return null;
		}
		#endregion
	}

}
