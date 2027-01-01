using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Skua.Core.Interfaces;
using Skua.Core.Models.Quests;
using Skua.Core.Models.Skills;
using Skua.Core.Options;

namespace Skua.Core.Scripts
{
    /// <summary>
    /// Betik dosyasinin basindaki <c>/* name: ... description: ... tags: ... */</c> blogunun
    /// cozumlenmis hali. Eksik/bozuk alanlar bos/null kalir; okuma asla istisna atmaz.
    /// </summary>
    public sealed class ScriptMetadata
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public List<string> Tags { get; set; }
        public string Version { get; set; }
        public string Author { get; set; }
        public Dictionary<string, string> Extra { get; set; }
        public string SourcePath { get; set; }

        public ScriptMetadata()
        {
            Name = null;
            Description = null;
            Tags = new List<string>();
            Version = null;
            Author = null;
            Extra = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        public static bool TryParse(string source, out ScriptMetadata metadata)
        {
            metadata = ParseCore(source, null);
            return metadata != null && metadata.HasMetaBlock;
        }

        internal bool HasMetaBlock;

        public static ScriptMetadata ReadFromFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return new ScriptMetadata();

            try
            {
                if (!File.Exists(path))
                    return new ScriptMetadata { SourcePath = path };

                string text = File.ReadAllText(path);
                return ParseCore(text, path);
            }
            catch (Exception)
            {
                return new ScriptMetadata { SourcePath = path };
            }
        }

        private static ScriptMetadata ParseCore(string source, string path)
        {
            var metadata = new ScriptMetadata { SourcePath = path };
            if (string.IsNullOrEmpty(source))
                return metadata;

            int index = 0;
            if (source[0] == '\uFEFF')
                index = 1;

            // Baslik blogundan once sadece bosluk olabilir.
            while (index < source.Length && char.IsWhiteSpace(source[index]))
                index++;

            if (index + 1 >= source.Length || source[index] != '/' || source[index + 1] != '*')
                return metadata;

            int end = source.IndexOf("*/", index + 2, StringComparison.Ordinal);
            if (end < 0)
                return metadata;

            metadata.HasMetaBlock = true;
            string block = source.Substring(index + 2, end - (index + 2));
            string[] lines = block.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            foreach (string rawLine in lines)
            {
                string line = rawLine.Trim();
                if (line.Length == 0)
                    continue;

                int colon = line.IndexOf(':');
                if (colon <= 0)
                    continue;

                string key = line.Substring(0, colon).Trim();
                string value = line.Substring(colon + 1).Trim();
                if (key.Length == 0)
                    continue;

                if (string.Equals(key, "name", StringComparison.OrdinalIgnoreCase))
                    metadata.Name = NormalizeValue(value);
                else if (string.Equals(key, "description", StringComparison.OrdinalIgnoreCase))
                    metadata.Description = NormalizeValue(value);
                else if (string.Equals(key, "tags", StringComparison.OrdinalIgnoreCase))
                    metadata.Tags = SplitTags(NormalizeValue(value));
                else if (string.Equals(key, "version", StringComparison.OrdinalIgnoreCase))
                    metadata.Version = NormalizeValue(value);
                else if (string.Equals(key, "author", StringComparison.OrdinalIgnoreCase))
                    metadata.Author = NormalizeValue(value);
                else
                    metadata.Extra[key] = value;
            }

            return metadata;
        }

        private static string NormalizeValue(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            value = value.Trim();
            if (string.Equals(value, "null", StringComparison.OrdinalIgnoreCase))
                return string.Empty;

            return value;
        }

