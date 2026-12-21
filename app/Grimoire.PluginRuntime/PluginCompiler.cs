using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Grimoire.PluginSdk;

namespace Grimoire.PluginRuntime
{
    public sealed class CompilerMessage
    {
        public string Id { get; set; }
        public string Severity { get; set; }
        public string Message { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
        public int EndLine { get; set; }
        public int EndColumn { get; set; }
    }

    public sealed class PluginBuild
    {
        public bool Success { get; set; }
        public byte[] Assembly { get; set; }
        public CompilerMessage[] Diagnostics { get; set; }
    }

    public static class PluginCompiler
    {
        public const int MaximumSourceCharacters = 48000;

        public static string ValidateName(string name)
        {
            if (name == null || !Regex.IsMatch(name, "^[A-Za-z][A-Za-z0-9_]{0,63}$"))
                throw new ArgumentException("Use a plugin name starting with a letter, with up to 64 letters, digits or underscores.");
            return name;
        }

        public static PluginBuild Compile(string name, string source, IEnumerable<string> extraReferences = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var compilation = CreateCompilation(name, source, extraReferences, cancellationToken);
            using (var output = new MemoryStream())
            {
                var result = compilation.Emit(output, cancellationToken: cancellationToken);
                return new PluginBuild
                {
                    Success = result.Success, Assembly = result.Success ? output.ToArray() : null,
                    Diagnostics = result.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning)
                        .Take(100).Select(FormatDiagnostic).ToArray()
                };
            }
        }

        // Analysis never emits or loads an assembly and never executes plugin code.
        public static CompilerMessage[] Check(string name, string source, IEnumerable<string> extraReferences = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var compilation = CreateCompilation(name, source, extraReferences, cancellationToken);
            var messages = compilation.GetDiagnostics(cancellationToken).Where(d => d.Severity >= DiagnosticSeverity.Warning)
                .Take(100).Select(FormatDiagnostic).ToList();
            var tree = compilation.SyntaxTrees.Single();
            var model = compilation.GetSemanticModel(tree);
            var root = tree.GetRoot(cancellationToken);
            foreach (var node in root.DescendantNodes())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (messages.Count >= 100) break;
                string id = null, message = null;
                if (node is MethodDeclarationSyntax method && method.Modifiers.Any(SyntaxKind.AsyncKeyword)
                    && method.ReturnType is PredefinedTypeSyntax predefined && predefined.Keyword.IsKind(SyntaxKind.VoidKeyword))
                { id = "GP001"; message = "Prefer Task-returning plugin methods; async void exceptions and completion cannot be observed by the host."; }
                var symbol = node is InvocationExpressionSyntax invocation ? model.GetSymbolInfo(invocation, cancellationToken).Symbol as IMethodSymbol : null;
                if (symbol != null && ((symbol.ContainingType.ToDisplayString() == "System.Threading.Thread" && symbol.Name == "Sleep")
                    || (symbol.ContainingType.OriginalDefinition.ToDisplayString() == "System.Threading.Tasks.Task" && (symbol.Name == "Wait" || symbol.Name == "WaitAll" || symbol.Name == "WaitAny"))))
                { id = "GP002"; message = "Avoid blocking waits. Use await and Context.DelayAsync with the run cancellation token."; }
                if (node is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText == "Result"
                    && model.GetSymbolInfo(member, cancellationToken).Symbol is IPropertySymbol property
                    && property.ContainingType.OriginalDefinition.ToDisplayString() == "System.Threading.Tasks.Task<TResult>")
                { id = "GP002"; message = "Await this task instead of blocking on Result."; }
                if (id != null) messages.Add(FormatDiagnostic(Diagnostic.Create(new DiagnosticDescriptor(id, "Plugin guidance", message,
                    "Grimoire", DiagnosticSeverity.Warning, true), node.GetLocation())));
            }
            return messages.ToArray();
        }

        private static CompilerMessage FormatDiagnostic(Diagnostic diagnostic)
        {
            var span = diagnostic.Location.GetLineSpan();
            return new CompilerMessage { Id = diagnostic.Id, Severity = diagnostic.Severity.ToString(), Message = diagnostic.GetMessage(),
                Line = span.StartLinePosition.Line + 1, Column = span.StartLinePosition.Character + 1,
                EndLine = span.EndLinePosition.Line + 1, EndColumn = span.EndLinePosition.Character + 1 };
        }

        private static CSharpCompilation CreateCompilation(string name, string source, IEnumerable<string> extraReferences,
            CancellationToken cancellationToken)
        {
            ValidateName(name);
            if (string.IsNullOrWhiteSpace(source) || source.Length > MaximumSourceCharacters)
                throw new ArgumentException("C# source must contain between 1 and 48,000 characters.");

            string framework = Path.GetDirectoryName(typeof(object).Assembly.Location);
            var paths = new List<string>
            {
                typeof(object).Assembly.Location, typeof(Uri).Assembly.Location,
                typeof(Enumerable).Assembly.Location, typeof(IPlugin).Assembly.Location,
                Path.Combine(framework, "System.Windows.Forms.dll"),
                Path.Combine(framework, "System.Drawing.dll"),
                Path.Combine(framework, "System.Net.Http.dll"),
                Path.Combine(framework, "Facades", "netstandard.dll")
            };
            if (extraReferences != null) paths.AddRange(extraReferences);
            var references = paths.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(path => MetadataReference.CreateFromFile(path));
            var tree = CSharpSyntaxTree.ParseText(source,
                new CSharpParseOptions(LanguageVersion.CSharp7_3), "Plugin.cs", cancellationToken: cancellationToken);
            return CSharpCompilation.Create(name + "_" + Guid.NewGuid().ToString("N"),
                new[] { tree }, references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                    optimizationLevel: OptimizationLevel.Debug, allowUnsafe: false));
        }
    }
}
