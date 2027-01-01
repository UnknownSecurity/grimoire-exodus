using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Skua.Core.Interfaces;
using SkuaScriptCompiler;

namespace Grimoire.SkuaScripting
{
    /// <summary>
    /// Sonucu derlenmis Skua betigi: tanilamalar, eksik include'lar ve (basariliysa) PE baytlari.
    /// </summary>
    public sealed class SkuaScriptBuildResult
    {
        public bool Success { get; set; }
        public byte[] AssemblyBytes { get; set; }
        public string[] Errors { get; set; }
        public string[] Warnings { get; set; }
        public string[] MissingIncludes { get; set; }
    }

    /// <summary>
    /// Host icindeki Skua betigi yasam dongusu: Roslyn ile bellek icinde derler,
    /// <c>ScriptMain(IScriptInterface)</c> girisini bulur ve cagirir.
    /// Betigin meta/option okumasi bu sinifin isi degildir; o is <c>ScriptLoader</c>'dadir
    /// ve betik kodunu calistirmaz.
    /// </summary>
    public sealed class SkuaScriptRunner
    {
        /// <summary>Betigi derler; diske yazmaz ve betik kodunu calistirmaz.</summary>
        public SkuaScriptBuildResult Compile(string scriptPath, string scriptsRoot, string assemblyName = null)
        {
            if (string.IsNullOrWhiteSpace(scriptPath))
                throw new ArgumentException("Betik yolu bos olamaz.", nameof(scriptPath));
            if (string.IsNullOrWhiteSpace(scriptsRoot))
                throw new ArgumentException("Betik kok dizini bos olamaz.", nameof(scriptsRoot));

            string fullPath = System.IO.Path.GetFullPath(scriptPath);
            string name = string.IsNullOrWhiteSpace(assemblyName)
                ? "SkuaScript_" + Guid.NewGuid().ToString("N")
                : assemblyName;

            ScriptCompilationResult result = SkuaScriptCompiler.SkuaScriptCompiler.Compile(
                name, new[] { fullPath }, scriptsRoot, false);

            var errors = new List<string>();
            var warnings = new List<string>();
            foreach (Diagnostic diagnostic in result.Diagnostics ?? Enumerable.Empty<Diagnostic>())
            {
                if (diagnostic.Severity == DiagnosticSeverity.Error)
                    errors.Add(FormatDiagnostic(diagnostic, result.TreeMap));
                else if (diagnostic.Severity == DiagnosticSeverity.Warning)
                    warnings.Add(FormatDiagnostic(diagnostic, result.TreeMap));
            }

            return new SkuaScriptBuildResult
            {
                Success = result.Success,
                AssemblyBytes = result.Success ? result.AssemblyBytes : null,
                Errors = errors.ToArray(),
                Warnings = warnings.ToArray(),
                MissingIncludes = result.IncludeResult == null
                    ? new string[0]
                    : result.IncludeResult.MissingIncludes.ToArray()
            };
        }

        /// <summary>
        /// Betigi derler ve <c>ScriptMain(IScriptInterface)</c> cagrisini bu iş parcaciginda calistirir.
        /// Durdurma isbirlikcidir: host <see cref="IScriptInterface.Stop"/> cagirir, betik
        /// <c>ShouldExit</c> bayragini gorup cikar. Iptal edilmis token ile baslamaz.
        /// </summary>
        public object Run(string scriptPath, string scriptsRoot, IScriptInterface bot, CancellationToken token)
        {
            if (bot == null)
                throw new ArgumentNullException(nameof(bot));
            token.ThrowIfCancellationRequested();

            SkuaScriptBuildResult build = Compile(scriptPath, scriptsRoot);
            if (!build.Success)
            {
                string message = build.Errors.Length == 0
                    ? "Betik derlenemedi."
                    : "Betik derlenemedi:" + Environment.NewLine + string.Join(Environment.NewLine, build.Errors);
                throw new InvalidOperationException(message);
            }

            token.ThrowIfCancellationRequested();
            Assembly assembly = Assembly.Load(build.AssemblyBytes);
            Type entryType = FindEntryType(assembly);
            if (entryType == null)
                throw new InvalidOperationException("Betikte ScriptMain(IScriptInterface) girisi bulunamadi.");

            object instance = Activator.CreateInstance(entryType);
            MethodInfo entry = entryType.GetMethod(
                "ScriptMain",
                BindingFlags.Public | BindingFlags.Instance,
                null,
                new[] { typeof(IScriptInterface) },
                null);

            try
            {
                entry.Invoke(instance, new object[] { bot });
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw new InvalidOperationException("Betik calisirken hata verdi: " + ex.InnerException.Message, ex.InnerException);
            }

            return instance;
        }

        /// <summary>Betigi arka plan gorevinde calistirir; hata olursa gorev hatayla tamamlanir.</summary>
        public Task<object> RunAsync(string scriptPath, string scriptsRoot, IScriptInterface bot, CancellationToken token)
        {
            return Task.Run(() => Run(scriptPath, scriptsRoot, bot, token), token);
        }

        /// <summary>Derlenmis betikte <c>ScriptMain(IScriptInterface)</c> tasiyan ilk genel tipi bulur.</summary>
        public static Type FindEntryType(Assembly assembly)
        {
            if (assembly == null)
                return null;

            foreach (Type type in assembly.GetTypes())
            {
                if (!type.IsClass || type.IsAbstract)
                    continue;

                MethodInfo entry = type.GetMethod(
                    "ScriptMain",
                    BindingFlags.Public | BindingFlags.Instance,
                    null,
                    new[] { typeof(IScriptInterface) },
                    null);
                if (entry != null && entry.ReturnType == typeof(void))
                    return type;
            }

            return null;
        }

        private static string FormatDiagnostic(Diagnostic diagnostic, IReadOnlyDictionary<SyntaxTree, string> treeMap)
        {
            string location = string.Empty;
            if (diagnostic.Location != null && diagnostic.Location != Location.None)
            {
                FileLinePositionSpan span = diagnostic.Location.GetLineSpan();
                string file = span.Path;
                if (treeMap != null && diagnostic.Location.SourceTree != null)
                {
                    string mapped;
                    if (treeMap.TryGetValue(diagnostic.Location.SourceTree, out mapped))
                        file = mapped;
                }
                location = System.IO.Path.GetFileName(file) + "(" + (span.StartLinePosition.Line + 1) + "," +
                           (span.StartLinePosition.Character + 1) + "): ";
            }

            return location + diagnostic.Id + ": " + diagnostic.GetMessage();
        }
    }
}
