using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;
using Skua.Core.Interfaces;

namespace SkuaScriptCompiler
{
    public sealed class ScriptCompilationResult
    {
        public bool Success { get; set; }
        public byte[] AssemblyBytes { get; set; }
        public byte[] PdbBytes { get; set; }
        public CSharpCompilation Compilation { get; set; }
        public IReadOnlyList<Diagnostic> Diagnostics { get; set; }
        public IReadOnlyDictionary<SyntaxTree, string> TreeMap { get; set; }
        public IncludeResolutionResult IncludeResult { get; set; }
    }

    /// <summary>
    /// Reusable Roslyn compiler for Skua C# scripts targeting .NET Framework 4.8 with in-memory net48 compatibility transforms.
    /// </summary>
    public static class SkuaScriptCompiler
    {
        public static readonly string[] GlobalUsingNamespaces =
        {
            "System",
            "System.Collections",
            "System.Collections.Generic",
            "System.Diagnostics",
            "System.Drawing",
            "System.Dynamic",
            "System.Globalization",
            "System.IO",
            "System.Linq",
            "System.Net",
            "System.Net.Http",
            "System.Reflection",
            "System.Runtime.CompilerServices",
            "System.Text",
            "System.Text.RegularExpressions",
            "System.Threading",
            "System.Threading.Tasks",
            "System.Timers",
            "System.Windows.Forms",
            "Skua.Core",
            "Skua.Core.Interfaces",
            "Skua.Core.Interfaces.Services",
            "Skua.Core.Models",
            "Skua.Core.Models.Items",
            "Skua.Core.Models.Monsters",
            "Skua.Core.Models.Players",
            "Skua.Core.Models.Quests",
            "Skua.Core.Models.Servers",
            "Skua.Core.Models.Shops",
            "Skua.Core.Models.Skills",
            "Skua.Core.Models.Auras",
            "Skua.Core.Models.Factions",
            "Skua.Core.Options",
            "Skua.Core.Utils",
            "CommunityToolkit.Mvvm.DependencyInjection",
            "Newtonsoft.Json",
            "Newtonsoft.Json.Linq"
        };

        private const string CompilerPolyfillSource = @"namespace System.Runtime.CompilerServices
{
    internal static class RuntimeHelpers
    {
        public static T[] GetSubArray<T>(T[] array, System.Range range)
        {
            if (array == null) throw new System.ArgumentNullException(nameof(array));
            var (offset, length) = range.GetOffsetAndLength(array.Length);
            var dest = new T[length];
            System.Array.Copy(array, offset, dest, 0, length);
            return dest;
        }
    }

    internal static class IsExternalInit
    {
    }
}";

        public static ScriptCompilationResult Compile(
            string assemblyName,
            IEnumerable<string> entryFiles,
            string scriptsRoot,
            bool emitPdb = false)
        {
            var includeResult = IncludeResolver.Resolve(entryFiles, scriptsRoot);
            var parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Latest);
            var trees = new List<SyntaxTree>();
            var treeMap = new Dictionary<SyntaxTree, string>();

            string globalUsingText = string.Join(Environment.NewLine, GlobalUsingNamespaces.Select(ns => $"global using {ns};"));
            var globalTree = CSharpSyntaxTree.ParseText(globalUsingText, parseOptions, path: "<GlobalUsings.g.cs>");
            trees.Add(globalTree);
            treeMap[globalTree] = "<GlobalUsings.g.cs>";

            var polyfillTree = CSharpSyntaxTree.ParseText(CompilerPolyfillSource, parseOptions, path: "<Net48CompilerPolyfills.g.cs>");
            trees.Add(polyfillTree);
            treeMap[polyfillTree] = "<Net48CompilerPolyfills.g.cs>";

            foreach (var file in includeResult.OrderedSourceFiles)
            {
                string src = includeResult.ProcessedSources[file];
                var tree = CSharpSyntaxTree.ParseText(src, parseOptions, path: file);
                trees.Add(tree);
                treeMap[tree] = file;
            }

