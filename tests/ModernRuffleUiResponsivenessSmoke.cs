extern alias client;
using Grimoire.Clients;
using Grimoire.UI.Modern;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Grimoire.Utils
{
    public static class AppPaths
    {
        // Map only this synthetic fixture, never the installed shell or user data.
        public static string ApplicationDirectory => Path.Combine(ModernUiWebViewDataDirectory, "Fixture");

        public static string ModernUiWebViewDataDirectory
        {
            get
            {
                string value = Environment.GetEnvironmentVariable("GRIMOIRE_MODERN_SMOKE_PROFILE");
                if (string.IsNullOrWhiteSpace(value))
                    throw new InvalidOperationException("The isolated Modern UI test profile was not configured.");
                return value;
            }
        }
    }

    public static class StartupDiagnostics
    {
        public static void RecordException(string context, Exception exception, bool fatal)
        {
        }
    }
}

[ComVisible(true)]
[ClassInterface(ClassInterfaceType.AutoDual)]
public sealed class ModernRuffleSmokeHostObject
{
    internal readonly string Token = Guid.NewGuid().ToString("N");
    internal int Entries, Batches, BarrierEntries, Faults;
    private long next = 1;
    public string GetNotificationProtocol(string token)
    {
        return token == Token ? "{\"protocol\":1,\"maxEntries\":32,\"targetChars\":65536,\"maxEntryChars\":4194304}" : null;
    }
    public string DispatchNotifications(string json)
    {
        RuffleNotificationBatch batch;
        if (RuffleNotificationBatch.Parse(json,Token,out batch) != NotificationParseResult.Valid || batch.First != next)
            return "{\"protocol\":1,\"accepted\":false,\"through\":0}";
        foreach (var entry in batch.Entries)
        {
            if (entry.Name != "debug" || entry.Arguments[0].Value<int>() != Entries) throw new InvalidOperationException("Shared-frame notification order changed.");
            Entries++;
        }
        Batches++; next = batch.Last+1;
        return new JObject { ["protocol"]=1,["accepted"]=true,["through"]=batch.Last }.ToString(Formatting.None);
    }
    public string Dispatch(string name,string json)
    {
        if (name != "modifyServers") throw new InvalidOperationException("An unexpected shared-frame control was delivered.");
        BarrierEntries=Entries; return JArray.Parse(json)[0].Value<string>();
    }
    public void ReportNotificationFailure(string token) { Faults++; }
    public string Ping()
    {
        return "pong";
    }
}

internal static partial class ModernRuffleUiResponsivenessSmoke
{
    private const int OperationTimeoutMilliseconds = 7000;
    private const int MaximumUiResponseMilliseconds = 750;

