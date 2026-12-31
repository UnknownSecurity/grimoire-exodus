using Grimoire.UI.Modern;
using Grimoire.Utils;
using Newtonsoft.Json.Linq;
using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows.Forms;

internal static class ModernUiProtocolSmoke
{
    [STAThread]
    private static int Main()
    {
        try
        {
            TestFeatureFlag();
            TestRufflePreferences();
            TestRequestValidation();
            TestBotEditorCompatibility();
            TestViewportMapping();
            TestFooterOverlay();
            TestClientLoadingClip();
            TestTooltips();
            TestNotifications();
            TestViewportUpdateGate();
            TestEnvelopes();
            Console.WriteLine("PASS: modern UI feature flags, protocol allowlist, envelopes, and viewport bounds are validated.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static void TestRufflePreferences()
    {
        var validate = typeof(AppPreferenceSnapshot).Assembly.GetType("Grimoire.UI.Root").GetMethod(
            "ValidateModernPreferences", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        var preferences = new AppPreferenceSnapshot { ActiveClientFramesPerSecond = 60, InactiveClientFramesPerSecond = 15,
            RuffleRenderer = Grimoire.Clients.RuffleRendererPreference.Canvas, RuffleQuality = Grimoire.Clients.RuffleQualityPreference.High };
        validate.Invoke(null, new object[] { preferences });
        preferences.RuffleQuality = (Grimoire.Clients.RuffleQualityPreference)999;
        try { validate.Invoke(null, new object[] { preferences }); }
        catch (System.Reflection.TargetInvocationException exception)
        {
            if (exception.InnerException is ArgumentException) return;
            throw;
        }
        throw new InvalidOperationException("Modern settings accepted an unsupported Ruffle quality.");
    }

    private static void TestBotEditorCompatibility()
    {
        var settings = Grimoire.Botting.BotJson.CreateSettings(Newtonsoft.Json.DefaultValueHandling.Include);
        var original = new Grimoire.Botting.Configuration
        {
            Author = "Synthetic author", Description = "Synthetic description", EnablePickup = true,
            Commands = new System.Collections.Generic.List<Grimoire.Botting.IBotCommand>
            {
                new Grimoire.Botting.Commands.Misc.CmdDelay { Delay = 1000 },
                new Grimoire.Botting.Commands.Misc.CmdLabel { Name = "Begin" }
            }
        };
        JObject document = JObject.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(original, settings));
        var apply = typeof(Grimoire.Botting.Configuration).Assembly.GetType("Grimoire.UI.Root").GetMethod(
            "ApplyModernBotEdit", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        Action<JObject> edit = parameters => apply.Invoke(null, new object[] { document, parameters });
        edit(BotEdit("operation", "move", "index", 0, "target", 1));
        edit(BotEdit("operation", "duplicate", "index", 1));
        edit(BotEdit("operation", "insert", "index", 3, "type", "Grimoire.Botting.Commands.Misc.CmdLabel, Grimoire"));
        edit(BotEdit("operation", "field", "key", "Drops", "value", new JArray("Synthetic drop")));
        edit(BotEdit("operation", "field", "key", "BotDelay", "value", 250));
        var restored = Newtonsoft.Json.JsonConvert.DeserializeObject<Grimoire.Botting.Configuration>(document.ToString(), settings);
        AssertEqual(4, restored.Commands.Count, "V2 command count");
        AssertEqual(typeof(Grimoire.Botting.Commands.Misc.CmdLabel), restored.Commands[0].GetType(), "V2 preserves legacy command type");
        AssertEqual(1000, ((Grimoire.Botting.Commands.Misc.CmdDelay)restored.Commands[1]).Delay, "V2 preserves command values");
        AssertEqual(1000, ((Grimoire.Botting.Commands.Misc.CmdDelay)restored.Commands[2]).Delay, "V2 duplicates without losing values");
        AssertEqual(string.Empty, ((Grimoire.Botting.Commands.Misc.CmdLabel)restored.Commands[3]).Name, "V2 new label has a safe string default");
        AssertEqual("Synthetic author", restored.Author, "V2 preserves unrelated metadata");
        AssertEqual(true, restored.EnablePickup, "V2 preserves unrelated settings");
        AssertEqual("Synthetic drop", restored.Drops[0], "V2 list metadata round trip");
        AssertEqual(250, restored.BotDelay, "V2 setting edit");
        edit(BotEdit("operation", "remove", "index", 3));
        foreach (JObject invalid in new[] {
            BotEdit("operation", "move", "index", 0, "target", 99),
            BotEdit("operation", "field", "key", "$type", "value", "System.Object"),
            BotEdit("operation", "field", "key", "Commands", "value", new JArray()),
            BotEdit("operation", "insert", "index", 0, "type", "System.Diagnostics.Process, System"),
            BotEdit("operation", "replace", "index", 0, "value", BotEdit("$type", "System.Object"))
        })
        {
            string before = document.ToString(); bool rejected = false;
            try { edit(invalid); }
            catch (System.Reflection.TargetInvocationException exception) { rejected = exception.InnerException != null && exception.InnerException.GetType().Name == "ModernUiActionException"; }
            AssertEqual(true, rejected, "V2 invalid edit rejected");
            AssertEqual(before, document.ToString(), "V2 rejected edit does not mutate document");
        }
        foreach (string method in new[] { "bots.editor.state", "bots.editor.catalog", "bots.editor.apply", "bots.editor.load", "bots.editor.save" })
        {
            ModernUiRequest request; JObject error;
            var envelope = BotEdit("protocol", "1.0", "id", "editor", "method", method, "params", BotEdit("sessionId", Guid.NewGuid().ToString("D")));
            AssertEqual(true, ModernUiProtocol.TryParseRequest(envelope.ToString(), out request, out error), "V2 method allowlist");
            envelope["params"] = new JObject();
            AssertEqual(false, ModernUiProtocol.TryParseRequest(envelope.ToString(), out request, out error), "V2 requires session");
        }
    }

    private static JObject BotEdit(params object[] pairs)
    {
        var value = new JObject();
        for (int index = 0; index < pairs.Length; index += 2)
            value[(string)pairs[index]] = pairs[index + 1] as JToken ?? JToken.FromObject(pairs[index + 1]);
        return value;
    }

    private static void TestFeatureFlag()
    {
        AssertEqual(false, ModernShellFeature.IsEnabled(new string[0], null), "modern shell default");
        AssertEqual(true, ModernShellFeature.IsEnabled(new[] { "Grimoire.exe", "--modern-ui" }, null), "command flag");
        AssertEqual(true, ModernShellFeature.IsEnabled(new string[0], "yes"), "environment flag");
        AssertEqual(
            true,
            ModernShellFeature.IsEnabled(new string[0], null, UserInterfaceMode.Modern),
            "persisted modern preference");
        AssertEqual(
            false,
            ModernShellFeature.IsEnabled(new[] { "Grimoire.exe", "--legacy-ui" }, "1", UserInterfaceMode.Modern),
            "legacy recovery override over persisted preference");
        AssertEqual(
            false,
            ModernShellFeature.IsEnabled(new[] { "Grimoire.exe", "--modern-ui", "--legacy-ui" }, "1"),
            "legacy recovery override");
    }

    private static void TestRequestValidation()
    {
        foreach (string method in new[] { "plugins.manager.state", "plugins.manager.browse", "plugins.manager.load", "plugins.manager.unload", "ui.footerOverlay", "footer.action" })
        {
            var manager = new JObject();
            manager["protocol"] = "1.0"; manager["id"] = "plugin-manager"; manager["method"] = method;
            manager["params"] = new JObject(new JProperty("pluginId", "official-mcp"));
            ModernUiRequest managerRequest; JObject managerError;
            AssertEqual(true, ModernUiProtocol.TryParseRequest(manager.ToString(), out managerRequest, out managerError), "plugin manager allowlist");
        }
        Guid id = Guid.NewGuid();
        JObject parameters = new JObject();
        parameters["sessionId"] = id.ToString("D");
        JObject envelope = new JObject();
        envelope["protocol"] = ModernUiProtocol.Version;
        envelope["id"] = "request-1";
        envelope["method"] = "sessions.activate";
        envelope["params"] = parameters;
        string valid = envelope.ToString();
        ModernUiRequest request;
        JObject error;
        AssertEqual(true, ModernUiProtocol.TryParseRequest(valid, out request, out error), "valid request");
        AssertEqual("sessions.activate", request.Method, "parsed method");
        AssertEqual(null, error, "valid request error");

        AssertRejected(valid.Replace("1.0", "2.0"), "UNSUPPORTED_PROTOCOL");
        AssertRejected(valid.Replace("sessions.activate", "runtime.invokeAnything"), "UNKNOWN_METHOD");
        AssertRejected(valid.Replace(id.ToString("D"), "not-a-guid"), "INVALID_SESSION");
        AssertRejected(new string('x', ModernUiProtocol.MaximumMessageCharacters + 1), "REQUEST_TOO_LARGE");

        foreach (string method in new[] { "settings.onboarding.load", "settings.onboarding.complete", "settings.onboarding.reset", "settings.onboarding.restart" })
        {
            JObject onboarding = JObject.Parse(valid);
            onboarding["method"] = method;
            onboarding["params"] = new JObject();
            AssertEqual(true, ModernUiProtocol.TryParseRequest(onboarding.ToString(), out request, out error), method);
        }

        JObject repository = JObject.Parse(valid);
        repository["params"] = new JObject();
        foreach (string method in new[] { "repository.auth.state", "repository.auth.login", "repository.auth.register", "repository.auth.logout", "repository.auth.forget",
            "repository.catalog", "repository.mine", "repository.file.choose", "repository.submission.create", "repository.submission.edit",
            "repository.submission.submit", "repository.submission.withdraw", "repository.submission.delete", "repository.submission.preview", "repository.review.queue",
            "repository.review.decide", "repository.bot.download", "repository.submission.validate", "repository.submission.publish",
            "repository.bot.upvote", "repository.bot.unvote", "repository.contributor.profile",
            "repository.bot.report", "repository.report.queue", "repository.report.resolve" })
        {
            repository["method"] = method;
            AssertEqual(true, ModernUiProtocol.TryParseRequest(repository.ToString(), out request, out error), "repository action allowlist");
        }
        repository["method"] = "repository.auth.arbitrary";
        AssertRejected(repository.ToString(), "UNKNOWN_METHOD");

        envelope["method"] = "options.toggle";
        parameters["option"] = "lag-killer";
        AssertEqual(
            true,
            ModernUiProtocol.TryParseRequest(envelope.ToString(), out request, out error),
            "client option request");
        AssertEqual("options.toggle", request.Method, "client option method");

        parameters["sessionId"] = "not-a-guid";
        AssertEqual(
            false,
            ModernUiProtocol.TryParseRequest(envelope.ToString(), out request, out error),
            "client option session validation");
        AssertEqual("INVALID_SESSION", error["error"].Value<string>("code"), "client option rejection code");

        foreach (string method in new[]
        {
            "navigation.client",
            "home.getState",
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
            "updates.install",
            "window.beginDrag",
            "window.minimize",
            "window.toggleMaximize",
            "window.close"
        })
        {
            envelope["method"] = method;
            envelope["params"] = new JObject();
            AssertEqual(
                true,
                ModernUiProtocol.TryParseRequest(envelope.ToString(), out request, out error),
                method + " request");
        }

        foreach (string method in new[] { "location.refresh", "location.pads", "location.move" })
        {
            envelope["method"] = method;
            JObject locationParameters = new JObject();
            locationParameters["sessionId"] = id.ToString("D");
            envelope["params"] = locationParameters;
            AssertEqual(
                true,
                ModernUiProtocol.TryParseRequest(envelope.ToString(), out request, out error),
                method + " request");
        }
    }

    private static void TestViewportMapping()
    {
        JObject value = new JObject();
        value["x"] = 100;
        value["y"] = 50;
        value["width"] = 500;
        value["height"] = 300;
        value["viewportWidth"] = 1000;
        value["viewportHeight"] = 500;
        ModernGameViewport viewport;
        AssertEqual(true, ModernUiProtocol.TryParseViewport(value, out viewport), "valid viewport");
        Rectangle mapped = ModernUiProtocol.MapViewport(viewport, new Size(2000, 1000));
        AssertEqual(new Rectangle(200, 100, 1000, 600), mapped, "scaled viewport");

        value["x"] = 900;
        value["width"] = 500;
        AssertEqual(true, ModernUiProtocol.TryParseViewport(value, out viewport), "clamped viewport input");
        mapped = ModernUiProtocol.MapViewport(viewport, new Size(1000, 500));
        AssertEqual(new Rectangle(900, 50, 100, 300), mapped, "clamped viewport bounds");

        value["width"] = 0;
        AssertEqual(false, ModernUiProtocol.TryParseViewport(value, out viewport), "zero-width viewport rejection");
    }

    private static void TestFooterOverlay()
    {
        ModernGameViewport bounds;
        var valid = JObject.Parse("{'visible':true,'x':600,'y':400,'width':276,'height':180,'viewportWidth':960,'viewportHeight':620}");
        AssertEqual(true, ModernUiProtocol.TryParseFooterOverlay(valid, out bounds), "Vue footer overlay bounds");
        foreach (Action<JObject> invalidate in new Action<JObject>[] {
            item => item["visible"] = "true", item => item["width"] = 401,
            item => item["height"] = 481, item => item["x"] = 950, item => item["y"] = 610,
            item => item["viewportWidth"] = 0, item => item["x"] = double.NaN
        })
        {
            var invalid = (JObject)valid.DeepClone(); invalidate(invalid);
            AssertEqual(false, ModernUiProtocol.TryParseFooterOverlay(invalid, out bounds), "invalid footer overlay rejected");
        }
        AssertEqual(true, ModernUiProtocol.TryParseFooterOverlay(JObject.Parse("{'visible':false}"), out bounds), "footer overlay dismissal");
        AssertEqual(null, bounds, "dismissal removes the exclusion");
        var rootType = typeof(Grimoire.UI.Root);
        object root = FormatterServices.GetUninitializedObject(rootType);
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var overlay = rootType.GetField("footerOverlayBounds", hidden);
        var clip = rootType.GetMethod("ApplyFooterClip", hidden);
        using (var host = new Panel { Bounds = new Rectangle(60, 50, 880, 530) })
        {
            Rectangle original = host.Bounds;
            overlay.SetValue(root, new Rectangle(600, 400, 276, 180));
            clip.Invoke(root, new object[] { host });
            AssertEqual(true, host.Region.IsVisible(10, 10), "game remains visible outside Vue menu");
            AssertEqual(false, host.Region.IsVisible(550, 380), "native game yields the Vue menu footprint");
            AssertEqual(original, host.Bounds, "overlay never resizes the native game");
            overlay.SetValue(root, Rectangle.Empty);
            clip.Invoke(root, new object[] { host });
            AssertEqual(null, host.Region, "dismissal fully restores the native game region");
        }
    }

    private static void TestClientLoadingClip()
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var rootType = typeof(Grimoire.UI.Root);
        object root = FormatterServices.GetUninitializedObject(rootType);
        var workspaceType = rootType.GetNestedType("ClientWorkspaceState", BindingFlags.NonPublic);
        var workspace = Activator.CreateInstance(workspaceType, true);
        var sessionType = typeof(Grimoire.Clients.ClientSession);
        var session = FormatterServices.GetUninitializedObject(sessionType);
        var state = sessionType.GetField("state", hidden);
        workspaceType.GetField("Session").SetValue(workspace, session);
        var modern = rootType.GetField("modernShellActive", hidden);
        var clip = rootType.GetMethod("ApplyClientSurfaceClip", hidden);
        using (var host = new Panel { Bounds = new Rectangle(60, 50, 880, 530) })
        {
            workspaceType.GetField("Host").SetValue(workspace, host);
            state.SetValue(session, Grimoire.Clients.ClientSessionState.Initializing);
            modern.SetValue(root, true);
            clip.Invoke(root, new[] { workspace });
            AssertEqual(true, host.Visible, "loading never hides the runtime control");
            AssertEqual(false, host.Region.IsVisible(10, 10), "Vue loading covers native placeholder");
            rootType.GetField("footerOverlayBounds", hidden).SetValue(root, new Rectangle(600, 400, 276, 180));
            clip.Invoke(root, new[] { workspace });
            AssertEqual(false, host.Region.IsVisible(10, 10), "footer menu cannot reveal a loading native control");
            state.SetValue(session, Grimoire.Clients.ClientSessionState.Ready);
            clip.Invoke(root, new[] { workspace });
            AssertEqual(true, host.Region.IsVisible(10, 10), "ready game appears beneath native footer exclusion");
            AssertEqual(false, host.Region.IsVisible(550, 380), "ready game preserves footer exclusion");
            rootType.GetField("footerOverlayBounds", hidden).SetValue(root, Rectangle.Empty);
            state.SetValue(session, Grimoire.Clients.ClientSessionState.Running);
            clip.Invoke(root, new[] { workspace });
            AssertEqual(null, host.Region, "running bot remains ready and fully visible");
            state.SetValue(session, Grimoire.Clients.ClientSessionState.Initializing);
            modern.SetValue(root, false);
            clip.Invoke(root, new[] { workspace });
            AssertEqual(null, host.Region, "Legacy UI retains native loading");
        }
        // Uninitialized instances deliberately own no resources; do not run Form finalization.
        GC.SuppressFinalize(root);
        GC.SuppressFinalize(session);
    }

    private static void TestViewportUpdateGate()
    {
        Rectangle current = new Rectangle(12, 20, 800, 450);
        AssertEqual(
            false,
            ModernUiProtocol.ShouldApplyViewport(current, current),
            "identical viewport update");
        AssertEqual(
            true,
            ModernUiProtocol.ShouldApplyViewport(current, new Rectangle(12, 20, 801, 450)),
            "changed viewport update");
        AssertEqual(
            true,
            ModernUiProtocol.ShouldApplyViewport(Rectangle.Empty, current),
            "initial viewport update");
    }

    private static void TestNotifications()
    {
        var valid = JObject.Parse("{'notices':[{'id':'action-1','title':'Bot started','description':'','error':false,'duration':4000}],'x':580,'y':80,'width':368,'height':300,'viewportWidth':960,'viewportHeight':620}");
        JArray notices; ModernGameViewport bounds;
        AssertEqual(true, ModernUiProtocol.TryParseNotifications(valid, out notices, out bounds), "valid notification overlay");
        foreach (Action<JObject> invalidate in new Action<JObject>[] {
            item => item["notices"][0]["title"] = new string('x',257),
            item => item["notices"][0]["duration"] = 999999,
            item => item["notices"][0]["duration"] = JToken.Parse("99999999999999999999999999999999999"),
            item => ((JArray)item["notices"]).Add(item["notices"][0].DeepClone()),
            item => item["width"] = 800,
            item => item["y"] = 600
        })
        {
            var invalid = (JObject)valid.DeepClone(); invalidate(invalid);
            AssertEqual(false, ModernUiProtocol.TryParseNotifications(invalid, out notices, out bounds), "invalid notification overlay");
        }
    }

    private static void TestTooltips()
    {
        JObject valid = JObject.Parse("{ 'text':'Plugin Studio', 'shortcut':'F5', 'fontSize':12.5, 'x':220, 'y':60, 'width':160, 'height':32, 'viewportWidth':960, 'viewportHeight':620 }");
        ModernTooltipRequest tooltip;
        AssertEqual(true, ModernUiProtocol.TryParseTooltip(valid, out tooltip), "valid tooltip");
        AssertEqual("Plugin Studio", tooltip.Text, "tooltip text");
        AssertEqual(new Rectangle(440, 120, 320, 64), ModernUiProtocol.MapViewport(tooltip.Bounds, new Size(1920, 1240)), "DPI tooltip bounds");
        foreach (Action<JObject> invalidate in new Action<JObject>[] {
            item => item["text"] = new string('x', 257),
            item => item["text"] = "first\nsecond",
            item => item["shortcut"] = new string('x', 49),
            item => item["fontSize"] = 300,
            item => item["width"] = 513,
            item => item["viewportWidth"] = 0,
            item => item["x"] = 900,
            item => item["height"] = -1
        })
        {
            var invalid = (JObject)valid.DeepClone(); invalidate(invalid);
            AssertEqual(false, ModernUiProtocol.TryParseTooltip(invalid, out tooltip), "invalid tooltip");
        }
    }

    private static void TestEnvelopes()
    {
        JObject result = new JObject();
        result["ready"] = true;
        JObject success = ModernUiProtocol.CreateSuccess("42", result);
        AssertEqual("1.0", success.Value<string>("protocol"), "success protocol");
        AssertEqual(true, success.Value<bool>("ok"), "success flag");

        JObject failure = ModernUiProtocol.CreateError("42", "FAILED", "Failed safely.");
        AssertEqual(false, failure.Value<bool>("ok"), "failure flag");
        AssertEqual("FAILED", failure["error"].Value<string>("code"), "failure code");

        JObject eventValue = ModernUiProtocol.CreateEvent("app.stateChanged", 7, new JObject());
        AssertEqual(7L, eventValue.Value<long>("sequence"), "event sequence");
    }

    private static void AssertRejected(string json, string expectedCode)
    {
        ModernUiRequest ignored;
        JObject error;
        if (ModernUiProtocol.TryParseRequest(json, out ignored, out error))
            throw new InvalidOperationException("The invalid modern UI request was accepted.");
        AssertEqual(expectedCode, error["error"].Value<string>("code"), "request rejection code");
    }

    private static void AssertEqual<T>(T expected, T actual, string scenario)
    {
        if (!object.Equals(expected, actual))
        {
            throw new InvalidOperationException(
                "Unexpected value for " + scenario + ". Expected: " + expected + "; actual: " + actual + ".");
        }
    }
}
