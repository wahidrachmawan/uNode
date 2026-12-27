using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEditor;
using MaxyGames.OdinSerializer;
using Object = UnityEngine.Object;

namespace MaxyGames.UNode.Editors {
	/// <summary>
	/// A persisted reference to a Unity asset stored in a template file.
	/// </summary>
	[Serializable]
	public class GraphTemplateReference {
		public string path;
		public string guid;
		public int uid;

		public static GraphTemplateReference Create(Object obj) {
			if(obj == null)
				return null;
			var path = AssetDatabase.GetAssetPath(obj);
			if(string.IsNullOrEmpty(path))
				return null;
			return new GraphTemplateReference() {
				path = path,
				guid = AssetDatabase.AssetPathToGUID(path),
				uid = uNodeUtility.GetObjectID(obj),
			};
		}

		public Object Resolve() {
			if(!string.IsNullOrEmpty(guid)) {
				var tempPath = AssetDatabase.GUIDToAssetPath(guid);
				if(!string.IsNullOrEmpty(tempPath)) {
					path = tempPath;
				}
			}
			if(string.IsNullOrEmpty(path))
				return null;
			var obj = AssetDatabase.LoadAssetAtPath(path, typeof(Object));
			if(obj == null)
				return null;
			if(uNodeUtility.GetObjectID(obj) == uid) {
				return obj;
			}
			var objs = AssetDatabase.LoadAllAssetsAtPath(path);
			if(objs != null) {
				for(int i = 0; i < objs.Length; i++) {
					if(objs[i] != null && uNodeUtility.GetObjectID(objs[i]) == uid) {
						return objs[i];
					}
				}
			}
			return null;
		}
	}

	/// <summary>
	/// Contents of a graph template file. Saved as Odin binary bytes with all fields
	/// kept public so the format is easy to inspect and extend.
	/// </summary>
	[Serializable]
	public class GraphTemplateFile {
		public const int CurrentVersion = 2;

		/// <summary>Format version.</summary>
		public int version = CurrentVersion;
		/// <summary>Full type name of the source graph kind (e.g. MaxyGames.UNode.ClassDefinition).</summary>
		public string graphKind;
		/// <summary>Human readable kind label shown in the editor.</summary>
		public string graphKindDisplay;
		/// <summary>Odin binary serialized Graph payload.</summary>
		public byte[] graphData;
		/// <summary>Unity asset references used by the serialized graph.</summary>
		public GraphTemplateReference[] references;

		public void Save(string filePath) {
			var dir = Path.GetDirectoryName(filePath);
			if(!string.IsNullOrEmpty(dir)) {
				Directory.CreateDirectory(dir);
			}
			byte[] bytes;
			using(var cache = SerializerUtility.UnitySerializationContext) {
				bytes = MaxyGames.OdinSerializer.SerializationUtility.SerializeValue(this, DataFormat.Binary, cache);
			}
			File.WriteAllBytes(filePath, bytes);
		}

		public static GraphTemplateFile Load(string filePath) {
			if(string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
				return null;
			try {
				var bytes = File.ReadAllBytes(filePath);
				using(var cache = SerializerUtility.UnityDeserializationContext) {
					return MaxyGames.OdinSerializer.SerializationUtility.DeserializeValue<GraphTemplateFile>(bytes, DataFormat.Binary, cache);
				}
			}
			catch(Exception ex) {
				Debug.LogException(ex);
				return null;
			}
		}

		/// <summary>
		/// Deserialize the stored Graph payload with its Unity asset references resolved.
		/// </summary>
		public Graph LoadGraph() {
			if(graphData == null || graphData.Length == 0)
				return null;
			var serializedData = new OdinSerializedData() {
				data = graphData,
				format = DataFormat.Binary,
				references = new List<Object>(),
			};
			if(references != null) {
				for(int i = 0; i < references.Length; i++) {
					serializedData.references.Add(references[i] != null ? references[i].Resolve() : null);
				}
			}
			using(var cache = SerializerUtility.UnityDeserializationContext) {
				return SerializerUtility.Deserialize<Graph>(serializedData, cache);
			}
		}

		/// <summary>
		/// Capture a graph into a template file object.
		/// </summary>
		public static GraphTemplateFile Create(IGraph graph) {
			if(graph == null || graph.GraphData == null)
				return null;
			OdinSerializedData serializedData;
			using(var cache = SerializerUtility.UnitySerializationContext) {
				serializedData = SerializerUtility.SerializeValue<Graph>(graph.GraphData, DataFormat.Binary, cache);
			}
			var references = new List<GraphTemplateReference>();
			if(serializedData.references != null) {
				foreach(var reference in serializedData.references) {
					references.Add(GraphTemplateReference.Create(reference));
				}
			}
			return new GraphTemplateFile() {
				version = CurrentVersion,
				graphKind = GraphTemplateUtility.GetGraphKind(graph),
				graphKindDisplay = GraphTemplateUtility.GetGraphKindDisplay(graph),
				graphData = serializedData.data ?? Array.Empty<byte>(),
				references = references.ToArray(),
			};
		}
	}
}
