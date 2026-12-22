using AxShockwaveFlashObjects;
using Grimoire.Clients;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Web.WebView2.Core;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;

internal static class RuffleAnimationSmoke
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if ((args.Length != 8 && args.Length != 11) || !System.Text.RegularExpressions.Regex.IsMatch(args[7], "^[A-F0-9]{64}$"))
                throw new ArgumentException("Expected bounded animation fixture parameters.");
            string fixture = args[0], engine = args[1], report = args[2];
            int avatars = int.Parse(args[3]), skills = int.Parse(args[4]), seconds = int.Parse(args[5]), warmup = int.Parse(args[6]);
            string mode=args.Length==11?args[8]:"full", kind=args.Length==11?args[9]:"none";
            int allocation=args.Length==11?int.Parse(args[10]):0;
            if(kind!="none" && kind!="timing" && kind!="cdp") throw new ArgumentException("Unknown profiling kind.");
            if(kind=="cdp" && engine!="Ruffle") throw new ArgumentException("CDP profiling requires the isolated Ruffle browser.");
            if ((engine != "Ruffle" && engine != "FlashActiveX") || avatars < 1 || avatars > 100 || skills < 1 || skills > 200
                || seconds < 2 || seconds > 60 || warmup < 1 || warmup > 30) throw new ArgumentException("Animation fixture limits exceeded.");
            Application.EnableVisualStyles();
            using (var form = new Form { Width = 960, Height = 620, ShowInTaskbar = false, Left = -32000, Top = -32000, StartPosition = FormStartPosition.Manual })
            {
                IFlashBridge bridge;
                if (engine == "Ruffle")
                {
                    bridge = new RuffleFlashBridge(new RuffleDiagnosticOptions(RuffleRendererPreference.WgpuWebgl, RuffleQualityPreference.High));
                    form.Controls.Add(bridge.HostControl);
                }
                else
                {
                    var control = new AxShockwaveFlash { Dock = DockStyle.Fill };
                    ((ISupportInitialize)control).BeginInit(); form.Controls.Add(control); ((ISupportInitialize)control).EndInit();
                    bridge = new ActiveXFlashBridge(control);
                }
                using (bridge)
                using (var session = new ClientSession("Synthetic animation fixture", bridge))
                using (ClientSessionContext.Push(session))
                {
                    session.MarkInitializing(); form.Show(); bridge.LoadMovie(File.ReadAllBytes(fixture));
                    var ready = Stopwatch.StartNew();
                    while (!session.IsReady && ready.ElapsedMilliseconds < 60000) Pump(10);
                    if (!session.IsReady) throw new InvalidOperationException("The animation fixture did not become ready.");
                    bridge.Call<object>("FixtureConfigure", avatars, skills);
                    if(mode!="full" || kind!="none") bridge.Call<object>("FixtureSetProfileMode",mode,allocation,kind!="none");
                    if (!(bool)typeof(ClientSession).GetMethod("TrySetFrameRate", Hidden).Invoke(session, new object[] { 60, false }))
                        throw new InvalidOperationException("The animation fixture did not acknowledge its stage cap.");
                    Pump(warmup * 1000);
                    var ruffle = bridge as RuffleFlashBridge;
                    if (ruffle != null)
                    {
                        bridge.Call<object>("FixtureFreeze"); Pump(200);
                        using (var picture = new FileStream(Path.ChangeExtension(report,"png"),FileMode.CreateNew,FileAccess.Write,FileShare.None))
                        {
                            var capture=((WebView2)bridge.HostControl).CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,picture);
                            var wait=Stopwatch.StartNew();
                            while(!capture.IsCompleted && wait.ElapsedMilliseconds<7000) Pump(5);
                            if(!capture.IsCompleted) throw new TimeoutException("Animation preview capture timed out.");
                            capture.GetAwaiter().GetResult();
                        }
                    }
                    string renderer = ruffle?.SelectedRenderer;
                    if (ruffle != null && renderer != "wgpu-webgl") throw new InvalidOperationException("The requested animation renderer was not verified.");
                    int[] ids = ruffle == null ? new int[0] : ((IEnumerable<int>)typeof(RuffleFlashBridge).GetMethod("DiagnosticBrowserProcessIds", Hidden)
                        .Invoke(ruffle, null)).Take(64).ToArray();
                    using(var profiler=kind=="cdp"?new RuffleFixtureProfiler(((WebView2)bridge.HostControl).CoreWebView2):null)
                    {
                    profiler?.Start();
                    var before = Cpu(ids); var host = Process.GetCurrentProcess();
                    double hostCpu = host.TotalProcessorTime.TotalMilliseconds;
                    int gc0 = GC.CollectionCount(0), gc1 = GC.CollectionCount(1), gc2 = GC.CollectionCount(2);
                    bridge.Call<object>("FixtureBegin");
                    var watch = Stopwatch.StartNew(); Pump(seconds * 1000);
                    JObject scene = JObject.Parse(bridge.Call<string>("FixtureEnd"));
                    double actualMs = watch.Elapsed.TotalMilliseconds;
                    var after = Cpu(ids);
                    host.Refresh();
                    double hostCpuElapsed = host.TotalProcessorTime.TotalMilliseconds-hostCpu;
                    long hostPrivateBytes = host.PrivateMemorySize64;
                    int collections0=GC.CollectionCount(0)-gc0, collections1=GC.CollectionCount(1)-gc1, collections2=GC.CollectionCount(2)-gc2;
                    JObject profile=profiler?.Stop();
                    if (scene.Value<int>("avatars") != avatars || scene.Value<int>("skills") != skills
                        || scene.Value<bool>("animationsOn") != (mode!="static-render") || scene.Value<bool>("playersVisible") != (mode!="script-only")
                        || (scene.Value<string>("profileMode") ?? "full") != mode || scene.Value<int>("stageCap") != 60 || scene.Value<int>("samples") < 2)
                        throw new InvalidOperationException("The animation scene lost its required parity conditions.");
                    var histogram = (JArray)scene["histogram"];
                    if (histogram.Count != 1002 || histogram.Sum(value => value.Value<int>()) != scene.Value<int>("samples"))
                        throw new InvalidOperationException("Invalid bounded animation histogram.");
                    double browserCpu = after.Where(pair => before.ContainsKey(pair.Key)).Sum(pair => Math.Max(0, pair.Value - before[pair.Key]));
                    var result = new JObject {
                        ["schemaVersion"] = 1, ["fixture"] = "synthetic-vector-skills-v1", ["engine"] = engine,
                        ["visibility"] = "offscreen-native-fixture", ["fixtureSha256"] = Hash(fixture),
                        ["integrationSha256"] = Hash(typeof(ClientSession).Assembly.Location),
                        ["harnessSourceSha256"] = args[7],
                        ["flashOcxSha256"] = ruffle == null ? Hash(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Flash.ocx")) : null,
                        ["runtimeVersion"] = ruffle == null ? null : Runtime(ruffle,"RuntimeVersion"),
                        ["runtimeCommit"] = ruffle == null ? null : Runtime(ruffle,"RuntimeCommit"),
                        ["runtimeArchiveSha256"] = ruffle == null ? null : Runtime(ruffle,"RuntimeArchiveSha256"),
                        ["webView2Version"] = ruffle == null ? null : Runtime(ruffle,"DiagnosticBrowserVersion"),
                        ["renderer"] = renderer, ["width"] = bridge.HostControl.ClientSize.Width, ["height"] = bridge.HostControl.ClientSize.Height,
                        ["warmupSeconds"] = warmup, ["requestedSeconds"] = seconds, ["actualMs"] = actualMs, ["scene"] = scene,
                        ["p50UpperMs"] = Percentile(histogram,.5), ["p95UpperMs"] = Percentile(histogram,.95), ["p99UpperMs"] = Percentile(histogram,.99),
                        ["hostCpuMs"] = hostCpuElapsed, ["browserCpuMs"] = browserCpu,
                        ["browserCpuSamplesMissing"] = ids.Length-before.Count + ids.Length-after.Count,
                        ["hostPrivateBytesAtEnd"] = hostPrivateBytes,
                        ["gc0"] = collections0, ["gc1"] = collections1, ["gc2"] = collections2
                    };
                    if(kind!="none" || mode!="full") result["profiling"]=new JObject { ["protocol"]=1,["kind"]=kind,["mode"]=mode,["data"]=profile };
                    File.WriteAllText(report, result.ToString());
                    Console.WriteLine("PASS: bounded synthetic animation capture completed for " + engine + ".");
                    }
                }
            }
            return 0;
        }
        catch (Exception exception) { Console.Error.WriteLine(exception.GetBaseException().Message); return 1; }
    }
    private static string Runtime(RuffleFlashBridge bridge, string property) => (string)typeof(RuffleFlashBridge).GetProperty(property, Hidden).GetValue(bridge, null);
    private static void Pump(int milliseconds) { var watch=Stopwatch.StartNew(); while(watch.ElapsedMilliseconds<milliseconds){Application.DoEvents();Thread.Sleep(1);} }
    private static int? Percentile(JArray histogram, double percentile)
    {
        int target=(int)Math.Ceiling(histogram.Sum(value=>value.Value<int>())*percentile), total=0;
        for(int i=0;i<histogram.Count;i++){total+=histogram[i].Value<int>();if(total>=target)return i==1001?(int?)null:i;}
        return null;
    }
    private static Dictionary<int,double> Cpu(IEnumerable<int> ids)
    {
        var result=new Dictionary<int,double>();
        foreach(int id in ids) try { using(var process=Process.GetProcessById(id)) result[id]=process.TotalProcessorTime.TotalMilliseconds; }
        catch(ArgumentException){} catch(InvalidOperationException){} catch(System.ComponentModel.Win32Exception){}
        return result;
    }
    private static string Hash(string path) { using(var algorithm=SHA256.Create())using(var stream=File.OpenRead(path)) return BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-",""); }
}