    [STAThread]
    private static int Main()
    {
        Form form = null;
        ModernShellHost shell = null;
        LoopbackPageHost pageHost = null;
        IRuffleFrame frame = null;
        Grimoire.Utils.PerformanceCapture capture = new Grimoire.Utils.PerformanceCapture();
        try
        {
            Application.EnableVisualStyles();
            SmokeApplication application = new SmokeApplication();
            shell = new ModernShellHost(application);
            form = new Form
            {
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                Left = -32000,
                Top = -32000,
                Width = 960,
                Height = 620
            };
            form.Controls.Add(shell);
            form.Show();

            var notificationHost = new ModernRuffleSmokeHostObject();
            string page = File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Resources","Ruffle","index.html"));
            int senderStart=page.IndexOf("    const notificationConfig",StringComparison.Ordinal);
            int senderEnd=page.IndexOf("    window.RufflePlayer =",senderStart,StringComparison.Ordinal);
            string sender=page.Substring(senderStart,senderEnd-senderStart).Replace("__NOTIFICATION_CONFIG__",
                new JObject { ["protocol"]=1,["token"]=notificationHost.Token }.ToString(Formatting.None));
            pageHost = new LoopbackPageHost(
                "modernrufflesmoke1234",
                "<!doctype html><html><body><script>const host=()=>window.chrome.webview.hostObjects.sync.grimoire;"+sender+"window.grimoireSmokeValue='42';</script></body></html>");
            string fixtureDirectory = Path.Combine(Grimoire.Utils.AppPaths.ApplicationDirectory, "Resources", "Shell");
            Directory.CreateDirectory(fixtureDirectory);
            File.WriteAllText(Path.Combine(fixtureDirectory, "index.html"),
                "<!doctype html><html><body><div id='background-stack' class='ruffle-frame-stack visible' style='left:0;top:0;width:940px;height:550px'></div><script>"
                + "window.__grimoireSmokeResponse=null;"
                + "window.chrome.webview.addEventListener('message',function(e){"
                + "if(e.data&&e.data.event==='engine.ruffle.mount'){"
                + "var f=document.createElement('iframe');f.name=e.data.payload.name;"
                + "f.src=e.data.payload.source;document.getElementById('background-stack').appendChild(f);return;}"
                + "if(e.data&&e.data.event==='engine.ruffle.unmount'){for(const f of document.querySelectorAll('iframe'))if(f.name===e.data.payload.name)f.remove();return;}"
                + "if(e.data&&e.data.id==='modern-ruffle-smoke')window.__grimoireSmokeResponse=e.data;"
                + "if(e.data&&typeof e.data.id==='string'&&e.data.id.startsWith('async-'))(window.__asyncResponses??=[]).push(e.data.id);"
                + "});"
                + "window.chrome.webview.postMessage({protocol:'1.0',id:'smoke-ready',method:'ui.ready',params:{}});"
                + "</script></body></html>");
            WebView2 browser = (WebView2)shell.InvocationControl;
            // Exercise the production mapping, navigation guards, event wiring,
            // and ui.ready handshake at the trusted shell URL.
            WaitForTask(
                shell.InitializeAsync(),
                OperationTimeoutMilliseconds,
                "Modern UI fixture initialization");
            if (browser.Source.AbsoluteUri != "https://grimoire.local/Shell/index.html")
                throw new InvalidOperationException("The fixture did not use the trusted shell URL.");
            AssertUntrustedRequestRejected(form, browser, shell, application, pageHost.PageUrl);
            capture.Begin();
            Grimoire.Utils.PerformanceCapture.ActiveShellCapture = capture;

            string frameName = "grimoire-ruffle-modern-smoke";
            string sessionId = Guid.NewGuid().ToString("D");
            Task<IRuffleFrame> attach = shell.AttachRuffleFrameAsync(
                frameName,
                sessionId,
                new Uri(pageHost.PageUrl),
                notificationHost);
            frame = WaitForTask(attach, OperationTimeoutMilliseconds, "Modern Ruffle frame attachment");
            WaitForFrameValue(frame, OperationTimeoutMilliseconds);
            string barrierResult=WaitForTask(frame.ExecuteScriptAsync("for(let i=0;i<63;i++)window.debug(i);window.modifyServers('synchronous-result');"),
                OperationTimeoutMilliseconds,"Shared-frame notification batching");
            if (notificationHost.Entries!=63 || notificationHost.Batches!=2 || notificationHost.BarrierEntries!=63 || notificationHost.Faults!=0
                || JsonConvert.DeserializeObject<string>(barrierResult)!="synchronous-result")
                throw new InvalidOperationException("The shared-frame sender did not preserve bounded batches and its synchronous barrier.");
            Console.WriteLine("PASS: the production notification sender batches and flushes ordered callbacks through the trusted shared-frame host object.");
            application.Frame = frame;
            AssertAdmissionBudgets(shell, application);
            AssertFairBurst(form, shell, browser, application, page, capture);
            AssertBackgroundClients(shell, browser);

            Stopwatch timer = Stopwatch.StartNew();
            ExecuteScript(
                browser,
                "window.chrome.webview.postMessage({"
                + "protocol:'1.0',id:'modern-ruffle-smoke',method:'options.toggle',"
                + "params:{sessionId:'" + sessionId + "',smoke:true}});",
                OperationTimeoutMilliseconds);

            JObject response = null;
            while (response == null && timer.ElapsedMilliseconds < OperationTimeoutMilliseconds)
            {
                string encoded = ExecuteScript(
                    browser,
                    "JSON.stringify(window.__grimoireSmokeResponse)",
                    OperationTimeoutMilliseconds);
                string responseText = JsonConvert.DeserializeObject<string>(encoded);
                if (!string.IsNullOrWhiteSpace(responseText) && responseText != "null")
                    response = JObject.Parse(responseText);
                else
                {
                    Application.DoEvents();
                    Thread.Sleep(5);
                }
            }

            if (response == null)
                throw new TimeoutException("The Modern UI request never received a native response.");
            if (timer.ElapsedMilliseconds > MaximumUiResponseMilliseconds)
            {
                throw new InvalidOperationException(
                    "The Modern UI request was blocked by the shared Ruffle frame for "
                    + timer.ElapsedMilliseconds
                    + " ms; the maximum responsive interval is "
                    + MaximumUiResponseMilliseconds
                    + " ms.");
            }
            if (response["ok"]?.Value<bool>() != true)
                throw new InvalidOperationException("The Modern UI action returned an error response.");
            if (application.FrameResult != "42")
                throw new InvalidOperationException("The Modern UI action did not receive the child-frame result.");
            if (application.AsyncFrameCalls != 1)
                throw new InvalidOperationException("The shared-frame action did not use the optional async application boundary.");
            capture.End();
            if (capture.Snapshot()["metrics"]["ShellHandlerMs"].Value<long>("count") == 0)
                throw new InvalidOperationException("The shell did not produce bounded request timing counters.");

            Console.WriteLine(
                "PASS: Modern UI answered while a shared Ruffle-frame call completed ("
                + timer.ElapsedMilliseconds
                + " ms)." );
            application.HeldAction = new TaskCompletionSource<JToken>();
            ExecuteScript(browser,"window.chrome.webview.postMessage({protocol:'1.0',id:'async-held',method:'location.refresh',params:{sessionId:'"+sessionId+"',smoke:true}});"
                +"window.chrome.webview.postMessage({protocol:'1.0',id:'async-follow',method:'app.getBootstrap',params:{}});",OperationTimeoutMilliseconds);
            int ticks=0;
            using(var heartbeat=new System.Windows.Forms.Timer {Interval=10})
            {
                heartbeat.Tick+=(tickSender,args)=>ticks++; heartbeat.Start();
                Stopwatch wait=Stopwatch.StartNew();
                while(wait.ElapsedMilliseconds<150) {Application.DoEvents();Thread.Sleep(1);}
                if(ticks<3 || !application.HeldInvoked || application.HeldToken.IsCancellationRequested)
                    throw new InvalidOperationException("An awaited application request blocked the UI loop.");
            }
            string pending=ExecuteScript(browser,"JSON.stringify(window.__asyncResponses||[])",OperationTimeoutMilliseconds);
            if(JsonConvert.DeserializeObject<string>(pending)!="[]") throw new InvalidOperationException("The shell overtook an awaited FIFO request.");
            application.HeldAction.SetResult(new JObject { ["accepted"]=true });
            Stopwatch fifo=Stopwatch.StartNew(); string responses="";
            while(fifo.ElapsedMilliseconds<OperationTimeoutMilliseconds)
            {
                responses=JsonConvert.DeserializeObject<string>(ExecuteScript(browser,"JSON.stringify(window.__asyncResponses||[])",OperationTimeoutMilliseconds));
                if(responses=="[\"async-held\",\"async-follow\"]") break;
                Application.DoEvents();Thread.Sleep(1);
            }
            if(responses!="[\"async-held\",\"async-follow\"]") throw new InvalidOperationException("Async shell responses changed FIFO order.");
            application.HeldInvoked=false; application.HeldAction=new TaskCompletionSource<JToken>();
            ExecuteScript(browser,"window.chrome.webview.postMessage({protocol:'1.0',id:'async-close',method:'location.refresh',params:{sessionId:'"+sessionId+"',smoke:true}});",OperationTimeoutMilliseconds);
            Stopwatch closing=Stopwatch.StartNew();
            while(!application.HeldInvoked && closing.ElapsedMilliseconds<OperationTimeoutMilliseconds) {Application.DoEvents();Thread.Sleep(1);}
            if(!application.HeldInvoked) throw new InvalidOperationException("The close fixture did not start its async operation.");
            shell.Dispose();
            if(!application.HeldToken.IsCancellationRequested) throw new InvalidOperationException("Shell disposal did not cancel its pending UI operation.");
            application.HeldAction.SetResult(new JObject());
            Application.DoEvents();
            Console.WriteLine("PASS: async application requests yield UI ticks, preserve FIFO responses and cancel on shell disposal.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
        finally
        {
            Grimoire.Utils.PerformanceCapture.ActiveShellCapture = null;
            capture.End();
            if (frame != null)
                frame.Dispose();
            if (pageHost != null)
                pageHost.Dispose();
            if (shell != null)
                shell.Dispose();
            if (form != null)
                form.Dispose();
        }
    }

    private static string ExecuteScript(WebView2 browser, string script, int timeoutMilliseconds)
    {
        return WaitForTask(browser.ExecuteScriptAsync(script), timeoutMilliseconds, "Modern UI script execution");
    }

    private static bool Admit(ModernShellHost shell, ModernUiRequest request, int characters, out string error)
    {
        object[] args={request,characters,null};
        bool accepted=(bool)typeof(ModernShellHost).GetMethod("TryAdmitRequest",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(shell,args);
        error=(string)args[2]; return accepted;
    }

    private static void AssertAdmissionBudgets(ModernShellHost shell, SmokeApplication application)
    {
        var hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        var queue=(Queue<ModernUiRequest>)typeof(ModernShellHost).GetField("pendingRequests",hidden).GetValue(shell);
        MethodInfo release=typeof(ModernShellHost).GetMethod("ReleaseRequest",hidden), clear=typeof(ModernShellHost).GetMethod("ClearPendingRequests",hidden);
        string error;
        for(int i=0;i<64;i++)
            if(!Admit(shell,new ModernUiRequest {Id="count-"+i,Method="app.getBootstrap",Parameters=new JObject()},1,out error))
                throw new InvalidOperationException("A bounded request prefix was rejected.");
        ModernUiRequest active=queue.Dequeue();
        if(Admit(shell,new ModernUiRequest {Id="overflow",Method="app.getBootstrap",Parameters=new JObject()},1,out error) || error!="UI_BUSY")
            throw new InvalidOperationException("The active request escaped the count budget.");
        if(Admit(shell,new ModernUiRequest {Id="count-0",Method="app.getBootstrap",Parameters=new JObject()},1,out error) || error!="DUPLICATE_REQUEST")
            throw new InvalidOperationException("An active duplicate request was admitted.");
        clear.Invoke(shell,null); release.Invoke(shell,new object[]{active});
        for(int i=0;i<8;i++)
            if(!Admit(shell,new ModernUiRequest {Id="chars-"+i,Method="app.getBootstrap",Parameters=new JObject()},256*1024,out error))
                throw new InvalidOperationException("The request character budget rejected a bounded prefix.");
        active=queue.Dequeue();
        if(Admit(shell,new ModernUiRequest {Id="char-overflow",Method="app.getBootstrap",Parameters=new JObject()},1,out error) || error!="UI_BUSY")
            throw new InvalidOperationException("The active request escaped the character budget.");
        clear.Invoke(shell,null); release.Invoke(shell,new object[]{active});
        if((int)typeof(ModernShellHost).GetField("outstandingRequestCount",hidden).GetValue(shell)!=0
            || (int)typeof(ModernShellHost).GetField("outstandingRequestCharacters",hidden).GetValue(shell)!=0)
            throw new InvalidOperationException("Request cleanup leaked admission capacity.");
        int invocations=application.InvocationCount;
        var expired=new ModernUiRequest {Id="expired-probe",Method="app.getBootstrap",Parameters=new JObject(),PerformanceOwner=Grimoire.Utils.PerformanceCapture.ActiveShellCapture};
        if(!Admit(shell,expired,1,out error)) throw new InvalidOperationException("The expiry fixture could not admit its request.");
        expired.AdmissionTimestamp=Stopwatch.GetTimestamp()-10*Stopwatch.Frequency;
        typeof(ModernShellHost).GetMethod("ScheduleRequestDispatch",hidden).Invoke(shell,null);
        Stopwatch deadline=Stopwatch.StartNew();
        while((int)typeof(ModernShellHost).GetField("outstandingRequestCount",hidden).GetValue(shell)!=0 && deadline.ElapsedMilliseconds<OperationTimeoutMilliseconds)
        {Application.DoEvents();Thread.Sleep(1);}
        if(application.InvocationCount!=invocations || expired.AdmissionAccounted)
            throw new InvalidOperationException("Expired queued work executed or retained its admission slot.");
        Console.WriteLine("PASS: request count/character budgets include active work, duplicate IDs and bounded cleanup.");
    }

    private static void AssertFairBurst(Form form, ModernShellHost shell, WebView2 browser, SmokeApplication application, string page, Grimoire.Utils.PerformanceCapture capture)
    {
        var hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        using(var bridge=new client::Grimoire.Clients.RuffleFlashBridge(new NativeFrameHost(shell),"synthetic-fair-scheduling",0))
        using(var session=new client::Grimoire.Clients.ClientSession("Synthetic fair scheduling",bridge))
        {
            string token=(string)typeof(client::Grimoire.Clients.RuffleFlashBridge).GetField("notificationToken",hidden).GetValue(bridge);
            object host=typeof(client::Grimoire.Clients.RuffleFlashBridge).GetField("hostObject",hidden).GetValue(bridge);
            int start=page.IndexOf("    const notificationConfig",StringComparison.Ordinal),end=page.IndexOf("    window.RufflePlayer =",start,StringComparison.Ordinal);
            string sender=page.Substring(start,end-start).Replace("__NOTIFICATION_CONFIG__",new JObject { ["protocol"]=1,["token"]=token }.ToString(Formatting.None));
            using(var fixture=new LoopbackPageHost("fairsharedframe1234","<!doctype html><script>const host=()=>window.chrome.webview.hostObjects.sync.grimoire;"+sender
                +"window.grimoireSmokeValue='42';window.grimoireInvoke=()=>JSON.stringify({ok:true,value:37});</script>"))
            using(IRuffleFrame frame=WaitForTask(shell.AttachRuffleFrameAsync("fair-scheduling-frame",session.Id.ToString("D"),new Uri(fixture.PageUrl),host),OperationTimeoutMilliseconds,"Fairness frame attachment"))
            {
                WaitForFrameValue(frame,OperationTimeoutMilliseconds);
                typeof(client::Grimoire.Clients.RuffleFlashBridge).GetField("sharedFrame",hidden).SetValue(bridge,new NativeFrame(frame));
                typeof(client::Grimoire.Clients.RuffleFlashBridge).GetField("navigationReady",hidden).SetValue(bridge,true);
                typeof(client::Grimoire.Clients.RuffleFlashBridge).GetField("<IsGameReady>k__BackingField",hidden).SetValue(bridge,true);
                int callbacks=0; bool callbackOverlap=false; bool callbackFailure=false;
                application.FairCallbackCount=()=>callbacks;
                bridge.FlashCall+=(control,name,args)=> {
                    if(name!="debug" || Convert.ToInt32(args[0])!=callbacks) callbackFailure=true;
                    if(callbacks==0) application.HeldAction.TrySetResult(new JObject { ["accepted"]=true });
                    if(callbacks==512 && bridge.Call<int>("synthetic",new object[0])!=37) callbackFailure=true;
                    callbacks++;
                    if(application.FairActions>0 && application.FairActions<63) callbackOverlap=true;
                    Stopwatch work=Stopwatch.StartNew(); while(work.ElapsedMilliseconds<1) Thread.SpinWait(50);
                };
                ExecuteScript(browser,"window.__fairResponses=[];window.__fairAnonymous=0;window.chrome.webview.addEventListener('message',e=>{if(e.data?.id?.startsWith('fair-'))window.__fairResponses.push({id:e.data.id,ok:e.data.ok,code:e.data.error?.code,retryable:e.data.error?.retryable});if(e.data?.error?.code==='DUPLICATE_REQUEST')window.__fairAnonymous++;});",OperationTimeoutMilliseconds);
                application.HeldAction=new TaskCompletionSource<JToken>(); application.HeldInvoked=false;
                ExecuteScript(browser,"window.chrome.webview.postMessage({protocol:'1.0',id:'fair-held',method:'location.refresh',params:{sessionId:'"+session.Id+"',smoke:true}});",OperationTimeoutMilliseconds);
                Stopwatch wait=Stopwatch.StartNew();
                while(!application.HeldInvoked && wait.ElapsedMilliseconds<OperationTimeoutMilliseconds) {Application.DoEvents();Thread.Sleep(1);}
                if(!application.HeldInvoked) throw new InvalidOperationException("The fairness admission barrier did not start.");
                ExecuteScript(browser,"for(let i=0;i<80;i++)window.chrome.webview.postMessage({protocol:'1.0',id:'fair-'+i,method:'app.getBootstrap',params:{fair:i}});window.chrome.webview.postMessage({protocol:'1.0',id:'fair-0',method:'app.getBootstrap',params:{fair:0}});",OperationTimeoutMilliseconds);
                wait.Restart(); JObject admission=null;
                while(wait.ElapsedMilliseconds<OperationTimeoutMilliseconds)
                {
                    admission=JObject.Parse(JsonConvert.DeserializeObject<string>(ExecuteScript(browser,"JSON.stringify({responses:window.__fairResponses,duplicates:window.__fairAnonymous})",OperationTimeoutMilliseconds)));
                    if(((JArray)admission["responses"]).Count==17 && admission.Value<int>("duplicates")==1) break;
                    Application.DoEvents();Thread.Sleep(1);
                }
                if(admission==null || ((JArray)admission["responses"]).Count!=17 || application.FairActions!=0 || admission.Value<int>("duplicates")!=1)
                    throw new InvalidOperationException("Shell admission did not reject excess/duplicate work before execution.");
                foreach(JObject response in admission["responses"])
                    if(response.Value<bool>("ok") || response.Value<string>("code")!="UI_BUSY" || !response.Value<bool>("retryable"))
                        throw new InvalidOperationException("Overload did not return a retryable busy response.");
                int ticks=0;
                using(var heartbeat=new System.Windows.Forms.Timer {Interval=10})
                {
                    heartbeat.Tick+=(tickSender,args)=>ticks++; heartbeat.Start();
                    Task burst=frame.ExecuteScriptAsync("for(let i=0;i<512;i++)window.debug(i);");
                    WaitForTask(burst,OperationTimeoutMilliseconds,"Fairness notification burst");
                    wait.Restart();
                    while((callbacks<512 || application.FairActions<63) && wait.ElapsedMilliseconds<OperationTimeoutMilliseconds) {Application.DoEvents();Thread.Sleep(1);}
                }
                if(callbacks!=512 || application.FairActions!=63 || callbackFailure || !callbackOverlap || !application.FairOverlap || ticks<3)
                    throw new InvalidOperationException("Shared-shell fairness failed: callbacks="+callbacks+", actions="+application.FairActions+", callbackError="+callbackFailure+", callbackOverlap="+callbackOverlap+", actionOverlap="+application.FairOverlap+", ticks="+ticks+".");
                wait.Restart(); JArray responses=null;
                while(wait.ElapsedMilliseconds<OperationTimeoutMilliseconds)
                {
                    responses=JArray.Parse(JsonConvert.DeserializeObject<string>(ExecuteScript(browser,"JSON.stringify(window.__fairResponses.filter(x=>x.ok).map(x=>x.id))",OperationTimeoutMilliseconds)));
                    if(responses.Count==64) break;
                    Application.DoEvents();Thread.Sleep(1);
                }
                if(responses==null || responses.Count!=64 || responses[0].Value<string>()!="fair-held")
                    throw new InvalidOperationException("The accepted shell response prefix was incomplete.");
                for(int i=0;i<63;i++) if(responses[i+1].Value<string>()!="fair-"+i) throw new InvalidOperationException("Shell FIFO responses changed order.");
                WaitForTask(frame.ExecuteScriptAsync("window.debug(512);"),OperationTimeoutMilliseconds,"Shared callback re-entry probe");
                wait.Restart();
                while(callbacks<513 && wait.ElapsedMilliseconds<OperationTimeoutMilliseconds) {Application.DoEvents();Thread.Sleep(1);}
                if(callbacks!=513 || callbackFailure) throw new InvalidOperationException("Shared native callback re-entry changed order or return values.");
                JObject metrics=(JObject)capture.Snapshot()["metrics"];
                if(metrics["ShellSchedulingYields"].Value<long>("sum")<16 || metrics["ShellStateCoalesced"].Value<long>("sum")==0
                    || metrics["ShellOutstandingUtf16Chars"].Value<double>("max")>ModernShellHost.MaximumOutstandingCharacters)
                    throw new InvalidOperationException("Yield/coalescing diagnostics or admission bounds failed.");
                application.FairCallbackCount=null;
                shell.DetachRuffleFrame("fair-scheduling-frame");
            }
        }
        Console.WriteLine("PASS: bounded IPC overload responses, duplicate protection, fair shell/native Ruffle progress, FIFO callbacks/responses and UI ticks.");
    }

    private sealed class NativeFrameHost : client::Grimoire.Clients.IRuffleFrameHost
    {
        private readonly ModernShellHost shell;
        internal NativeFrameHost(ModernShellHost shell) {this.shell=shell;}
        public Control InvocationControl=>shell.InvocationControl;
        public async Task<client::Grimoire.Clients.IRuffleFrame> AttachRuffleFrameAsync(string name,string id,Uri source,object host)
        {return new NativeFrame(await shell.AttachRuffleFrameAsync(name,id,source,host));}
        public void DetachRuffleFrame(string name) {shell.DetachRuffleFrame(name);}
    }
    private sealed class NativeFrame : client::Grimoire.Clients.IRuffleFrame
    {
        private readonly IRuffleFrame frame;
        internal NativeFrame(IRuffleFrame frame) {this.frame=frame;}
        public event Action<Exception> Failed {add {frame.Failed+=value;} remove {frame.Failed-=value;}}
        public Task<string> ExecuteScriptAsync(string script) {return frame.ExecuteScriptAsync(script);}
        public void Dispose() {frame.Dispose();}
    }

    private static void WaitForFrameValue(IRuffleFrame frame, int timeoutMilliseconds)
    {
        Stopwatch timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < timeoutMilliseconds)
        {
            string encoded = WaitForTask(
                frame.ExecuteScriptAsync("window.grimoireSmokeValue"),
                timeoutMilliseconds,
                "Shared Ruffle frame preflight");
            string value = JsonConvert.DeserializeObject<string>(encoded);
            if (value == "42")
                return;
            Application.DoEvents();
            Thread.Sleep(10);
        }
        throw new TimeoutException("The shared Ruffle frame did not finish navigating.");
    }

    private static void AssertUntrustedRequestRejected(
        Form form,
        WebView2 trustedBrowser,
        ModernShellHost shell,
        SmokeApplication application,
        string untrustedUrl)
    {
        MethodInfo handler = typeof(ModernShellHost).GetMethod(
            "CoreWebView2_WebMessageReceived", BindingFlags.Instance | BindingFlags.NonPublic);
        FieldInfo queueField = typeof(ModernShellHost).GetField(
            "pendingRequests", BindingFlags.Instance | BindingFlags.NonPublic);
        if (handler == null || queueField == null)
            throw new InvalidOperationException("The Modern UI request boundary was not found.");
        const string requestJson = "{\"protocol\":\"1.0\",\"id\":\"untrusted-smoke\",\"method\":\"app.getBootstrap\",\"params\":{}}";
        ModernUiRequest request;
        JObject error;
        if (!ModernUiProtocol.TryParseRequest(requestJson, out request, out error))
            throw new InvalidOperationException("The negative-origin probe must use an otherwise valid request.");

        // A separate surface supplies real WebMessageReceived arguments from a
        // disallowed origin without bypassing the trusted browser's navigation guard.
        using (WebView2 untrustedBrowser = new WebView2 { Width = 1, Height = 1 })
        {
            form.Controls.Add(untrustedBrowser);
            WaitForTask(
                untrustedBrowser.EnsureCoreWebView2Async(trustedBrowser.CoreWebView2.Environment),
                OperationTimeoutMilliseconds,
                "Untrusted fixture browser creation");
            TaskCompletionSource<bool> navigated = new TaskCompletionSource<bool>();
            untrustedBrowser.NavigationCompleted += delegate(object sender, CoreWebView2NavigationCompletedEventArgs e)
            {
                if (e.IsSuccess)
                    navigated.TrySetResult(true);
                else
                    navigated.TrySetException(new InvalidOperationException("The untrusted fixture could not load."));
            };
            untrustedBrowser.CoreWebView2.Navigate(untrustedUrl);
            WaitForTask(navigated.Task, OperationTimeoutMilliseconds, "Untrusted fixture navigation");

            TaskCompletionSource<bool> rejected = new TaskCompletionSource<bool>();
            untrustedBrowser.CoreWebView2.WebMessageReceived += delegate(object sender, CoreWebView2WebMessageReceivedEventArgs e)
            {
                try
                {
                    if (e.Source != untrustedUrl)
                        throw new InvalidOperationException("The negative-origin probe used an unexpected source.");
                    if (((ICollection)queueField.GetValue(shell)).Count != 0)
                        throw new InvalidOperationException("The shell request queue was not empty before the origin probe.");
                    int previousInvocations = application.InvocationCount;
                    handler.Invoke(shell, new object[] { sender, e });
                    // Check synchronously, before any accepted request could drain.
                    if (((ICollection)queueField.GetValue(shell)).Count != 0
                        || application.InvocationCount != previousInvocations)
                        throw new InvalidOperationException("The shell accepted a request from an untrusted origin.");
                    rejected.TrySetResult(true);
                }
                catch (Exception exception)
                {
                    rejected.TrySetException(exception);
                }
            };
            ExecuteScript(untrustedBrowser,
                "window.chrome.webview.postMessage(" + requestJson + ");",
                OperationTimeoutMilliseconds);
            WaitForTask(rejected.Task, OperationTimeoutMilliseconds, "Untrusted-origin rejection");
        }
        Console.WriteLine("PASS: the production shell rejects requests from the loopback fixture origin.");
    }

    private static T WaitForTask<T>(Task<T> task, int timeoutMilliseconds, string operation)
    {
        Stopwatch timer = Stopwatch.StartNew();
        while (!task.IsCompleted && timer.ElapsedMilliseconds < timeoutMilliseconds)
        {
            Application.DoEvents();
            Thread.Sleep(1);
        }
        if (!task.IsCompleted)
            throw new TimeoutException(operation + " timed out.");
        return task.GetAwaiter().GetResult();
    }

    private static void WaitForTask(Task task, int timeoutMilliseconds, string operation)
    {
        Stopwatch timer = Stopwatch.StartNew();
        while (!task.IsCompleted && timer.ElapsedMilliseconds < timeoutMilliseconds)
        {
            Application.DoEvents();
            Thread.Sleep(1);
        }
        if (!task.IsCompleted)
            throw new TimeoutException(operation + " timed out.");
        task.GetAwaiter().GetResult();
    }

    private sealed class SmokeApplication : IModernUiApplication, IAsyncModernUiApplication
    {
        public IRuffleFrame Frame { private get; set; }

        public string FrameResult { get; private set; }

        public int InvocationCount { get; private set; }
        public int AsyncFrameCalls { get; private set; }
        public TaskCompletionSource<JToken> HeldAction;
        public bool HeldInvoked;
        public CancellationToken HeldToken;
        public int FairActions;
        public bool FairOverlap;
        public Func<int> FairCallbackCount;

        public JObject GetBootstrap()
        {
            return new JObject { ["smoke"] = true };
        }

        public async Task<JToken> InvokeAsync(string method, JObject parameters, CancellationToken cancellation)
        {
            if(method=="location.refresh" && parameters?["smoke"]?.Value<bool>()==true)
            {
                HeldInvoked=true; HeldToken=cancellation;
                JToken result=await HeldAction.Task; cancellation.ThrowIfCancellationRequested(); return result;
            }
            if (method == "options.toggle" && parameters?["smoke"]?.Value<bool>() == true)
            {
                InvocationCount++;
                AsyncFrameCalls++;
                string encoded = await Frame.ExecuteScriptAsync("window.grimoireSmokeValue");
                cancellation.ThrowIfCancellationRequested();
                FrameResult = JsonConvert.DeserializeObject<string>(encoded);
                return new JObject { ["success"] = true };
            }
            return Invoke(method, parameters);
        }

        public JToken Invoke(string method, JObject parameters)
        {
            InvocationCount++;
            if(parameters?["fair"]!=null)
            {
                if(parameters.Value<int>("fair")!=FairActions) throw new InvalidOperationException("Fair actions changed order.");
                FairActions++;
                if(FairCallbackCount!=null && FairCallbackCount()>0 && FairCallbackCount()<512) FairOverlap=true;
                Stopwatch work=Stopwatch.StartNew(); while(work.ElapsedMilliseconds<1) Thread.SpinWait(50);
                return new JObject { ["accepted"]=true };
            }
            if (method == "app.getBootstrap")
                return GetBootstrap();
            if (method == "options.toggle" && parameters?["smoke"]?.Value<bool>() == true)
            {
                if (Frame == null)
                    throw new InvalidOperationException("The Modern Ruffle frame is not attached.");
                Task<string> task = Frame.ExecuteScriptAsync("window.grimoireSmokeValue");
                string encoded = WaitForTask(task, 2000, "Shared Ruffle frame callback");
                FrameResult = JsonConvert.DeserializeObject<string>(encoded);
                return new JObject { ["success"] = true };
            }
            return new JObject { ["success"] = true };
        }
    }

    private sealed class LoopbackPageHost : IDisposable
    {
        private readonly TcpListener listener;
        private readonly Thread worker;
        private volatile bool disposed;

        private readonly string page;

        public LoopbackPageHost(string token, string page)
        {
            this.page = page ?? throw new ArgumentNullException(nameof(page));
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            PageUrl = "http://127.0.0.1:" + port + "/" + token + "/index.html";
            worker = new Thread(Run) { IsBackground = true, Name = "ModernRuffleSmokeHost" };
            worker.Start();
        }

        public string PageUrl { get; }

        private void Run()
        {
            while (!disposed)
            {
                try
                {
                    using (TcpClient client = listener.AcceptTcpClient())
                    using (NetworkStream stream = client.GetStream())
                    {
                        ReadHeaders(stream);
                        byte[] body = Encoding.UTF8.GetBytes(page);
                        byte[] header = Encoding.ASCII.GetBytes(
                            "HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: "
                            + body.Length
                            + "\r\nConnection: close\r\n\r\n");
                        stream.Write(header, 0, header.Length);
                        stream.Write(body, 0, body.Length);
                    }
                }
                catch (SocketException)
                {
                    if (!disposed)
                        throw;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (IOException)
                {
                    if (disposed)
                        return;
                }
            }
        }

        private static void ReadHeaders(Stream stream)
        {
            int matched = 0;
            while (matched < 4)
            {
                int value = stream.ReadByte();
                if (value < 0)
                    return;
                byte expected = matched == 0 || matched == 2 ? (byte)'\r' : (byte)'\n';
                matched = value == expected ? matched + 1 : 0;
            }
        }

        public void Dispose()
        {
            disposed = true;
            listener.Stop();
            if (worker.IsAlive)
                worker.Join(1000);
        }
    }
}
