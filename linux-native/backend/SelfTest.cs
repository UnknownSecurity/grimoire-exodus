using Grimoire.Botting;
using Newtonsoft.Json.Linq;

namespace Grimoire.Native;

public static class SelfTest
{
    private static void Assert(bool value,string label){if(!value)throw new InvalidOperationException("FAIL: "+label);}
    private static string Document(params (string type,object data)[] commands)=>new JObject{
        ["$type"]="Grimoire.Botting.Configuration, Grimoire",["BotDelay"]=0,
        ["Commands"]=new JArray(commands.Select(command=>{var item=new JObject{["$type"]="Grimoire.Botting.Commands."+command.type+", Grimoire"};item.Merge(JObject.FromObject(command.data));return item;}))}.ToString();
    public static async Task Run(string root)
    {
        var legacy=BotDocument.Load(await File.ReadAllTextAsync(Path.Combine(root,"shared/fixtures/gbot/v1/legacy-delay.gbot")));
        Assert(legacy.Commands.Count==1&&((NativeCommand)legacy.Commands[0]).Data["Delay"].Value<int>()==321,"legacy fixture");
        Assert(BotDocument.Load(BotDocument.Save(legacy)).Commands[0].GetType()==legacy.Commands[0].GetType(),"legacy round trip");
        Assert(!BotDocument.Save(legacy).Contains("System.Private.CoreLib"),"Windows-compatible core assembly aliases");
        string fixtures=Path.Combine(root,"linux-native/generated/tests/exported");Directory.CreateDirectory(fixtures);await File.WriteAllTextAsync(Path.Combine(fixtures,"legacy-roundtrip.gbot"),BotDocument.Save(legacy));
        bool rejected=false;try{BotDocument.Load(Document(("Misc.CmdDelay",new{Delay=1,Hidden=new Dictionary<string,object>{{"$type","System.IO.FileInfo, mscorlib"}}})));}catch{rejected=true;}Assert(rejected,"nested disallowed metadata");
        rejected=false;try{BotDocument.Load("{\"Commands\":[],\"Commands\":[]}");}catch{rejected=true;}Assert(rejected,"duplicate fields");
        foreach(string file in Directory.EnumerateFiles(Path.Combine(root,"app/Bot"),"*.gbot",SearchOption.AllDirectories))
        {var config=BotDocument.Load(await File.ReadAllTextAsync(file));var roundtrip=BotDocument.Load(BotDocument.Save(config));Assert(roundtrip.Commands.Count==config.Commands.Count,"repository corpus round trip");for(int index=0;index<config.Commands.Count;index++){var before=(NativeCommand)config.Commands[index];var after=(NativeCommand)roundtrip.Commands[index];Assert(before.GetType()==after.GetType()&&before.Data.Count==after.Data.Count&&before.Data.All(field=>after.Data.TryGetValue(field.Key,out var value)&&JToken.DeepEquals(field.Value,value)),"command field round trip");}}
        Console.WriteLine("PASS: repository bot loading, legacy aliases, safe binding, and round trips.");
        var calls=new List<string>();var bot=new BotEngine((session,method,args,token)=>{lock(calls)calls.Add(method);return Task.FromResult<JToken>(method switch{"State"=>new JValue(1),"GetServerName"=>new JValue("Synthetic"),_=>new JValue(true)});},()=>{});
        string session=Guid.NewGuid().ToString();
        await bot.OpenSessionAsync(session);
        await bot.LoadAsync(Document(("Misc.CmdDelay",new{Delay=10000})),"Synthetic.gbot");await bot.StartAsync(session);await Task.Delay(30);
        var stop=System.Diagnostics.Stopwatch.StartNew();await bot.StopAsync();Assert(stop.ElapsedMilliseconds<1000,"cancellable delay");
        await bot.LoadAsync(Document(("Misc.CmdRestart",new{})),"Synthetic.gbot");await bot.StartAsync(session);await bot.PauseAsync();Assert((bool)JObject.FromObject(bot.Snapshot())["paused"],"pause");await bot.StartAsync(session,true);await bot.StopAsync();
        rejected=false;try{await bot.LoadAsync(Document(("Misc.UnknownNativeCommand",new{})),"Synthetic.gbot");await bot.StartAsync(session);}catch{rejected=true;}Assert(rejected&&calls.Count==0,"unknown command types prevent side effects");
        var unsupportedOptions=JObject.Parse(Document(("Combat.CmdAttack",new{Monster="synthetic"})));unsupportedOptions["UnknownNativeSetting"]=true;await bot.LoadAsync(unsupportedOptions.ToString(),"Synthetic.gbot");rejected=false;try{await bot.StartAsync(session);}catch{rejected=true;}Assert(rejected&&calls.Count==0,"unsupported options preflight");
        await bot.LoadAsync(Document(("Misc.CmdIndex",new{Type="Goto",Index=2}),("Combat.CmdAttack",new{Monster="synthetic"}),("Misc.CmdStop",new{})),"Synthetic.gbot");await bot.StartAsync(session);await Task.Delay(100);await bot.StopAsync();Assert(!calls.Contains("AttackMonster"),"legacy index ordering");
        await bot.LoadAsync(Document(("Combat.CmdAttack",new{Monster="synthetic"}),("Misc.CmdStop",new{})),"Synthetic.gbot");await bot.StartAsync(session);await Task.Delay(100);Assert(!(bool)JObject.FromObject(bot.Snapshot())["running"],"natural completion publishes stopped state");await bot.StopAsync();Assert(calls.Contains("AttackMonster"),"game adapter executes");
        await bot.EndSessionAsync(session);string nextSession=Guid.NewGuid().ToString();await bot.OpenSessionAsync(nextSession);rejected=false;try{await bot.StartAsync(session);}catch{rejected=true;}Assert(rejected,"superseded client cannot start");
        Console.WriteLine("PASS: native execution, command ordering, pause/resume, cancellation, and unsupported-command preflight.");
        string folder=Path.Combine(root,"linux-native/generated/tests/backend-"+Guid.NewGuid().ToString("N"));
        try{
            var plugins=new PluginHost(folder,bot,(_,_,_,_)=>Task.FromResult<JToken>(new JValue(false)));
            var compiled=JObject.FromObject(plugins.Compile("SyntheticPlugin",PluginHost.Template));string id=(string)compiled["buildId"];
            Assert((bool)JObject.FromObject(plugins.BuildStatus(id))["success"],"SDK plugin compilation");
            await plugins.Start(id,null,true);for(int i=0;i<100&&(string)JObject.FromObject(plugins.Status())["state"]=="Running";i++)await Task.Delay(25);
            Assert((string)JObject.FromObject(plugins.Status())["state"]=="Completed","SDK self-test");
            var failed=JObject.FromObject(plugins.Compile("InvalidPlugin","using System.Windows.Forms; public class Broken {}"));Assert(!(bool)JObject.FromObject(plugins.BuildStatus((string)failed["buildId"]))["success"],"Windows-only plugin rejection");
            await plugins.Save("SyntheticPlugin",PluginHost.Template);Assert((string)JObject.FromObject(plugins.Project("SyntheticPlugin"))["source"]==PluginHost.Template,"plugin draft persistence");
            rejected=false;try{await plugins.Save("../escape",PluginHost.Template);}catch{rejected=true;}Assert(rejected,"plugin project containment");
            var monitor=JObject.FromObject(plugins.Compile("BotRunMonitor",await File.ReadAllTextAsync(Path.Combine(root,"examples/plugins/BotRunMonitor.cs"))));
            string monitorId=(string)monitor["buildId"];Assert((bool)JObject.FromObject(plugins.BuildStatus(monitorId))["success"],"monitor source compilation");
            await plugins.Start(monitorId,null,true);for(int i=0;i<200&&(string)JObject.FromObject(plugins.Status())["state"]=="Running";i++)await Task.Delay(25);Assert((string)JObject.FromObject(plugins.Status())["state"]=="Completed","original monitor assertions and storage");
            var catalog=new PluginCatalog(Path.Combine(folder,"Installed"));var installed=JObject.FromObject(await catalog.Install("SyntheticPlugin",plugins.Export(id)));var entry=catalog.Read((string)installed["id"]);Assert(entry.bytes.Length>0,"installed plugin checksum");
            var imported=JObject.FromObject(plugins.UseInstalled(entry.name,entry.bytes));await plugins.Start((string)imported["buildId"],nextSession,false);for(int i=0;i<100&&(string)JObject.FromObject(plugins.Status())["state"]=="Running";i++)await Task.Delay(25);Assert((string)JObject.FromObject(plugins.Status())["state"]=="Completed","installed plugin execution");
            await catalog.Remove((string)installed["id"]);
            rejected=false;try{catalog.Read("../escape");}catch{rejected=true;}Assert(rejected,"installed plugin containment");
            await bot.LoadAsync(Document(("Misc.CmdDelay",new{Delay=60000})),"Synthetic.gbot");
            const string lifecycle="using System.Threading; using System.Threading.Tasks; using Grimoire.PluginSdk; [PluginEntry] public sealed class Lifecycle : PluginBase { public override string Name => \"Lifecycle\"; public override async Task RunAsync(CancellationToken token) { await Context.Bot.StartAsync(); await Context.DelayAsync(30,token); await Context.Bot.PauseAsync(); await Context.Bot.ResumeAsync(); await Context.Bot.StopAsync(); } }";
            string lifecycleId=(string)JObject.FromObject(plugins.Compile("Lifecycle",lifecycle))["buildId"];
            await plugins.Start(lifecycleId,nextSession,false);for(int i=0;i<200&&(string)JObject.FromObject(plugins.Status())["state"]=="Running";i++)await Task.Delay(25);Assert((string)JObject.FromObject(plugins.Status())["state"]=="Completed"&&!(bool)JObject.FromObject(bot.Snapshot())["running"],"SDK bot lifecycle services");
            await plugins.Stop();
        }finally{if(Directory.Exists(folder))Directory.Delete(folder,true);}
        Console.WriteLine("PASS: native C# plugin compilation, SDK self-test, draft storage, and Windows dependency rejection.");
        await FarmSelfTest.Run(root);
    }
}
