using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SkuaScriptCompiler
{
    public sealed class IncludeResolutionResult
    {
        public List<string> OrderedSourceFiles { get; } = new List<string>();
        public Dictionary<string, string> ProcessedSources { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public List<string> ReferenceDlls { get; } = new List<string>();
        public List<string> MissingIncludes { get; } = new List<string>();
        public List<string> MissingReferences { get; } = new List<string>();
        public List<string> CycleWarnings { get; } = new List<string>();
    }

    public static class IncludeResolver
    {
        public static IncludeResolutionResult Resolve(IEnumerable<string> entryFiles, string scriptsRoot)
        {
            var result = new IncludeResolutionResult();
            var visitedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var refSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in entryFiles)
            {
                string full = Path.GetFullPath(entry);
                Visit(full, scriptsRoot, result, visitedPaths, visiting, refSet);
            }

            return result;
        }

        private static void Visit(
            string filePath,
            string scriptsRoot,
            IncludeResolutionResult result,
            HashSet<string> visitedPaths,
            HashSet<string> visiting,
            HashSet<string> refSet)
        {
            if (visitedPaths.Contains(filePath))
                return;

            if (!visiting.Add(filePath))
            {
                result.CycleWarnings.Add($"Include döngüsü tespit edildi: {filePath}");
                return;
            }

            if (!File.Exists(filePath))
            {
                result.MissingIncludes.Add(filePath);
                visiting.Remove(filePath);
                return;
            }

            string raw = File.ReadAllText(filePath, Encoding.UTF8);
            string[] lines = raw.Replace("\r\n", "\n").Split('\n');
            var sb = new StringBuilder(raw.Length);
            var childIncludes = new List<string>();

            string fileDir = Path.GetDirectoryName(filePath) ?? scriptsRoot;

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                string trimmed = line.Trim();

                if (trimmed.StartsWith("//cs_include", StringComparison.OrdinalIgnoreCase))
                {
                    string arg = ExtractDirectiveArg(trimmed, "//cs_include");
                    if (!string.IsNullOrEmpty(arg))
                    {
                        string resolved = ResolveIncludePath(arg, fileDir, scriptsRoot);
                        if (resolved != null)
                        {
                            childIncludes.Add(resolved);
                        }
                        else
                        {
                            result.MissingIncludes.Add($"{arg} (from {Path.GetFileName(filePath)})");
                        }
                    }
                    sb.Append("// [harness-include] ").AppendLine(arg);
                }
                else if (trimmed.StartsWith("//cs_ref", StringComparison.OrdinalIgnoreCase))
                {
                    string arg = ExtractDirectiveArg(trimmed, "//cs_ref");
                    if (!string.IsNullOrEmpty(arg))
                    {
                        string resolved = ResolveIncludePath(arg, fileDir, scriptsRoot);
                        if (resolved != null && refSet.Add(resolved))
                        {
                            result.ReferenceDlls.Add(resolved);
                        }
                        else if (resolved == null)
                        {
                            result.MissingReferences.Add($"{arg} (from {Path.GetFileName(filePath)})");
                        }
                    }
                    sb.Append("// [harness-ref] ").AppendLine(arg);
                }
                else
                {
                    sb.AppendLine(line);
                }
            }

            foreach (var child in childIncludes)
            {
                Visit(child, scriptsRoot, result, visitedPaths, visiting, refSet);
            }

            visiting.Remove(filePath);

            visitedPaths.Add(filePath);
            result.OrderedSourceFiles.Add(filePath);
            result.ProcessedSources[filePath] = sb.ToString();
        }

        private static string ExtractDirectiveArg(string trimmedLine, string prefix)
        {
            string rest = trimmedLine.Substring(prefix.Length).Trim();
            if (rest.Length == 0) return string.Empty;

            // Skua betiklerinde bosluk iceren yollar tirnaksiz yazilir
            // (ornek: "Scripts/Ultrasv3/Entwined Eclipse/CoreUltra.cs").
            int commentIdx = rest.IndexOf("//", StringComparison.Ordinal);
            return commentIdx >= 0 ? rest.Substring(0, commentIdx).Trim() : rest;
        }

        private static string ResolveIncludePath(string arg, string currentDir, string scriptsRoot)
        {
            string normalized = arg.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            string withoutScriptsPrefix = normalized.StartsWith("Scripts" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                ? normalized.Substring("Scripts".Length + 1)
                : normalized;

            var candidates = new[]
            {
                Path.Combine(scriptsRoot, withoutScriptsPrefix),
                Path.Combine(scriptsRoot, normalized),
                Path.Combine(currentDir, normalized),
                Path.Combine(currentDir, withoutScriptsPrefix),
                normalized
            };

            foreach (var c in candidates)
            {
                try
                {
                    string full = Path.GetFullPath(c);
                    if (File.Exists(full))
                        return full;
                }
                catch
                {
                }
            }

            return null;
        }
    }
}
