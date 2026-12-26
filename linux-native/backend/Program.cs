using System.Collections.Concurrent;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Grimoire.Native;

if(args.Contains("--self-test")){await SelfTest.Run(args.Last());return;}
var protocol=new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true};
Console.SetOut(TextWriter.Null);Console.SetError(TextWriter.Null);
var writeLock=new object();
void Send(object value){lock(writeLock)protocol.WriteLine(JsonConvert.SerializeObject(value));}
var callbacks=new ConcurrentDictionary<string,TaskCompletionSource<JToken>>();
async Task<JToken> Game(string session,string method,object[] arguments,CancellationToken token)
{
    string id=Guid.NewGuid().ToString("N");var completion=new TaskCompletionSource<JToken>(TaskCreationOptions.RunContinuationsAsynchronously);
    if(callbacks.Count>=32)throw new InvalidOperationException("Game bridge is busy.");callbacks[id]=completion;
    bool completed=false;try{Send(new{@event="game.call",payload=new{id,session,method,args=arguments}});var result=await completion.Task.WaitAsync(TimeSpan.FromSeconds(15),token);completed=true;return result;}finally{callbacks.TryRemove(id,out _);if(!completed)Send(new{@event="game.cancel",payload=new{id}});}
}
string data=Environment.GetEnvironmentVariable("GRIMOIRE_NATIVE_DATA");
if(string.IsNullOrWhiteSpace(data)||!Path.IsPathFullyQualified(data))return;
Directory.CreateDirectory(data);
BotEngine bot=null;bot=new BotEngine(Game,()=>Send(new{@event="bot.changed",payload=bot.Snapshot(false)}),data);
using var progress=new Timer(_=>{if(bot.IsRunning)Send(new{@event="bot.changed",payload=bot.Snapshot(false)});},null,250,250);
var plugins=new PluginHost(Path.Combine(data,"Plugins"),bot,Game);
var catalog=new PluginCatalog(Path.Combine(data,"Plugins","Installed"));
var requests=new SemaphoreSlim(16,16);var active=new ConcurrentDictionary<string,Task>();
async Task Handle(JObject message)
{
    string id=(string)message["id"];
    if(id==null||id.Length>100||!requests.Wait(0)){Send(new{id,ok=false,error=new{code="BACKEND_BUSY",message="Native backend is busy."}});return;}
    try{
        string method=(string)message["method"];var values=message["params"] as JObject??new JObject();object result;
        switch(method){
            case "backend.ready":result=new{protocol=1,version="1.9.0",sdk="1.1"};break;
            case "bots.state":result=bot.Snapshot();break;
            case "bots.load":await bot.LoadAsync((string)values["text"],(string)values["name"]);result=bot.Snapshot();break;
            case "bots.document":result=new{text=bot.Save()};break;
            case "sets.import":{string name=Path.GetFileName((string)values["name"]??"");if(!name.EndsWith(".gset",StringComparison.OrdinalIgnoreCase)||name.Length>255||name.Contains('\\'))throw new InvalidOperationException();string text=(string)values["text"];var tree=BotDocument.ReadSafeTree(text);if(tree is not JObject||tree["Set"]==null)throw new InvalidOperationException();await PluginHost.AtomicText(Path.Combine(data,"Sets",name),text);result=new{imported=true};break;}
            case "bots.start":await bot.StartAsync((string)values["sessionId"]);result=bot.Snapshot();break;
            case "bots.resume":await bot.StartAsync((string)values["sessionId"],true);result=bot.Snapshot();break;
            case "bots.pause":await bot.PauseAsync((string)values["sessionId"]);result=bot.Snapshot();break;
            case "bots.stop":await bot.StopAsync((string)values["sessionId"]);result=bot.Snapshot();break;
            case "session.open":await bot.OpenSessionAsync((string)values["sessionId"]);result=new{accepted=true};break;
            case "game.state":await bot.UpdateGameState((string)values["sessionId"],(bool?)values["isReady"]==true,(bool?)values["isLoggedIn"]==true);result=new{accepted=true};break;
            case "game.drops":bot.ReceiveDrops((string)values["sessionId"],values["drops"] as JArray);result=new{accepted=true};break;
            case "session.end":await plugins.Stop();await bot.EndSessionAsync((string)values["sessionId"]);result=new{accepted=true};break;
            case "plugins.project":result=plugins.Project((string)values["name"]??"MyPlugin");break;
            case "plugins.save":await plugins.Save((string)values["name"],(string)values["source"]);result=new{saved=true};break;
            case "plugins.compile":result=plugins.Compile((string)values["name"],(string)values["source"]);break;
            case "plugins.check":result=plugins.Check((string)values["name"],(string)values["source"]);break;
            case "plugins.buildStatus":result=plugins.BuildStatus((string)values["buildId"]);break;
            case "plugins.status":result=plugins.Status();break;
            case "plugins.run":case "plugins.test":await plugins.Start((string)values["buildId"],(string)values["sessionId"],method=="plugins.test");result=plugins.Status();break;
            case "plugins.stop":await plugins.Stop();result=plugins.Status();break;
            case "plugins.export":result=new{bytes=Convert.ToBase64String(plugins.Export((string)values["buildId"]))};break;
            case "plugins.installed":result=new{plugins=catalog.List()};break;
            case "plugins.installBinary":result=await catalog.Install((string)values["name"],Convert.FromBase64String((string)values["bytes"]));break;
            case "plugins.useInstalled":{var installed=catalog.Read((string)values["id"]);result=plugins.UseInstalled(installed.name,installed.bytes);break;}
            case "plugins.removeInstalled":if((bool?)values["confirmed"]!=true||(string)JObject.FromObject(plugins.Status())["state"] is "Running" or "Stopping")throw new InvalidOperationException();await catalog.Remove((string)values["id"]);result=new{removed=true};break;
            default:throw new NotSupportedException();
        }
        Send(new{id,ok=true,result});
    }catch{Send(new{id,ok=false,error=new{code="NATIVE_BACKEND_ERROR",message="The native action failed. Check inputs, command support, and the selected client."}});}
    finally{requests.Release();}
}
string line;
while((line=await Console.In.ReadLineAsync())!=null){
    if(line.Length>12*1024*1024)break;
    JObject message;try{message=JObject.Parse(line);}catch{continue;}
    string reply=(string)message["replyTo"];
    if(reply!=null){if(callbacks.TryRemove(reply,out var callback)){if((bool?)message["ok"]==true)callback.TrySetResult(message["result"]);else callback.TrySetException(new InvalidOperationException("Game callback failed."));}continue;}
    if(active.Count>=32){Send(new{id=(string)message["id"],ok=false,error=new{code="BACKEND_BUSY",message="Native backend is busy."}});continue;}
    string taskId=Guid.NewGuid().ToString("N");var task=Task.Run(()=>Handle(message));active[taskId]=task;
    _=task.ContinueWith(_=>active.TryRemove(taskId,out var removed),TaskScheduler.Default);
}
await plugins.Stop();await bot.StopAsync();
