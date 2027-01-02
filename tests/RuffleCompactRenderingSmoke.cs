using Grimoire.Clients;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class RuffleCompactRenderingSmoke
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Application.EnableVisualStyles();
            foreach (RuffleQualityPreference quality in new[] { RuffleQualityPreference.Automatic, RuffleQualityPreference.High })
            using (var form = new Form { ShowInTaskbar = false, Left = -32000, Top = -32000, StartPosition = FormStartPosition.Manual })
            using (var bridge = new RuffleFlashBridge(new RuffleDiagnosticOptions(RuffleRendererPreference.WgpuWebgl, quality)))
            using (var session = new ClientSession("Synthetic compact rendering client", bridge))
            using (ClientSessionContext.Push(session))
            {
                form.Controls.Add(bridge.HostControl);
                form.ClientSize = new Size(640, 360);
                session.MarkInitializing(); form.Show(); bridge.LoadMovie(File.ReadAllBytes(args[0]));
                var ready = Stopwatch.StartNew();
                while (!session.IsReady && ready.ElapsedMilliseconds < 60000) Pump(10);
                Assert(session.IsReady, "The synthetic rendering fixture did not become ready.");
                var browser = ((WebView2)bridge.HostControl).CoreWebView2;
                foreach (bool compact in new[] { true, false, true })
                {
                    if (compact) form.ClientSize = new Size(640, 360);
                    else form.Size = new Size(960, 620);
                    Pump(300);
                    JObject surface = JObject.Parse(JsonConvert.DeserializeObject<string>(Wait(browser.ExecuteScriptAsync(@"JSON.stringify((() => {
                        const player = document.querySelector('ruffle-player'), bounds = player.getBoundingClientRect();
                        return {width:bounds.width,height:bounds.height,layoutWidth:player.offsetWidth,
                          layoutHeight:player.offsetHeight,dpi:devicePixelRatio,transform:player.style.transform};
                    })())"))));
                    double width = surface.Value<double>("width"), height = surface.Value<double>("height");
                    double multiplier = surface.Value<double>("layoutWidth") / width;
                    Assert(Math.Abs(width - form.ClientSize.Width) < 1 && Math.Abs(height - form.ClientSize.Height) < 1,
                        "Compact raster sizing changed the visible game viewport.");
                    Assert(multiplier >= .99 && multiplier <= 2.01, "Raster scaling exceeded its bounds.");
                    if (quality == RuffleQualityPreference.Automatic)
                        Assert(Math.Abs(multiplier - 1) < .01, "Automatic quality added raster work.");
                    else if (compact && surface.Value<double>("dpi") < 1.5)
                        Assert(multiplier > 1, "Compact High quality did not increase the raster surface.");
                    JObject tree = JObject.Parse(Wait(browser.CallDevToolsProtocolMethodAsync("DOM.getDocument", "{\"depth\":-1,\"pierce\":true}")));
                    bool rasterMatches = tree.Descendants().OfType<JObject>().Where(node => node.Value<string>("nodeName") == "CANVAS")
                        .Any(node => {
                            JArray attributes = node["attributes"] as JArray;
                            int rasterWidth = 0, rasterHeight = 0;
                            for (int i = 0; attributes != null && i + 1 < attributes.Count; i += 2)
                            {
                                if ((string)attributes[i] == "width") int.TryParse((string)attributes[i + 1], out rasterWidth);
                                if ((string)attributes[i] == "height") int.TryParse((string)attributes[i + 1], out rasterHeight);
                            }
                            return Math.Abs(rasterWidth - surface.Value<double>("layoutWidth") * surface.Value<double>("dpi")) < 3
                                && Math.Abs(rasterHeight - surface.Value<double>("layoutHeight") * surface.Value<double>("dpi")) < 3;
                        });
                    Assert(rasterMatches, "Ruffle did not rasterize at the requested physical surface size.");
                    double scale = Math.Min(width / 960, height / 550);
                    foreach (string type in new[] { "mousePressed", "mouseReleased" })
                        Wait(browser.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", new JObject(
                            new JProperty("type", type), new JProperty("x", 480 * scale), new JProperty("y", 275 * scale),
                            new JProperty("button", "left"), new JProperty("clickCount", 1)).ToString(Formatting.None)));
                    Pump(30);
                    JObject click = JObject.Parse(bridge.Call<string>("FixtureLastClick"));
                    Assert(Math.Abs(click.Value<double>("x") - 480) < 3 && Math.Abs(click.Value<double>("y") - 275) < 3,
                        "Raster scaling changed game input coordinates.");
                    foreach (bool light in new[] { false, true })
                    {
                        bridge.Call<object>("FixtureTheme", light); Pump(100);
                        string name = "ruffle-" + quality.ToString().ToLowerInvariant() + (compact ? "-compact" : "-default")
                            + (light ? "-light.png" : "-dark.png");
                        using (var stream = File.Create(Path.Combine(args[1], name)))
                            Wait(browser.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream));
                    }
                }
                form.Close();
            }
            Console.WriteLine("PASS: compact/default High and Automatic surfaces, bounded raster work, input coordinates, resize restoration and light/dark previews.");
            return 0;
        }
        catch (Exception exception) { Console.Error.WriteLine(exception.GetBaseException().Message); return 1; }
    }
    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static void Pump(int milliseconds)
    {
        var watch = Stopwatch.StartNew();
        do { Application.DoEvents(); Thread.Sleep(1); } while (watch.ElapsedMilliseconds < milliseconds);
    }
    private static void Wait(Task task)
    {
        var watch = Stopwatch.StartNew();
        while (!task.IsCompleted && watch.ElapsedMilliseconds < 15000) Pump(5);
        if (!task.IsCompleted) throw new TimeoutException("The rendering probe timed out.");
        task.GetAwaiter().GetResult();
    }
    private static T Wait<T>(Task<T> task) { Wait((Task)task); return task.GetAwaiter().GetResult(); }
}
