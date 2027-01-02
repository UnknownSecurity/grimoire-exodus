using Grimoire.Botting;
using Grimoire.Clients;
using Grimoire.Utils;
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;

namespace Grimoire.Utils
{
    // Compile production preference/config sources against repository-owned storage.
    public static class AppPaths
    {
        public static string DataDirectory { get; } = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "preferences-smoke-" + Guid.NewGuid().ToString("N"));
        public static string ConfigFile => Path.Combine(DataDirectory, "config.cfg");
        public static string ExternalBotsDirectory => Path.Combine(DataDirectory, "UnusedBots");
    }
}

internal static class AppPreferencesSmoke
{
    private static int Main()
    {
        Config original = Config.Instance;
        string directory = AppPaths.DataDirectory;
        try
        {
            Directory.CreateDirectory(directory);
            Config.Instance = new Config
            {
                file = Path.Combine(directory, "config.cfg"),
                Contents = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            };

            AppPreferenceSnapshot defaults = AppPreferences.Load();
            AssertEqual(true, AppPreferences.IsOnboardingRequired, "First open must require onboarding.");
            AssertEqual(UserInterfaceMode.Modern, AppPreferences.LoadForOnboarding().InterfaceMode, "New setups must recommend Modern UI.");
            AssertEqual(UserInterfaceMode.Legacy, defaults.InterfaceMode, "The legacy interface must remain the compatibility default.");
            AssertEqual(FlashRenderingProfile.Automatic, defaults.RenderingProfile, "Rendering must remain Automatic by default.");
            AssertEqual(FlashRenderQuality.Automatic, defaults.RenderQuality, "Render quality must remain Automatic by default.");
            AssertEqual(RuffleRendererPreference.Automatic, defaults.RuffleRenderer, "Ruffle renderer must default to Automatic.");
            AssertEqual(RuffleQualityPreference.Automatic, defaults.RuffleQuality, "Ruffle quality must default to Automatic.");
            AssertEqual("{}", new RuffleDiagnosticOptions().LoadOptionsJson(), "Automatic must not override runtime load options.");
            AssertEqual(false, defaults.UseActiveClientFrameRate, "Active-client FPS must remain opt-in.");
            AssertEqual(60, defaults.ActiveClientFramesPerSecond, "The active-client FPS default changed.");
            AssertEqual(false, defaults.ThrottleInactiveClients, "Inactive-client throttling must remain opt-in.");
            AssertEqual(15, defaults.InactiveClientFramesPerSecond, "The inactive-client FPS default changed.");
            AssertEqual(false, defaults.UsePrereleaseUpdates, "Prerelease updates must remain opt-in.");
            AssertEqual(false, defaults.EnableMultiClient, "Multi-client mode must remain opt-in.");
            AssertEqual(GameEngineKind.FlashActiveX, defaults.GameEngine, "Flash.ocx must remain the default game engine.");

            AppPreferences.Save(new AppPreferenceSnapshot
            {
                InterfaceMode = UserInterfaceMode.Modern,
                ConfirmOnClose = true,
                MinimizeToTray = true,
                EnableMultiClient = true,
                AllowUnlimitedClients = true,
                RenderingProfile = FlashRenderingProfile.Gpu,
                RenderQuality = FlashRenderQuality.Low,
                RuffleRenderer = RuffleRendererPreference.WebGpu,
                RuffleQuality = RuffleQualityPreference.Best,
                UseActiveClientFrameRate = true,
                ActiveClientFramesPerSecond = 144,
                ThrottleInactiveClients = true,
                InactiveClientFramesPerSecond = 12,
                UsePrereleaseUpdates = true,
                GameEngine = GameEngineKind.Ruffle
            });
            AssertEqual("Ruffle", Config.Instance.Get("settings.gameEngine"), "The serialized engine preference changed.");
            AppPreferenceSnapshot saved = AppPreferences.Load();
            AssertEqual(true, AppPreferences.IsOnboardingRequired, "Saving ordinary settings must not complete onboarding.");
            AppPreferences.Save(saved, completeOnboarding: true);
            Config.Instance = Config.Load(Config.Instance.file);
            AssertEqual(false, AppPreferences.IsOnboardingRequired, "Completed onboarding must survive a config reload.");
            AppPreferences.ResetOnboarding();
            Config.Instance = Config.Load(Config.Instance.file);
            AssertEqual(true, AppPreferences.IsOnboardingRequired, "Reset onboarding must survive a config reload.");
            AssertEqual(saved.GameEngine, AppPreferences.Load().GameEngine, "Reset onboarding must preserve the selected engine.");
            AssertEqual(saved.RenderingProfile, AppPreferences.Load().RenderingProfile, "Reset onboarding must preserve rendering preferences.");
            saved.InterfaceMode = UserInterfaceMode.Legacy;
            AppPreferences.Save(saved, completeOnboarding: true);
            AssertEqual(UserInterfaceMode.Legacy, AppPreferences.LoadForOnboarding().InterfaceMode, "Redo must retain a saved Legacy selection.");
            saved.InterfaceMode = UserInterfaceMode.Modern;
            AppPreferences.Save(saved);
            AssertEqual(UserInterfaceMode.Modern, saved.InterfaceMode, "The selected interface was not persisted.");
            AssertEqual(FlashRenderingProfile.Gpu, saved.RenderingProfile, "The rendering profile was not persisted.");
            AssertEqual(FlashRenderQuality.Low, saved.RenderQuality, "The render quality was not persisted.");
            AssertEqual(RuffleRendererPreference.WebGpu, saved.RuffleRenderer, "The Ruffle renderer was not persisted.");
            AssertEqual(RuffleQualityPreference.Best, saved.RuffleQuality, "The Ruffle quality was not persisted.");
            RuffleDiagnosticOptions frozen = RuffleDiagnosticOptions.FromPreferences(saved);
            saved.RuffleRenderer = RuffleRendererPreference.Canvas;
            AssertEqual("webgpu", frozen.RequestedRenderer, "A running client's load options must remain immutable.");
            JObject load = JObject.Parse(frozen.LoadOptionsJson());
            AssertEqual("webgpu", load.Value<string>("preferredRenderer"), "The public Ruffle renderer option was not mapped.");
            AssertEqual("best", load.Value<string>("quality"), "The public Ruffle quality option was not mapped.");
            AssertEqual("{}", new RuffleDiagnosticOptions((RuffleRendererPreference)999, (RuffleQualityPreference)999).LoadOptionsJson(), "Invalid native options did not fall back to Automatic.");
            string backend;
            AssertEqual(true, RuffleDiagnosticOptions.TryReadRenderer("{\"protocol\":1,\"renderer\":\"webgl\",\"source\":\"ruffle-0.7.1-startup\",\"private\":\"ignored\"}", out backend), "A valid backend observation was rejected.");
            AssertEqual("webgl", backend, "The actual backend was not retained.");
            AssertEqual(false, RuffleDiagnosticOptions.TryReadRenderer("{\"protocol\":1,\"renderer\":\"private-device-marker\",\"source\":\"ruffle-0.7.1-startup\"}", out backend), "An arbitrary renderer label was accepted.");
            try { AppPreferences.Save(new AppPreferenceSnapshot { RuffleRenderer = (RuffleRendererPreference)999 }); throw new InvalidOperationException("Invalid Ruffle preferences were saved."); }
            catch (ArgumentException) { }
            AssertEqual(true, saved.UseActiveClientFrameRate, "The active-client FPS switch was not persisted.");
            AssertEqual(144, saved.ActiveClientFramesPerSecond, "The active-client FPS was not persisted.");
            AssertEqual(true, saved.ThrottleInactiveClients, "The inactive-client throttle was not persisted.");
            AssertEqual(12, saved.InactiveClientFramesPerSecond, "The inactive-client FPS was not persisted.");
            AssertEqual(true, saved.UsePrereleaseUpdates, "The prerelease update preference was not persisted.");
            AssertEqual(true, saved.EnableMultiClient, "The multi-client preference was not persisted.");
            AssertEqual(true, saved.AllowUnlimitedClients, "The unlimited-client preference was not persisted.");
            AssertEqual(Environment.Is64BitProcess ? GameEngineKind.Ruffle : GameEngineKind.FlashActiveX, saved.GameEngine, "The engine preference did not respect process architecture.");

            Config.Instance.Set("settings.renderingProfile", "unsupported");
            Config.Instance.Set("settings.renderQuality", "unsupported");
            Config.Instance.Set("settings.ruffleRenderer", "999");
            Config.Instance.Set("settings.ruffleQuality", "unsupported");
            Config.Instance.Set("settings.activeClientFramesPerSecond", "999");
            Config.Instance.Set("settings.inactiveClientFramesPerSecond", "0");
            Config.Instance.Set("settings.gameEngine", "unsupported");
            Config.Instance.Set("settings.interfaceMode", "unsupported");
            AppPreferenceSnapshot sanitized = AppPreferences.Load();
            AssertEqual(UserInterfaceMode.Legacy, sanitized.InterfaceMode, "An unknown interface did not fall back to the legacy UI.");
            AssertEqual(FlashRenderingProfile.Automatic, sanitized.RenderingProfile, "An unknown rendering profile did not fall back safely.");
            AssertEqual(FlashRenderQuality.Automatic, sanitized.RenderQuality, "An unknown render quality did not fall back safely.");
            AssertEqual(RuffleRendererPreference.Automatic, sanitized.RuffleRenderer, "An unknown Ruffle renderer did not fall back safely.");
            AssertEqual(RuffleQualityPreference.Automatic, sanitized.RuffleQuality, "An unknown Ruffle quality did not fall back safely.");
            AssertEqual(240, sanitized.ActiveClientFramesPerSecond, "The active-client FPS was not clamped.");
            AssertEqual(1, sanitized.InactiveClientFramesPerSecond, "The inactive-client FPS was not clamped.");
            AssertEqual(GameEngineKind.FlashActiveX, sanitized.GameEngine, "An unknown game engine did not fall back to Flash.ocx.");

            Console.WriteLine("PASS: interface, engine, rendering, FPS, client-limit, and update-channel preferences keep compatibility defaults and persist safely.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
        finally
        {
            Config.Instance = original;
            string boundary = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!Path.GetFullPath(directory).StartsWith(boundary, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("The preference fixture escaped its output boundary.");
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
        }
    }

    private static void AssertEqual<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException(message + " Expected: " + expected + "; actual: " + actual + ".");
    }
}
