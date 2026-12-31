using AxShockwaveFlashObjects;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using System.Xml.Linq;
using Grimoire.Clients;
using Newtonsoft.Json.Linq;

internal static class FlashLoadProgressSmoke
{
    private const int TimeoutMilliseconds = 60000;

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length < 1 || args.Length > 2 || !File.Exists(args[0]))
        {
            Console.Error.WriteLine("A Grimoire SWF path is required.");
            return 2;
        }

        Form host = null;
        AxShockwaveFlash flash = null;
        ClientSession session = null;
        try
        {
            string loadError = null;
            int progress = 0;
            bool callbacksReady = false;
            host = new Form
            {
                FormBorderStyle = FormBorderStyle.FixedToolWindow,
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                Left = -32000,
                Top = -32000,
                Width = 960,
                Height = 620
            };
            bool showFlash = args.Length == 2 && string.Equals(args[1], "--visible", StringComparison.OrdinalIgnoreCase);
            flash = new AxShockwaveFlash { Dock = DockStyle.Fill, Visible = showFlash };
            // Modern loading clips the host rather than hiding its runtime. Verify
            // actual Flash progress/readiness callbacks still arrive with an empty region.
            Panel gameHost = new Panel { Dock = DockStyle.Fill, Region = new Region(Rectangle.Empty) };
            ((ISupportInitialize)flash).BeginInit();
            host.Controls.Add(gameHost);
            gameHost.Controls.Add(flash);
            ((ISupportInitialize)flash).EndInit();
            ActiveXFlashBridge bridge = new ActiveXFlashBridge(flash);
            session = new ClientSession("Flash performance test", bridge);
            session.MarkInitializing();
            flash.FlashCall += delegate(object sender, _IShockwaveFlashEvents_FlashCallEvent e)
            {
                XElement request = XElement.Parse(e.request);
                XAttribute nameAttribute = request.Attribute("name");
                XElement argumentsElement = request.Element("arguments");
                string function = nameAttribute == null ? string.Empty : nameAttribute.Value;
                string argument = argumentsElement == null ? string.Empty : argumentsElement.Value;
                if (function == "progress")
                    int.TryParse(argument, out progress);
                else if (function == "gameReady")
                {
                    var status = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(argument);
                    callbacksReady = Convert.ToInt32(status["protocol"]) == 1
                        && Convert.ToBoolean(status["ready"]) && !Convert.ToBoolean(status["ruffle"])
                        && Convert.ToString(status["assetBase"]) == "https://game.aq.com/game/gamefiles/";
                    if (!callbacksReady) loadError = "The Flash bootstrap acknowledgement was invalid.";
                }
                else if (function == "loadError")
                    loadError = argument;
            };

            host.Show();
            Application.DoEvents();
            bridge.LoadMovie(File.ReadAllBytes(args[0]));
            Console.WriteLine("ActiveX ready state after load: " + flash.ReadyState + "; playing: " + flash.Playing);

            Stopwatch timeout = Stopwatch.StartNew();
            while (timeout.ElapsedMilliseconds < TimeoutMilliseconds && (!callbacksReady || !session.IsReady) && loadError == null)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(15);
            }

            if (loadError != null)
                throw new InvalidOperationException("The embedded SWF reported a load failure: " + loadError);
            if (progress < 100 || !callbacksReady || !session.IsReady)
                throw new TimeoutException("The embedded SWF did not acknowledge callback readiness within 60 seconds.");
            Region loadingRegion = gameHost.Region;
            gameHost.Region = null;
            loadingRegion.Dispose();

            foreach (int requested in new[] { 30, 60 })
            {
                string response = bridge.Call<string>("SetFrameRate", requested);
                var status = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(response);
                if (Math.Abs(Convert.ToDouble(status["frameRate"]) - requested) > .01)
                    throw new InvalidOperationException("The Flash stage did not acknowledge its requested frame cap.");
            }

            if (session.Performance.Enabled) throw new InvalidOperationException("Performance capture must default off.");
            session.Performance.Begin();
            string probeAck = bridge.Call<string>("SetPerformanceCapture", true, session.Performance.Generation);
            if (string.IsNullOrEmpty(probeAck) || !probeAck.Contains("\"enabled\":true")) throw new InvalidOperationException("The Flash probe did not start.");
            Stopwatch probeTimer = Stopwatch.StartNew();
            while (probeTimer.ElapsedMilliseconds < 2200) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
            session.Performance.AcceptProbe(bridge.Call<string>("SetPerformanceCapture", false, session.Performance.Generation));
            session.Performance.End();
            JObject report = session.Performance.Snapshot();
            if (report["metrics"]["StageUpdateIntervalMs"].Value<long>("count") == 0
                || report["metrics"]["BridgeRoundTripMs"].Value<long>("count") == 0)
                throw new InvalidOperationException("The Flash probe did not produce cadence and native bridge counters.");

            Console.WriteLine("PASS: Flash acknowledged readiness, asset base, 30/60 FPS caps and opt-in stage/native-bridge counters.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
        finally
        {
            if (session != null)
                session.Dispose();
            else if (flash != null)
                flash.Dispose();
            if (host != null)
                host.Dispose();
        }
    }

}
