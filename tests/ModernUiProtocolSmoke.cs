using Grimoire.UI.Modern;
using Grimoire.Utils;
using Newtonsoft.Json.Linq;
using System;
using System.Drawing;

internal static class ModernUiProtocolSmoke
{
    private static int Main()
    {
        try
        {
            TestFeatureFlag();
            TestRufflePreferences();
            TestRequestValidation();
            TestViewportMapping();
            TestTooltips();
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
