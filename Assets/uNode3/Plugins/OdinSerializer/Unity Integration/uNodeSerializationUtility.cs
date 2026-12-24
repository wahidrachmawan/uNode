using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace MaxyGames.OdinSerializer.Unity_Integration {
	using System;
	using System.Collections.Generic;
	using System.IO;
	using UnityEngine;
	using Utilities;

	public static class uNodeSerializationUtility {
		private static IDataReader GetCachedReader(out IDisposable cache, DataFormat format, Stream stream, DeserializationContext context) {
			IDataReader reader;

			if(format == DataFormat.Binary) {
				var binaryCache = Cache<BinaryDataReader>.Claim();
				var binaryReader = binaryCache.Value;

				binaryReader.Stream = stream;
				binaryReader.Context = context;
				binaryReader.PrepareNewSerializationSession();

				reader = binaryReader;
				cache = binaryCache;
			} else if(format == DataFormat.JSON) {
				var jsonCache = Cache<JsonDataReader>.Claim();
				var jsonReader = jsonCache.Value;

				jsonReader.Stream = stream;
				jsonReader.Context = context;
				jsonReader.PrepareNewSerializationSession();

				reader = jsonReader;
				cache = jsonCache;
			} else if(format == DataFormat.Nodes) {
				throw new InvalidOperationException("Cannot automatically create a reader for the format '" + DataFormat.Nodes + "', because it does not use a stream.");
			} else {
				throw new NotImplementedException(format.ToString());
			}

			return reader;
		}

		public static object DeserializeValueWeak(byte[] bytes, DataFormat format, Type type, DeserializationContext context = null) {
			using(var stream = CachedMemoryStream.Claim(bytes)) {
				return DeserializeValueWeak(stream.Value.MemoryStream, format, type, context);
			}
		}

		public static object DeserializeValueWeak(byte[] bytes, DataFormat format, List<UnityEngine.Object> referencedUnityObjects, Type type, DeserializationContext context = null) {
			using(var stream = CachedMemoryStream.Claim(bytes)) {
				return DeserializeValueWeak(stream.Value.MemoryStream, format, referencedUnityObjects, type, context);
			}
		}

		public static object DeserializeValueWeak(Stream stream, DataFormat format, Type type, DeserializationContext context = null) {
			IDisposable cache;
			var reader = GetCachedReader(out cache, format, stream, context);

			try {
				if(context != null) {
					return DeserializeValueWeak(reader, type);
				}
				else {
					using(var con = Cache<DeserializationContext>.Claim()) {
						reader.Context = con;
						return DeserializeValueWeak(reader, type);
					}
				}
			}
			finally {
				cache.Dispose();
			}
		}

		public static object DeserializeValueWeak(Stream stream, DataFormat format, List<UnityEngine.Object> referencedUnityObjects, Type type, DeserializationContext context = null) {
			IDisposable cache;
			var reader = GetCachedReader(out cache, format, stream, context);

			try {
				if(context != null) {
					return DeserializeValueWeak(reader, referencedUnityObjects, type);
				} else {
					using(var con = Cache<DeserializationContext>.Claim()) {
						reader.Context = con;
						return DeserializeValueWeak(reader, referencedUnityObjects, type);
					}
				}
			}
			finally {
				cache.Dispose();
			}
		}

		public static object DeserializeValueWeak(List<SerializationNode> nodes, List<UnityEngine.Object> referencedUnityObjects, Type type, DeserializationContext context = null) {
			if(context != null) {
				using(var reader = new SerializationNodeDataReader(context))
				using(var resolver = Cache<UnityReferenceResolver>.Claim()) {
					resolver.Value.SetReferencedUnityObjects(referencedUnityObjects);
					context.IndexReferenceResolver = resolver.Value;

					reader.Nodes = nodes;

					return DeserializeValueWeak(reader, referencedUnityObjects, type);
				}
			}
			else {
				using(var newContext = Cache<DeserializationContext>.Claim())
				using(var reader = new SerializationNodeDataReader(newContext))
				using(var resolver = Cache<UnityReferenceResolver>.Claim()) {
					resolver.Value.SetReferencedUnityObjects(referencedUnityObjects);
					newContext.Value.IndexReferenceResolver = resolver.Value;

					reader.Nodes = nodes;

					return DeserializeValueWeak(reader, referencedUnityObjects, type);
				}
			}
		}

		public static object DeserializeValueWeak(List<SerializationNode> nodes, Type type, DeserializationContext context = null) {
			if(context != null) {
				using(var reader = new SerializationNodeDataReader(context)) {
					reader.Nodes = nodes;

					return DeserializeValueWeak(reader, type);
				}
			}
			else {
				using(var newContext = Cache<DeserializationContext>.Claim())
				using(var reader = new SerializationNodeDataReader(newContext)) {
					reader.Nodes = nodes;

					return DeserializeValueWeak(reader, type);
				}
			}
		}

		public static object DeserializeValueWeak(IDataReader reader, Type type) {
			return Serializer.Get(type).ReadValueWeak(reader);
		}

		public static object DeserializeValueWeak(IDataReader reader, List<UnityEngine.Object> referencedUnityObjects, Type type) {
			using(var unityResolver = Cache<UnityReferenceResolver>.Claim()) {
				unityResolver.Value.SetReferencedUnityObjects(referencedUnityObjects);
				reader.Context.IndexReferenceResolver = unityResolver.Value;
				return Serializer.Get(type).ReadValueWeak(reader);
			}
		}

		public static void SerializeToNodes<T>(T value, ref List<SerializationNode> nodes, ref List<UnityEngine.Object> referencedUnityObjects, SerializationContext context = null) {
			if(context == null) {
				using(var newContext = Cache<SerializationContext>.Claim())
				using(var writer = new SerializationNodeDataWriter(newContext))
				using(var resolver = Cache<UnityReferenceResolver>.Claim()) {
					if(nodes != null) {
						// Reuse pre-expanded list to keep GC down
						nodes.Clear();
						writer.Nodes = nodes;
					}

					resolver.Value.SetReferencedUnityObjects(referencedUnityObjects);

					newContext.Value.Config.SerializationPolicy = SerializationPolicies.Unity;
					newContext.Value.IndexReferenceResolver = resolver.Value;

					writer.Context = newContext;

					SerializationUtility.SerializeValue(value, writer);

					nodes = writer.Nodes;
					referencedUnityObjects = resolver.Value.GetReferencedUnityObjects();
				}
			}
			else {
				using(var writer = new SerializationNodeDataWriter(context))
				using(var resolver = Cache<UnityReferenceResolver>.Claim()) {
					if(nodes != null) {
						// Reuse pre-expanded list to keep GC down
						nodes.Clear();
						writer.Nodes = nodes;
					}

					resolver.Value.SetReferencedUnityObjects(referencedUnityObjects);
					context.IndexReferenceResolver = resolver.Value;

					SerializationUtility.SerializeValue(value, writer);

					nodes = writer.Nodes;
					referencedUnityObjects = resolver.Value.GetReferencedUnityObjects();
				}
			}
		}

		public static void SerializeToNodes<T>(T value, ref List<SerializationNode> nodes, SerializationContext context = null) {
			if(context == null) {
				using(var newContext = Cache<SerializationContext>.Claim())
				using(var writer = new SerializationNodeDataWriter(newContext)) {
					if(nodes != null) {
						// Reuse pre-expanded list to keep GC down
						nodes.Clear();
						writer.Nodes = nodes;
					}

					newContext.Value.Config.SerializationPolicy = SerializationPolicies.Unity;

					writer.Context = newContext;

					SerializationUtility.SerializeValue(value, writer);

					nodes = writer.Nodes;
				}
			}
			else {
				using(var writer = new SerializationNodeDataWriter(context)) {
					if(nodes != null) {
						// Reuse pre-expanded list to keep GC down
						nodes.Clear();
						writer.Nodes = nodes;
					}

					SerializationUtility.SerializeValue(value, writer);

					nodes = writer.Nodes;
				}
			}
		}

		public static void SerializeToNodesWeak(object value, ref List<SerializationNode> nodes, SerializationContext context = null) {
			if(context == null) {
				using(var newContext = Cache<SerializationContext>.Claim())
				using(var writer = new SerializationNodeDataWriter(newContext)) {
					if(nodes != null) {
						// Reuse pre-expanded list to keep GC down
						nodes.Clear();
						writer.Nodes = nodes;
					}

					newContext.Value.Config.SerializationPolicy = SerializationPolicies.Unity;

					writer.Context = newContext;

					SerializationUtility.SerializeValueWeak(value, writer);

					nodes = writer.Nodes;
				}
			}
			else {
				using(var writer = new SerializationNodeDataWriter(context)){
					if(nodes != null) {
						// Reuse pre-expanded list to keep GC down
						nodes.Clear();
						writer.Nodes = nodes;
					}

					SerializationUtility.SerializeValueWeak(value, writer);

					nodes = writer.Nodes;
				}
			}
		}

		public static void SerializeToNodesWeak(object value, ref List<SerializationNode> nodes, ref List<UnityEngine.Object> referencedUnityObjects, SerializationContext context = null) {
			if(context == null) {
				using(var newContext = Cache<SerializationContext>.Claim())
				using(var writer = new SerializationNodeDataWriter(newContext))
				using(var resolver = Cache<UnityReferenceResolver>.Claim()) {
					if(nodes != null) {
						// Reuse pre-expanded list to keep GC down
						nodes.Clear();
						writer.Nodes = nodes;
					}

					resolver.Value.SetReferencedUnityObjects(referencedUnityObjects);

					newContext.Value.Config.SerializationPolicy = SerializationPolicies.Unity;
					newContext.Value.IndexReferenceResolver = resolver.Value;

					writer.Context = newContext;

					SerializationUtility.SerializeValueWeak(value, writer);

					nodes = writer.Nodes;
					referencedUnityObjects = resolver.Value.GetReferencedUnityObjects();
				}
			}
			else {
				using(var writer = new SerializationNodeDataWriter(context))
				using(var resolver = Cache<UnityReferenceResolver>.Claim()) {
					if(nodes != null) {
						// Reuse pre-expanded list to keep GC down
						nodes.Clear();
						writer.Nodes = nodes;
					}

					resolver.Value.SetReferencedUnityObjects(referencedUnityObjects);
					context.IndexReferenceResolver = resolver.Value;

					SerializationUtility.SerializeValueWeak(value, writer);

					nodes = writer.Nodes;
					referencedUnityObjects = resolver.Value.GetReferencedUnityObjects();
				}
			}
		}
	}
}
