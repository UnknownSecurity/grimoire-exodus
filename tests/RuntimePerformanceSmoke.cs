using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Grimoire.Clients;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class RuntimePerformanceSmoke
{
    private static IFlashBridge bridge;
    private static string engine;
    private static void Pump(int milliseconds) { Stopwatch watch=Stopwatch.StartNew(); while(watch.ElapsedMilliseconds<milliseconds){Application.DoEvents();Thread.Sleep(2);} }
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            string data = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "RuntimeTestData");
            Directory.CreateDirectory(data);
            typeof(Grimoire.Utils.AppPaths).GetField("<DataDirectory>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)
                .SetValue(null, data);
            if(args.Length>1 && args[1]=="NativeMulti") return MultiClient(args);
            engine=args[1]; Application.EnableVisualStyles();
            using(var host=new Form {Width=960,Height=620,StartPosition=FormStartPosition.Manual,Left=30,Top=30,ShowInTaskbar=false})
            {
                bridge = engine=="Native"
                    ? (IFlashBridge)Activator.CreateInstance(typeof(ClientSession).Assembly.GetType("Grimoire.Clients.NativeRuffleFlashBridge"), new object[]{RuffleQualityPreference.High})
                    : (IFlashBridge)new RuffleFlashBridge(new RuffleDiagnosticOptions(RuffleRendererPreference.Automatic,RuffleQualityPreference.High));
                host.Controls.Add(bridge.HostControl); host.Show();
                var session=new ClientSession("Synthetic runtime benchmark",bridge);
                session.MarkInitializing(); Stopwatch initialization=Stopwatch.StartNew();
                bridge.LoadMovie(File.ReadAllBytes(args[0]));
                while(!session.IsReady && initialization.ElapsedMilliseconds<30000) Pump(10);
                if(!session.IsReady) throw new Exception("The benchmark fixture did not initialize.");
                double initializationMs=initialization.Elapsed.TotalMilliseconds;
                JObject echo=bridge.Call<JObject>("FixtureEcho",new JObject { ["text"]="Unicode \u03bb \u65e5\u672c", ["number"]=17, ["flag"]=true });
                if(echo==null || echo.Value<int>("number")!=17 || !echo.Value<bool>("flag")) throw new Exception("Typed native bridge round trip failed.");
                Pump(2000);
                var phases=new JArray();
                phases.Add(Measure("idle",8,0,false));
                phases.Add(Measure("dense_vectors",12,250,false));
                phases.Add(Measure("repeated_transitions",12,250,true));
                phases.Add(Measure("recovery",8,0,false));
                if(args.Length>3) phases.Add(Measure("dense_soak",int.Parse(args[3]),250,true));
                session.Dispose();
                var completion=bridge.GetType().GetProperty("ShutdownCompletion");
                if(completion!=null) { var task=(System.Threading.Tasks.Task)completion.GetValue(bridge,null); while(!task.IsCompleted) Pump(10); task.GetAwaiter().GetResult(); }
                host.Close();
                File.WriteAllText(args[2],new JObject { ["engine"]=engine,["fixtureSha256"]=Hash(args[0]),["initializationMs"]=initializationMs,["phases"]=phases,["viewport"]="960x620 window; visible synthetic fixture; High quality" }.ToString(Formatting.Indented));
            }
            Console.WriteLine("PASS: measured runtime initialization, typed bridge, idle, synthetic density, transitions, and recovery."); return 0;
        }
        catch(Exception exception){ Console.Error.WriteLine("FAIL: "+exception.Message); return 1; }
    }
    private static JObject Measure(string name,int seconds,int density,bool transitions)
    {
        bridge.Call<object>("FixtureDensity",density); Pump(500);
        JObject before=JObject.Parse(bridge.Call<string>("FixtureStats"));
        Stopwatch time=Stopwatch.StartNew(); double initialCpu=Cpu(),peakPrivate=0,peakWorking=0,firstPrivate=0,lastPrivate=0; int nextTransition=500,transitionCount=0;
        var calls=new List<double>();
        while(time.Elapsed.TotalSeconds<seconds)
        {
            if(transitions && time.ElapsedMilliseconds>=nextTransition){bridge.Call<object>("FixtureDensity",(transitionCount%2)==0?10:density);transitionCount++;nextTransition+=500;}
            Stopwatch call=Stopwatch.StartNew(); bridge.Call<string>("FixtureStats"); calls.Add(call.Elapsed.TotalMilliseconds);
            double privateBytes=0,working=0;
            foreach(int id in Ids()) try{using(Process p=Process.GetProcessById(id)){privateBytes+=p.PrivateMemorySize64;working+=p.WorkingSet64;}}catch(ArgumentException){}
            if(firstPrivate==0)firstPrivate=privateBytes;lastPrivate=privateBytes;peakPrivate=Math.Max(peakPrivate,privateBytes);peakWorking=Math.Max(peakWorking,working);
            Pump(100);
        }
        double cpu=Cpu()-initialCpu; JObject after=JObject.Parse(bridge.Call<string>("FixtureStats"));
        calls.Sort();
        return new JObject { ["name"]=name,["seconds"]=time.Elapsed.TotalSeconds,["peakPrivateMiB"]=peakPrivate/1048576,["peakWorkingSetMiB"]=peakWorking/1048576,
            ["privateGrowthMiB"]=(lastPrivate-firstPrivate)/1048576,["cpuPercentOneCore"]=cpu/time.Elapsed.TotalMilliseconds*100,
            ["swfFramesPerSecond"]=(after.Value<double>("frames")-before.Value<double>("frames"))/(after.Value<double>("elapsed")-before.Value<double>("elapsed"))*1000,
            ["bridgeP50Ms"]=calls[calls.Count/2],["bridgeP95Ms"]=calls[(int)(calls.Count*0.95)],["transitions"]=transitionCount };
    }
    private static IEnumerable<int> Ids()
    {
        var ids=new HashSet<int>{Process.GetCurrentProcess().Id};
        MethodInfo method=bridge.GetType().GetMethod("DiagnosticBrowserProcessIds",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
        if(method!=null) foreach(int id in (IEnumerable<int>)method.Invoke(bridge,null))ids.Add(id);
        return ids;
    }
    private static double Cpu(){double value=0;foreach(int id in Ids())try{using(Process p=Process.GetProcessById(id))value+=p.TotalProcessorTime.TotalMilliseconds;}catch(ArgumentException){}return value;}
    private static string Hash(string path){using(var sha=System.Security.Cryptography.SHA256.Create())return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-","");}

    private static int MultiClient(string[] args)
    {
        Application.EnableVisualStyles();
        var sessions=new List<ClientSession>(); var engines=new List<IFlashBridge>();
        var expected=new List<int>(); var frames=new List<int>();
        byte[] movie=File.ReadAllBytes(args[0]); int seconds=int.Parse(args[3]);
        using(var host=new Form {Width=960,Height=620,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Left=30,Top=30})
        using(var grid=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=3,RowCount=2})
        {
            for(int i=0;i<3;i++)grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
            for(int i=0;i<2;i++)grid.RowStyles.Add(new RowStyle(SizeType.Percent,50));
            host.Controls.Add(grid); host.Show();
            try
            {
                for(int i=0;i<6;i++)
                {
                    var native=(IFlashBridge)Activator.CreateInstance(typeof(ClientSession).Assembly.GetType("Grimoire.Clients.NativeRuffleFlashBridge"),new object[]{RuffleQualityPreference.High});
                    var session=new ClientSession("Synthetic stress client",native);
                    engines.Add(native); sessions.Add(session); expected.Add(0); frames.Add(-1);
                    grid.Controls.Add(native.HostControl,i%3,i/3); session.MarkInitializing(); native.LoadMovie(movie);
                }
                Stopwatch start=Stopwatch.StartNew();
                while(sessions.Any(s=>!s.IsReady) && start.Elapsed.TotalSeconds<90)Pump(10);
                if(sessions.Any(s=>!s.IsReady))throw new Exception("A concurrent native fixture did not become ready.");
                for(int i=0;i<6;i++){expected[i]=50+i*30;engines[i].Call<object>("FixtureDensity",expected[i]);}
                Pump(1000);
                var initialFrames=engines.Select(e=>JObject.Parse(e.Call<string>("FixtureStats")).Value<int>("frames")).ToArray();
                double firstPrivate; using(Process process=Process.GetCurrentProcess())firstPrivate=process.PrivateMemorySize64;
                double peakPrivate=firstPrivate,lastPrivate=firstPrivate;
                int swaps=0,next=0,cleanup=30000; start.Restart();
                while(start.Elapsed.TotalSeconds<seconds)
                {
                    if(start.ElapsedMilliseconds>=next)
                    {
                        int index=swaps%6;expected[index]=((swaps/6)%2)==0?250:10;
                        engines[index].Call<object>("FixtureDensity",expected[index]);swaps++;next+=500;
                    }
                    for(int i=0;i<6;i++)
                    {
                        if(sessions[i].State==ClientSessionState.Faulted)throw new Exception("A native stress session faulted.");
                        JObject stats=JObject.Parse(engines[i].Call<string>("FixtureStats"));
                        if(stats.Value<int>("actors")!=expected[i] || stats.Value<int>("frames")<frames[i])
                            throw new Exception("Concurrent native fixture state was corrupted.");
                        frames[i]=stats.Value<int>("frames");
                    }
                    if(start.ElapsedMilliseconds>=cleanup){var native=engines[(cleanup/30000)%6];native.GetType().GetMethod("RequestMemoryCleanup").Invoke(native,null);cleanup+=30000;}
                    using(Process process=Process.GetCurrentProcess()){lastPrivate=process.PrivateMemorySize64;peakPrivate=Math.Max(peakPrivate,lastPrivate);}
                    Pump(100);
                }
                for(int i=0;i<6;i++)if(frames[i]-initialFrames[i]<seconds/2)throw new Exception("A native stress animation stopped advancing.");
                File.WriteAllText(args[2],new JObject { ["fixtureSha256"]=Hash(args[0]),["sessions"]=6,["seconds"]=start.Elapsed.TotalSeconds,
                    ["sceneReplacements"]=swaps,["peakPrivateMiB"]=peakPrivate/1048576,["privateGrowthMiB"]=(lastPrivate-firstPrivate)/1048576,
                    ["viewport"]="960x620 host; six visible native cells; High quality" }.ToString());
            }
            finally
            {
                foreach(var session in sessions)session.Dispose();
                var completions=engines.Select(e=>(System.Threading.Tasks.Task)e.GetType().GetProperty("ShutdownCompletion").GetValue(e,null)).ToArray();
                Stopwatch closing=Stopwatch.StartNew();
                while(completions.Any(t=>!t.IsCompleted) && closing.Elapsed.TotalSeconds<60)Pump(10);
                if(completions.Any(t=>!t.IsCompleted))throw new Exception("A native stress session did not join during shutdown.");
                foreach(var completion in completions)completion.GetAwaiter().GetResult();
                host.Close();
            }
        }
        Console.WriteLine("PASS: six concurrent native engines, independent animated scenes, replacements, memory cleanup and joined shutdown.");
        return 0;
    }
}
