using System;
using System.Collections.Generic;
using UnityEngine;

namespace MaxyGames.UNode.Editors {
	/// <summary>
	/// Logs swallowed completion exceptions once per category so repeated keystrokes do not spam the console.
	/// </summary>
#if UNITY_6000_7_OR_NEWER
	[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
	internal static class CompletionDiagnostics {
		private static readonly HashSet<string> loggedCategories = new HashSet<string>();
		private static readonly object logLock = new object();

		public static void LogOnce(string category, Exception exception) {
			if(exception == null) {
				return;
			}
			category = string.IsNullOrEmpty(category) ? "general" : category;
			lock(logLock) {
				if(!loggedCategories.Add(category)) {
					return;
				}
			}
			try {
				Debug.LogWarning("[uNode AutoComplete] " + category + ": " + exception.GetType().Name + ": " + exception.Message);
			}
			catch { }
		}
	}
}
