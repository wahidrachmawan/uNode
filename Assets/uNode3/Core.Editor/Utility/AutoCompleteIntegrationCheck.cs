#if UNODE_DEV
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using UnityEditor;
using UnityEngine;

namespace MaxyGames.UNode.Editors {
	/// <summary>
	/// Developer check for the shared auto complete integration: insertion rules, host symbols,
	/// settings factories and receiver member mode.
	/// </summary>
	public static class AutoCompleteIntegrationCheck {
		[MenuItem("Tools/uNode/Run Auto Complete Integration Check")]
		public static void RunFromMenu() {
			var report = Run(out bool passed);
			if(passed) {
				Debug.Log(report);
			}
			else {
				Debug.LogError(report);
			}
		}

		public static string Run(out bool passed) {
			var failures = new List<string>();
			var report = new StringBuilder();
			report.AppendLine("Auto Complete integration check");
			void Check(string name, Action test) {
				try {
					test();
					report.AppendLine("PASS: " + name);
				}
				catch(Exception ex) {
					failures.Add(name + ": " + ex.Message);
					report.AppendLine("FAIL: " + name + " - " + ex.Message);
				}
			}

			Check("CompletionInsertion end-of-text identifier", () => {
				var completion = new CompletionInfo() {
					name = "Mathf",
					kind = CompletionKind.Type,
					member = typeof(Mathf),
					isResolved = true,
				};
				var result = CompletionInsertion.Apply("Math", 4, completion);
				AssertEqual("Mathf", result.text, "text");
				AssertEqual(5, result.caretIndex, "caret");
				Assert(result.changed, "changed");
			});

			Check("CompletionInsertion mid-text suffix preserved", () => {
				var completion = new CompletionInfo() {
					name = "Clamp",
					kind = CompletionKind.Method,
					member = typeof(Mathf).GetMethod("Clamp", new[] { typeof(float), typeof(float), typeof(float) }),
					isResolved = true,
				};
				var result = CompletionInsertion.Apply("Cl()", 2, completion);
				AssertEqual("Clamp()", result.text, "text");
				AssertEqual(5, result.caretIndex, "caret");
				Assert(result.changed, "changed");
			});

			Check("CompletionInsertion conditional indexer", () => {
				var completion = new CompletionInfo() {
					name = "this",
					kind = CompletionKind.Property,
					isIndexer = true,
					member = typeof(List<int>).GetProperty("Item"),
					isResolved = true,
				};
				var result = CompletionInsertion.Apply("obj?.Le", 7, completion);
				AssertEqual("obj?[]", result.text, "text");
				AssertEqual(5, result.caretIndex, "caret");
				Assert(result.changed, "changed");
			});

			Check("CompletionInsertion generic caret inside angle brackets", () => {
				var completion = new CompletionInfo() {
					name = "List",
					kind = CompletionKind.Type,
					genericArity = 1,
					member = typeof(List<>),
					isResolved = true,
				};
				var result = CompletionInsertion.Apply("List", 4, completion);
				AssertEqual("List<>", result.text, "text");
				AssertEqual(5, result.caretIndex, "caret");
				Assert(result.changed, "changed");
			});

			Check("CompletionInsertion literal no duplicate", () => {
				var completion = new CompletionInfo() {
					name = "\"hi\"",
					kind = CompletionKind.Literal,
					member = typeof(string),
				};
				var result = CompletionInsertion.Apply("\"hi\"", 4, completion);
				AssertEqual("\"hi\"", result.text, "text");
				Assert(!result.changed, "changed");
			});

			Check("CompletionInsertion unchanged detection", () => {
				var completion = new CompletionInfo() {
					name = "Mathf",
					kind = CompletionKind.Type,
					member = typeof(Mathf),
					isResolved = true,
				};
				var result = CompletionInsertion.Apply("Mathf", 5, completion);
				AssertEqual("Mathf", result.text, "text");
				Assert(!result.changed, "changed");
			});

			Check("Custom symbols host declarations and compile", () => {
				var setting = new CompletionEvaluator.CompletionSetting() {
					namespaces = new[] { "UnityEngine", "System.Collections.Generic" },
					validCompletionKind = CompletionKind.uNodeParameter | CompletionKind.uNodeLocalVariable | CompletionKind.uNodeVariable | CompletionKind.Keyword,
					allowExpression = true,
					customSymbols = new List<CompletionInfo>() {
						new CompletionInfo() { name = "a", kind = CompletionKind.uNodeParameter, member = typeof(float) },
						new CompletionInfo() { name = "b", kind = CompletionKind.uNodeLocalVariable, member = typeof(int) },
						new CompletionInfo() { name = "c", kind = CompletionKind.uNodeVariable, member = typeof(string) },
						new CompletionInfo() { name = "a", kind = CompletionKind.uNodeParameter, member = typeof(string) },
						new CompletionInfo() { name = "1bad", kind = CompletionKind.uNodeParameter, member = typeof(float) },
						new CompletionInfo() { name = "a", kind = CompletionKind.uNodeVariable, member = typeof(string) },
					},
				};
				var host = RoslynHostSymbols.Capture(setting);
				AssertEqual(1, host.parameterDeclarations.Count(d => d.EndsWith(" a")), "parameter a declaration count");
				AssertEqual(0, host.parameterDeclarations.Count(d => d.Contains("1bad")), "invalid parameter declaration count");
				AssertEqual(1, host.localDeclarations.Count(d => d.Contains(" b")), "local b declaration count");
				AssertEqual(1, host.memberDeclarations.Count(d => d.Contains(" c")), "field c declaration count");
				AssertEqual(0, host.memberDeclarations.Count(d => d.EndsWith(" a;")), "parameter shadows same-named field");
				AssertEqual(1, host.uNodeCompletions.Count(c => c.name == "a"), "duplicate symbol name count");
				AssertEqual(CompletionKind.uNodeParameter, host.uNodeCompletions.First(c => c.name == "a").kind, "parameter should win over field");
				var errors = CompileHost(setting, host);
				Assert(errors.Count == 0, "host source compile errors: " + string.Join("; ", errors));
			});

			var data = RoslynCompletionData.Capture();
			var token = CancellationToken.None;

			Check("ForTypePicker returns types, namespaces and keywords", () => {
				var setting = AutoCompleteIntegration.ForTypePicker();
				var keywordResults = RoslynCompletionService.CompleteType("str", setting, data, -1, token, out _);
				Assert(keywordResults.Any(c => c.kind == CompletionKind.Keyword && c.name == "string"), "missing type keyword 'string'");
				var typeResults = RoslynCompletionService.CompleteType("Math", setting, data, -1, token, out _);
				Assert(typeResults.Any(c => c.kind == CompletionKind.Type && c.name == "Mathf"), "missing type 'Mathf'");
				var namespaceResults = RoslynCompletionService.CompleteType("Unity", setting, data, -1, token, out _);
				Assert(namespaceResults.Any(c => c.kind == CompletionKind.Namespace && c.name.StartsWith("Unity", StringComparison.OrdinalIgnoreCase)), "missing UnityEngine namespace");
			});

			Check("ForNamespace returns namespaces only", () => {
				var setting = AutoCompleteIntegration.ForNamespace();
				var results = RoslynCompletionService.CompleteType("Unity", setting, data, -1, token, out _);
				Assert(results.Length > 0, "no namespace results");
				Assert(results.All(c => c.kind == CompletionKind.Namespace), "non-namespace completion returned");
				Assert(results.Any(c => c.name.StartsWith("Unity", StringComparison.OrdinalIgnoreCase)), "missing UnityEngine namespace");
			});

			Check("ForExpression includes input symbols and statement keywords", () => {
				var inputs = AutoCompleteIntegration.CreateInputSymbols(new[] {
					("speed", typeof(float)),
					("speed", typeof(int)),
					("1bad", typeof(float)),
					("", typeof(float)),
				});
				AssertEqual(1, inputs.Count, "input symbol count");
				var expressionSetting = AutoCompleteIntegration.ForExpression(null, new[] { "UnityEngine", "System" }, inputs, allowStatements: false);
				new CompletionEvaluator(expressionSetting);
				var expressionHost = RoslynHostSymbols.Capture(expressionSetting);
				var expressionResults = RoslynCompletionService.Complete("sp", expressionSetting, data, expressionHost, -1, token, out _);
				Assert(expressionResults.Any(c => c.kind == CompletionKind.uNodeParameter && c.name == "speed"), "missing custom input symbol 'speed'");
				var expressionKeywords = RoslynCompletionService.Complete("ret", expressionSetting, data, expressionHost, -1, token, out _);
				Assert(!expressionKeywords.Any(c => c.kind == CompletionKind.Keyword && c.name == "return"), "return keyword should be excluded without statements");

				var statementSetting = AutoCompleteIntegration.ForExpression(null, new[] { "UnityEngine", "System" }, inputs, allowStatements: true);
				new CompletionEvaluator(statementSetting);
				var statementHost = RoslynHostSymbols.Capture(statementSetting);
				var statementKeywords = RoslynCompletionService.Complete("ret", statementSetting, data, statementHost, -1, token, out _);
				Assert(statementKeywords.Any(c => c.kind == CompletionKind.Keyword && c.name == "return"), "missing return keyword with statements enabled");
			});

			Check("ForExpression includes graph symbols and parameter shadows graph variable", () => {
				var graph = ScriptableObject.CreateInstance<MacroGraph>();
				try {
					var graphVariable = new Variable() { name = "gvar" };
					graphVariable.type = typeof(float);
					graph.GraphData.variableContainer.AddChild(graphVariable);

					var graphOnlySetting = AutoCompleteIntegration.ForExpression(graph, new[] { "UnityEngine", "System" }, null, allowStatements: true);
					new CompletionEvaluator(graphOnlySetting);
					var graphOnlyHost = RoslynHostSymbols.Capture(graphOnlySetting);
					var graphOnlyResults = RoslynCompletionService.Complete("gv", graphOnlySetting, data, graphOnlyHost, -1, token, out _);
					Assert(graphOnlyResults.Any(c => c.kind == CompletionKind.uNodeVariable && c.name == "gvar"), "missing graph variable symbol 'gvar'");

					var inputs = AutoCompleteIntegration.CreateInputSymbols(new[] { ("gvar", typeof(int)) });
					var shadowSetting = AutoCompleteIntegration.ForExpression(graph, new[] { "UnityEngine", "System" }, inputs, allowStatements: true);
					new CompletionEvaluator(shadowSetting);
					var shadowHost = RoslynHostSymbols.Capture(shadowSetting);
					var shadowResults = RoslynCompletionService.Complete("gv", shadowSetting, data, shadowHost, -1, token, out _);
					var matching = shadowResults.Where(c => c.name == "gvar").ToList();
					AssertEqual(1, matching.Count, "expected one gvar completion");
					AssertEqual(CompletionKind.uNodeParameter, matching[0].kind, "parameter should shadow graph variable");
				}
				finally {
					UnityEngine.Object.DestroyImmediate(graph);
				}
			});

			Check("Member mode returns instance, static, nested and constructor members", () => {
				var stringSetting = AutoCompleteIntegration.ForMember(typeof(string));
				var stringHost = RoslynHostSymbols.Capture(stringSetting);
				var stringMembers = RoslynCompletionService.Complete("", stringSetting, data, stringHost, -1, token, out _);
				Assert(stringMembers.Any(c => c.kind == CompletionKind.Method && c.name == "Contains"), "missing instance method Contains");
				Assert(stringMembers.Any(c => c.kind == CompletionKind.Method && c.name == "Concat"), "missing static method Concat");
				Assert(stringMembers.Any(c => c.kind == CompletionKind.Field && c.name == "Empty"), "missing static field Empty");
				Assert(stringMembers.Any(c => c.kind == CompletionKind.Constructor && c.name == "String"), "missing constructor String");
				var prefixed = RoslynCompletionService.Complete("Con", stringSetting, data, stringHost, -1, token, out _);
				Assert(prefixed.Any(c => c.name == "Contains"), "prefix missing Contains");
				Assert(prefixed.Any(c => c.name == "Concat"), "prefix missing Concat");

				var envSetting = AutoCompleteIntegration.ForMember(typeof(Environment));
				var envHost = RoslynHostSymbols.Capture(envSetting);
				var envMembers = RoslynCompletionService.Complete("Spec", envSetting, data, envHost, -1, token, out _);
				Assert(envMembers.Any(c => c.kind == CompletionKind.Type && c.name == "SpecialFolder"), "missing nested type SpecialFolder");
			});

			Check("Member mode respects member type and static filters", () => {
				var propertySetting = AutoCompleteIntegration.ForMember(typeof(string), new FilterAttribute() {
					ValidMemberType = MemberTypes.Property,
				});
				var propertyMembers = RoslynCompletionService.Complete("", propertySetting, data, RoslynHostSymbols.Capture(propertySetting), -1, token, out _);
				Assert(propertyMembers.Length > 0, "property filter returned no members");
				Assert(propertyMembers.All(c => c.kind == CompletionKind.Property), "property filter returned non-property members");

				var instanceSetting = AutoCompleteIntegration.ForMember(typeof(string), new FilterAttribute() {
					Static = false,
					Instance = true,
				});
				var instanceMembers = RoslynCompletionService.Complete("Con", instanceSetting, data, RoslynHostSymbols.Capture(instanceSetting), -1, token, out _);
				Assert(instanceMembers.Any(c => c.name == "Contains"), "instance filter missing Contains");
				Assert(!instanceMembers.Any(c => c.name == "Concat"), "instance filter included static Concat");
			});

			Check("CompletionToMemberData matches ItemSelector shape", () => {
				var method = typeof(string).GetMethod("Contains", new[] { typeof(string) });
				var completion = new CompletionInfo() {
					name = "Contains",
					kind = CompletionKind.Method,
					member = method,
					isResolved = true,
				};
				var member = AutoCompleteIntegration.CompletionToMemberData(completion);
				Assert(member != null, "conversion returned null");
				AssertEqual(typeof(string), member.startType, "startType");
				AssertEqual(typeof(bool), member.type, "type");
				AssertEqual(MemberData.TargetType.Method, member.targetType, "targetType");
				AssertEqual(false, member.isStatic, "isStatic");
				Assert(member.Items != null && member.Items.Length == 2, "item count");
				AssertEqual("Contains", member.Items[1].name, "member item name");
			});

			passed = failures.Count == 0;
			report.AppendLine(passed ? "All checks passed." : failures.Count + " check(s) failed.");
			return report.ToString();
		}

