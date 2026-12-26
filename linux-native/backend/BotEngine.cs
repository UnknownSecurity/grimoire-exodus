using System.Text.RegularExpressions;
using Grimoire.Botting;
using Newtonsoft.Json.Linq;

namespace Grimoire.Native;

public sealed partial class BotEngine
{
    private readonly Func<string,string,object[],CancellationToken,Task<JToken>> game;
    private readonly Action changed;
    private readonly SemaphoreSlim transitions=new(1,1);
    private Run current;
    private Configuration document=new();
    private string name="Untitled Bot";
    private string error="";
    private string owner;
    private string activeSession;
    private CancellationTokenSource sessionLifetime=new();
    private Grimoire.PluginSdk.GameSnapshot gameState=new(){Engine="Ruffle"};
    private int savedIndex;
    private readonly AsyncLocal<long?> serviceEpoch=new();
    private readonly AsyncLocal<bool> restContext=new();
    private readonly string storageRoot;
    private sealed class Run
    {
        public Configuration Config; public string Session; public string Name; public int Index; public int Delay;
        public CancellationTokenSource Cancellation=new(); public Task Task=Task.CompletedTask;
        public TaskCompletionSource Gate=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Paused; public DateTime Started=DateTime.UtcNow;
        public bool UsedGame; public bool Finished;
        public Task Services=Task.CompletedTask;
        public CancellationTokenSource ServiceCancellation;
        public SemaphoreSlim Effects=new(1,1);
        public System.Diagnostics.Stopwatch Clock=System.Diagnostics.Stopwatch.StartNew();
        public long Epoch;
        public string SkillSet="",Server="",Failure="";
        public bool Recovering,RelogRequested;
        public Stack<(Configuration config,int index,string name)> Calls=new();
        public Dictionary<int,(string name,bool ac,long seen,long attempted)> Drops=new();
        public System.Collections.Concurrent.ConcurrentDictionary<string,int> Retries=new();
        public long LastAfk=-60000,LastSave=-300000;
        public bool PacketSpam;
        public string SpamPacket="",ProvokePacket="";
        public int SpamDelay;
        public long LastPacket=-300000;
        public string BotCell="",BotPad="";
        public long RecoveryEpoch;
        public bool Resting;
        public SemaphoreSlim RestLock=new(1,1);
        public TaskCompletionSource RestGate=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Dictionary<string,object> Applied=new();
        public Dictionary<string,string> Variables=new(StringComparer.Ordinal);
        public Dictionary<string,int> Integers=new(StringComparer.Ordinal);
    }
    public BotEngine(Func<string,string,object[],CancellationToken,Task<JToken>> game,Action changed,string storageRoot=null){this.game=game;this.changed=changed;this.storageRoot=storageRoot;}
    private static readonly HashSet<string> Control=new(StringComparer.Ordinal){"CmdDelay","CmdBlank","CmdLabel","CmdStop","CmdRestart","CmdIndex","CmdGotoLabel","CmdBotDelay","CmdBotDelay2","CmdInt","CmdSetVar","CmdUpdateVar","CmdIntIs","CmdIntIsNot","CmdIntEqualInt","CmdIntNotEqualInt","CmdIntGreaterThan","CmdIntLessThan"};
    private static readonly HashSet<string> GameCommands=new(StringComparer.Ordinal){"CmdAttack","CmdCancelTarget","CmdCancelAutoAttack","CmdMoveToCell","CmdJoin","CmdJoin2","CmdWalk","CmdSetSpawn","CmdMapItem","CmdMapItem2","CmdAcceptQuest","CmdAcceptQuest2","CmdCompleteQuest","CmdCompleteQuest2"};
    public bool IsRunning { get {var run=current;return run!=null&&!run.Finished&&!run.Task.IsCompleted&&!run.Paused;} }
    public object Snapshot(bool includeCommands=true){var run=current;var config=run?.Config??document;return new{running=run!=null&&!run.Finished&&!run.Task.IsCompleted&&!run.Paused,paused=run?.Paused??false,name=run?.Name??name,index=run?.Index??savedIndex,commandCount=config.Commands.Count,
        activeAction=run==null||run.Finished?null:config.Commands[Math.Clamp(run.Index,0,Math.Max(0,config.Commands.Count-1))].GetType().Name,
        runtime=run==null?"00:00:00":(DateTime.UtcNow-run.Started).ToString(@"hh\:mm\:ss"),error,
        unsupported=includeCommands?Unsupported(config):Array.Empty<string>(),commands=includeCommands?config.Commands.Take(500).Select((command,index)=>new{index,type=command.GetType().FullName,supported=Supported(command)}).ToArray():null,commandsTruncated=includeCommands&&config.Commands.Count>500,messages=includeCommands?Messages():null};}
    private static bool Supported(IBotCommand command)=>Control.Contains(command.GetType().Name)||GameCommands.Contains(command.GetType().Name)||ExtraCommands.Contains(command.GetType().Name)||StatementCommands.Contains(command.GetType().Name);
    public static string[] Unsupported(Configuration config)=>config.Commands.Where(command=>!Supported(command)).Select(command=>command.GetType().Name).Distinct().Order().ToArray();
    private static void ValidateFeatures(Configuration config)
    {
        if(Unsupported(config).Length>0)throw new InvalidOperationException("This bot contains commands that are not ported yet. Review the unsupported command list.");
        if(config.NativeExtensionData?.Count>0)throw new InvalidOperationException("Unknown bot settings cannot be executed.");
        if(config.BotDelay<0||config.SkillDelay<0||config.SkillDelay>3600000||config.DropDelay<0||config.DropDelay>3600000||config.RelogDelay<0||config.RelogDelay>3600000||config.WalkSpeed<0||config.WalkSpeed>10000||config.RestHp<0||config.RestHp>100||config.RestMp<0||config.RestMp>100)throw new InvalidOperationException("Invalid farming timing or thresholds.");
        if(config.Skills.Count>128||config.Quests.Count>256||config.Drops.Count>512||config.Boosts.Count>64||config.Items.Count>512)throw new InvalidOperationException("Farming lists exceed native bounds.");
        var knownFlags=new HashSet<string>(StringComparer.Ordinal){"ExitCombatBeforeRest","ExitCombatBeforeQuest","ExitCombatBeforeStop","EnablePickup","EnableRejection","EnablePickupAll","EnablePickupAcTagged","EnableRejectAll","AutoRelogin","RelogRetryUponFailure","WaitForAllSkills","WaitForSkill","SkipDelayIndexIf","InfiniteAttackRange","ProvokeMonsters","ProvokeAllMonster","Untarget","EnemyMagnet","LagKiller","HidePlayers","SkipCutscenes","DisableAnimations","AutoSaveState","RestIfMp","RestIfHp","RestartUponDeath","UnbankOnStart","BankOnStop","NotifyItemOnPickup","RelogUponQuestFailure","RelogUponItemBuyFailure","AFK"};
        if(typeof(Configuration).GetProperties(System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.Instance).Any(property=>property.PropertyType==typeof(bool)&&!knownFlags.Contains(property.Name)&&(bool)property.GetValue(config)))throw new InvalidOperationException("A new automation option requires a native adapter.");
    }
    public bool IsSessionActive(string session)=>session!=null&&activeSession==session;
    public CancellationToken SessionLifetime(string session)=>IsSessionActive(session)?sessionLifetime.Token:new CancellationToken(true);
    public async Task OpenSessionAsync(string session){if(!Guid.TryParse(session,out var id))throw new InvalidOperationException();await transitions.WaitAsync();try{if(activeSession!=session){await StopCore();sessionLifetime.Cancel();sessionLifetime.Dispose();sessionLifetime=new();lock(dropLock){knownDrops.Clear();activeSession=session;}gameState=new(){SessionId=id,Engine="Ruffle",ObservedAtUtc=DateTimeOffset.UtcNow};}}finally{transitions.Release();}}
    public async Task UpdateGameState(string session,bool ready,bool loggedIn){await transitions.WaitAsync();try{if(IsSessionActive(session))gameState=new(){SessionId=Guid.Parse(session),Engine="Ruffle",ObservedAtUtc=DateTimeOffset.UtcNow,IsReady=ready,IsLoggedIn=loggedIn};}finally{transitions.Release();}}
    public Grimoire.PluginSdk.GameSnapshot ReadGameState(string session){var cached=gameState;return IsSessionActive(session)?new(){SessionId=cached.SessionId,Engine=cached.Engine,ObservedAtUtc=cached.ObservedAtUtc,IsReady=cached.IsReady,IsLoggedIn=cached.IsLoggedIn,PingMilliseconds=cached.PingMilliseconds,MapId=cached.MapId}:new(){Engine="Ruffle",ObservedAtUtc=DateTimeOffset.UtcNow};}
    private void CheckSession(string session){if(session!=null&&!IsSessionActive(session))throw new InvalidOperationException("The captured client has ended.");}
    public async Task LoadAsync(string text,string displayName,string session=null,CancellationToken token=default)
    {
        var next=BotDocument.Load(text);
        await transitions.WaitAsync(token);try{token.ThrowIfCancellationRequested();CheckSession(session);await StopCore();document=next;name=Path.GetFileNameWithoutExtension(displayName??"Untitled Bot");error="";savedIndex=0;changed();}finally{transitions.Release();}
    }
    public string Save()=>BotDocument.Save(document);
    public async Task StartAsync(string session,bool resume=false,CancellationToken token=default)
    {
        if(!Guid.TryParse(session,out _))throw new InvalidOperationException("Select a live native client.");
        await transitions.WaitAsync(token);try{
            token.ThrowIfCancellationRequested();CheckSession(session);
            if(resume&&current?.Paused==true&&!current.Task.IsCompleted&&current.Session==session){current.Paused=false;current.Clock.Start();current.Gate.TrySetResult();changed();return;}
            await StopCore();ValidateFeatures(document);if(document.Commands.Count==0)throw new InvalidOperationException("Load a bot before starting.");
            var run=new Run{Config=BotDocument.Load(Save()),Session=session,Name=name,Index=resume?savedIndex:0,Delay=document.BotDelay};
            current=run;owner=session;error="";run.Gate.TrySetResult();run.Task=Task.Run(()=>ExecuteLoop(run));changed();
        }finally{transitions.Release();}
    }
    public async Task StopAsync(string session=null,CancellationToken token=default){await transitions.WaitAsync(token);try{token.ThrowIfCancellationRequested();CheckSession(session);await StopCore();changed();}finally{transitions.Release();}}
    private async Task StopCore(){var run=current;if(run==null)return;run.Cancellation.Cancel();run.Gate.TrySetCanceled();try{await run.Task;}catch(OperationCanceledException){}if(ReferenceEquals(current,run)){savedIndex=run.Index;current=null;}run.Cancellation.Dispose();}
    public async Task PauseAsync(string session=null,CancellationToken token=default){await transitions.WaitAsync(token);try{token.ThrowIfCancellationRequested();CheckSession(session);if(current!=null&&!current.Task.IsCompleted&&!current.Paused){var run=current;run.Paused=true;run.Clock.Stop();run.Gate=new(TaskCreationOptions.RunContinuationsAsynchronously);await run.Effects.WaitAsync(token);run.Effects.Release();changed();}}finally{transitions.Release();}}
    public async Task EndSessionAsync(string session){await transitions.WaitAsync();try{if(IsSessionActive(session)){sessionLifetime.Cancel();await StopCore();lock(dropLock){knownDrops.Clear();activeSession=null;}owner=null;changed();}}finally{transitions.Release();}}
    private sealed class ServiceChangedException:Exception{}
    private async Task<JToken> Call(Run run,string method,params object[] args){
        var token=Token(run);
        while(true){token.ThrowIfCancellationRequested();await run.Gate.Task.WaitAsync(token);if(run.Resting&&!restContext.Value)await run.RestGate.Task.WaitAsync(token);await run.Effects.WaitAsync(token);
            try{token.ThrowIfCancellationRequested();if(run.Paused||run.Resting&&!restContext.Value)continue;if(serviceEpoch.Value is long epoch&&(epoch!=run.Epoch||run.Recovering||run.RelogRequested))throw new ServiceChangedException();return await game(run.Session,method,args,token).WaitAsync(token);}
            finally{run.Effects.Release();}}
    }
    private static string Text(NativeCommand command,string key,string fallback="")=>command.Data.TryGetValue(key,out var value)?value.ToString():fallback;
    private static int Number(NativeCommand command,string key,int fallback=0){string text=Text(command,key);if(text.Length==0)return fallback;if(int.TryParse(text,out var value))return value;string[] names=(command.GetType().Name,key.ToLowerInvariant())switch{("CmdIndex","type")=>new[]{"Up","Down","Goto"},("CmdInt","type")=>new[]{"Set","Upper","Lower"},("CmdWhitelist","state")=>new[]{"On","Off","Clear","Add","Remove"},("CmdQuestlist","state")=>new[]{"Add","Remove","Clear"},("CmdKillFor","itemtype")=>new[]{"Items","TempItems"},_=>Array.Empty<string>()};int index=Array.FindIndex(names,name=>Same(name,text));return index>=0?index:throw new FormatException("Invalid command integer or enum.");}
    private static string Value(Run run,string value)=>Regex.Replace(value??"",@"\[([^\]]+)\]",match=>run.Variables.TryGetValue(match.Groups[1].Value,out var result)?result:match.Value);
    private static int DelayValue(int value){if(value<0||value>3600000)throw new InvalidOperationException("A bot delay is outside the native limit.");return value;}
    private async Task Until(Run run,Func<Task<bool>> condition){var start=run.Clock.ElapsedMilliseconds;while(!await condition()){if(run.Clock.ElapsedMilliseconds-start>=30000)throw new TimeoutException();await Delay(run,250);}}
    private static bool Truth(JToken value)=>value?.Type==JTokenType.Boolean?(bool)value:bool.TryParse(value?.ToString(),out var result)&&result;
    private async Task ExecuteLoop(Run run)
    {
        try{
            await InitializeFarm(run);
            run.ServiceCancellation=CancellationTokenSource.CreateLinkedTokenSource(run.Cancellation.Token);
            run.Services=Task.Run(()=>MaintainFarm(run));
            while(!run.Cancellation.IsCancellationRequested){
                try{
                await run.Gate.Task.WaitAsync(run.Cancellation.Token);
                if(NeedsGame(run.Config.Commands[run.Index])){await Connected(run);run.UsedGame=true;}
                var command=(NativeCommand)run.Config.Commands[run.Index];string kind=command.GetType().Name;
                string V(string key,string fallback="")=>Value(run,Text(command,key,fallback));
                switch(kind){
                    case "CmdDelay":await Task.Delay(DelayValue(Number(command,"Delay")),run.Cancellation.Token);break;
                    case "CmdBlank":case "CmdLabel":break;
                    case "CmdStop":return;
                    case "CmdRestart":run.Index=-1;break;
                    case "CmdBotDelay":case "CmdBotDelay2":run.Delay=DelayValue(int.Parse(V("Delay")));if(run.Config.BotDelay!=run.Delay)await ChangeConfig(run,config=>config.BotDelay=run.Delay);break;
                    case "CmdGotoLabel":{int next=run.Config.Commands.FindIndex(item=>item.GetType().Name=="CmdLabel"&&string.Equals(Text((NativeCommand)item,"Name"),V("Label"),StringComparison.OrdinalIgnoreCase));if(next>=0)run.Index=next;break;}
                    case "CmdIndex":{int distance=Number(command,"Index"),type=Number(command,"Type");if(type<0||type>2)break;long next=type==2?distance:type==0?(long)run.Index-distance:(long)run.Index+distance;if((type==2||distance>0)&&next>=0&&next<run.Config.Commands.Count)run.Index=(int)next-1;break;}
                    case "CmdInt":{string key=Text(command,"Int");int type=Number(command,"type");if(type<0||type>2)break;run.Integers[key]=type==0?Number(command,"Value"):checked(run.Integers[key]+(type==1?1:-1));break;}
                    case "CmdSetVar":run.Variables[Text(command,"Value1")]=Text(command,"Value2");break;
                    case "CmdUpdateVar":if(run.Variables.ContainsKey(Text(command,"Value1")))run.Variables[Text(command,"Value1")]=Text(command,"Value2");else run.Index++;break;
                    case "CmdIntIs":case "CmdIntIsNot":case "CmdIntEqualInt":case "CmdIntNotEqualInt":case "CmdIntGreaterThan":case "CmdIntLessThan":{
                        int left=run.Integers[V("Value1")],right=kind is "CmdIntEqualInt" or "CmdIntNotEqualInt"?run.Integers[V("Value2")]:int.Parse(V("Value2"));
                        bool match=kind switch{"CmdIntIs" or "CmdIntEqualInt"=>left==right,"CmdIntIsNot" or "CmdIntNotEqualInt"=>left!=right,"CmdIntGreaterThan"=>left>=right,_=>left<right};if(!match)run.Index++;break;}
                    case "CmdAttack":await Call(run,"AttackMonster",V("Monster"));break;
                    case "CmdCancelTarget":await Call(run,"CancelTarget");break;
                    case "CmdCancelAutoAttack":await Call(run,"CancelAutoAttack");break;
                    case "CmdMoveToCell":{string cell=V("Cell","Enter");if(cell is "Wait" or "Blank")cell="Enter";await Call(run,"Jump",cell,V("Pad","Spawn"));await Until(run,async()=>string.Equals((await Call(run,"Cell"))?.ToString(),cell,StringComparison.OrdinalIgnoreCase));run.BotCell=cell;run.BotPad=V("Pad","Spawn");break;}
                    case "CmdJoin":case "CmdJoin2":{
                        string destination=V("Map");if(kind=="CmdJoin2"){string room=V("Room");if(room=="1e99")room=Random.Shared.Next(1001,99999).ToString();if(room.Length>0)destination+="-"+room;}
                        string map=destination.Split('-')[0],cell=V("Cell","Enter"),pad=V("Pad","Spawn");if(cell is "Wait" or "Blank")cell="Enter";
                        if(destination[map.Length..].Contains("Packet",StringComparison.OrdinalIgnoreCase)){await Call(run,"native.sendServerPacket","%xt%zm%cmd%1%tfer%"+(await Call(run,"Username"))+"%"+map+"-100000");await Delay(run,1000);}else{destination=Regex.Replace(destination,@"1e[0-9]+",_=>Random.Shared.Next(1001,99999).ToString(),RegexOptions.None,TimeSpan.FromMilliseconds(100));if(!string.Equals((await Call(run,"Map"))?.ToString()?.Split('-')[0],map,StringComparison.OrdinalIgnoreCase))await Call(run,"Join",destination,cell,pad);}
                        await Until(run,async()=>Same((await Call(run,"Map")).ToString().Split('-')[0],map));
                        if(!Same((await Call(run,"Cell")).ToString(),cell))await Call(run,"Jump",cell,pad);run.BotCell=cell;run.BotPad=pad;break;}
                    case "CmdWalk":{string x=V("X"),y=V("Y");if(Text(command,"Type")=="Random"){x=Random.Shared.Next(150,700).ToString();y=Random.Shared.Next(320,450).ToString();}await Call(run,"WalkToPoint",x,y);await Until(run,async()=>{var position=await Call(run,"Position");return position is JArray array&&array.Count>=2&&array[0].ToString()==x&&array[1].ToString()==y;});break;}
                    case "CmdSetSpawn":await Call(run,"SetSpawnPoint");break;
                    case "CmdMapItem":case "CmdMapItem2":await Call(run,"GetMapItem",V("ItemId"));break;
                    case "CmdAcceptQuest":case "CmdAcceptQuest2":{string id=kind.EndsWith('2')?V("QuestID"):Field(command.Data["Quest"],"QuestID","Id");await AcceptQuest(run,id);break;}
                    case "CmdCompleteQuest":case "CmdCompleteQuest2":{string id=kind.EndsWith('2')?V("QuestID"):Field(command.Data["Quest"],"QuestID","Id");string item=kind.EndsWith('2')?V("ItemID","-1"):Field(command.Data["Quest"],"ItemId","ItemID");await CompleteQuest(run,id,item);break;}
                    default:if(StatementCommands.Contains(kind)){if(!await Statement(run,command))run.Index++;}else await ExecuteExtra(run,command);break;
                }
                await Delay(run,run.Config.SkipDelayIndexIf&&(StatementCommands.Contains(kind)||kind is "CmdIndex" or "CmdLabel" or "CmdGotoLabel" or "CmdBlank" or "CmdSkillSet")?10:Math.Max(10,DelayValue(run.Delay)));
                run.Index++;if(run.Index>=run.Config.Commands.Count)run.Index=0;
                }catch(RestartCommandException){run.Index=0;}
            }
        }catch(OperationCanceledException)when(run.Cancellation.IsCancellationRequested){}
        catch{if(ReferenceEquals(current,run))error="Bot execution stopped. Check login, command values, and native command support.";}
        finally{
            run.ServiceCancellation?.Cancel();
            try{await run.Services;}catch(OperationCanceledException){}
            if(run.Failure.Length>0&&ReferenceEquals(current,run))error=run.Failure;
            await CleanupFarm(run);
            if(run.UsedGame&&run.Config.ExitCombatBeforeStop){using var cleanup=new CancellationTokenSource(3000);try{await game(run.Session,"CancelAutoAttack",Array.Empty<object>(),cleanup.Token);await game(run.Session,"CancelTarget",Array.Empty<object>(),cleanup.Token);}catch{}}
            run.Finished=true;run.Paused=false;
            run.ServiceCancellation?.Dispose();
            if(ReferenceEquals(current,run)){savedIndex=Math.Max(0,run.Index);changed();}
        }
    }
}
