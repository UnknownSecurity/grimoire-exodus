using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Drawing;

namespace Grimoire.UI.Modern
{
    public sealed class ModernUiRequest
    {
        public string Id { get; internal set; }

        public string Method { get; internal set; }

        public JObject Parameters { get; internal set; }
        internal Grimoire.Utils.PerformanceStamp PerformanceEnqueued { get; set; }
        internal Grimoire.Utils.PerformanceCapture PerformanceOwner { get; set; }
        internal int AdmissionCharacters, AdmissionGeneration;
        internal bool AdmissionAccounted;
        internal long AdmissionTimestamp;
        internal System.Threading.CancellationToken DocumentCancellation;
    }

    public sealed class ModernGameViewport
    {
        public double X { get; internal set; }

        public double Y { get; internal set; }

        public double Width { get; internal set; }

        public double Height { get; internal set; }

        public double ViewportWidth { get; internal set; }

        public double ViewportHeight { get; internal set; }
    }

    public sealed class ModernTooltipRequest
    {
        public string Text { get; internal set; }
        public string Shortcut { get; internal set; }
        public double FontSize { get; internal set; }
        public ModernGameViewport Bounds { get; internal set; }
    }

    public static class ModernUiProtocol
    {
        public const string Version = "1.0";
        public const int MaximumMessageCharacters = 256 * 1024;
        private const int MaximumIdentifierCharacters = 128;
        private const int MaximumMethodCharacters = 96;

        private static readonly HashSet<string> AllowedMethods = new HashSet<string>(
            new[]
            {
                "app.getBootstrap",
                "repository.auth.state",
                "repository.auth.login",
                "repository.auth.forget",
                "repository.auth.register",
                "repository.auth.logout",
                "repository.catalog",
                "repository.mine",
                "repository.file.choose",
                "repository.submission.create",
                "repository.submission.edit",
                "repository.submission.submit",
                "repository.submission.withdraw",
                "repository.submission.delete",
                "repository.submission.preview",
                "repository.submission.validate",
                "repository.submission.publish",
                "repository.review.queue",
                "repository.review.decide",
                "repository.bot.report",
                "repository.report.queue",
                "repository.report.resolve",
                "repository.bot.download",
                "repository.bot.upvote",
                "repository.bot.unvote",
                "repository.contributor.profile",
                "ui.notifications.sync",
                "ui.tooltip.show",
                "ui.tooltip.hide",
                "legionnaire.previews",
                "accounts.getState",
                "accounts.save",
                "accounts.edit",
                "accounts.restart",
                "accounts.use",
                "accounts.remove",
                "accounts.support",
                "accounts.configure",
                "accounts.toggle",
                "accounts.summon",
                "accounts.recall",
                "accounts.previews",
                "legionnaire.state",
                "legionnaire.add",
                "legionnaire.remove",
                "legionnaire.toggle",
                "legionnaire.configure",
                "legionnaire.summon",
                "legionnaire.recall",
                "workspace.open",
                "workspace.focus",
                "workspace.operation",
                "plugins.project",
                "plugins.manager.state",
                "plugins.manager.load",
                "plugins.manager.unload",
                "plugins.manager.browse",
                "plugins.save",
                "plugins.import",
                "plugins.compile",
                "plugins.check",
                "home.content.releases",
                "home.content.calendar",
                "home.content.open",
                "plugins.buildStatus",
                "plugins.run",
                "plugins.test",
                "plugins.status",
                "plugins.stop",
                "plugins.export",
                "plugins.exportSdk",
                "settings.load",
                "settings.onboarding.load",
                "settings.onboarding.complete",
                "settings.onboarding.reset",
                "settings.onboarding.restart",
                "settings.restart",
                "settings.save",
                "settings.logs",
                "settings.releases",
                "settings.install",
                "settings.checkUpdate",
                "settings.openDiagnostics",
                "settings.deleteCredentials",
                "settings.reset",
                "ui.ready",
                "ui.footerOverlay",
                "footer.action",
                "ui.setGameViewport",
                "navigation.home",
                "navigation.client",
                "sessions.activate",
                "sessions.create",
                "sessions.close",
                "bots.start",
                "bots.stop",
                "bots.editor.state",
                "bots.editor.catalog",
                "bots.editor.apply",
                "bots.editor.load",
                "bots.editor.save",
                "location.refresh",
                "location.pads",
                "location.move",
                "updates.install",
                "options.toggle",
                "tools.open",
                "home.getState",
                "home.accounts.save",
                "home.accounts.remove",
                "home.accounts.open",
                "home.botFolder",
                "home.doctor.begin",
                "home.doctor.status",
                "home.doctor.copy",
                "home.report.begin",
                "home.report.status",
                "home.link.open",
                "window.beginDrag",
                "window.minimize",
                "window.toggleMaximize",
                "window.close"
            },
            StringComparer.Ordinal);