		private static List<string> CompileHost(CompletionEvaluator.CompletionSetting setting, RoslynHostSymbols host) {
			var builder = new StringBuilder();
			foreach(var ns in setting.namespaces ?? new[] { "UnityEngine" }) {
				if(!string.IsNullOrEmpty(ns)) {
					builder.Append("using global::").Append(ns).AppendLine(";");
				}
			}
			string baseName = RoslynHostSymbols.GetTypeName(host.hostBaseType);
			builder.Append("class ").Append(RoslynCompletionService.HostClassName);
			if(host.typeParameterDeclarations.Count > 0) {
				builder.Append('<').Append(string.Join(", ", host.typeParameterDeclarations)).Append('>');
			}
			if(!string.IsNullOrEmpty(baseName) && baseName != "global::System.Object") {
				builder.Append(" : ").Append(baseName);
			}
			foreach(var constraint in host.typeParameterConstraints) {
				builder.Append(' ').Append(constraint);
			}
			builder.AppendLine(" {");
			foreach(var declaration in host.memberDeclarations) {
				builder.Append("    ").AppendLine(declaration);
			}
			builder.Append("    void ").Append(RoslynCompletionService.HostMethodName).Append('(').Append(string.Join(", ", host.parameterDeclarations)).AppendLine(") {");
			foreach(var declaration in host.localDeclarations) {
				builder.Append("        ").AppendLine(declaration);
			}
			builder.AppendLine("    }");
			builder.AppendLine("}");
			var data = RoslynCompletionData.Capture();
			var tree = CSharpSyntaxTree.ParseText(builder.ToString(), data.parseOptions);
			var compilation = CSharpCompilation.Create(
				"UNodeAutoCompleteCheck",
				new[] { tree },
				data.references,
				new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
			return compilation.GetDiagnostics()
				.Where(d => d.Severity == DiagnosticSeverity.Error)
				.Select(d => d.GetMessage())
				.ToList();
		}

		private static void Assert(bool condition, string message) {
			if(!condition) {
				throw new Exception(message);
			}
		}

		private static void AssertEqual<T>(T expected, T actual, string message) {
			if(!EqualityComparer<T>.Default.Equals(expected, actual)) {
				throw new Exception(message + " (expected: " + expected + ", actual: " + actual + ")");
			}
		}
	}
}
#endif
