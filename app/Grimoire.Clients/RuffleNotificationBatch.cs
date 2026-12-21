using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Grimoire.Clients
{
    internal enum NotificationParseResult { Invalid, Stale, Valid }

    /// <summary>Closed admission envelope. Packet bodies stay in memory and never enter diagnostics.</summary>
    internal sealed class RuffleNotificationBatch
    {
        internal const int MaximumEntries = 32;
        internal const int TargetCharacters = 64 * 1024;
        internal const int MaximumEntryCharacters = 4 * 1024 * 1024;
        internal const int MaximumQueueCharacters = 8 * 1024 * 1024;
        internal const int MaximumWireCharacters = 2 * MaximumEntryCharacters + 16 * 1024;
        internal const long MaximumSequence = 9007199254740991;
        internal static bool Enabled { get; private set; } = true;
        internal static void Configure(string[] arguments) { Enabled = arguments == null || !arguments.Contains("--ruffle-direct-notifications"); }
        internal sealed class Entry { internal string Name, ArgumentsJson; internal JArray Arguments; }
        internal long First;
        internal double DelayMilliseconds;
        internal int Characters;
        internal readonly List<Entry> Entries = new List<Entry>();
        internal long Last => First + Entries.Count - 1;

        internal static bool IsNotification(string name)
        {
            switch (name)
            {
                case "packetFromClient": case "packetFromServer": case "xtPacket": case "packet":
                case "debug": case "pext": case "ping": case "gameReady": case "disconnect": return true;
                default: return false;
            }
        }

        internal static NotificationParseResult Parse(string json, string token, out RuffleNotificationBatch batch)
        {
            batch = null;
            if (string.IsNullOrEmpty(json) || json.Length > MaximumWireCharacters) return NotificationParseResult.Invalid;
            try
            {
                JObject data = JObject.Parse(json);
                if (data["token"]?.Type != JTokenType.String) return NotificationParseResult.Invalid;
                if (data.Value<string>("token") != token) return NotificationParseResult.Stale;
                JArray entries = data["entries"] as JArray;
                if (data["protocol"]?.Type != JTokenType.Integer || data.Value<int>("protocol") != 1
                    || data["first"]?.Type != JTokenType.Integer || entries == null || entries.Count < 1 || entries.Count > MaximumEntries
                    || (data["delayMs"]?.Type != JTokenType.Float && data["delayMs"]?.Type != JTokenType.Integer)) return NotificationParseResult.Invalid;
                var candidate = new RuffleNotificationBatch { First = data.Value<long>("first"), DelayMilliseconds = data.Value<double>("delayMs") };
                if (candidate.First < 1 || candidate.First > MaximumSequence - entries.Count + 1
                    || double.IsNaN(candidate.DelayMilliseconds) || double.IsInfinity(candidate.DelayMilliseconds)
                    || candidate.DelayMilliseconds < 0 || candidate.DelayMilliseconds > 86400000) return NotificationParseResult.Invalid;
                foreach (JToken item in entries)
                {
                    JObject entry = item as JObject;
                    if (entry == null || entry["name"]?.Type != JTokenType.String || entry["args"]?.Type != JTokenType.String) return NotificationParseResult.Invalid;
                    string name = entry.Value<string>("name"), args = entry.Value<string>("args");
                    if (!IsNotification(name) || args.Length > MaximumEntryCharacters) return NotificationParseResult.Invalid;
                    candidate.Characters += args.Length;
                    candidate.Entries.Add(new Entry { Name = name, ArgumentsJson = args, Arguments = JArray.Parse(args) });
                }
                if (entries.Count > 1 && candidate.Characters > TargetCharacters) return NotificationParseResult.Invalid;
                batch = candidate;
                return NotificationParseResult.Valid;
            }
            catch (Exception exception) when (exception is JsonException || exception is ArgumentException
                || exception is FormatException || exception is OverflowException || exception is InvalidCastException)
            { return NotificationParseResult.Invalid; }
        }
    }
}
