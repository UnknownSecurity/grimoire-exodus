using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Linq;

namespace Grimoire.Utils
{
    // Account references only. Credentials remain exclusively in AccountVault.
    internal sealed class LegionnaireSettings
    {
        internal bool Enabled;
        internal bool FreshJoinRetries = true;
        internal string SupportType = "requested";
        internal int RoomId = new Random().Next(10000, 99999);
        internal readonly string[] AccountIds = new string[4];
        internal readonly bool[] SlotEnabled = new[] { true, true, true, true };

        internal static LegionnaireSettings Load(string path)
        {
            var settings = new LegionnaireSettings();
            if (!File.Exists(path)) return settings;
            try
            {
                if (new FileInfo(path).Length > 16384) return settings;
                JObject json = JObject.Parse(File.ReadAllText(path));
                if (json.Value<int?>("version") != 1) return settings;
                string type = json.Value<string>("supportType");
                int room = json.Value<int?>("roomId") ?? 0;
                if ((type != "requested" && type != "follow") || room < 1 || room > 999999) return settings;
                settings.Enabled = json.Value<bool?>("enabled") ?? false;
                settings.FreshJoinRetries = json.Value<bool?>("freshJoinRetries") ?? true;
                settings.SupportType = type; settings.RoomId = room;
                JArray slots = json["slots"] as JArray;
                if (slots == null || slots.Count > 4) return new LegionnaireSettings();
                for (int i = 0; i < slots.Count; i++)
                {
                    var slot = slots[i] as JObject;
                    string id = slot?.Value<string>("accountId");
                    Guid ignored;
                    if (!Guid.TryParse(id, out ignored) || settings.AccountIds.Any(existing => string.Equals(existing, id, StringComparison.OrdinalIgnoreCase))) continue;
                    settings.AccountIds[i] = id;
                    settings.SlotEnabled[i] = slot.Value<bool?>("enabled") ?? true;
                }
                return settings;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
                || exception is Newtonsoft.Json.JsonException || exception is ArgumentException || exception is FormatException || exception is OverflowException || exception is InvalidCastException)
            { return new LegionnaireSettings(); }
        }

        internal void Save(string path)
        {
            var slots = new JArray();
            for (int i = 0; i < 4; i++) slots.Add(new JObject { ["accountId"] = AccountIds[i], ["enabled"] = SlotEnabled[i] });
            AtomicFile.WriteAllText(path, new JObject { ["version"] = 1, ["enabled"] = Enabled,
                ["supportType"] = SupportType, ["freshJoinRetries"] = FreshJoinRetries, ["roomId"] = RoomId, ["slots"] = slots }.ToString());
        }
    }
}