        public static bool TryParseRequest(string json, out ModernUiRequest request, out JObject error)
        {
            request = null;
            error = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                error = CreateError(null, "INVALID_REQUEST", "The request body is required.");
                return false;
            }
            if (json.Length > MaximumMessageCharacters)
            {
                error = CreateError(null, "REQUEST_TOO_LARGE", "The request is too large.");
                return false;
            }

            JObject envelope;
            try
            {
                envelope = JObject.Parse(json);
            }
            catch (JsonException)
            {
                error = CreateError(null, "INVALID_JSON", "The request is not valid JSON.");
                return false;
            }

            string id = envelope.Value<string>("id");
            if (string.IsNullOrWhiteSpace(id) || id.Length > MaximumIdentifierCharacters)
            {
                error = CreateError(null, "INVALID_ID", "The request identifier is invalid.");
                return false;
            }
            if (!string.Equals(envelope.Value<string>("protocol"), Version, StringComparison.Ordinal))
            {
                error = CreateError(id, "UNSUPPORTED_PROTOCOL", "The UI protocol version is not supported.");
                return false;
            }

            string method = envelope.Value<string>("method");
            if (string.IsNullOrWhiteSpace(method)
                || method.Length > MaximumMethodCharacters
                || !AllowedMethods.Contains(method))
            {
                error = CreateError(id, "UNKNOWN_METHOD", "The requested UI action is not available.");
                return false;
            }

            JToken parameterToken = envelope["params"];
            if (parameterToken != null && parameterToken.Type != JTokenType.Object)
            {
                error = CreateError(id, "INVALID_PARAMS", "The request parameters are invalid.");
                return false;
            }
            JObject parameters = parameterToken as JObject ?? new JObject();
            if (RequiresSession(method))
            {
                string sessionId = parameters.Value<string>("sessionId");
                if (!Guid.TryParse(sessionId, out Guid ignored))
                {
                    error = CreateError(id, "INVALID_SESSION", "A valid client session is required.");
                    return false;
                }
            }

            request = new ModernUiRequest
            {
                Id = id,
                Method = method,
                Parameters = parameters
            };
            return true;
        }

        public static bool TryParseViewport(JObject parameters, out ModernGameViewport viewport)
        {
            viewport = null;
            if (parameters == null)
                return false;

            if (!TryReadFinite(parameters, "x", out double x)
                || !TryReadFinite(parameters, "y", out double y)
                || !TryReadFinite(parameters, "width", out double width)
                || !TryReadFinite(parameters, "height", out double height)
                || !TryReadFinite(parameters, "viewportWidth", out double viewportWidth)
                || !TryReadFinite(parameters, "viewportHeight", out double viewportHeight)
                || width < 1d
                || height < 1d
                || viewportWidth < 1d
                || viewportHeight < 1d
                || x < 0d
                || y < 0d
                || x > viewportWidth
                || y > viewportHeight)
            {
                return false;
            }

            viewport = new ModernGameViewport
            {
                X = x,
                Y = y,
                Width = width,
                Height = height,
                ViewportWidth = viewportWidth,
                ViewportHeight = viewportHeight
            };
            return true;
        }

        public static bool TryParseFooterOverlay(JObject parameters, out ModernGameViewport bounds)
        {
            bounds = null;
            if (parameters?["visible"]?.Type != JTokenType.Boolean) return false;
            if (!parameters.Value<bool>("visible")) return true;
            return TryParseViewport(parameters, out bounds) && bounds.Width <= 400 && bounds.Height <= 480
                && bounds.X + bounds.Width <= bounds.ViewportWidth && bounds.Y + bounds.Height <= bounds.ViewportHeight;
        }

        public static bool TryParseNotifications(JObject parameters, out JArray notices, out ModernGameViewport bounds)
        {
            notices = null; bounds = null;
            if (!(parameters?["notices"] is JArray list) || list.Count > 2
                || !TryParseViewport(parameters, out bounds)
                || bounds.Width > 384 || bounds.Height > 320
                || bounds.ViewportWidth < 64 || bounds.ViewportHeight < 64
                || bounds.X + bounds.Width > bounds.ViewportWidth || bounds.Y + bounds.Height > bounds.ViewportHeight) return false;
            var identifiers = new HashSet<string>(StringComparer.Ordinal);
            foreach (JToken value in list)
            {
                if (!(value is JObject notice) || notice["id"]?.Type != JTokenType.String
                    || notice["title"]?.Type != JTokenType.String || notice["description"]?.Type != JTokenType.String
                    || notice["error"]?.Type != JTokenType.Boolean || notice["duration"]?.Type != JTokenType.Integer) return false;
                string id = notice.Value<string>("id");
                if (string.IsNullOrEmpty(id) || id.Length > 64 || !identifiers.Add(id)
                    || notice.Value<string>("title").Length > 256 || notice.Value<string>("description").Length > 1024
                    || (notice["duration"].ToString(Formatting.None) != "0" && notice["duration"].ToString(Formatting.None) != "4000")) return false;
            }
            notices = (JArray)list.DeepClone(); return true;
        }

