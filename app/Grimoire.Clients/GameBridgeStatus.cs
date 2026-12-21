using Newtonsoft.Json.Linq;
using System;

namespace Grimoire.Clients
{
    /// <summary>Non-secret, versioned bootstrap acknowledgement.</summary>
    public sealed class GameBridgeStatus
    {
        public bool IsRuffle { get; private set; }
        public bool ByteLoaded { get; private set; }
        public double FrameRate { get; private set; }
        public string AssetBase { get; private set; }
        public int HotStateProtocol { get; private set; }

        internal static bool TryParse(string json, out GameBridgeStatus status)
        {
            status = null;
            if (string.IsNullOrEmpty(json) || json.Length > 2048)
                return false;
            try
            {
                JObject value = JObject.Parse(json);
                if (value["protocol"]?.Type != JTokenType.Integer || value.Value<int>("protocol") != 1
                    || value["ready"]?.Type != JTokenType.Boolean || !value.Value<bool>("ready")
                    || value["ruffle"]?.Type != JTokenType.Boolean
                    || value["byteLoaded"]?.Type != JTokenType.Boolean
                    || (value["frameRate"]?.Type != JTokenType.Float && value["frameRate"]?.Type != JTokenType.Integer)
                    || value["assetBase"]?.Type != JTokenType.String)
                    return false;
                double rate = value.Value<double>("frameRate");
                string assetBase = value.Value<string>("assetBase");
                if (double.IsNaN(rate) || double.IsInfinity(rate) || rate < 1 || rate > 1000
                    || assetBase != "https://game.aq.com/game/gamefiles/")
                    return false;
                status = new GameBridgeStatus
                {
                    IsRuffle = value.Value<bool>("ruffle"),
                    ByteLoaded = value.Value<bool>("byteLoaded"),
                    FrameRate = rate,
                    AssetBase = assetBase,
                    HotStateProtocol = value["hotStateProtocol"]?.Type == JTokenType.Integer && value.Value<int>("hotStateProtocol") == 1 ? 1 : 0
                };
                return true;
            }
            catch (Exception exception) when (exception is Newtonsoft.Json.JsonException
                || exception is FormatException || exception is OverflowException || exception is ArgumentException)
            {
                return false;
            }
        }
    }

    /// <summary>Optional capability; existing IFlashBridge implementations remain compatible.</summary>
    public interface IGameReadyBridge
    {
        bool IsGameReady { get; }
        event Action<GameBridgeStatus> GameReady;
    }
}