        private static List<string> SplitTags(string value)
        {
            var tags = new List<string>();
            if (string.IsNullOrWhiteSpace(value))
                return tags;

            foreach (string part in value.Split(','))
            {
                string tag = part.Trim();
                if (tag.Length > 0)
                    tags.Add(tag);
            }

            return tags;
        }
    }

    /// <summary>
    /// Bir <c>new Option&lt;T&gt;(...)</c> bildiriminin kodu calistirilmadan cozumlenmis hali.
    /// <see cref="Supported"/> false ise <see cref="Reason"/> nedenini aciklar.
    /// </summary>
    public sealed class ScriptOptionDefinition
    {
        public string Name { get; set; }
        public string DisplayName { get; set; }
        public string Description { get; set; }
        public string TypeName { get; set; }
        public Type Type { get; set; }
        public object DefaultValue { get; set; }
        public bool Transient { get; set; }
        public string Category { get; set; }
        public int Line { get; set; }
        public bool Supported { get; set; }
        public string Reason { get; set; }
    }

    /// <summary>
    /// Betik kaynagindaki <c>Option&lt;T&gt;</c> olusturmalarini sozdizimsel olarak tarar.
    /// Statik alan baslaticilari ve betik kodu ASLA calistirilmaz; yalnizca sabit argumanlar kabul edilir.
    /// </summary>
    public static class ScriptOptionReader
    {
        public static List<ScriptOptionDefinition> ReadFromFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return new List<ScriptOptionDefinition>();

            try
            {
                if (!File.Exists(path))
                    return new List<ScriptOptionDefinition>();

                return ReadFromSource(File.ReadAllText(path));
            }
            catch (Exception)
            {
                return new List<ScriptOptionDefinition>();
            }
        }

        public static List<ScriptOptionDefinition> ReadFromSource(string source)
        {
            var result = new List<ScriptOptionDefinition>();
            if (string.IsNullOrEmpty(source))
                return result;

            List<ScriptToken> tokens = ScriptLexer.Tokenize(source);
            int i = 0;
            while (i < tokens.Count)
            {
                if (tokens[i].Kind != ScriptTokenKind.Identifier || tokens[i].Text != "new")
                {
                    i++;
                    continue;
                }

                int start = i;
                if (i + 2 >= tokens.Count ||
                    tokens[i + 1].Kind != ScriptTokenKind.Identifier ||
                    tokens[i + 1].Text != "Option" ||
                    tokens[i + 2].Kind != ScriptTokenKind.Punct ||
                    tokens[i + 2].Text != "<")
                {
                    i++;
                    continue;
                }

                int cursor = i + 3;
                string typeName;
                if (!TryReadTypeName(tokens, ref cursor, out typeName))
                {
                    i = start + 1;
                    continue;
                }

                if (cursor >= tokens.Count || tokens[cursor].Kind != ScriptTokenKind.Punct || tokens[cursor].Text != "(")
                {
                    i = start + 1;
                    continue;
                }

                int closeParen = FindMatching(tokens, cursor, "(", ")");
                if (closeParen < 0)
                {
                    result.Add(Unsupported(typeName, tokens[start].Line, "Kapanis parantezi bulunamadi."));
                    i = start + 1;
                    continue;
                }

                string category = null;
                int after = closeParen + 1;
                if (after < tokens.Count && tokens[after].Kind == ScriptTokenKind.Punct && tokens[after].Text == "{")
                {
                    int closeBrace = FindMatching(tokens, after, "{", "}");
                    if (closeBrace > 0)
                    {
                        category = TryReadCategory(tokens, after + 1, closeBrace);
                        after = closeBrace + 1;
                    }
                }

                ScriptOptionDefinition definition = ParseOption(tokens, cursor + 1, closeParen, typeName, tokens[start].Line);
                if (definition != null)
                {
                    if (!string.IsNullOrEmpty(category))
                        definition.Category = category;
                    result.Add(definition);
                }

                i = Math.Max(after, start + 1);
            }

            return result;
        }

        private static bool TryReadTypeName(List<ScriptToken> tokens, ref int cursor, out string typeName)
        {
            typeName = null;
            int depth = 1;
            int begin = cursor;
            var sb = new StringBuilder();
            while (cursor < tokens.Count)
            {
                ScriptToken token = tokens[cursor];
                if (token.Kind == ScriptTokenKind.Punct && token.Text == "<")
                {
                    depth++;
                    sb.Append('<');
                    cursor++;
                    continue;
                }

                if (token.Kind == ScriptTokenKind.Punct && token.Text == ">")
                {
                    depth--;
                    cursor++;
                    if (depth == 0)
                    {
                        typeName = sb.ToString().Trim();
                        return typeName.Length > 0;
                    }

                    sb.Append('>');
                    continue;
                }

                if (depth == 1 && (token.Kind == ScriptTokenKind.Identifier || (token.Kind == ScriptTokenKind.Punct && token.Text == ".")))
                {
                    sb.Append(token.Text);
                    cursor++;
                    continue;
                }

                if (token.Kind == ScriptTokenKind.Punct && token.Text == ",")
                {
                    sb.Append(',');
                    cursor++;
                    continue;
                }

                break;
            }

            cursor = begin;
            return false;
        }

        private static ScriptOptionDefinition ParseOption(
            List<ScriptToken> tokens,
            int argStart,
            int argEnd,
            string typeName,
            int line)
        {
            List<List<ScriptToken>> args = SplitArguments(tokens, argStart, argEnd);
            if (args.Count > 5)
                return Unsupported(typeName, line, "Cok fazla kurucu argumani.");

            string name = null;
            string displayName = null;
            string description = null;
            object defaultValue = null;
            bool transient = false;

            if (args.Count >= 1)
            {
                string reason;
                object value;
                if (!TryEvalConstant(args[0], out value, out reason) || !(value is string))
                    return Unsupported(typeName, line, "Option adi sabit bir string degil (" + reason + ").");
                name = (string)value;
            }

            if (string.IsNullOrWhiteSpace(name))
                return Unsupported(typeName, line, "Option adi bos.");

            if (args.Count >= 2)
            {
                string reason;
                object value;
                if (!TryEvalConstant(args[1], out value, out reason))
                    return Unsupported(typeName, line, "DisplayName sabit degil (" + reason + ").", name);
                displayName = value == null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
            }

            if (args.Count >= 3)
            {
                string reason;
                object value;
                if (!TryEvalConstant(args[2], out value, out reason))
                    return Unsupported(typeName, line, "Aciklama sabit degil (" + reason + ").", name);
                description = value == null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
            }

            Type type;
            if (!TryResolveType(typeName, out type))
                return Unsupported(typeName, line, "Tip cozumlenemedi: " + typeName, name);

            if (args.Count >= 4)
            {
                string reason;
                object value;
                if (!TryEvalConstant(args[3], out value, out reason))
                    return Unsupported(typeName, line, "Varsayilan deger sabit degil (" + reason + ").", name);

                if (!TryConvertDefault(type, value, out defaultValue))
                    return Unsupported(typeName, line, "Varsayilan deger tipe uygun degil.", name);
            }
            else
            {
                defaultValue = type.IsValueType ? Activator.CreateInstance(type) : null;
            }

            if (args.Count >= 5)
            {
                string reason;
                object value;
                if (!TryEvalConstant(args[4], out value, out reason) || !(value is bool))
                    return Unsupported(typeName, line, "Transient argumani sabit bool degil (" + reason + ").", name);
                transient = (bool)value;
            }

            return new ScriptOptionDefinition
            {
                Name = name,
                DisplayName = string.IsNullOrEmpty(displayName) ? name : displayName,
                Description = description ?? string.Empty,
                TypeName = typeName,
                Type = type,
                DefaultValue = defaultValue,
                Transient = transient,
                Line = line,
                Supported = true,
                Reason = null
            };
        }

        private static ScriptOptionDefinition Unsupported(string typeName, int line, string reason, string name = null)
        {
            return new ScriptOptionDefinition
            {
                Name = name,
                TypeName = typeName,
                Line = line,
                Supported = false,
                Reason = reason
            };
        }

        private static List<List<ScriptToken>> SplitArguments(List<ScriptToken> tokens, int start, int end)
        {
            var args = new List<List<ScriptToken>>();
            var current = new List<ScriptToken>();
            int depth = 0;

            for (int i = start; i < end; i++)
            {
                ScriptToken token = tokens[i];
                if (token.Kind == ScriptTokenKind.Punct)
                {
                    if (token.Text == "(" || token.Text == "[" || token.Text == "{")
                        depth++;
                    else if (token.Text == ")" || token.Text == "]" || token.Text == "}")
                        depth--;
                    else if (token.Text == "," && depth == 0)
                    {
                        args.Add(current);
                        current = new List<ScriptToken>();
                        continue;
                    }
                }

                current.Add(token);
            }

            if (current.Count > 0 || args.Count > 0)
                args.Add(current);

            return args;
        }

        private static bool TryEvalConstant(List<ScriptToken> tokens, out object value, out string reason)
        {
            value = null;
            reason = null;
            if (tokens == null || tokens.Count == 0)
            {
                reason = "bos ifade";
                return false;
            }

            if (tokens.Count == 1)
            {
                ScriptToken token = tokens[0];
                if (token.Kind == ScriptTokenKind.String || token.Kind == ScriptTokenKind.Char || token.Kind == ScriptTokenKind.Number)
                {
                    value = token.Value;
                    return true;
                }

                if (token.Kind == ScriptTokenKind.Identifier)
                {
                    if (token.Text == "true") { value = true; return true; }
                    if (token.Text == "false") { value = false; return true; }
                    if (token.Text == "null") { value = null; return true; }
                }

                reason = "desteklenmeyen sabit: " + token.Text;
                return false;
            }

            if (tokens.Count == 2 && tokens[0].Kind == ScriptTokenKind.Punct &&
                (tokens[0].Text == "-" || tokens[0].Text == "+") &&
                tokens[1].Kind == ScriptTokenKind.Number)
            {
                object inner = tokens[1].Value;
                if (tokens[0].Text == "+")
                {
                    value = inner;
                    return true;
                }

                if (inner is long)
                {
                    value = -(long)inner;
                    return true;
                }

                if (inner is double)
                {
                    value = -(double)inner;
                    return true;
                }

                if (inner is decimal)
                {
                    value = -(decimal)inner;
                    return true;
                }
            }

            reason = "sabit olmayan ifade";
            return false;
        }

        private static bool TryResolveType(string typeName, out Type type)
        {
            switch (typeName)
            {
                case "int": case "Int32": case "System.Int32": type = typeof(int); return true;
                case "long": case "Int64": case "System.Int64": type = typeof(long); return true;
                case "short": case "Int16": case "System.Int16": type = typeof(short); return true;
                case "byte": case "Byte": case "System.Byte": type = typeof(byte); return true;
                case "sbyte": case "SByte": case "System.SByte": type = typeof(sbyte); return true;
                case "uint": case "UInt32": case "System.UInt32": type = typeof(uint); return true;
                case "ulong": case "UInt64": case "System.UInt64": type = typeof(ulong); return true;
                case "ushort": case "UInt16": case "System.UInt16": type = typeof(ushort); return true;
                case "bool": case "Boolean": case "System.Boolean": type = typeof(bool); return true;
                case "string": case "String": case "System.String": type = typeof(string); return true;
                case "char": case "Char": case "System.Char": type = typeof(char); return true;
                case "float": case "Single": case "System.Single": type = typeof(float); return true;
                case "double": case "Double": case "System.Double": type = typeof(double); return true;
                case "decimal": case "Decimal": case "System.Decimal": type = typeof(decimal); return true;
                default:
                    type = null;
                    return false;
            }
        }

        private static bool TryConvertDefault(Type type, object value, out object converted)
        {
            converted = null;
            if (value == null)
            {
                converted = type.IsValueType ? Activator.CreateInstance(type) : null;
                return true;
            }

            if (type == typeof(string))
            {
                if (!(value is string))
                    return false;

                converted = value;
                return true;
            }

            if (type == typeof(bool))
            {
                if (!(value is bool))
                    return false;

                converted = value;
                return true;
            }

            if (type == typeof(char))
            {
                if (!(value is char))
                    return false;

                converted = value;
                return true;
            }

            if (type.IsEnum)
                return false;

            try
            {
                converted = Convert.ChangeType(value, type, CultureInfo.InvariantCulture);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static int FindMatching(List<ScriptToken> tokens, int openIndex, string open, string close)
        {
            int depth = 0;
            for (int i = openIndex; i < tokens.Count; i++)
            {
                if (tokens[i].Kind != ScriptTokenKind.Punct)
                    continue;

                if (tokens[i].Text == open)
                    depth++;
                else if (tokens[i].Text == close)
                {
                    depth--;
                    if (depth == 0)
                        return i;
                }
            }

            return -1;
        }

        private static string TryReadCategory(List<ScriptToken> tokens, int start, int end)
        {
            for (int i = start; i < end; i++)
            {
                if (tokens[i].Kind == ScriptTokenKind.Identifier && tokens[i].Text == "Category" &&
                    i + 2 < end && tokens[i + 1].Kind == ScriptTokenKind.Punct && tokens[i + 1].Text == "=" &&
                    tokens[i + 2].Kind == ScriptTokenKind.String)
                {
                    return tokens[i + 2].Value as string;
                }
            }

            return null;
        }
    }

    /// <summary>
    /// Cozumlenmis option tanimlarini mevcut bir <see cref="OptionContainer"/> uzerine ekler.
    /// Daha once var olan option'larin degerleri EZILMEZ; yeni option'lar varsayilanla eklenir,
    /// kayitli dosyada deger varsa o deger yuklenir.
    /// </summary>
    public static class ScriptOptionLoader
    {
        public static List<IOption> ApplyTo(
            OptionContainer container,
            IEnumerable<ScriptOptionDefinition> definitions,
            bool loadStoredValues = true)
        {
            if (container == null)
                throw new ArgumentNullException(nameof(container));

            var added = new List<IOption>();
            if (definitions == null)
                return added;

            foreach (ScriptOptionDefinition definition in definitions)
            {
                if (definition == null || !definition.Supported || definition.Type == null)
                    continue;

                if (string.IsNullOrWhiteSpace(definition.Name))
                    continue;

                bool exists = false;
                foreach (IOption existing in container.Options)
                {
                    if (existing != null && string.Equals(existing.Name, definition.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        exists = true;
                        break;
                    }
                }

                if (exists)
                    continue;

                IOption option = CreateOption(definition);
                if (option == null)
                    continue;

                if (!string.IsNullOrEmpty(definition.Category))
                    option.Category = definition.Category;

                added.Add(option);
            }

            if (added.Count == 0)
                return added;

            if (loadStoredValues && !string.IsNullOrWhiteSpace(container.Storage))
            {
                var temporary = new OptionContainer { Storage = container.Storage };
                foreach (IOption option in added)
                    temporary.Options.Add(option);
                temporary.Load();
            }

            foreach (IOption option in added)
                container.Options.Add(option);

            return added;
        }

        private static IOption CreateOption(ScriptOptionDefinition definition)
        {
            try
            {
                Type optionType = typeof(Option<>).MakeGenericType(definition.Type);
                ConstructorInfo ctor = optionType.GetConstructor(new[]
                {
                    typeof(string), typeof(string), typeof(string), definition.Type, typeof(bool)
                });

                if (ctor == null)
                    return null;

                object defaultValue = definition.DefaultValue;
                if (defaultValue == null && definition.Type.IsValueType)
                    defaultValue = Activator.CreateInstance(definition.Type);

                return (IOption)ctor.Invoke(new object[]
                {
                    definition.Name,
                    string.IsNullOrEmpty(definition.DisplayName) ? definition.Name : definition.DisplayName,
                    definition.Description ?? string.Empty,
                    defaultValue,
                    definition.Transient
                });
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Meta okuma + option cikarimini tek adimda yapar; betigi derlemez ve calistirmaz.
    /// </summary>
    public sealed class ScriptLoadResult
    {
        public ScriptMetadata Metadata { get; set; }
        public List<ScriptOptionDefinition> Definitions { get; set; }
        public List<IOption> AddedOptions { get; set; }
        public List<ScriptOptionDefinition> Unsupported { get; set; }
    }

    public static class ScriptLoader
    {
        public static ScriptLoadResult LoadFile(string scriptPath, OptionContainer container, bool loadStoredValues = true)
        {
            ScriptMetadata metadata = ScriptMetadata.ReadFromFile(scriptPath);
            List<ScriptOptionDefinition> definitions = ScriptOptionReader.ReadFromFile(scriptPath);
            return Apply(metadata, definitions, container, loadStoredValues);
        }

        public static ScriptLoadResult LoadSource(string source, OptionContainer container, bool loadStoredValues = true)
        {
            ScriptMetadata metadata;
            ScriptMetadata.TryParse(source, out metadata);
            List<ScriptOptionDefinition> definitions = ScriptOptionReader.ReadFromSource(source);
            return Apply(metadata, definitions, container, loadStoredValues);
        }

        private static ScriptLoadResult Apply(
            ScriptMetadata metadata,
            List<ScriptOptionDefinition> definitions,
            OptionContainer container,
            bool loadStoredValues)
        {
            var unsupported = new List<ScriptOptionDefinition>();
            foreach (ScriptOptionDefinition definition in definitions)
            {
                if (!definition.Supported)
                    unsupported.Add(definition);
            }

            List<IOption> added = ScriptOptionLoader.ApplyTo(container, definitions, loadStoredValues);
            return new ScriptLoadResult
            {
                Metadata = metadata ?? new ScriptMetadata(),
                Definitions = definitions,
                AddedOptions = added,
                Unsupported = unsupported
            };
        }
    }

    /// <summary>
    /// İstemci veri dosyaları için toleranslı okuyucular. Dosya yoksa/bozuksa boş liste döner.
    /// AdvancedSkills.json: { "Sinif": { "Base": { "skillUseMode": "...", "skills": [ { "skillId": 1, ... } ] } } }
    /// veya satır biçimi: Sinif|Base|1,2,3|UseIfAvailable
    /// Quests.txt / QuestData.json: QuestData JSON dizisi.
    /// </summary>
    public static class ClientDataFiles
    {
        public static List<AdvancedSkill> ReadAdvancedSkills(string path)
        {
            var result = new List<AdvancedSkill>();
            if (string.IsNullOrWhiteSpace(path))
                return result;

            try
            {
                if (!File.Exists(path))
                    return result;

                string text = File.ReadAllText(path);
                if (string.IsNullOrWhiteSpace(text))
                    return result;

                string trimmed = text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
                if (trimmed.StartsWith("{", StringComparison.Ordinal))
                {
                    JObject root = JObject.Parse(trimmed);
                    foreach (JProperty classProperty in root.Properties())
                    {
                        JObject modes = classProperty.Value as JObject;
                        if (modes == null)
                            continue;

                        foreach (JProperty modeProperty in modes.Properties())
                        {
                            JObject modeObject = modeProperty.Value as JObject;
                            if (modeObject == null)
                                continue;

                            ClassUseMode classMode;
                            if (!Enum.TryParse(modeProperty.Name, true, out classMode))
                                classMode = ClassUseMode.Base;

                            SkillUseMode skillMode;
                            string modeText = (string)modeObject["skillUseMode"];
                            if (!Enum.TryParse(modeText, true, out skillMode))
                                skillMode = SkillUseMode.UseIfAvailable;

                            var skillIds = new List<string>();
                            JArray skills = modeObject["skills"] as JArray;
                            if (skills != null)
                            {
                                foreach (JToken skill in skills)
                                {
                                    JObject skillObject = skill as JObject;
                                    if (skillObject == null)
                                        continue;

                                    JToken idToken = skillObject["skillId"];
                                    if (idToken != null)
                                        skillIds.Add(idToken.ToString());
                                }
                            }

                            result.Add(new AdvancedSkill
                            {
                                ClassName = classProperty.Name,
                                Skills = string.Join(",", skillIds),
                                ClassUseMode = classMode,
                                SkillUseMode = skillMode
                            });
                        }
                    }

                    return result;
                }

                foreach (string rawLine in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal) || line.StartsWith("//", StringComparison.Ordinal))
                        continue;

                    string[] parts = line.Split('|');
                    if (parts.Length < 3)
                        continue;

                    ClassUseMode classMode;
                    if (!Enum.TryParse(parts[1].Trim(), true, out classMode))
                        classMode = ClassUseMode.Base;

                    SkillUseMode skillMode = SkillUseMode.UseIfAvailable;
                    if (parts.Length >= 4)
                        Enum.TryParse(parts[3].Trim(), true, out skillMode);

                    result.Add(new AdvancedSkill
                    {
                        ClassName = parts[0].Trim(),
                        Skills = parts[2].Trim(),
                        ClassUseMode = classMode,
                        SkillUseMode = skillMode
                    });
                }
            }
            catch (Exception)
            {
                // Bozuk veri dosyasi host/betigi durdurmamali.
            }

            return result;
        }

        public static List<QuestData> ReadQuests(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return new List<QuestData>();

            try
            {
                if (!File.Exists(path))
                    return new List<QuestData>();

                string text = File.ReadAllText(path);
                if (string.IsNullOrWhiteSpace(text))
                    return new List<QuestData>();

                List<QuestData> parsed = JsonConvert.DeserializeObject<List<QuestData>>(text.TrimStart('\uFEFF'));
                return parsed ?? new List<QuestData>();
            }
            catch (Exception)
            {
                return new List<QuestData>();
            }
        }
    }

    internal enum ScriptTokenKind
    {
        Identifier,
        Number,
        String,
        Char,
        InterpolatedString,
        Punct
    }

    internal struct ScriptToken
    {
        public ScriptTokenKind Kind;
        public string Text;
        public int Line;
        public object Value;
    }

    internal static class ScriptLexer
    {
        public static List<ScriptToken> Tokenize(string source)
        {
            var tokens = new List<ScriptToken>();
            if (string.IsNullOrEmpty(source))
                return tokens;

            int pos = 0;
            int line = 1;
            int length = source.Length;
            if (source[0] == '\uFEFF')
                pos = 1;

            while (pos < length)
            {
                char c = source[pos];
                if (c == '\r')
                {
                    pos++;
                    if (pos < length && source[pos] == '\n')
                        pos++;
                    line++;
                    continue;
                }

                if (c == '\n')
                {
                    pos++;
                    line++;
                    continue;
                }

                if (char.IsWhiteSpace(c))
                {
                    pos++;
                    continue;
                }

                if (c == '/' && pos + 1 < length && source[pos + 1] == '/')
                {
                    pos += 2;
                    while (pos < length && source[pos] != '\n' && source[pos] != '\r')
                        pos++;
                    continue;
                }

                if (c == '/' && pos + 1 < length && source[pos + 1] == '*')
                {
                    pos += 2;
                    while (pos + 1 < length && !(source[pos] == '*' && source[pos + 1] == '/'))
                    {
                        if (source[pos] == '\n')
                            line++;
                        pos++;
                    }

                    if (pos + 1 < length)
                        pos += 2;
                    else
                        pos = length;
                    continue;
                }

                if (c == '#')
                {
                    while (pos < length && source[pos] != '\n' && source[pos] != '\r')
                        pos++;
                    continue;
                }

                bool verbatim = false;
                bool interpolated = false;
                int stringPrefix = 0;
                if (c == '$' && pos + 1 < length && source[pos + 1] == '"')
                {
                    interpolated = true;
                    stringPrefix = 1;
                }
                else if (c == '$' && pos + 2 < length && source[pos + 1] == '@' && source[pos + 2] == '"')
                {
                    interpolated = true;
                    verbatim = true;
                    stringPrefix = 2;
                }
                else if (c == '@' && pos + 2 < length && source[pos + 1] == '$' && source[pos + 2] == '"')
                {
                    interpolated = true;
                    verbatim = true;
                    stringPrefix = 2;
                }
                else if (c == '@' && pos + 1 < length && source[pos + 1] == '"')
                {
                    verbatim = true;
                    stringPrefix = 1;
                }

                if (c == '"' || stringPrefix > 0)
                {
                    int startLine = line;
                    pos += stringPrefix + 1;
                    var sb = new StringBuilder();
                    while (pos < length)
                    {
                        char ch = source[pos];
                        if (verbatim)
                        {
                            if (ch == '"')
                            {
                                if (pos + 1 < length && source[pos + 1] == '"')
                                {
                                    sb.Append('"');
                                    pos += 2;
                                    continue;
                                }

                                pos++;
                                break;
                            }

                            if (ch == '\n')
                                line++;
                            sb.Append(ch);
                            pos++;
                            continue;
                        }

                        if (ch == '\\' && pos + 1 < length)
                        {
                            pos++;
                            char esc = source[pos++];
                            switch (esc)
                            {
                                case 'n': sb.Append('\n'); break;
                                case 'r': sb.Append('\r'); break;
                                case 't': sb.Append('\t'); break;
                                case '0': sb.Append('\0'); break;
                                case '\\': sb.Append('\\'); break;
                                case '"': sb.Append('"'); break;
                                case '\'': sb.Append('\''); break;
                                case 'u':
                                    if (pos + 4 <= length)
                                    {
                                        int code;
                                        if (int.TryParse(source.Substring(pos, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                                            sb.Append((char)code);
                                        pos += 4;
                                    }
                                    break;
                                default:
                                    sb.Append(esc);
                                    break;
                            }

                            continue;
                        }

                        if (ch == '"')
                        {
                            pos++;
                            break;
                        }

                        if (ch == '\n')
                            line++;
                        sb.Append(ch);
                        pos++;
                    }

                    if (interpolated)
                    {
                        tokens.Add(new ScriptToken { Kind = ScriptTokenKind.InterpolatedString, Text = sb.ToString(), Line = startLine });
                    }
                    else
                    {
                        tokens.Add(new ScriptToken { Kind = ScriptTokenKind.String, Text = sb.ToString(), Line = startLine, Value = sb.ToString() });
                    }

                    continue;
                }

                if (c == '\'')
                {
                    int startLine = line;
                    pos++;
                    char value = '\0';
                    if (pos < length)
                    {
                        if (source[pos] == '\\' && pos + 1 < length)
                        {
                            pos++;
                            char esc = source[pos++];
                            switch (esc)
                            {
                                case 'n': value = '\n'; break;
                                case 'r': value = '\r'; break;
                                case 't': value = '\t'; break;
                                case '0': value = '\0'; break;
                                case '\\': value = '\\'; break;
                                case '\'': value = '\''; break;
                                default: value = esc; break;
                            }
                        }
                        else
                        {
                            value = source[pos++];
                        }

                        while (pos < length && source[pos] != '\'' && source[pos] != '\n' && source[pos] != '\r')
                            pos++;
                        if (pos < length && source[pos] == '\'')
                            pos++;
                    }

                    tokens.Add(new ScriptToken { Kind = ScriptTokenKind.Char, Text = value.ToString(), Line = startLine, Value = value });
                    continue;
                }

                if (char.IsDigit(c))
                {
                    int start = pos;
                    bool isHex = false;
                    bool isFloat = false;
                    if (c == '0' && pos + 1 < length && (source[pos + 1] == 'x' || source[pos + 1] == 'X'))
                    {
                        isHex = true;
                        pos += 2;
                        while (pos < length && Uri.IsHexDigit(source[pos]))
                            pos++;
                    }
                    else
                    {
                        while (pos < length && char.IsDigit(source[pos]))
                            pos++;

                        if (pos + 1 < length && source[pos] == '.' && char.IsDigit(source[pos + 1]))
                        {
                            isFloat = true;
                            pos++;
                            while (pos < length && char.IsDigit(source[pos]))
                                pos++;
                        }

                        if (pos < length && (source[pos] == 'e' || source[pos] == 'E'))
                        {
                            int save = pos;
                            pos++;
                            if (pos < length && (source[pos] == '+' || source[pos] == '-'))
                                pos++;
                            if (pos < length && char.IsDigit(source[pos]))
                            {
                                isFloat = true;
                                while (pos < length && char.IsDigit(source[pos]))
                                    pos++;
                            }
                            else
                            {
                                pos = save;
                            }
                        }
                    }

                    int numberEnd = pos;
                    while (pos < length && char.IsLetter(source[pos]))
                        pos++;

                    string raw = source.Substring(start, numberEnd - start);
                    string suffix = source.Substring(numberEnd, pos - numberEnd);
                    object numberValue;
                    if (isHex)
                    {
                        long hexValue;
                        if (long.TryParse(raw.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out hexValue))
                            numberValue = hexValue;
                        else
                            numberValue = null;
                    }
                    else if (isFloat || suffix.IndexOfAny(new[] { 'f', 'F', 'd', 'D', 'm', 'M' }) >= 0)
                    {
                        double doubleValue;
                        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out doubleValue))
                            numberValue = doubleValue;
                        else
                            numberValue = null;
                    }
                    else
                    {
                        long longValue;
                        if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out longValue))
                            numberValue = longValue;
                        else
                            numberValue = null;
                    }

                    tokens.Add(new ScriptToken { Kind = ScriptTokenKind.Number, Text = source.Substring(start, pos - start), Line = line, Value = numberValue });
                    continue;
                }

                if (char.IsLetter(c) || c == '_' || c == '@')
                {
                    int start = pos;
                    if (c == '@')
                        pos++;
                    while (pos < length && (char.IsLetterOrDigit(source[pos]) || source[pos] == '_'))
                        pos++;
                    string ident = source.Substring(start, pos - start);
                    if (ident.StartsWith("@", StringComparison.Ordinal))
                        ident = ident.Substring(1);
                    tokens.Add(new ScriptToken { Kind = ScriptTokenKind.Identifier, Text = ident, Line = line });
                    continue;
                }

                tokens.Add(new ScriptToken { Kind = ScriptTokenKind.Punct, Text = c.ToString(), Line = line });
                pos++;
            }

            return tokens;
        }
    }
}
