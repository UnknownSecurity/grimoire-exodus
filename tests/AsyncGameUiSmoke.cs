using Grimoire.Clients;
using Grimoire.Game.Data;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class AsyncGameUiSmoke
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void Assert(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    private static Task<string> NativeCall(RuffleFlashBridge bridge, string name, CancellationToken token, params object[] arguments)
    {
        return (Task<string>)typeof(RuffleFlashBridge).GetMethod("CallAsync", Hidden).MakeGenericMethod(typeof(string))
            .Invoke(bridge,new object[] { name,token,false,arguments });
    }
    private static async Task Cancelled(Task task)
    {
        try { await task; } catch(OperationCanceledException) { return; }
        throw new InvalidOperationException("A cancelled operation returned a usable result.");
    }
    private static async Task Failed(Task task)
    {
        try { await task; } catch(InvalidOperationException) { return; } catch(TimeoutException) { return; }
        throw new InvalidOperationException("An operation exceeded its admission policy.");
    }
    [STAThread]
    private static int Main()
    {
        int result=1;
        Application.EnableVisualStyles();
        using(var form=new Form {ShowInTaskbar=false,Left=-32000,Top=-32000,StartPosition=FormStartPosition.Manual,Width=960,Height=620})
        {
            form.Shown+=async delegate {
                try { await Run(form); Console.WriteLine("PASS: async UI yielding, FIFO compatibility, bounds, cancellation, terminal deadlines, late results and stale UI/session isolation."); result=0; }
                catch(Exception exception) { Console.Error.WriteLine(exception.GetBaseException()); }
                finally { form.Close(); }
            };
            Application.Run(form);
        }
        return result;
    }

    private static async Task Run(Form form)
    {
        int uiThread=Thread.CurrentThread.ManagedThreadId, beats=0;
        using(var heartbeat=new System.Windows.Forms.Timer {Interval=10})
        {
            heartbeat.Tick+=(sender,args)=>beats++; heartbeat.Start();
            var order=new List<string>(); var first=new TaskCompletionSource<string>();
            using(var cancellation=new CancellationTokenSource())
            using(var queue=new RuffleInvocationQueue(form,e=>{throw new InvalidOperationException("Unexpected terminal failure.");},null))
            {
                Task<string> a=queue.Enqueue(10,()=> {Assert(Thread.CurrentThread.ManagedThreadId==uiThread,"A script escaped its UI thread."); order.Add("a");return first.Task;},()=>{},cancellation.Token);
                Task<string> b=queue.Enqueue(10,()=>{order.Add("b");return Task.FromResult("b");},()=>{},CancellationToken.None);
                await Task.Delay(100);
                Assert(beats>=3 && order.Count==1,"An awaited invocation blocked UI ticks or overlapped another script.");
                cancellation.Cancel(); await Cancelled(a); await Task.Delay(20);
                Assert(order.Count==1 && !b.IsCompleted,"Caller cancellation released an issued script's lane.");
                first.SetResult("late"); Assert(await b=="b" && string.Join(",",order)=="a,b","FIFO order changed after cancellation.");
                using(var cancelled=new CancellationTokenSource())
                {
                    cancelled.Cancel(); int issued=0;
                    await Cancelled(queue.Enqueue(1,()=>{issued++;return Task.FromResult("");},()=>{},cancelled.Token));
                    Assert(issued==0,"Cancelled queued work was issued.");
                }
            }
        }
        using(var queue=new RuffleInvocationQueue(form,e=>{},null))
        {
            var calls=new List<Task<string>>();
            for(int i=0;i<32;i++) calls.Add(queue.Enqueue(1,()=>Task.FromResult("x"),()=>{},CancellationToken.None));
            await Failed(queue.Enqueue(1,()=>Task.FromResult("overflow"),()=>{},CancellationToken.None));
            foreach(var call in calls) await call;
        }
        using(var queue=new RuffleInvocationQueue(form,e=>{},null))
        {
            Task<string> a=queue.Enqueue(8*1024*1024,()=>Task.FromResult("a"),()=>{},CancellationToken.None);
            Task<string> b=queue.Enqueue(8*1024*1024,()=>Task.FromResult("b"),()=>{},CancellationToken.None);
            await Failed(queue.Enqueue(1,()=>Task.FromResult("overflow"),()=>{},CancellationToken.None));
            await a; await b;
        }
        int terminal=0, tailIssued=0; var abandoned=new TaskCompletionSource<string>();
        using(var queue=new RuffleInvocationQueue(form,e=>terminal++,null,60))
        {
            Task<string> a=queue.Enqueue(1,()=>abandoned.Task,()=>{},CancellationToken.None);
            Task<string> b=queue.Enqueue(1,()=>{tailIssued++;return Task.FromResult("tail");},()=>{},CancellationToken.None);
            await Failed(a); await Failed(b); await Task.Delay(40);
            Assert(terminal==1 && tailIssued==0,"An issued timeout allowed a following command or did not fault once.");
            abandoned.SetResult("ignored");
            await Failed(queue.Enqueue(1,()=>Task.FromResult("retry"),()=>{},CancellationToken.None));
        }
        int expiredIssued=0;
        using(var queue=new RuffleInvocationQueue(form,e=>terminal++,null,40))
        {
            Task<string> expired=queue.Enqueue(1,()=>{expiredIssued++;return Task.FromResult("expired");},()=>{},CancellationToken.None);
            Thread.Sleep(80); // Deliberately delay dispatch: expired work must never issue later.
            await Failed(expired); await Task.Delay(20);
            Assert(expiredIssued==0,"An admission deadline did not prevent late issuance.");
        }

        var frame=new FakeFrame(); var host=new FakeHost(form,frame);
        using(var bridge=new RuffleFlashBridge(host,"synthetic-async",0))
        using(var session=new ClientSession("Synthetic async UI",bridge,new Grimoire.Botting.Bot()))
        {
            typeof(RuffleFlashBridge).GetField("sharedFrame",Hidden).SetValue(bridge,frame);
            typeof(RuffleFlashBridge).GetField("navigationReady",Hidden).SetValue(bridge,true);
            typeof(RuffleFlashBridge).GetField("<IsGameReady>k__BackingField",Hidden).SetValue(bridge,true);
            session.GameState.IsLoggedIn=true;
            frame.Hold=new TaskCompletionSource<string>();
            Task<string> asynchronous=NativeCall(bridge,"async",CancellationToken.None);
            await Task.Delay(30);
            Task<string> synchronous=Task.Run(()=>bridge.Call<string>("sync",new object[0]));
            await Task.Delay(30); Assert(frame.Names.Count==1,"A legacy call overlapped asynchronous work.");
            frame.Hold.SetResult(FakeFrame.Response("async")); frame.Hold=null;
            Assert(await asynchronous=="async" && await synchronous=="sync","The compatibility adapter changed return values.");
            Assert(string.Join(",",frame.Names)=="async,sync","The compatibility adapter reordered mixed callers.");

            frame.Hold=new TaskCompletionSource<string>(); var blocked=frame.Hold;
            Task<string> blocker=NativeCall(bridge,"blocker",CancellationToken.None); await Task.Delay(20);
            Type contextType=typeof(RuffleFlashBridge).Assembly.GetType("Grimoire.Clients.GameBridgeOperationContext");
            int errors=0; bridge.FlashError+=(control,error,function,arguments)=>errors++;
            using(var oldRun=new CancellationTokenSource())
            {
                Task<string> stale;
                using((IDisposable)contextType.GetMethod("Push",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{oldRun.Token,session}))
                    stale=Task.Run(()=>bridge.Call<string>("stale-run",new object[0]));
                object[] arguments={"before"};
                Task<string> frozen=NativeCall(bridge,"frozen",CancellationToken.None,arguments); arguments[0]="after";
                await Task.Delay(20); oldRun.Cancel();
                Assert(await stale==null && errors==0,"Run cancellation became a bridge failure or returned a stale value.");
                frame.Hold=null; blocked.SetResult(FakeFrame.Response("blocker")); await blocker; await frozen;
                Assert(!frame.Names.Contains("stale-run") && frame.Arguments["frozen"][0].Value<string>()=="before","A stopped run issued queued work or queued arguments changed.");
            }

            frame.Hold=new TaskCompletionSource<string>(); var held=frame.Hold;
            Task<string> prior=NativeCall(bridge,"prior",CancellationToken.None); await Task.Delay(20);
            Task release=Task.Run(async ()=>{await Task.Delay(40); held.SetResult(FakeFrame.Response("prior"));});
            frame.Hold=null;
            Assert(bridge.Call<string>("ui-sync",new object[0])=="ui-sync","Legacy UI compatibility deadlocked behind asynchronous work.");
            await release; Assert(await prior=="prior","A pumped compatibility call corrupted its predecessor.");

            Type scopeType=typeof(RuffleFlashBridge).Assembly.GetType("Grimoire.Clients.GameUiReadOperation");
            bool current=true;
            IDisposable scope=(IDisposable)Activator.CreateInstance(scopeType,Hidden,null,new object[] {session,new Func<bool>(()=>current),CancellationToken.None},null);
            using(scope)
            {
                frame.Hold=new TaskCompletionSource<string>(); var readHold=frame.Hold;
                Task<string> read=(Task<string>)scopeType.GetMethod("ReadAsync",Hidden).MakeGenericMethod(typeof(string))
                    .Invoke(scope,new object[]{"Cell",new string[0]});
                await Task.Delay(20); current=false;
                readHold.SetResult(FakeFrame.Response("\"Enter\"")); frame.Hold=null;
                await Cancelled(read);
            }
            current=true;
            using((IDisposable)Activator.CreateInstance(scopeType,Hidden,null,new object[] {session,new Func<bool>(()=>true),CancellationToken.None},null))
            { /* A scope can end without issuing work. */ }
            IDisposable replaced=(IDisposable)Activator.CreateInstance(scopeType,Hidden,null,new object[] {session,new Func<bool>(()=>true),CancellationToken.None},null);
            using(replaced)
            {
                frame.Hold=new TaskCompletionSource<string>(); var readHold=frame.Hold;
                Task<string> read=(Task<string>)scopeType.GetMethod("ReadAsync",Hidden).MakeGenericMethod(typeof(string))
                    .Invoke(replaced,new object[]{"Cell",new string[0]});
                await Task.Delay(20);
                session.BotEngine.Configuration=new Grimoire.Botting.Configuration();
                await Cancelled(read); frame.Hold=null; readHold.SetResult(FakeFrame.Response("\"Enter\""));
                await Task.Delay(20);
            }
            using(var cancel=new CancellationTokenSource())
            {
                frame.Hold=new TaskCompletionSource<string>(); var late=frame.Hold;
                Task<string> read=NativeCall(bridge,"close",cancel.Token); await Task.Delay(20);
                bridge.Dispose(); await Cancelled(read);
                late.SetResult(FakeFrame.Response("ignored")); frame.Hold=null; await Task.Delay(20);
                Assert(session.State!=ClientSessionState.Ready,"A late result resurrected a disposed bridge.");
            }
        }
    }

    private sealed class FakeHost : IRuffleFrameHost
    {
        private readonly FakeFrame frame;
        public FakeHost(Control control,FakeFrame frame) {InvocationControl=control;this.frame=frame;}
        public Control InvocationControl {get;private set;}
        public Task<IRuffleFrame> AttachRuffleFrameAsync(string name,string id,Uri source,object host) {return Task.FromResult<IRuffleFrame>(frame);}
        public void DetachRuffleFrame(string name) { }
    }
    private sealed class FakeFrame : IRuffleFrame
    {
        public event Action<Exception> Failed;
        internal readonly List<string> Names=new List<string>();
        internal readonly Dictionary<string,JArray> Arguments=new Dictionary<string,JArray>();
        internal TaskCompletionSource<string> Hold;
        internal static string Response(string value) {return JsonConvert.SerializeObject(new JObject { ["ok"]=true,["value"]=value }.ToString(Formatting.None));}
        public Task<string> ExecuteScriptAsync(string script)
        {
            string envelope=JsonConvert.DeserializeObject<string>(script.Substring("window.grimoireInvoke(".Length,script.Length-"window.grimoireInvoke(".Length-2));
            JObject data=JObject.Parse(envelope); string name=data.Value<string>("name"); Names.Add(name); Arguments[name]=(JArray)data["args"];
            return Hold==null?Task.FromResult(Response(name)):Hold.Task;
        }
        public void Dispose() { }
    }
}
