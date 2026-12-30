using System;
using System.Collections.Generic;
using System.Reflection;

namespace MaxyGames.UNode {
	/// <summary>
	/// Helpers for ScriptGraph type graphs that are nested inside another type graph
	/// of the same ScriptGraph asset.
	/// </summary>
	public static class ScriptTypeNesting {
		static readonly HashSet<string> CSharpKeywords = new HashSet<string>() {
			"abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
			"class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else",
			"enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for",
			"foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock",
			"long", "namespace", "new", "null", "object", "operator", "out", "override", "params",
			"private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short",
			"sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true",
			"try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual",
			"void", "volatile", "while"
		};

		static bool IsInvalidTypeName(string typeName) {
			if(string.IsNullOrEmpty(typeName))
				return true;
			if(CSharpKeywords.Contains(typeName))
				return true;
			return uNodeUtility.AutoCorrectName(typeName) != typeName;
		}
		/// <summary>
		/// True when the type can contain nested types (class, struct or interface).
		/// Enums cannot contain nested types.
		/// </summary>
		public static bool CanHaveNestedTypes(this IScriptGraphType type) {
			return type is ClassScript || type is InterfaceScript;
		}

		public static IScriptGraphType GetParentType(this IScriptGraphType type) {
			return type?.ScriptTypeData?.parentType;
		}

		public static bool IsNested(this IScriptGraphType type) {
			return type != null && type.ScriptTypeData != null && type.ScriptTypeData.parentType != null;
		}

		public static IEnumerable<IScriptGraphType> GetNestedTypes(this IScriptGraphType type) {
			var scriptGraph = type?.ScriptTypeData?.scriptGraph;
			if(scriptGraph == null)
				yield break;
			foreach(var candidate in scriptGraph.TypeList.GetTypes()) {
				if(object.ReferenceEquals(candidate.GetParentType(), type))
					yield return candidate;
			}
		}

		private const BindingFlags EnclosingStaticFlags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;

		private static bool ContainsMemberName<T>(List<T> members, string name) where T : MemberInfo {
			for(int i = 0; i < members.Count; i++) {
				if(members[i] != null && members[i].Name == name)
					return true;
			}
			return false;
		}

		private static Type GetEnclosingReflectionType(IScriptGraphType type) {
			if(type != null && type.IsNested()) {
				var parent = type.GetParentType();
				if(parent is IReflectionType reflectionType) {
					return reflectionType.ReflectionType;
				}
			}
			return null;
		}

		public static void AddEnclosingStaticFields(IScriptGraphType type, List<FieldInfo> members) {
			var enclosingType = GetEnclosingReflectionType(type);
			if(enclosingType == null)
				return;
			foreach(var field in enclosingType.GetFields(EnclosingStaticFlags)) {
				if(field != null && field.IsStatic && !ContainsMemberName(members, field.Name)) {
					members.Add(field);
				}
			}
		}

		public static void AddEnclosingStaticProperties(IScriptGraphType type, List<PropertyInfo> members) {
			var enclosingType = GetEnclosingReflectionType(type);
			if(enclosingType == null)
				return;
			foreach(var property in enclosingType.GetProperties(EnclosingStaticFlags)) {
				if(property == null)
					continue;
				var accessor = property.GetGetMethod(true) ?? property.GetSetMethod(true);
				if(accessor != null && accessor.IsStatic && !ContainsMemberName(members, property.Name)) {
					members.Add(property);
				}
			}
		}

		public static void AddEnclosingStaticMethods(IScriptGraphType type, List<MethodInfo> members) {
			var enclosingType = GetEnclosingReflectionType(type);
			if(enclosingType == null)
				return;
			foreach(var method in enclosingType.GetMethods(EnclosingStaticFlags)) {
				if(method != null && method.IsStatic && !ContainsMemberName(members, method.Name)) {
					members.Add(method);
				}
			}
		}

		/// <summary>
		/// Names from outermost to innermost, e.g. "Outer.Inner".
		/// </summary>
		public static string GetTypeNameChain(this IScriptGraphType type, char separator = '.') {
			var names = new List<string>();
			var current = type;
			int guard = 0;
			while(current != null && guard++ < 64) {
				names.Add(current.ScriptName);
				var parent = current.GetParentType();
				if(parent == null)
					break;
				current = parent;
			}
			names.Reverse();
			return string.Join(separator.ToString(), names);
		}