        public static bool TryParseTooltip(JObject parameters, out ModernTooltipRequest tooltip)
        {
            tooltip = null;
            if (parameters == null || parameters["text"]?.Type != JTokenType.String
                || (parameters["shortcut"] != null && parameters["shortcut"].Type != JTokenType.String)) return false;
            string text = parameters.Value<string>("text");
            string shortcut = parameters.Value<string>("shortcut") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(text) || text.Length > 256 || shortcut.Length > 48
                || ContainsControlCharacter(text) || ContainsControlCharacter(shortcut)
                || !TryReadFinite(parameters, "fontSize", out double fontSize) || fontSize < 10 || fontSize > 16
                || !TryParseViewport(parameters, out ModernGameViewport bounds)
                || bounds.Width < 16 || bounds.Width > 512 || bounds.Height < 16 || bounds.Height > 128
                || bounds.ViewportWidth < 64 || bounds.ViewportWidth > 32768
                || bounds.ViewportHeight < 64 || bounds.ViewportHeight > 32768
                || bounds.X + bounds.Width > bounds.ViewportWidth || bounds.Y + bounds.Height > bounds.ViewportHeight) return false;
            tooltip = new ModernTooltipRequest { Text = text, Shortcut = shortcut, FontSize = fontSize, Bounds = bounds };
            return true;
        }

        private static bool ContainsControlCharacter(string value)
        {
            foreach (char character in value) if (char.IsControl(character)) return true;
            return false;
        }

        public static Rectangle MapViewport(ModernGameViewport viewport, Size hostSize)
        {
            if (viewport == null || hostSize.Width < 1 || hostSize.Height < 1)
                return Rectangle.Empty;

            double scaleX = hostSize.Width / viewport.ViewportWidth;
            double scaleY = hostSize.Height / viewport.ViewportHeight;
            Rectangle proposed = Rectangle.FromLTRB(
                (int)Math.Round(viewport.X * scaleX),
                (int)Math.Round(viewport.Y * scaleY),
                (int)Math.Round((viewport.X + viewport.Width) * scaleX),
                (int)Math.Round((viewport.Y + viewport.Height) * scaleY));
            Rectangle bounds = new Rectangle(Point.Empty, hostSize);
            Rectangle clamped = Rectangle.Intersect(bounds, proposed);
            return clamped.Width < 1 || clamped.Height < 1 ? Rectangle.Empty : clamped;
        }

        public static bool ShouldApplyViewport(Rectangle current, Rectangle next)
        {
            return current != next;
        }

        public static JObject CreateSuccess(string id, JToken result)
        {
            return new JObject
            {
                ["protocol"] = Version,
                ["id"] = id,
                ["ok"] = true,
                ["result"] = result ?? new JObject()
            };
        }

        public static JObject CreateError(string id, string code, string message, bool retryable = false)
        {
            JObject response = new JObject
            {
                ["protocol"] = Version,
                ["ok"] = false,
                ["error"] = new JObject
                {
                    ["code"] = code,
                    ["message"] = message,
                    ["retryable"] = retryable
                }
            };
            if (!string.IsNullOrWhiteSpace(id))
                response["id"] = id;
            return response;
        }

        public static JObject CreateEvent(string eventName, long sequence, JToken payload)
        {
            return new JObject
            {
                ["protocol"] = Version,
                ["event"] = eventName,
                ["sequence"] = sequence,
                ["payload"] = payload ?? new JObject()
            };
        }

        private static bool RequiresSession(string method)
        {
            return method.StartsWith("bots.editor.", StringComparison.Ordinal)
                || string.Equals(method, "sessions.activate", StringComparison.Ordinal)
                || string.Equals(method, "plugins.run", StringComparison.Ordinal)
                || string.Equals(method, "sessions.close", StringComparison.Ordinal)
                || string.Equals(method, "bots.start", StringComparison.Ordinal)
                || string.Equals(method, "bots.stop", StringComparison.Ordinal)
                || string.Equals(method, "location.refresh", StringComparison.Ordinal)
                || string.Equals(method, "location.pads", StringComparison.Ordinal)
                || string.Equals(method, "location.move", StringComparison.Ordinal)
                || string.Equals(method, "options.toggle", StringComparison.Ordinal);
        }

        private static bool TryReadFinite(JObject value, string name, out double number)
        {
            number = 0d;
            JToken token = value[name];
            if (token == null || (token.Type != JTokenType.Float && token.Type != JTokenType.Integer))
                return false;
            number = token.Value<double>();
            return !double.IsNaN(number) && !double.IsInfinity(number);
        }
    }
}
