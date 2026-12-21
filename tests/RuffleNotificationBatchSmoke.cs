using Grimoire.Clients;
using Grimoire.Utils;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

internal static class RuffleNotificationBatchSmoke
{
    private static readonly BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void Assert(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    private static string Token(RuffleFlashBridge bridge) { return (string)typeof(RuffleFlashBridge).GetField("notificationToken",Hidden).GetValue(bridge); }
    private static object Call(RuffleFlashBridge bridge,string name,params object[] args) { return typeof(RuffleFlashBridge).GetMethod(name,Hidden).Invoke(bridge,args); }
    private static string Batch(string token,long first,params string[] args)
    {
        JArray entries=new JArray(); foreach(string value in args) entries.Add(new JObject(new JProperty("name","debug"),new JProperty("args",value)));
        return new JObject(new JProperty("protocol",1),new JProperty("token",token),new JProperty("first",first),new JProperty("delayMs",0),new JProperty("entries",entries)).ToString(Newtonsoft.Json.Formatting.None);
    }
    private static bool Send(RuffleFlashBridge bridge,string json) { return JObject.Parse((string)Call(bridge,"DispatchNotifications",json)).Value<bool>("accepted"); }
    private static void Pump(Func<bool> done)
    {
        Stopwatch timer=Stopwatch.StartNew(); while(!done() && timer.ElapsedMilliseconds<5000) { Application.DoEvents(); Thread.Sleep(1); }
        Assert(done(),"The bounded notification drain did not finish.");
    }
    [STAThread]
    private static int Main()
    {
        try
        {
            Application.EnableVisualStyles();
            using(Form host=new Form {ShowInTaskbar=false,Left=-32000,Top=-32000,StartPosition=FormStartPosition.Manual,Width=320,Height=240})
            using(RuffleFlashBridge first=new RuffleFlashBridge())
            using(RuffleFlashBridge second=new RuffleFlashBridge())
            using(ClientSession owner=new ClientSession("Synthetic ordered callbacks",first))
            using(ClientSession otherOwner=new ClientSession("Synthetic independent callbacks",second))
            {
                host.Controls.Add(first.HostControl); host.Controls.Add(second.HostControl); host.Show();
                string token=Token(first), other=Token(second);
                Assert(Call(first,"GetNotificationProtocol",token)!=null && Call(second,"GetNotificationProtocol",other)!=null,"The batch protocol did not negotiate.");
                var seen=new List<string>(); int otherCount=0;
                var pluginSeen=new List<string>();
                Grimoire.Tools.FlashCallHandler plugin = (control,name,values) => {
                    if(ClientSessionContext.Current == owner) pluginSeen.Add(name+":"+values[0]);
                    else Assert(ClientSessionContext.Current == otherOwner,"A plugin callback lost its owning session.");
                };
                Grimoire.Tools.Flash.FlashCall += plugin;
                try
                {
                first.FlashCall+=(control,name,values)=>seen.Add(name+":"+values[0]); second.FlashCall+=(control,name,values)=>otherCount++;
                Assert(!Send(first,Batch(other,1,"[\"stale\"]")),"Another document's batch was admitted.");
                Call(first,"ReportNotificationFailure",other);
                Assert(!Send(first,"{}") && !Send(first,"not-json"),"A malformed envelope was admitted.");
                JObject nullEntry=JObject.Parse(Batch(token,1,"[0]")); nullEntry["entries"][0]=JValue.CreateNull();
                Assert(!Send(first,nullEntry.ToString()),"A null entry was admitted.");
                Assert(Send(first,Batch(token,1,"[0]","[1]")),"A valid notification prefix was rejected.");
                Call(first,"Dispatch","openWebsite","[\"synthetic\"]");
                Assert(Send(first,Batch(token,3,"[2]")),"A subsequent ordered batch was rejected.");
                Assert(Send(second,Batch(other,1,"[9]")),"Another client's independent sequence was rejected.");
                Pump(()=>seen.Count==4 && otherCount==1);
                Assert(string.Join(",",seen)=="debug:0,debug:1,openWebsite:synthetic,debug:2","Mixed control/notification FIFO order changed.");
                Assert(string.Join(",",pluginSeen)==string.Join(",",seen),"Plugin event names, argument values or ordering changed.");
                JObject invalid=JObject.Parse(Batch(token,4,"[3]","[4]")); invalid["entries"][1]["name"]="modifyServers";
                Assert(!Send(first,invalid.ToString()),"A return-bearing callback entered a notification batch.");
                Assert(Send(first,Batch(token,4,"[5]")),"Invalid-tail rejection partially advanced the sequence.");
                Pump(()=>seen.Count==5);
                Assert(!Send(first,Batch(token,4,"[5]")),"A duplicate sequence was replayed.");
                Pump(()=> (bool)typeof(RuffleFlashBridge).GetField("notificationFaulted",Hidden).GetValue(first));
                Assert(Send(second,Batch(other,2,"[10]")),"One stream fault contaminated another client.");
                Pump(()=>otherCount==2);
                first.Dispose(); Assert(!Send(first,Batch(token,5,"[6]")),"Disposed delivery was admitted.");
                }
                finally { Grimoire.Tools.Flash.FlashCall -= plugin; }
            }
            using(Form host=new Form {ShowInTaskbar=false,Left=-32000,Top=-32000,StartPosition=FormStartPosition.Manual,Width=320,Height=240})
            using(RuffleFlashBridge bridge=new RuffleFlashBridge())
            using(ClientSession session=new ClientSession("Synthetic notification limits",bridge))
            {
                host.Controls.Add(bridge.HostControl); host.Show(); session.GameState.IsLoggedIn=true; session.Performance.Begin();
                string token=Token(bridge); Call(bridge,"GetNotificationProtocol",token);
                // Hold drain scheduling while filling the real retained-character budget.
                typeof(RuffleFlashBridge).GetField("scriptInvocationInProgress",Hidden).SetValue(bridge,true);
                string large="[\""+new string('x',4*1024*1024-4)+"\"]";
                Assert(Send(bridge,Batch(token,1,large)) && Send(bridge,Batch(token,2,large)),"An existing-limit large single entry was rejected.");
                Assert(!Send(bridge,Batch(token,3,"[0]")),"The retained-character budget was exceeded.");
                bool reloadRejected=false;
                try { bridge.LoadMovie(new byte[] { 0 }); } catch(InvalidOperationException) { reloadRejected=true; }
                Assert(reloadRejected,"A reload bypassed a fault before posted cancellation ran.");
                Pump(()=>session.LifetimeToken.IsCancellationRequested);
                Assert(session.State==ClientSessionState.Faulted && !session.GameState.IsLoggedIn,"Transport overload did not terminate its owning session's work.");
                session.Performance.End(); string report=session.Performance.Snapshot().ToString();
                Assert(!report.Contains(token),"A document token entered the aggregate report.");
                Assert(session.Performance.Snapshot()["metrics"]["NotificationDiscardedOnFault"].Value<double>("sum")==2,"Terminal pending callbacks were not accounted for.");
            }
            using(Form host=new Form {ShowInTaskbar=false,Left=-32000,Top=-32000,StartPosition=FormStartPosition.Manual})
            using(RuffleFlashBridge bridge=new RuffleFlashBridge())
            {
                host.Controls.Add(bridge.HostControl); host.Show(); string token=Token(bridge); Call(bridge,"GetNotificationProtocol",token);
                typeof(RuffleFlashBridge).GetField("scriptInvocationInProgress",Hidden).SetValue(bridge,true);
                string[] entries=new string[32]; for(int i=0;i<entries.Length;i++) entries[i]="[0]";
                for(int first=1;first<=4096;first+=32) Assert(Send(bridge,Batch(token,first,entries)),"The callback count budget rejected a bounded prefix.");
                Assert(!Send(bridge,Batch(token,4097,"[0]")),"The callback count budget was exceeded.");
            }
            using(Form host=new Form {ShowInTaskbar=false,Left=-32000,Top=-32000,StartPosition=FormStartPosition.Manual})
            using(RuffleFlashBridge bridge=new RuffleFlashBridge())
            {
                host.Controls.Add(bridge.HostControl); host.Show(); string token=Token(bridge); Call(bridge,"GetNotificationProtocol",token);
                Assert(!Send(bridge,Batch(token,2,"[0]")),"A sequence gap was admitted.");
                Assert(!Send(bridge,Batch(token,1,"[0]")),"A sequence-gap fault was silently recovered.");
            }
            Console.WriteLine("PASS: atomic bounded admission, FIFO/control ordering, sequence/session/document isolation, terminal overflow, disposal and diagnostic privacy.");
            return 0;
        }
        catch(Exception exception) { Console.Error.WriteLine(exception.GetBaseException().Message); return 1; }
    }
}