		/// <summary>
		/// C# full name with dots: "My.Ns.Outer.Inner".
		/// </summary>
		public static string GetFullTypeName(this IScriptGraphType type, string @namespace = null) {
			if(type == null)
				return string.Empty;
			var ns = @namespace ?? type.ScriptTypeData?.scriptGraph?.Namespace;
			var chain = type.GetTypeNameChain('.');
			return string.IsNullOrEmpty(ns) ? chain : ns + "." + chain;
		}

		/// <summary>
		/// Display name that distinguishes nested types, e.g. "Outer.Inner".
		/// Top-level types keep their short name.
		/// </summary>
		public static string GetDisplayTypeName(this IScriptGraphType type) {
			if(type == null)
				return string.Empty;
			return type.IsNested() ? type.GetTypeNameChain('.') : type.ScriptName;
		}

		/// <summary>
		/// Reflection full name with '+': "My.Ns.Outer+Inner".
		/// This is the name used by System.Type.GetType and TypeSerializer.ToType.
		/// </summary>
		public static string GetReflectionFullName(this IScriptGraphType type, string @namespace = null) {
			if(type == null)
				return string.Empty;
			var ns = @namespace ?? type.ScriptTypeData?.scriptGraph?.Namespace;
			var chain = type.GetTypeNameChain('+');
			return string.IsNullOrEmpty(ns) ? chain : ns + "." + chain;
		}

		/// <summary>
		/// Reflection full name for any graph. Nested ScriptGraph types use the '+' form,
		/// other graphs use their full graph name.
		/// </summary>
		public static string GetReflectionTypeName(this IGraph graph, string @namespace = null) {
			if(graph is IScriptGraphType scriptType)
				return scriptType.GetReflectionFullName(@namespace);
			return graph != null ? graph.GetFullGraphName() : string.Empty;
		}

		/// <summary>
		/// Returns null when the nesting is valid, else a readable error message.
		/// </summary>
		public static string GetValidationError(this IScriptGraphType type) {
			if(type == null || !type.IsNested())
				return null;
			return type.GetValidationError(type.ScriptName);
		}

		/// <summary>
		/// Returns null when the type can use the candidate name, else a readable error message.
		/// </summary>
		public static string GetValidationError(this IScriptGraphType type, string candidateName) {
			if(type == null)
				return "Type is null.";
			if(IsInvalidTypeName(candidateName))
				return $"Type name '{candidateName}' is not a valid C# identifier.";
			if(type.ScriptTypeData == null)
				return "Type has no script type data.";
			var parent = type.GetParentType();
			if(parent == null) {
				var scriptGraph = type.ScriptTypeData.scriptGraph;
				if(scriptGraph != null) {
					foreach(var sibling in scriptGraph.TypeList.GetTypes()) {
						if(!object.ReferenceEquals(sibling, type) && sibling.GetParentType() == null && sibling.ScriptName == candidateName)
							return $"Type name '{candidateName}' is already used in this ScriptGraph.";
					}
				}
				return null;
			}
			if(type.ScriptTypeData.scriptGraph == null ||
			   !object.ReferenceEquals(type.ScriptTypeData.scriptGraph, parent.ScriptTypeData?.scriptGraph))
				return $"Nested type '{candidateName}' must be in the same ScriptGraph as its parent '{parent.ScriptName}'.";
			if(!parent.CanHaveNestedTypes())
				return $"Type '{parent.ScriptName}' cannot contain nested types.";
			if(candidateName == parent.ScriptName)
				return $"Nested type '{candidateName}' cannot have the same name as its parent.";
			if(parent is IGraph parentGraph) {
				foreach(var variable in parentGraph.GetVariables()) {
					if(variable != null && variable.name == candidateName)
						return $"Nested type name '{candidateName}' is already used by a field in '{parent.ScriptName}'.";
				}
				foreach(var property in parentGraph.GetProperties()) {
					if(property != null && property.name == candidateName)
						return $"Nested type name '{candidateName}' is already used by a property in '{parent.ScriptName}'.";
				}
				foreach(var function in parentGraph.GetFunctions()) {
					if(function != null && function.name == candidateName)
						return $"Nested type name '{candidateName}' is already used by a method in '{parent.ScriptName}'.";
				}
			}
			foreach(var sibling in parent.GetNestedTypes()) {
				if(!object.ReferenceEquals(sibling, type) && sibling.ScriptName == candidateName)
					return $"Nested type name '{candidateName}' is already used in '{parent.ScriptName}'.";
			}
			int guard = 0;
			var current = parent;
			while(current != null && guard++ < 64) {
				if(object.ReferenceEquals(current, type))
					return $"Nested type '{candidateName}' creates a nesting cycle.";
				current = current.GetParentType();
			}
			return null;
		}
	}
}
