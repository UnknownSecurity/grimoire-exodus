extern alias client;
using Grimoire.UI.Modern;
using Microsoft.Web.WebView2.WinForms;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static partial class ModernRuffleUiResponsivenessSmoke
{
    private const BindingFlags HiddenInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    private static object BackgroundPolicy(client::Grimoire.Clients.RuffleFlashBridge bridge)
    {
        return bridge.GetType().GetProperty("BackgroundPolicy", HiddenInstance).GetValue(bridge, null);
    }

    private static void Foreground(client::Grimoire.Clients.RuffleFlashBridge bridge, bool foreground)
    {
        object policy = BackgroundPolicy(bridge);
        policy.GetType().GetProperty("IsForeground", HiddenInstance).SetValue(policy, foreground, null);
    }

    private static void AssertBackgroundClients(ModernShellHost shell, WebView2 browser)
    {
        byte[] swf = File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ruffle-background-fixture.swf"));
        using (var firstBridge = new client::Grimoire.Clients.RuffleFlashBridge(new NativeFrameHost(shell), "background-fixture-a", 0))
        using (var secondBridge = new client::Grimoire.Clients.RuffleFlashBridge(new NativeFrameHost(shell), "background-fixture-b", 1))
        using (var first = new client::Grimoire.Clients.ClientSession("Synthetic foreground", firstBridge))
        using (var second = new client::Grimoire.Clients.ClientSession("Synthetic background", secondBridge))
        using (var firstEcho = new BackgroundEcho())
        using (var secondEcho = new BackgroundEcho())
        {
            first.MarkInitializing(); second.MarkInitializing();
            firstBridge.LoadMovie(swf); secondBridge.LoadMovie(swf);
            PumpUntil(() => first.IsReady && second.IsReady, 45000, "Two real shared-host Ruffle clients did not become ready.");
            MapEcho(firstBridge, firstEcho.Port); MapEcho(secondBridge, secondEcho.Port);
            firstBridge.Call<object>("FixtureConnect"); secondBridge.Call<object>("FixtureConnect");
            PumpUntil(() => State(firstBridge).Value<int>("received") > 1 && State(secondBridge).Value<int>("received") > 1,
                10000, "Real Ruffle socket-proxy echoes did not start.");
            Foreground(firstBridge, true); Foreground(secondBridge, false);
            SetFrameDisplay(browser, firstBridge, secondBridge);
            JObject firstBefore = State(firstBridge), secondBefore = State(secondBridge);
            PumpFor(1300);
            AssertAdvances(firstBefore, State(firstBridge), "foreground");
            AssertAdvances(secondBefore, State(secondBridge), "inactive production CSS");

            // Three native queues compete on the same UI surface: the two real
            // Ruffle callback lanes and a UI heartbeat. A slow handler cannot be
            // preempted, so each synthetic handler stays below either turn budget.
            int a = 0, b = 0, heartbeat = 0;
            bool orderError = false, aOverlap = false, bOverlap = false;
            firstBridge.FlashCall += (control, name, args) => {
                if (name != "debug") return;
                if (Convert.ToInt32(args[0]) != a++) orderError = true;
                if (b > 0 && b < 128) aOverlap = true;
                SpinOneMillisecond();
            };
            secondBridge.FlashCall += (control, name, args) => {
                if (name != "debug") return;
                if (Convert.ToInt32(args[0]) != b++) orderError = true;
                if (a > 0 && a < 128) bOverlap = true;
                SpinOneMillisecond();
            };
            first.Performance.Begin(); second.Performance.Begin();
            using (var timer = new System.Windows.Forms.Timer { Interval = 10 })
            {
                timer.Tick += (sender, args) => heartbeat++;
                timer.Start();
                // Queue both browser executions before pumping either result.
                Task<string> burstA = Frame(firstBridge).ExecuteScriptAsync(BurstScript(128));
                Task<string> burstB = Frame(secondBridge).ExecuteScriptAsync(BurstScript(128));
                WaitForTask(Task.WhenAll(burstA, burstB), 10000, "Two-client callback bursts");
                PumpUntil(() => a == 128 && b == 128, 10000, "A Ruffle callback lane starved.");
            }
            if (orderError || !aOverlap || !bOverlap || heartbeat < 3)
                throw new InvalidOperationException("Two-client callback fairness, FIFO or UI heartbeat failed.");
            if (first.Performance.Snapshot()["metrics"]["ForegroundCallbackTurns"].Value<long>("sum") == 0
                || second.Performance.Snapshot()["metrics"]["BackgroundCallbackTurns"].Value<long>("sum") < 16)
                throw new InvalidOperationException("The two clients did not use their foreground/background turn budgets.");

            // Switch the visible client, then hide the stack as Home does. Keep
            // both movies and sockets alive; no browser suspension or pause API.
            Foreground(firstBridge, false); Foreground(secondBridge, true);
            SetFrameDisplay(browser, secondBridge, firstBridge);
            firstBefore = State(firstBridge); secondBefore = State(secondBridge);
            PumpFor(1100);
            AssertAdvances(firstBefore, State(firstBridge), "switched background");
            AssertAdvances(secondBefore, State(secondBridge), "returned foreground");
            ExecuteScript(browser, "document.getElementById('background-stack').classList.remove('visible');document.getElementById('background-stack').inert=true;", 7000);
            try
            {
                firstBefore = State(firstBridge); secondBefore = State(secondBridge);
                PumpFor(1100);
                AssertAdvances(firstBefore, State(firstBridge), "Home background A");
                AssertAdvances(secondBefore, State(secondBridge), "Home background B");
            }
            finally { ExecuteScript(browser, "document.getElementById('background-stack').classList.add('visible');document.getElementById('background-stack').inert=false;", 7000); }
            // ClientSessionManager.Remove selects the survivor before disposing
            // the active client. Match that production transition in this harness.
            Foreground(firstBridge, true); Foreground(secondBridge, false);
            SetFrameDisplay(browser, firstBridge, secondBridge);
            second.Dispose();
            firstBefore = State(firstBridge); PumpFor(600);
            AssertAdvances(firstBefore, State(firstBridge), "remaining client after peer disposal");
            first.Performance.End();
        }
        Console.WriteLine("PASS: two real shared-host Ruffle clients retain hidden timers, ordered socket echoes, fair FIFO callbacks, UI ticks, tab return and independent disposal.");
    }

    private static void SpinOneMillisecond()
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 1) Thread.SpinWait(50);
    }

    private static client::Grimoire.Clients.IRuffleFrame Frame(client::Grimoire.Clients.RuffleFlashBridge bridge)
        => (client::Grimoire.Clients.IRuffleFrame)bridge.GetType().GetField("sharedFrame", HiddenInstance).GetValue(bridge);

    private static string BurstScript(int count) => "window.grimoireInvoke(" + JsonConvert.SerializeObject(
        new JObject { ["name"] = "FixtureBurst", ["args"] = new JArray(count) }.ToString(Formatting.None)) + ");";

    private static JObject State(client::Grimoire.Clients.RuffleFlashBridge bridge)
        => JObject.Parse(bridge.Call<string>("FixtureState"));

    private static void AssertAdvances(JObject before, JObject after, string stage)
    {
        if (after.Value<int>("frames") <= before.Value<int>("frames") || after.Value<int>("ticks") <= before.Value<int>("ticks")
            || after.Value<int>("received") <= before.Value<int>("received") || after.Value<int>("failures") != 0
            || !after.Value<bool>("connected"))
            throw new InvalidOperationException("Hidden-client continuity failed at " + stage + ": frames="
                + (after.Value<int>("frames")-before.Value<int>("frames")) + ", ticks="
                + (after.Value<int>("ticks")-before.Value<int>("ticks")) + ", echoes="
                + (after.Value<int>("received")-before.Value<int>("received")) + ", failures=" + after.Value<int>("failures") + ".");
    }

    private static void SetFrameDisplay(WebView2 browser, client::Grimoire.Clients.RuffleFlashBridge visible,
        client::Grimoire.Clients.RuffleFlashBridge hidden)
    {
        string visibleName = (string)visible.GetType().GetField("frameName", HiddenInstance).GetValue(visible);
        string hiddenName = (string)hidden.GetType().GetField("frameName", HiddenInstance).GetValue(hidden);
        string source = File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ruffle-background-fixture.css"));
        string css = "";
        foreach (Match match in Regex.Matches(source, @"\.ruffle-frame-stack[^{}]*\{[^{}]*\}")) css += match.Value;
        if (css.Length == 0) throw new InvalidOperationException("The production shared-frame CSS was not found.");
        ExecuteScript(browser, "if(!document.getElementById('background-style')){let style=document.createElement('style');style.id='background-style';style.textContent="
            + JsonConvert.SerializeObject(css) + ";document.head.appendChild(style);}"
            + "for(const f of document.querySelectorAll('iframe')){if(f.name===" + JsonConvert.SerializeObject(visibleName)
            + "||f.name===" + JsonConvert.SerializeObject(hiddenName)
            + "){f.classList.toggle('active',f.name===" + JsonConvert.SerializeObject(visibleName) + ");f.inert=!f.classList.contains('active');}}", 7000);
    }

    private static void MapEcho(client::Grimoire.Clients.RuffleFlashBridge bridge, int port)
    {
        // Synthetic fixture only: inject a loopback endpoint into this owned
        // adapter's private map. Production server-origin validation is intact.
        object map = bridge.GetType().GetField("serverMap", HiddenInstance).GetValue(bridge);
        var entries = (IDictionary)map.GetType().GetField("endpoints", HiddenInstance).GetValue(map);
        Type endpoint = map.GetType().Assembly.GetType("Grimoire.Clients.RuffleServerEndpoint", true);
        entries.Add(0, Activator.CreateInstance(endpoint, new object[] { "127.0.0.1", port }));
    }

    private static void PumpUntil(Func<bool> done, int timeout, string failure)
    {
        var watch = Stopwatch.StartNew();
        while (!done() && watch.ElapsedMilliseconds < timeout) { Application.DoEvents(); Thread.Sleep(1); }
        if (!done()) throw new InvalidOperationException(failure);
    }

    private static void PumpFor(int milliseconds)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < milliseconds) { Application.DoEvents(); Thread.Sleep(1); }
    }

    private sealed class BackgroundEcho : IDisposable
    {
        private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        private readonly Task worker;
        private readonly object sync = new object();
        private bool disposed;
        private TcpClient peer;
        internal int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
        internal BackgroundEcho()
        {
            listener.Start();
            worker = Run();
        }
        private async Task Run()
        {
            try
            {
                using (TcpClient accepted = await listener.AcceptTcpClientAsync().ConfigureAwait(false))
                {
                    lock (sync) { if (disposed) return; peer = accepted; }
                    using (NetworkStream stream = accepted.GetStream())
                    {
                        byte[] bytes = new byte[4096];
                        int count;
                        while ((count = await stream.ReadAsync(bytes, 0, bytes.Length).ConfigureAwait(false)) > 0)
                            await stream.WriteAsync(bytes, 0, count).ConfigureAwait(false);
                    }
                }
            }
            catch (IOException) { }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }
        public void Dispose() { lock (sync) { disposed = true; listener.Stop(); peer?.Close(); } }
    }
}
