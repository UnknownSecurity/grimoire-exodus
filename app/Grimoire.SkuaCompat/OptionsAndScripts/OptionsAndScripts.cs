using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Skua.Core.Interfaces;

namespace Skua.Core.Options
{
    /// <summary>
    /// Secenek degerine tip bagimsiz erisim. Host (Grimoire) secenekleri
    /// reflection ile toplayip kaydedebilsin diye kullanilir.
    /// </summary>
    public interface IOptionValue
    {
        object GetOptionValue();
        void SetOptionValue(object value);
    }

    public class Option<T> : IOption, IOptionValue
    {
        private readonly T _defaultValue;

        public Option(string name, string displayName, string description, T defaultValue = default(T), bool transient = false)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Option adi bos olamaz.", nameof(name));

            Name = name;
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? name : displayName;
            Description = description ?? string.Empty;
            _defaultValue = defaultValue;
            Value = defaultValue;
            Transient = transient;
        }

        public T Value { get; set; }

        public override string Name { get; }

        public override string DisplayName { get; }

        public override string Description { get; }

        public override Type Type
        {
            get { return typeof(T); }
        }

        public override object DefaultValue
        {
            get { return _defaultValue; }
        }

        public override bool Transient { get; }

        object IOptionValue.GetOptionValue()
        {
            return Value;
        }

        void IOptionValue.SetOptionValue(object value)
        {
            Value = OptionValueConverter.Convert<T>(value);
        }
    }

    public class OptionContainer : IOptionContainer
    {
        private readonly List<IOption> _options = new List<IOption>();

        public override List<IOption> Options
        {
            get { return _options; }
        }

        public override Dictionary<string, List<IOption>> MultipleOptions
        {
            get
            {
                return _options
                    .GroupBy(o => o.Category ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
            }
        }

        public override void SetDefaults()
        {
            foreach (IOption option in _options)
            {
                IOptionValue target = option as IOptionValue;
                if (target != null)
                    target.SetOptionValue(option.DefaultValue);
            }
        }

        public override void Load()
        {
            if (string.IsNullOrWhiteSpace(Storage))
            {
                SetDefaults();
                return;
            }

            try
            {
                if (!File.Exists(Storage))
                {
                    SetDefaults();
                    return;
                }

                JObject root = JObject.Parse(File.ReadAllText(Storage));
                foreach (IOption option in _options)
                {
                    IOptionValue target = option as IOptionValue;
                    if (target == null)
                        continue;

                    JToken token = root[option.Name];
                    if (token == null)
                    {
                        target.SetOptionValue(option.DefaultValue);
                        continue;
                    }

                    try
                    {
                        target.SetOptionValue(token.ToObject(option.Type));
                    }
                    catch (Exception)
                    {
                        target.SetOptionValue(option.DefaultValue);
                    }
                }
            }
            catch (Exception)
            {
                // Bozuk/okunamayan ayar dosyasi betigi durdurmamali.
                SetDefaults();
            }
        }

        public override void Save()
        {
            if (string.IsNullOrWhiteSpace(Storage))
                return;

            JObject root = new JObject();
            foreach (IOption option in _options)
            {
                if (option.Transient)
                    continue;

                IOptionValue source = option as IOptionValue;
                if (source == null)
                    continue;

                object value = source.GetOptionValue();
                root[option.Name] = value == null ? JValue.CreateNull() : JToken.FromObject(value);
            }

            string directory = Path.GetDirectoryName(Storage);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            // JsonConvert.SerializeObject, Newtonsoft.Json 13.0.1 (host) ve 13.0.4 (shim) ile uyumludur;
            // JToken.ToString(Formatting) eski 13.0.1 surumunde bulunmaz.
            File.WriteAllText(Storage, JsonConvert.SerializeObject(root, Formatting.Indented));
        }

        public override T Get<T>(string name)
        {
            IOption option = Find(name);
            return option == null ? default(T) : ReadValue<T>(option);
        }

        public override T Get<T>(IOption option)
        {
            return option == null ? default(T) : ReadValue<T>(option);
        }

        public override T Get<T>(string category, string name)
        {
            IOption option = _options.FirstOrDefault(o =>
                string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(o.Category ?? string.Empty, category ?? string.Empty, StringComparison.OrdinalIgnoreCase));

            return option == null ? default(T) : ReadValue<T>(option);
        }

        public override void Set<T>(string name, T value)
        {
            IOption option = Find(name);
            if (option == null)
                throw new ArgumentException($"Option bulunamadi: '{name}'", nameof(name));

            IOptionValue target = option as IOptionValue;
            if (target == null)
                throw new InvalidOperationException($"Option '{name}' deger tasimiyor (IOptionValue degil).");

            target.SetOptionValue(value);
        }

        private IOption Find(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;

            return _options.FirstOrDefault(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        private static T ReadValue<T>(IOption option)
        {
            IOptionValue source = option as IOptionValue;
            object raw = source != null ? source.GetOptionValue() : option.DefaultValue;
            return OptionValueConverter.Convert<T>(raw);
        }
    }

    public class ScriptOptionContainer : IScriptOptionContainer
    {
        public override void Configure()
        {
            // Headless host: kayitli degerleri yukle (dosya yoksa varsayilanlar kalir) ve diske yaz.
            // Grimoire kendi arayuzunu sunacaksa bu metodu override eder.
            Load();
            Save();
        }
    }

    internal static class OptionValueConverter
    {
        public static T Convert<T>(object value)
        {
            object converted = Convert(typeof(T), value);
            return converted == null ? default(T) : (T)converted;
        }

        public static object Convert(Type type, object value)
        {
            if (type == null)
                throw new ArgumentNullException(nameof(type));

            Type target = Nullable.GetUnderlyingType(type) ?? type;
            bool isNullable = Nullable.GetUnderlyingType(type) != null;

            if (value == null)
                return isNullable || !type.IsValueType ? null : Activator.CreateInstance(type);

            JToken token = value as JToken;
            if (token != null)
            {
                try
                {
                    return token.ToObject(type);
                }
                catch (Exception)
                {
                    value = token.Type == JTokenType.Null ? null : ((JValue)token).Value;
                    if (value == null)
                        return isNullable || !type.IsValueType ? null : Activator.CreateInstance(type);
                }
            }

            if (target.IsInstanceOfType(value))
                return value;

            if (target.IsEnum)
            {
                string text = value as string;
                if (text != null)
                {
                    if (string.IsNullOrWhiteSpace(text))
                        return Activator.CreateInstance(target);

                    return Enum.Parse(target, text.Trim(), true);
                }

                return Enum.ToObject(target, value);
            }

            if (target == typeof(Guid))
                return value is Guid ? value : new Guid(System.Convert.ToString(value, CultureInfo.InvariantCulture));

            if (target == typeof(bool))
            {
                string text = value as string;
                if (text != null)
                {
                    bool parsed;
                    if (bool.TryParse(text.Trim(), out parsed))
                        return parsed;

                    decimal number;
                    if (decimal.TryParse(text.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out number))
                        return number != 0m;
                }
            }

            if (target == typeof(string))
                return System.Convert.ToString(value, CultureInfo.InvariantCulture);

            if (value is IConvertible && typeof(IConvertible).IsAssignableFrom(target))
                return System.Convert.ChangeType(value, target, CultureInfo.InvariantCulture);

            return value;
        }
    }
}

namespace Skua.Core.Utils
{
    public static class FlashTrustManager { }
}

namespace Skua.Core.Scripts
{
    public class ScriptManager : IScriptManager
    {
        public ScriptManager()
        {
        }
    }
}