            var references = BuildMetadataReferences(includeResult.ReferenceDlls);
            var compilationOptions = new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                optimizationLevel: OptimizationLevel.Release,
                concurrentBuild: false,
                deterministic: true,
                allowUnsafe: true);

            var compilation = CSharpCompilation.Create(
                assemblyName: assemblyName,
                syntaxTrees: trees,
                references: references,
                options: compilationOptions);

            compilation = ApplyNet48InMemoryTransforms(compilation, treeMap);

            using (var peStream = new MemoryStream())
            using (var pdbStream = emitPdb ? new MemoryStream() : null)
            {
                EmitResult emit = compilation.Emit(peStream, pdbStream);
                return new ScriptCompilationResult
                {
                    Success = emit.Success,
                    AssemblyBytes = emit.Success ? peStream.ToArray() : null,
                    PdbBytes = emit.Success && pdbStream != null ? pdbStream.ToArray() : null,
                    Compilation = compilation,
                    Diagnostics = emit.Diagnostics,
                    TreeMap = treeMap,
                    IncludeResult = includeResult
                };
            }
        }

        private static List<MetadataReference> BuildMetadataReferences(IEnumerable<string> extraDlls)
        {
            var refs = new List<MetadataReference>();
            var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string refAsmDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Reference Assemblies", "Microsoft", "Framework", ".NETFramework", "v4.8");

            string[] frameworkDlls =
            {
                "mscorlib.dll",
                "System.dll",
                "System.Core.dll",
                "System.Data.dll",
                "System.Drawing.dll",
                "System.Net.Http.dll",
                "System.Runtime.Serialization.dll",
                "System.Windows.Forms.dll",
                "System.Xml.dll",
                "System.Xml.Linq.dll",
                "Microsoft.CSharp.dll"
            };

            if (Directory.Exists(refAsmDir))
            {
                foreach (var dll in frameworkDlls)
                {
                    string p = Path.Combine(refAsmDir, dll);
                    if (File.Exists(p) && added.Add(p))
                        refs.Add(MetadataReference.CreateFromFile(p));
                }

                string facadesDir = Path.Combine(refAsmDir, "Facades");
                if (Directory.Exists(facadesDir))
                {
                    foreach (var facade in new[] { "netstandard.dll", "System.Runtime.dll" })
                    {
                        string p = Path.Combine(facadesDir, facade);
                        if (File.Exists(p) && added.Add(p))
                            refs.Add(MetadataReference.CreateFromFile(p));
                    }
                }
            }
            else
            {
                string runtimeDir = RuntimeEnvironment.GetRuntimeDirectory();
                foreach (var dll in frameworkDlls)
                {
                    string p = Path.Combine(runtimeDir, dll);
                    if (File.Exists(p) && added.Add(p))
                        refs.Add(MetadataReference.CreateFromFile(p));
                }
            }

            string compatDll = typeof(IScriptInterface).Assembly.Location;
            if (!string.IsNullOrEmpty(compatDll) && File.Exists(compatDll) && added.Add(compatDll))
                refs.Add(MetadataReference.CreateFromFile(compatDll));

            string newtonsoftDll = Path.Combine(Path.GetDirectoryName(compatDll) ?? string.Empty, "Newtonsoft.Json.dll");
            if (!File.Exists(newtonsoftDll))
            {
                newtonsoftDll = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".nuget", "packages", "newtonsoft.json", "13.0.4", "lib", "net45", "Newtonsoft.Json.dll");
            }
            if (File.Exists(newtonsoftDll) && added.Add(newtonsoftDll))
                refs.Add(MetadataReference.CreateFromFile(newtonsoftDll));

            foreach (var extra in extraDlls)
            {
                if (!string.IsNullOrEmpty(extra) && File.Exists(extra) && added.Add(extra))
                    refs.Add(MetadataReference.CreateFromFile(extra));
            }

            return refs;
        }

        private static CSharpCompilation ApplyNet48InMemoryTransforms(
            CSharpCompilation compilation,
            Dictionary<SyntaxTree, string> treeMap)
        {
            foreach (var oldTree in compilation.SyntaxTrees.ToArray())
            {
                var root = oldTree.GetRoot();
                var model = compilation.GetSemanticModel(oldTree);
                var rewriter = new Net48CompatSyntaxRewriter(model);
                var newRoot = rewriter.Visit(root);
                if (newRoot != root)
                {
                    var newTree = oldTree.WithRootAndOptions(newRoot, oldTree.Options);
                    if (treeMap.TryGetValue(oldTree, out var mapped))
                        treeMap[newTree] = mapped;
                    compilation = compilation.ReplaceSyntaxTree(oldTree, newTree);
                }
            }

            return compilation;
        }

        private sealed class Net48CompatSyntaxRewriter : CSharpSyntaxRewriter
        {
            private static readonly HashSet<string> RewrittenMethodNames = new HashSet<string>(StringComparer.Ordinal)
            {
                "Move",
                "Clamp",
                "WriteAllBytesAsync",
                "IsWindowsVersionAtLeast",
                "GetRelativePath"
            };

            private static readonly Dictionary<(string ReceiverType, string MethodName), (int MinArgs, int MaxArgs, string Target)> StaticMethodRewrites =
                new Dictionary<(string, string), (int, int, string)>
                {
                    { ("System.IO.File", "Move"), (3, 3, "global::Skua.Core.Utils.FileMoveCompat.Move") },
                    { ("System.Math", "Clamp"), (3, 3, "global::Skua.Core.Utils.Net48Math.Clamp") },
                    { ("System.IO.File", "WriteAllBytesAsync"), (2, 3, "global::Skua.Core.Utils.Net48File.WriteAllBytesAsync") },
                    { ("System.OperatingSystem", "IsWindowsVersionAtLeast"), (1, 4, "global::Skua.Core.Utils.Net48Os.IsWindowsVersionAtLeast") },
                    { ("System.IO.Path", "GetRelativePath"), (2, 2, "global::Skua.Core.Utils.Net48Path.GetRelativePath") }
                };

            private readonly SemanticModel _model;

            public Net48CompatSyntaxRewriter(SemanticModel model)
            {
                _model = model;
            }

            public override SyntaxNode VisitElementAccessExpression(ElementAccessExpressionSyntax node)
            {
                var visited = (ElementAccessExpressionSyntax)base.VisitElementAccessExpression(node);
                if (visited.ArgumentList.Arguments.Count == 1 &&
                    visited.ArgumentList.Arguments[0].Expression is RangeExpressionSyntax rangeExpr)
                {
                    var typeInfo = _model.GetTypeInfo(node.Expression);
                    if (typeInfo.Type is INamedTypeSymbol named &&
                        named.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.List<T>")
                    {
                        var helperCall = SyntaxFactory.ParseExpression(
                            $"global::Skua.Core.Utils.Net48RangeHelpers.Slice({visited.Expression.ToFullString().Trim()}, {rangeExpr.ToFullString().Trim()})");
                        return helperCall.WithTriviaFrom(visited);
                    }
                }

                return visited;
            }

            public override SyntaxNode VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
            {
                var visited = (MemberAccessExpressionSyntax)base.VisitMemberAccessExpression(node);
                if (node.Name.Identifier.ValueText == "Shared")
                {
                    var receiverType = _model.GetSymbolInfo(node.Expression).Symbol as INamedTypeSymbol;
                    if (receiverType != null && receiverType.ToDisplayString() == "System.Random")
                    {
                        return SyntaxFactory.ParseExpression("global::Skua.Core.Utils.Net48Random.Shared")
                            .WithTriviaFrom(visited);
                    }
                }

                if (node.Name.Identifier.ValueText == "All")
                {
                    var receiverType = _model.GetSymbolInfo(node.Expression).Symbol as INamedTypeSymbol;
                    if (receiverType != null && receiverType.ToDisplayString() == "System.Net.DecompressionMethods")
                    {
                        return SyntaxFactory.ParseExpression("((global::System.Net.DecompressionMethods)3)")
                            .WithTriviaFrom(visited);
                    }
                }

                if (node.Name.Identifier.ValueText == "TickCount64")
                {
                    var receiverType = _model.GetSymbolInfo(node.Expression).Symbol as INamedTypeSymbol;
                    if (receiverType != null && receiverType.ToDisplayString() == "System.Environment")
                    {
                        return SyntaxFactory.ParseExpression("global::Skua.Core.Utils.Net48Environment.TickCount64")
                            .WithTriviaFrom(visited);
                    }
                }

                if (node.Name.Identifier.ValueText == "TrimEntries")
                {
                    var receiverType = _model.GetSymbolInfo(node.Expression).Symbol as INamedTypeSymbol;
                    if (receiverType != null && receiverType.ToDisplayString() == "System.StringSplitOptions")
                    {
                        return SyntaxFactory.ParseExpression("((global::System.StringSplitOptions)2)")
                            .WithTriviaFrom(visited);
                    }
                }

                return visited;
            }

            public override SyntaxNode VisitIdentifierName(IdentifierNameSyntax node)
            {
                var visited = (IdentifierNameSyntax)base.VisitIdentifierName(node);
                if (node.Identifier.ValueText == "EnumerationOptions" && IsUnresolved(node))
                {
                    return SyntaxFactory.ParseTypeName("global::Skua.Core.Utils.Net48EnumerationOptions")
                        .WithTriviaFrom(visited);
                }

                return visited;
            }

            public override SyntaxNode VisitGenericName(GenericNameSyntax node)
            {
                var visited = (GenericNameSyntax)base.VisitGenericName(node);
                if (node.Identifier.ValueText == "IReadOnlySet" &&
                    node.TypeArgumentList.Arguments.Count == 1 &&
                    IsUnresolved(node))
                {
                    return SyntaxFactory.ParseTypeName(
                            "global::System.Collections.Generic.ICollection<" +
                            visited.TypeArgumentList.Arguments[0].WithoutTrivia() + ">")
                        .WithTriviaFrom(visited);
                }

                return visited;
            }

            private bool IsUnresolved(SyntaxNode node)
            {
                var symbol = _model.GetSymbolInfo(node).Symbol;
                return symbol == null || symbol.Kind == SymbolKind.ErrorType;
            }

            private bool IsUnresolvedOrNotSearchOption(ExpressionSyntax expression)
            {
                var type = _model.GetTypeInfo(expression).Type;
                if (type == null || type.Kind == SymbolKind.ErrorType)
                    return true;

                return type.ToDisplayString() != "System.IO.SearchOption";
            }

            public override SyntaxNode VisitInvocationExpression(InvocationExpressionSyntax node)
            {
                var visited = (InvocationExpressionSyntax)base.VisitInvocationExpression(node);
                if (node.Expression is MemberAccessExpressionSyntax origMa)
                {
                    string methodName = origMa.Name.Identifier.ValueText;

                    if (methodName == "Add" &&
                        origMa.Expression is MemberAccessExpressionSyntax argumentListAccess &&
                        argumentListAccess.Name.Identifier.ValueText == "ArgumentList" &&
                        _model.GetTypeInfo(argumentListAccess.Expression).Type?.ToDisplayString() == "System.Diagnostics.ProcessStartInfo" &&
                        visited.Expression is MemberAccessExpressionSyntax visitedAdd &&
                        visitedAdd.Expression is MemberAccessExpressionSyntax visitedArgumentList)
                    {
                        var args = new List<ArgumentSyntax>
                        {
                            SyntaxFactory.Argument(visitedArgumentList.Expression.WithoutTrivia())
                        };
                        args.AddRange(visited.ArgumentList.Arguments);

                        return SyntaxFactory.InvocationExpression(
                                SyntaxFactory.ParseExpression("global::Skua.Core.Utils.Net48ProcessArguments.Add"),
                                SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(args)))
                            .WithTriviaFrom(visited);
                    }

                    if (methodName == "Kill" &&
                        node.ArgumentList.Arguments.Any(a => a.NameColon?.Name.Identifier.ValueText == "entireProcessTree") &&
                        _model.GetTypeInfo(origMa.Expression).Type?.ToDisplayString() == "System.Diagnostics.Process" &&
                        visited.Expression is MemberAccessExpressionSyntax visitedKill)
                    {
                        return SyntaxFactory.InvocationExpression(
                                SyntaxFactory.ParseExpression("global::Skua.Core.Utils.Net48Process.KillTree"),
                                SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(
                                    SyntaxFactory.Argument(visitedKill.Expression.WithoutTrivia()))))
                            .WithTriviaFrom(visited);
                    }

                    if (methodName == "Send" &&
                        _model.GetTypeInfo(origMa.Expression).Type?.ToDisplayString() == "System.Net.Http.HttpClient" &&
                        visited.Expression is MemberAccessExpressionSyntax visitedSend)
                    {
                        var args = new List<ArgumentSyntax>
                        {
                            SyntaxFactory.Argument(visitedSend.Expression.WithoutTrivia())
                        };
                        args.AddRange(visited.ArgumentList.Arguments);

                        return SyntaxFactory.InvocationExpression(
                                SyntaxFactory.ParseExpression("global::Skua.Core.Utils.Net48Http.Send"),
                                SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(args)))
                            .WithTriviaFrom(visited);
                    }

                    if (methodName == "Replace" &&
                        node.ArgumentList.Arguments.Count == 3 &&
                        _model.GetTypeInfo(origMa.Expression).Type?.SpecialType == SpecialType.System_String &&
                        _model.GetTypeInfo(node.ArgumentList.Arguments[2].Expression).Type?.ToDisplayString() == "System.StringComparison" &&
                        visited.Expression is MemberAccessExpressionSyntax visitedReplace)
                    {
                        var args = new List<ArgumentSyntax>
                        {
                            SyntaxFactory.Argument(visitedReplace.Expression.WithoutTrivia())
                        };
                        args.AddRange(visited.ArgumentList.Arguments);

                        return SyntaxFactory.InvocationExpression(
                                SyntaxFactory.ParseExpression("global::Skua.Core.Utils.Net48String.Replace"),
                                SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(args)))
                            .WithTriviaFrom(visited);
                    }

                    if (methodName == "EnumerateFiles" &&
                        node.ArgumentList.Arguments.Count == 3 &&
                        _model.GetTypeInfo(origMa.Expression).Type?.ToDisplayString() == "System.IO.Directory" &&
                        IsUnresolvedOrNotSearchOption(node.ArgumentList.Arguments[2].Expression) &&
                        visited.Expression is MemberAccessExpressionSyntax)
                    {
                        return SyntaxFactory.InvocationExpression(
                                SyntaxFactory.ParseExpression("global::Skua.Core.Utils.Net48Directory.EnumerateFiles"),
                                visited.ArgumentList)
                            .WithTriviaFrom(visited);
                    }

                    if (methodName == "GetValues" &&
                        origMa.Name is GenericNameSyntax valuesName &&
                        valuesName.TypeArgumentList.Arguments.Count == 1)
                    {
                        var enumType = _model.GetSymbolInfo(origMa.Expression).Symbol as INamedTypeSymbol;
                        if (enumType != null && enumType.ToDisplayString() == "System.Enum" &&
                            visited.Expression is MemberAccessExpressionSyntax visitedValues)
                        {
                            return visited.WithExpression(visitedValues.WithExpression(
                                SyntaxFactory.ParseExpression("global::Skua.Core.Utils.Net48Enum")
                                    .WithTriviaFrom(visitedValues.Expression)));
                        }
                    }

                    if ((methodName == "Parse" || methodName == "TryParse") &&
                        origMa.Name is GenericNameSyntax genericName &&
                        genericName.TypeArgumentList.Arguments.Count == 1)
                    {
                        var enumType = _model.GetSymbolInfo(origMa.Expression).Symbol as INamedTypeSymbol;
                        if (enumType != null && enumType.ToDisplayString() == "System.Enum" &&
                            visited.Expression is MemberAccessExpressionSyntax visitedEnum)
                        {
                            return visited.WithExpression(visitedEnum.WithExpression(
                                SyntaxFactory.ParseExpression("global::Skua.Core.Utils.Net48Enum")
                                    .WithTriviaFrom(visitedEnum.Expression)));
                        }
                    }

                    if (methodName == "Split" && node.ArgumentList.Arguments.Count >= 2 &&
                        _model.GetTypeInfo(origMa.Expression).Type?.SpecialType == SpecialType.System_String &&
                        node.ArgumentList.Arguments.Any(a => a.ToString().IndexOf("TrimEntries", StringComparison.Ordinal) >= 0))
                    {
                        if (visited.Expression is MemberAccessExpressionSyntax visitedSplit)
                        {
                            var args = new List<ArgumentSyntax>
                            {
                                SyntaxFactory.Argument(visitedSplit.Expression.WithoutTrivia())
                            };
                            foreach (var arg in visited.ArgumentList.Arguments)
                                args.Add(arg.WithoutTrivia());

                            return SyntaxFactory.InvocationExpression(
                                    SyntaxFactory.ParseExpression("global::Skua.Core.Utils.Net48Split.Split"),
                                    SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(args)))
                                .WithTriviaFrom(visited);
                        }
                    }

                    if (methodName == "HashData")
                    {
                        var hashType = _model.GetSymbolInfo(origMa.Expression).Symbol as INamedTypeSymbol;
                        if (hashType != null)
                        {
                            string hashName = hashType.ToDisplayString();
                            string hashTarget = hashName == "System.Security.Cryptography.SHA256"
                                ? "global::Skua.Core.Utils.Net48Hashes.Sha256HashData"
                                : hashName == "System.Security.Cryptography.MD5"
                                    ? "global::Skua.Core.Utils.Net48Hashes.Md5HashData"
                                    : null;
                            if (hashTarget != null)
                            {
                                return visited.WithExpression(
                                    SyntaxFactory.ParseExpression(hashTarget).WithTriviaFrom(visited.Expression));
                            }
                        }
                    }

                    if (methodName == "Join" && node.ArgumentList.Arguments.Count >= 2)
                    {
                        bool isStringType =
                            (_model.GetSymbolInfo(origMa.Expression).Symbol as INamedTypeSymbol)?.SpecialType == SpecialType.System_String ||
                            (origMa.Expression is PredefinedTypeSyntax pt && pt.Keyword.IsKind(SyntaxKind.StringKeyword));

                        if (isStringType &&
                            _model.GetTypeInfo(node.ArgumentList.Arguments[0].Expression).Type?.SpecialType == SpecialType.System_Char &&
                            visited.Expression is MemberAccessExpressionSyntax visitedMa)
                        {
                            var replacementReceiver = SyntaxFactory.ParseExpression("global::Skua.Core.Utils.Net48String")
                                .WithTriviaFrom(visitedMa.Expression);
                            return visited.WithExpression(visitedMa.WithExpression(replacementReceiver));
                        }
                    }

                    if (RewrittenMethodNames.Contains(methodName))
                    {
                        var receiverSymbol = _model.GetSymbolInfo(origMa.Expression).Symbol;
                        if (receiverSymbol is INamedTypeSymbol receiverType &&
                            StaticMethodRewrites.TryGetValue((receiverType.ToDisplayString(), methodName), out var rule))
                        {
                            int argCount = visited.ArgumentList.Arguments.Count;
                            if (argCount >= rule.MinArgs && argCount <= rule.MaxArgs)
                            {
                                var replacementExpr = SyntaxFactory.ParseExpression(rule.Target)
                                    .WithTriviaFrom(visited.Expression);
                                return visited.WithExpression(replacementExpr);
                            }
                        }
                    }
                }

                return visited;
            }
        }
    }
}
