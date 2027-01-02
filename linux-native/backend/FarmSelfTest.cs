using System.Collections.Concurrent;
using Newtonsoft.Json.Linq;

namespace Grimoire.Native;

internal static class FarmSelfTest
{
    private static void Assert(bool result,string label){if(!result)throw new InvalidOperationException("FAIL: "+label);}
    private static async Task Until(Func<bool> condition){var deadline=DateTime.UtcNow.AddSeconds(5);while(!condition()){if(DateTime.UtcNow>=deadline)throw new TimeoutException("Native farming fixture timed out.");await Task.Delay(10);}}
    private static JObject Command(string type,object data){var result=new JObject{["$type"]="Grimoire.Botting.Commands."+type+", Grimoire"};result.Merge(JObject.FromObject(data));return result;}
    private static JObject Document(params JObject[] commands)=>new(){["$type"]="Grimoire.Botting.Configuration, Grimoire",["BotDelay"]=0,["ExitCombatBeforeStop"]=false,["Commands"]=new JArray(commands)};
    private sealed class Game
    {
        public readonly ConcurrentQueue<string> Trace=new();
        public readonly object Sync=new();
        public JArray Inventory=new(),Bank=new(),Temp=new(),PlayerAuras=new(),TargetAuras=new(),VisibleMonsters=new();
        public int TargetHealth=100;
        public bool LoggedIn=true,Target,QuestComplete=true,QuestAccepted,BoostActive,DropVisible,FillRest=true;
        public int Health=100,Skills,Completes,Accepts;
        public readonly ConcurrentQueue<string> SkillIndexes=new();
        public Func<string,CancellationToken,Task> Before;
        public async Task<JToken> Call(string session,string method,object[] args,CancellationToken token){token.ThrowIfCancellationRequested();Trace.Enqueue(method);if(Before!=null)await Before(method,token);token.ThrowIfCancellationRequested();lock(Sync){
            JToken result=method switch{
                "GetVisibleMonstersInCell"=>VisibleMonsters.DeepClone(),
                "Username"=>new JValue("SyntheticPlayer"),
                "getGameObject"=>args[0]?.ToString() switch{
                    "world.myAvatar.dataLeaf.auras"=>PlayerAuras.DeepClone(),
                    "world.myAvatar.target.dataLeaf.auras"=>TargetAuras.DeepClone(),
                    "world.myAvatar.target.dataLeaf.intHP"=>new JValue(TargetHealth),
                    _=>JValue.CreateNull()},
                "IsLoggedIn"=>new JValue(LoggedIn),"State"=>new JValue(1),"GetServerName"=>new JValue("SyntheticServer"),"Health"=>new JValue(Health),"HealthMax" or "Mana" or "ManaMax"=>new JValue(100),"Gold"=>new JValue(20),"Level"=>new JValue(10),"Cell"=>new JValue("Enter"),"Pad"=>new JValue("Spawn"),"Map"=>new JValue("syntheticmap"),"Class"=>new JValue("SyntheticClass"),"GetInventoryItems"=>Inventory.DeepClone(),"GetBankItems"=>Bank.DeepClone(),"GetTempItems"=>Temp.DeepClone(),"GetHouseItems"=>new JArray(),"GetQuestTree"=>new JArray(new JObject{["QuestID"]=7}),"CanComplete"=>new JValue(QuestComplete),"IsInProgress"=>new JValue(QuestAccepted),"HasActiveBoost"=>new JValue(BoostActive),"HasDrop"=>new JValue(DropVisible),"HasTarget"=>new JValue(Target),"SkillAvailable" or "AllSkillsAvailable"=>new JValue(0),"GetFactions"=>new JArray(new JObject{["sName"]="SyntheticFaction",["iRep"]=10000}),"AvatarsInMap"=>new JArray(new JObject{["strFrame"]="Enter",["strUsername"]="synthetic",["uoName"]="Synthetic"}),"PlayersInMap"=>new JArray("synthetic"),_=>new JValue(true)};
            switch(method){
                case "AttackMonster":Target=true;break;
                case "UseSkill":SkillIndexes.Enqueue(args[0].ToString());Skills++;if(Skills>=2){Target=false;Inventory=new JArray(new JObject{["sName"]="SyntheticLoot",["iQty"]=3,["ItemID"]=2});}break;
                case "Rest":if(FillRest)Health=100;break;
                case "Complete":QuestComplete=false;QuestAccepted=false;Completes++;break;
                case "Accept":QuestAccepted=true;Accepts++;break;
                case "UseBoost":BoostActive=true;break;
                case "AcceptDrop":DropVisible=false;Inventory.Add(new JObject{["ItemID"]=1,["sName"]="SyntheticDrop",["iQty"]=1});break;
                case "Transfer":{string name=args[1].ToString();var source=args[0].ToString()=="Bank"?Inventory:Bank;var destination=ReferenceEquals(source,Inventory)?Bank:Inventory;var item=source.FirstOrDefault(item=>item["sName"]?.ToString()==name);if(item!=null){source.Remove(item);destination.Add(item);}break;}
                case "Equip":{var item=Inventory.FirstOrDefault(item=>item["ItemID"]?.ToString()==args[0].ToString());if(item!=null)item["bEquip"]=1;break;}
                case "BuyItem":Inventory.Add(new JObject{["sName"]=args[0].ToString(),["iQty"]=1});break;
                case "SellItem":{var item=Inventory.FirstOrDefault(item=>item["sName"]?.ToString()==args[0].ToString());if(item!=null)Inventory.Remove(item);break;}
                case "Login":LoggedIn=false;break;
                case "Connect":LoggedIn=true;break;
                case "Logout":LoggedIn=false;break;
            }
            return result;
        }}
    }
    private static async Task<(BotEngine bot,string session)> Start(Game game,JObject document,string storage=null){var bot=new BotEngine(game.Call,()=>{},storage);string session=Guid.NewGuid().ToString();await bot.OpenSessionAsync(session);await bot.LoadAsync(document.ToString(),"Synthetic fixture.gbot");await bot.StartAsync(session);return(bot,session);}
    private static async Task LegacyStatements(){
        async Task Check(string kind,string left,string right,Game game,bool expected,params JObject[] prefix){
            var data=new JObject{["Value1"]=left};if(right!=null)data["Value2"]=right;
            var commands=prefix.Concat(new[]{Command("Misc.Statements."+kind,data),Command("Combat.CmdAttack",new{Monster="Marker"}),Command("Misc.CmdStop",new{})}).ToArray();
            var run=await Start(game,Document(commands));await Until(()=>!run.bot.IsRunning);
            Assert(game.Trace.Contains("AttackMonster")==expected,"legacy "+kind+" boundary and skip ordering");await run.bot.StopAsync();
        }
        await Check("CmdMonstersLessThan","1","",new Game(),true);
        await Check("CmdMonstersLessThan","1","",new Game{VisibleMonsters=new JArray(new JObject())},false);
        foreach(string kind in new[]{"CmdPlayerAuraLessThan","CmdTargetAuraLessThan","CmdTargetAuraGreaterThan"}){
            bool greater=kind.EndsWith("GreaterThan",StringComparison.Ordinal);
            await Check(kind,"Synthetic Aura","1",new Game{Target=true},!greater);
            var aura=new JArray(new JObject{["nam"]="syntheticAura",["val"]="1.2 stacks"});
            await Check(kind,"Synthetic Aura","2",new Game{Target=true,PlayerAuras=aura,TargetAuras=aura},false);
            await Check(kind,"Synthetic Aura",greater?"1":"3",new Game{Target=true,PlayerAuras=aura,TargetAuras=aura},true);
            var malformed=new JArray(new JObject{["nam"]="Synthetic Aura",["val"]="invalid"});
            await Check(kind,"Synthetic Aura","1",new Game{Target=true,PlayerAuras=malformed,TargetAuras=malformed},false);
        }
        await Check("CmdTargetAuraLessThan","Synthetic Aura","1",new Game(),true);
        await Check("CmdTargetHealthLessThan","50",null,new Game(),false);
        await Check("CmdTargetHealthLessThan","50","true",new Game(),true);
        await Check("CmdTargetHealthLessThan","50","false",new Game{Target=true,TargetHealth=50},true);
        await Check("CmdTargetHealthLessThan","50","false",new Game{Target=true,TargetHealth=51},false);
        await Check("CmdVarEqualVar","Case","case",new Game(),false);
        await Check("CmdVarEqualVar","[unknown]","[unknown]",new Game(),true);
        await Check("CmdVarEqualVar","{PLAYERNAME}","SyntheticPlayer",new Game(),true);
        await Check("CmdVarEqualVar","[outer]+[number]","5",new Game(),true,
            Command("Misc.Statements.CmdSetVar",new{Value1="outer",Value2="[inner]"}),
            Command("Misc.Statements.CmdSetVar",new{Value1="inner",Value2="2"}),
            Command("Misc.CmdInt",new{Int="number",type=0,Value=3}));
    }
    public static async Task Run(string root){
        var game=new Game();var kill=Document(Command("Combat.CmdKillFor",new{Monster="SyntheticMonster",ItemName="SyntheticLoot",Quantity="3",ItemType=0}),Command("Misc.CmdStop",new{}));
        var first=await Start(game,kill);await Until(()=>!first.bot.IsRunning);Assert(game.Skills>=2&&game.Trace.Contains("AttackMonster"),"kill-for uses skills and observes inventory progress");await first.bot.StopAsync();
        game=new Game();var labelled=Document(Command("Combat.CmdSkillSet",new{Name="Synthetic"}),Command("Combat.CmdKill",new{Monster="SyntheticMonster"}),Command("Misc.CmdStop",new{}));labelled["Skills"]=new JArray(new JObject{["Text"]="[Synthetic]",["Type"]="Label"},new JObject{["Index"]="2",["Type"]="Safe",["SafeHp"]=true,["SafePercentage"]=100});var labels=await Start(game,labelled);await Until(()=>!labels.bot.IsRunning);Assert(game.SkillIndexes.Count>=2&&game.SkillIndexes.All(index=>index=="2"),"labelled safe-skill selection");await labels.bot.StopAsync();
        game=new Game{Health=20,DropVisible=true};var farm=Document(Command("Misc.CmdDelay",new{Delay=60000}));farm["RestIfHp"]=true;farm["RestHp"]=50;farm["EnablePickup"]=true;farm["Drops"]=new JArray("SyntheticDrop");farm["Quests"]=new JArray(new JObject{["QuestID"]=7});farm["Boosts"]=new JArray(new JObject{["ItemID"]=4,["sName"]="SyntheticBoost"});
        var services=await Start(game,farm);services.bot.ReceiveDrops(services.session,new JArray(new JObject{["id"]=1,["name"]="SyntheticDrop",["ac"]=false}));
        await Until(()=>game.Trace.Contains("AcceptDrop")&&game.Trace.Contains("Accept")&&game.Trace.Contains("UseBoost")&&game.Trace.Contains("Rest"));
        await services.bot.PauseAsync(services.session);int paused=game.Trace.Count;await Task.Delay(350);Assert(game.Trace.Count==paused,"paused workers admit no game calls");await services.bot.StartAsync(services.session,true);await services.bot.StopAsync();int stopped=game.Trace.Count;await Task.Delay(350);Assert(game.Trace.Count==stopped,"stopped workers cannot mutate their client");
        await services.bot.LoadAsync(Document(Command("Misc.CmdDelay",new{Delay=60000})).ToString(),"Replacement.gbot");await services.bot.StartAsync(services.session);await Task.Delay(300);Assert(game.Trace.Count==stopped,"superseded run has no background effects");await services.bot.StopAsync();
        game=new Game{DropVisible=true};var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);game.Before=async(method,token)=>{if(method=="HasDrop"){entered.TrySetResult();await release.Task.WaitAsync(token);}};
        var mutation=Document(Command("Misc.CmdDelay",new{Delay=100}),Command("Item.CmdWhitelist",new{State="Off"}),Command("Misc.CmdDelay",new{Delay=60000}));mutation["EnablePickup"]=true;mutation["Drops"]=new JArray("SyntheticDrop");var changing=await Start(game,mutation);changing.bot.ReceiveDrops(changing.session,new JArray(new JObject{["id"]=1,["name"]="SyntheticDrop"}));await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));await Until(()=>(int)JObject.FromObject(changing.bot.Snapshot())["index"]==1);await Task.Delay(30);release.TrySetResult();await Task.Delay(350);Assert(!game.Trace.Contains("AcceptDrop"),"stale service configuration cannot pick up after a whitelist change");await changing.bot.StopAsync();
        game=new Game{Bank=new JArray(new JObject{["ItemID"]=9,["sName"]="Stored",["sType"]="Sword",["iQty"]=1})};var items=Document(Command("Item.CmdBankTransfer",new{ItemName="Stored",TransferFromBank=true}),Command("Item.CmdBankTransfer",new{ItemName="Stored",TransferFromBank=false}),Command("Item.CmdBankTransfer",new{ItemName="Stored",TransferFromBank=true}),Command("Item.CmdEquip",new{ItemName="Stored",Safe=true}),Command("Item.CmdBuy2",new{ItemName="Purchased",ShopId="7"}),Command("Item.CmdSell",new{ItemName="Purchased"}),Command("Misc.CmdStop",new{}));var transactions=await Start(game,items);await Until(()=>!transactions.bot.IsRunning);Assert(game.Trace.Contains("Transfer")&&game.Trace.Contains("Equip")&&game.Trace.Contains("BuyItem")&&game.Trace.Contains("SellItem"),"bank/shop/equip transaction adapters");await transactions.bot.StopAsync();
        game=new Game{LoggedIn=false};var relog=Document(Command("Combat.CmdAttack",new{Monster="SyntheticMonster"}),Command("Misc.CmdStop",new{}));relog["AutoRelogin"]=true;relog["Server"]=new JObject{["sName"]="SyntheticServer"};var recovery=await Start(game,relog);await Until(()=>!recovery.bot.IsRunning);Assert(game.Trace.Contains("Login")&&game.Trace.Contains("Connect")&&game.Trace.Contains("AttackMonster"),"relogin resumes captured client");Assert(!game.Trace.Contains("Password"),"relogin never reads credentials back");await recovery.bot.StopAsync();
        foreach(var sample in new[]{("CmdGoldGreaterThan","20",false),("CmdGoldGreaterThan","19",true),("CmdGoldLessThan","20",false),("CmdLevelIs","10",true),("CmdHealthPercentageGreaterThan","100",false),("CmdFactionRankGreaterThan","3",true),("CmdFactionRankLessThan","4",false),("CmdCellIs","Blank",true),("CmdIsNotMember","",false)}){
            game=new Game();object data=sample.Item1.Contains("Faction")?new{Value1="SyntheticFaction",Value2=sample.Item2}:new{Value1=sample.Item2,Value2=""};var doc=Document(Command("Misc.Statements."+sample.Item1,data),Command("Combat.CmdAttack",new{Monster="Marker"}),Command("Misc.CmdStop",new{}));var condition=await Start(game,doc);await Until(()=>!condition.bot.IsRunning);Assert(game.Trace.Contains("AttackMonster")==sample.Item3,"legacy conditional equality and skip ordering");await condition.bot.StopAsync();
        }
        await LegacyStatements();
        string owned=Path.Combine(root,"linux-native/generated/tests/farming-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Path.Combine(owned,"Bots"));
        try{await File.WriteAllTextAsync(Path.Combine(owned,"Bots","Child.gbot"),Document(Command("Misc.CmdReturn",new{})).ToString());game=new Game();var nested=await Start(game,Document(Command("Misc.CmdLoadBot",new{BotFileName="Child.gbot",BotFilePath="Child.gbot"}),Command("Combat.CmdAttack",new{Monster="Marker"}),Command("Misc.CmdStop",new{})),owned);await Until(()=>!nested.bot.IsRunning);Assert(game.Trace.Count(method=>method=="AttackMonster")==1,"nested calls return in order");await nested.bot.StopAsync();}finally{Directory.Delete(owned,true);}
        var unsupported=typeof(BotEngine).Assembly.GetTypes().Where(type=>type!=typeof(NativeCommand)&&typeof(NativeCommand).IsAssignableFrom(type)).Select(type=>(Grimoire.Botting.IBotCommand)Activator.CreateInstance(type)).Where(command=>BotEngine.Unsupported(new Grimoire.Botting.Configuration{Commands=new(){command}}).Length>0).Select(command=>command.GetType().Name).Order().ToArray();
        Assert(unsupported.Length==0,"every checked-in command is accounted for by a native executor: "+string.Join(", ",unsupported));
        Console.WriteLine("PASS: farming workers, combat/skills, rest/boost/quest/drop services, pause/stop ownership, relogin, conditional boundaries, nested bots, and command coverage.");
    }
}
