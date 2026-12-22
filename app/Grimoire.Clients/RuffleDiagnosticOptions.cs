using Grimoire.Utils;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;

namespace Grimoire.Clients
{
    public enum RuffleRendererPreference { Automatic, WgpuWebgl, Webgl, Canvas, WebGpu }
    public enum RuffleQualityPreference { Automatic, High, Medium, Low, Best }

    /// <summary>Immutable per-client load choices for the pinned Ruffle web API.</summary>
    public sealed class RuffleDiagnosticOptions
    {
        public RuffleRendererPreference Renderer { get; }
        public RuffleQualityPreference Quality { get; }
        public string RequestedRenderer => RendererName(Renderer);
        public string RequestedQuality => Quality == RuffleQualityPreference.Automatic ? "automatic" : Quality.ToString().ToLowerInvariant();

        public RuffleDiagnosticOptions(RuffleRendererPreference renderer = RuffleRendererPreference.Automatic,
            RuffleQualityPreference quality = RuffleQualityPreference.Automatic)
        {
            Renderer = Enum.IsDefined(typeof(RuffleRendererPreference), renderer) ? renderer : RuffleRendererPreference.Automatic;
            Quality = Enum.IsDefined(typeof(RuffleQualityPreference), quality) ? quality : RuffleQualityPreference.Automatic;
        }

        public static RuffleDiagnosticOptions FromPreferences(AppPreferenceSnapshot preferences) => preferences == null
            ? new RuffleDiagnosticOptions() : new RuffleDiagnosticOptions(preferences.RuffleRenderer, preferences.RuffleQuality);

        internal string LoadOptionsJson()
        {
            JObject options = new JObject();
            if (Renderer != RuffleRendererPreference.Automatic) options["preferredRenderer"] = RequestedRenderer;
            if (Quality != RuffleQualityPreference.Automatic) options["quality"] = RequestedQuality;
            return options.ToString(Formatting.None);
        }

        private static string RendererName(RuffleRendererPreference renderer)
        {
            switch (renderer)
            {
                case RuffleRendererPreference.WgpuWebgl: return "wgpu-webgl";
                case RuffleRendererPreference.Webgl: return "webgl";
                case RuffleRendererPreference.Canvas: return "canvas";
                case RuffleRendererPreference.WebGpu: return "webgpu";
                default: return "automatic";
            }
        }

        internal static bool TryReadRenderer(string json, out string renderer)
            => TryReadRenderer(json, "0.7.1", out renderer);

        internal static bool TryReadRenderer(string json, string version, out string renderer)
        {
            renderer = null;
            if (string.IsNullOrEmpty(json) || json.Length > 256) return false;
            try
            {
                JObject data = JObject.Parse(json);
                if (data["protocol"]?.Type != JTokenType.Integer || data.Value<int>("protocol") != 1
                    || data.Value<string>("source") != "ruffle-" + version + "-startup") return false;
                string value = data.Value<string>("renderer");
                if (value != "wgpu-webgl" && value != "webgl" && value != "canvas" && value != "webgpu") return false;
                renderer = value;
                return true;
            }
            catch (Exception exception) when (exception is JsonException || exception is ArgumentException
                || exception is InvalidCastException || exception is FormatException || exception is OverflowException)
            { return false; }
        }
    }
}
