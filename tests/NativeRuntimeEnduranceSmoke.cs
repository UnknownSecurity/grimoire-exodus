using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Grimoire.Clients;
using Grimoire.Utils;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class NativeRuntimeEnduranceSmoke
{
    private static void Pump(int milliseconds)
    {
        var time = Stopwatch.StartNew();
        while (time.ElapsedMilliseconds < milliseconds) { Application.DoEvents(); Thread.Sleep(2); }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        var sessions = new List<ClientSession>();
        var engines = new List<NativeRuffleFlashBridge>();
        var elapsed = Stopwatch.StartNew();
        string resultPath = args[1];
        var report = new JObject { ["completed"] = false, ["passed"] = false };
        Form host = null;
        string failure = null;
        int replacements = 0;
        string stage = "initialization";
        int observedClient = -1;
        try
        {
            int seconds = int.Parse(args[2]), count = int.Parse(args[3]);
            if (seconds < 10 || seconds > 86400 || count < 1 || count > 6) throw new ArgumentException();
            string data = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "RuntimeTestData");
            Directory.CreateDirectory(data);
            typeof(AppPaths).GetField("<DataDirectory>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, data);
            byte[] movie = File.ReadAllBytes(args[0]);
            using (var hash = SHA256.Create()) report["fixtureSha256"] = BitConverter.ToString(hash.ComputeHash(movie)).Replace("-", "");
            using (var hash = SHA256.Create()) report["nativeSha256"] = BitConverter.ToString(hash.ComputeHash(File.ReadAllBytes(Path.Combine(AppPaths.ApplicationDirectory, "RuffleNative", "exodus_ruffle.dll")))).Replace("-", "");
            report["sessions"] = count;
            report["requestedSeconds"] = seconds;
            report["startedUtc"] = DateTime.UtcNow.ToString("O");
            report["scope"] = "Silent synthetic animated scenes; High quality; no game account or chat; no automatic memory cleanup";
            Application.EnableVisualStyles();
            {
                host = new Form { Width = 960, Height = 620, Text = "Exodus native endurance test", StartPosition = FormStartPosition.Manual, Left = 35, Top = 35 };
                var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = count == 1 ? 1 : 3, RowCount = count <= 3 ? 1 : 2 };
                for (int i = 0; i < grid.ColumnCount; i++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / grid.ColumnCount));
                for (int i = 0; i < grid.RowCount; i++) grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / grid.RowCount));
                host.Controls.Add(grid); host.Show();
                for (int i = 0; i < count; i++)
                {
                    var bridge = new NativeRuffleFlashBridge(RuffleQualityPreference.High);
                    var session = new ClientSession("Synthetic endurance", bridge);
                    sessions.Add(session); engines.Add(bridge);
                    grid.Controls.Add(bridge.HostControl, i % grid.ColumnCount, i / grid.ColumnCount);
                    session.MarkInitializing(); bridge.LoadMovie(movie);
                }
                var ready = Stopwatch.StartNew();
                while (sessions.Any(s => !s.IsReady) && ready.Elapsed.TotalSeconds < 90) Pump(10);
                if (sessions.Any(s => !s.IsReady)) throw new InvalidOperationException("A native session failed to initialize.");
                if (args.Length > 4 && args[4] == "Themes")
                {
                    host.Text = "Exodus native theme preview";
                    for (int i = 0; i < count; i++) engines[i].ApplyTheme(i == 0);
                }
                var expected = new int[count];
                var frames = Enumerable.Repeat(-1, count).ToArray();
                var advanced = new double[count];
                double peakPrivate = 0, peakWorking = 0, firstPrivate = 0, lastPrivate = 0, maxBridgeMs = 0;
                long nextReplacement = 0, nextSample = 0;
                double lastObservation = 0, maximumObservationGap = 0;
                int samples = 0;
                elapsed.Restart();
                while (elapsed.Elapsed.TotalSeconds < seconds)
                {
                    double now = elapsed.Elapsed.TotalSeconds;
                    maximumObservationGap = Math.Max(maximumObservationGap, now - lastObservation);
                    if (maximumObservationGap > 10) throw new InvalidOperationException("Endurance observation was interrupted for more than ten seconds.");
                    lastObservation = now;
                    if (host.IsDisposed) throw new InvalidOperationException("The endurance window was closed before completion.");
                    if (elapsed.ElapsedMilliseconds >= nextReplacement)
                    {
                        int index = replacements % count;
                        stage = "scene replacement"; observedClient = index;
                        expected[index] = (replacements / count) % 2 == 0 ? 250 : 10;
                        engines[index].Call<object>("FixtureDensity", expected[index]);
                        replacements++; nextReplacement = elapsed.ElapsedMilliseconds + 500;
                    }
                    for (int i = 0; i < count; i++)
                    {
                        stage = "frame probe"; observedClient = i;
                        if (sessions[i].State == ClientSessionState.Faulted) throw new InvalidOperationException("A native session faulted.");
                        var call = Stopwatch.StartNew();
                        JObject state = JObject.Parse(engines[i].Call<string>("FixtureStats"));
                        maxBridgeMs = Math.Max(maxBridgeMs, call.Elapsed.TotalMilliseconds);
                        if (state.Value<int>("actors") != expected[i]) throw new InvalidOperationException("A scene was corrupted or a bridge mutation expired.");
                        int frame = state.Value<int>("frames");
                        if (frame > frames[i]) advanced[i] = elapsed.Elapsed.TotalSeconds;
                        if (frame < frames[i] || elapsed.Elapsed.TotalSeconds - advanced[i] > 10) throw new InvalidOperationException("A native animation froze or its frame counter reset.");
                        frames[i] = frame;
                    }
                    if (elapsed.ElapsedMilliseconds >= nextSample)
                    {
                        stage = "process sample"; observedClient = -1;
                        using (var process = Process.GetCurrentProcess())
                        {
                            lastPrivate = process.PrivateMemorySize64 / 1048576.0;
                            if (samples == 0) firstPrivate = lastPrivate;
                            peakPrivate = Math.Max(peakPrivate, lastPrivate);
                            peakWorking = Math.Max(peakWorking, process.WorkingSet64 / 1048576.0);
                            var sample = new JObject { ["elapsedSeconds"] = elapsed.Elapsed.TotalSeconds, ["privateMiB"] = lastPrivate,
                                ["workingMiB"] = process.WorkingSet64 / 1048576.0, ["cpuMs"] = process.TotalProcessorTime.TotalMilliseconds,
                                ["frames"] = new JArray(frames), ["replacements"] = replacements, ["maxBridgeMs"] = maxBridgeMs,
                                ["maximumObservationGapSeconds"] = maximumObservationGap };
                            // At most 8,641 bounded count-only rows for the maximum run.
                            File.AppendAllText(resultPath + ".jsonl", sample.ToString(Formatting.None) + Environment.NewLine);
                        }
                        samples++; nextSample = elapsed.ElapsedMilliseconds + 10000;
                    }
                    Pump(100);
                }
                report["measuredSeconds"] = elapsed.Elapsed.TotalSeconds;
                report["sceneReplacements"] = replacements;
                report["peakPrivateMiB"] = peakPrivate;
                report["peakWorkingMiB"] = peakWorking;
                report["netPrivateGrowthMiB"] = lastPrivate - firstPrivate;
                report["maxBridgeMs"] = maxBridgeMs;
                report["maximumObservationGapSeconds"] = maximumObservationGap;
                report["coverageComplete"] = maximumObservationGap <= 10;
                report["completed"] = true;
                host.Hide();
            }
        }
        catch (Exception exception)
        {
            failure = exception is InvalidOperationException ? exception.Message : "An endurance probe failed.";
            // Preserve diagnostic categories without exception text, paths, or game data.
            report["failureType"] = exception.GetType().FullName;
            report["failureHResult"] = exception.HResult;
            report["failureStage"] = stage;
            report["failureClientIndex"] = observedClient;
            report["measuredSeconds"] = elapsed.Elapsed.TotalSeconds;
            report["sceneReplacements"] = replacements;
        }
        finally
        {
            foreach (var session in sessions) session.Dispose();
            Task[] shutdowns = engines.Select(e => e.ShutdownCompletion).ToArray();
            var closing = Stopwatch.StartNew();
            while (shutdowns.Any(t => !t.IsCompleted) && closing.Elapsed.TotalSeconds < 60) Pump(10);
            if (shutdowns.Any(t => !t.IsCompleted || t.IsFaulted)) failure = "A native worker did not shut down cleanly.";
            host?.Dispose();
            report["passed"] = failure == null && report.Value<bool>("completed");
            report["failure"] = failure;
            report["finishedUtc"] = DateTime.UtcNow.ToString("O");
            File.WriteAllText(resultPath, report.ToString(Formatting.Indented));
        }
        Console.WriteLine(report.Value<bool>("passed") ? "PASS: native endurance, independent animation, scene replacement and joined shutdown." : "FAIL: native endurance did not complete successfully.");
        return report.Value<bool>("passed") ? 0 : 1;
    }
}
