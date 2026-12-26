using System.Text.RegularExpressions;
using Grimoire.Botting;
using Grimoire.Game.Data;
using Newtonsoft.Json.Linq;

namespace Grimoire.Native;

public sealed partial class BotEngine
{
    private static readonly HashSet<string> ExtraCommands=new(StringComparer.Ordinal){"CmdBlank2","CmdBlank3","CmdClearTemp","CmdStopBotWithMessage","CmdBeep","CmdLog","CmdChange","CmdSetFPS","CmdSetClientLevel","CmdLogout","CmdFollow","CmdGotoPlayer","CmdLoadMapSwf","CmdKill","CmdKillFor","CmdRest","CmdSkillSet","CmdUseSkill","CmdUseSkill2","CmdBankSwap","CmdBankTransfer","CmdBankList","CmdBuy","CmdBuy2","CmdBuyByID","CmdBuyFast","CmdBuyFastByID","CmdBuyBack","CmdLoad","CmdLoad2","CmdSell","CmdEquip","CmdEquipSet","CmdGetDrop","CmdUseBoost","CmdWhitelist","CmdQuestlist","CmdLoadBot","CmdReturn","CmdPacket","CmdPacket2","CmdPacketlist2","CmdClientMessage","CmdToggleProvoke","CmdToggleProvokeInMap"};
    private readonly Queue<string> messages=new();
    private void Notice(string message){lock(messages){messages.Enqueue((message??"")[..Math.Min(1024,(message??"").Length)]);while(messages.Count>100)messages.Dequeue();}}
    private string[] Messages(){lock(messages)return messages.ToArray();}
    private async Task<bool> WaitFor(Run run,Func<Task<bool>> predicate,int milliseconds){long start=run.Clock.ElapsedMilliseconds;while(!await predicate()){if(run.Clock.ElapsedMilliseconds-start>=milliseconds)return false;await Delay(run,250);}return true;}
    private static readonly HashSet<string> Equippable=new(StringComparer.Ordinal){"Sword","Axe","Dagger","Gauntlet","Gun","HandGun","Bow","Mace","Polearm","Rifle","Staff","Wand","Whip","Class","Armor","Helm","Cape","Pet","Necklace","Misc","Item"};
    private async Task Equip(Run run,string name,bool safe){var item=(await Items(run)).FirstOrDefault(item=>Same(ItemName(item),name)&&Equippable.Contains(Field(item,"sType","Category")));if(item==null||Boolean(FieldToken(item,"bEquip","IsEquipped")))return;if(safe)await MoveOut(run);await ActionReady(run,"equipItem");await Call(run,"Equip",ItemId(item));await Until(run,async()=>(await Items(run)).Any(current=>ItemId(current)==ItemId(item)&&Boolean(FieldToken(current,"bEquip","IsEquipped"))));}
    private async Task Bank(Run run,string name,bool fromBank){await Call(run,"LoadBankItems");await Until(run,async()=>Truth(await Call(run,"IsBankLoaded")));bool present=Has(await Items(run,"Bank"),name);if(fromBank&&!present||!fromBank&&present)return;await MoveOut(run);await Call(run,"Transfer",fromBank?"Inventory":"Bank",name);await Until(run,async()=>Has(await Items(run,"Bank"),name)!=fromBank);}
    private async Task LoadShop(Run run,string id){await MoveOut(run);await ActionReady(run,"loadShop");await Call(run,"ResetShopInfo");await Call(run,"LoadShop",id);await Until(run,async()=>Truth(await Call(run,"IsShopLoaded")));}
    private async Task Buy(Run run,NativeCommand command,bool byId,bool load){string V(string key)=>Value(run,Text(command,key));if(load)await LoadShop(run,byId?V("ShopID"):V("ShopId"));await MoveOut(run);await ActionReady(run,"buyItem");var before=await Items(run);string target=byId?V("ItemID"):V("ItemName");int quantity=Quantity(before.FirstOrDefault(item=>byId?ItemId(item)==target:Same(ItemName(item),target)));if(byId)await Call(run,"BuyItemById",int.Parse(target),int.Parse(V("ShopID")),int.Parse(V("ShopItemID")),Boolean(command.Data.GetValueOrDefault("Manual")));else await Call(run,"BuyItem",target,Boolean(command.Data.GetValueOrDefault("Manual")));await Until(run,async()=>Quantity((await Items(run)).FirstOrDefault(item=>byId?ItemId(item)==target:Same(ItemName(item),target)))>quantity);}
    private async Task Boost(Run run,JToken item){string name=ItemName(item);if(Truth(await Call(run,"HasActiveBoost",name)))return;await ActionReady(run,"equipItem");await Call(run,"UseBoost",ItemId(item));await Until(run,async()=>Truth(await Call(run,"HasActiveBoost",name)));}
    private async Task Skill(Run run,NativeCommand command){string index=Value(run,Text(command,"Index")),monster=Value(run,Text(command,"Monster","*"));double hp=Numeric(await Call(run,"Health"))/Math.Max(1,Numeric(await Call(run,"HealthMax")))*100,mp=Numeric(await Call(run,"Mana"))/Math.Max(1,Numeric(await Call(run,"ManaMax")))*100;int safeHp=Number(command,"SafeHp"),safeMp=Number(command,"SafeMp");bool use=command.GetType().Name=="CmdUseSkill"?hp<=safeHp&&mp<=safeMp:safeHp!=100?hp<=safeHp:safeMp==100||mp<=safeMp;if(!use)return;if(Boolean(command.Data.GetValueOrDefault("Wait")))await Delay(run,Math.Max(0,Integer(await Call(run,"SkillAvailable",index))));if(command.GetType().Name=="CmdUseSkill"?index!="5":index!="5"||monster!="Self-targeted")await Call(run,"AttackMonster",Truth(await Call(run,"IsMonsterAvailable",monster))?monster:"*");await Call(run,"UseSkill",index);}
    private async Task UseSkills(Run run,refCursor cursor){
        var config=run.Config;var skills=config.Skills;int label=skills.FindIndex(skill=>SkillKind(Record(skill))==2&&Same(Field(Record(skill),"Text"),"["+run.SkillSet+"]"));
        if(label>=0){int first=label+1;if(first>=skills.Count||SkillKind(Record(skills[first]))==2)return;if(cursor.Index<first||cursor.Index>=skills.Count||SkillKind(Record(skills[cursor.Index]))==2)cursor.Index=first;var skill=Record(skills[cursor.Index++]);string index=Field(skill,"Index");if(config.WaitForSkill)await Delay(run,Math.Max(0,Integer(await Call(run,"SkillAvailable",index))));bool use=true;if(SkillKind(skill)==1){double percent=Boolean(skill["SafeHp"])?Numeric(await Call(run,"Health"))/Math.Max(1,Numeric(await Call(run,"HealthMax")))*100:Boolean(skill["SafeMp"])?Numeric(await Call(run,"Mana"))/Math.Max(1,Numeric(await Call(run,"ManaMax")))*100:Numeric(skill["SafePercentage"]);use=Boolean(skill["ComparisonType"])?percent>=Numeric(skill["SafePercentage"]):percent<=Numeric(skill["SafePercentage"]);}if(use)await Call(run,"UseSkill",index);
        }else{int index=cursor.Index%5+1;cursor.Index=index;if(index==5&&!(await Items(run)).Any(item=>Boolean(FieldToken(item,"bEquip","IsEquipped"))&&Field(item,"sType","Category")=="Item"))return;if(Truth(await Call(run,"CheckSkillAvailability",index.ToString())))await Call(run,"UseSkill",index.ToString());}
        await Delay(run,Math.Max(10,config.SkillDelay));
    }
    private sealed class refCursor{public int Index;}
    private static int SkillKind(JToken skill){string value=skill?["Type"]?.ToString()??"0";return int.TryParse(value,out var type)?type:value.ToLowerInvariant()switch{"normal"=>0,"safe"=>1,"label"=>2,_=>throw new FormatException("Invalid skill type.")};}
    private sealed class RestartCommandException:Exception{}
    private async Task BuyWithRecovery(Run run,NativeCommand command,bool byId,bool load){try{await Buy(run,command,byId,load);}catch(TimeoutException)when(run.Config.RelogUponItemBuyFailure){run.RelogRequested=true;await Connected(run);throw new RestartCommandException();}}
    private async Task Kill(Run run,string monster,Func<Task<bool>> progressed=null){
        long generation=run.RecoveryEpoch;if(!await WaitFor(run,async()=>Truth(await Call(run,"IsMonsterAvailable",monster)),8000))return;
        if(run.Config.WaitForAllSkills)await Delay(run,Math.Max(0,Integer(await Call(run,"AllSkillsAvailable"))));
        await Call(run,"AttackMonster",monster);var cursor=new refCursor();int unavailable=0;
        try{while(Truth(await Call(run,"HasTarget"))){await Connected(run);if(generation!=run.RecoveryEpoch)throw new RestartCommandException();if(Integer(await Call(run,"State"))==0)return;if(progressed!=null&&await progressed())return;if(progressed!=null){unavailable=Truth(await Call(run,"IsMonsterAvailable",monster))?0:unavailable+1;if(unavailable>=3)return;}
            string protectedTarget=monster=="Escherion"?"Staff of Inversion":monster=="Vath"?"Stalagbite":null;if(protectedTarget!=null&&Truth(await Call(run,"IsMonsterAvailable",protectedTarget)))await Call(run,"AttackMonster",protectedTarget);
            await UseSkills(run,cursor);await Delay(run,100);
        }}finally{if(!run.Cancellation.IsCancellationRequested)await Call(run,"CancelTarget");}
    }
    private async Task<string> Packet(Run run,string input){string text=Value(run,input);foreach(var pair in new[]{("{ROOM_ID}","RoomId"),("{ROOM_NUMBER}","RoomNumber"),("PLAYERNAME","Username"),("{GETMAP}","Map")})if(text.Contains(pair.Item1,StringComparison.Ordinal))text=text.Replace(pair.Item1,(await Call(run,pair.Item2)).ToString());text=Regex.Replace(text,@"-{2,}","-",RegexOptions.None,TimeSpan.FromMilliseconds(100));return Regex.Replace(text,@"1e[0-9]+",_=>Random.Shared.Next(1001,99999).ToString(),RegexOptions.None,TimeSpan.FromMilliseconds(100));}
    private string OwnedFile(string folder,string reference,string extension){if(storageRoot==null)throw new InvalidOperationException("Native file storage is unavailable.");string leaf=Path.GetFileName((reference??"").Replace('\\','/'));if(string.IsNullOrWhiteSpace(leaf)||!leaf.EndsWith(extension,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Import this dependency into native storage first.");string directory=Path.Combine(storageRoot,folder),file=Path.Combine(directory,leaf);if(new DirectoryInfo(directory).LinkTarget!=null||new FileInfo(file).LinkTarget!=null||new FileInfo(file).Length>8*1024*1024)throw new InvalidOperationException("Invalid native dependency.");return file;}
    private async Task ExecuteExtra(Run run,NativeCommand command){string kind=command.GetType().Name;string V(string key,string fallback="")=>Value(run,Text(command,key,fallback));
        switch(kind){
            case "CmdBlank2":case "CmdBlank3":case "CmdFollow":return; // These Windows commands are comments/no-ops too.
            case "CmdClearTemp":run.Variables.Clear();run.Integers.Clear();return;
            case "CmdStopBotWithMessage":Notice(V("Message","Bot stopped."));await Call(run,"native.alert",V("Message","Bot stopped."));run.Cancellation.Cancel();return;
            case "CmdBeep":for(int i=0;i<Math.Clamp(Number(command,"Times"),0,1000);i++){await Call(run,"native.beep");await Delay(run,150);}return;
            case "CmdLog":await Log(run,V("Text"));return;
            case "CmdChange":await Call(run,Boolean(command.Data.GetValueOrDefault("Guild"))?"ChangeGuild":"ChangeName",V("Text"));return;
            case "CmdSetFPS":await Call(run,"SetFPS",Number(command,"FPS"));return;
            case "CmdSetClientLevel":await Call(run,"sendClientPacket",new JObject{["t"]="xt",["b"]=new JObject{["r"]=-1,["o"]=new JObject{["cmd"]="levelUp",["intExpToLevel"]="0",["intLevel"]=await Call(run,"getGameObject","intLevelCap")}}}.ToString(Newtonsoft.Json.Formatting.None),"json");return;
            case "CmdLogout":await Call(run,"Logout");return;
            case "CmdGotoPlayer":if(!Rows(await Call(run,"PlayersInMap")).Any(player=>Same(player.ToString(),V("PlayerName")))){await ActionReady(run,"tfer");await Call(run,"GoTo",V("PlayerName"));await Until(run,async()=>Truth(await Call(run,"MapLoadComplete")));await Call(run,"SetSpawnPoint");run.BotCell=(await Call(run,"Cell")).ToString();run.BotPad=(await Call(run,"Pad")).ToString();}return;
            case "CmdLoadMapSwf":await ActionReady(run,"tfer");await Call(run,"LoadMap",V("Name"));await Until(run,async()=>Truth(await Call(run,"MapLoadComplete")));return;
            case "CmdSkillSet":run.SkillSet=V("Name").ToUpperInvariant();return;
            case "CmdUseSkill":case "CmdUseSkill2":await Skill(run,command);return;
            case "CmdKill":await Kill(run,V("Monster"));return;
            case "CmdKillFor":{string item=V("ItemName"),quantity=V("Quantity"),inventory=Number(command,"ItemType")==0?"Inventory":"Temp";while(!Has(await Items(run,inventory),item,quantity)){await Connected(run);int before=Quantity((await Items(run,inventory)).FirstOrDefault(row=>Same(ItemName(row),item)));await Kill(run,V("Monster"),async()=>Quantity((await Items(run,inventory)).FirstOrDefault(row=>Same(ItemName(row),item)))>before);await Delay(run,100);}await Call(run,"CancelTarget");return;}
            case "CmdRest":await Rest(run,Boolean(command.Data.GetValueOrDefault("Full")));return;
            case "CmdBankTransfer":await Bank(run,V("ItemName"),Boolean(command.Data.GetValueOrDefault("TransferFromBank")));return;
            case "CmdBankSwap":await Call(run,"LoadBankItems");await Until(run,async()=>Truth(await Call(run,"IsBankLoaded")));if(Has(await Items(run,"Bank"),V("BankItemName"))&&Has(await Items(run),V("InventoryItemName"))){await MoveOut(run);await Call(run,"BankSwap",V("InventoryItemName"),V("BankItemName"));await Until(run,async()=>!Has(await Items(run,"Bank"),V("BankItemName"))&&!Has(await Items(run),V("InventoryItemName")));}return;
            case "CmdBankList":await BankList(run,true);return;
            case "CmdLoad":case "CmdLoad2":await LoadShop(run,V("ShopId"));return;
            case "CmdBuy":case "CmdBuy2":await BuyWithRecovery(run,command,false,true);return;
            case "CmdBuyByID":await BuyWithRecovery(run,command,true,true);return;
            case "CmdBuyFast":await BuyWithRecovery(run,command,false,false);return;
            case "CmdBuyFastByID":await BuyWithRecovery(run,command,true,false);return;
            case "CmdBuyBack":{if(Has(await Items(run),V("ItemName")))return;await Call(run,"native.buybackReady");string id=(await Call(run,"native.buybackStart",V("ItemName"),Number(command,"PageNumberCap")))["id"].ToString();try{while(!Boolean((await Call(run,"native.buybackStep",id))["complete"]))await Delay(run,100);}finally{using var cleanup=new CancellationTokenSource(2000);try{await game(run.Session,"native.buybackCancel",new object[]{id},cleanup.Token);}catch{}}await Call(run,"Logout");return;}
            case "CmdSell":{var item=(await Items(run)).FirstOrDefault(item=>Same(ItemName(item),V("ItemName")));if(item==null)return;int before=Quantity(item);await MoveOut(run);await ActionReady(run,"sellItem");await Call(run,"SellItem",V("ItemName"));await Until(run,async()=>!Has(await Items(run),V("ItemName"))||Quantity((await Items(run)).FirstOrDefault(item=>Same(ItemName(item),V("ItemName"))))<before);return;}
            case "CmdEquip":await Equip(run,V("ItemName"),Boolean(command.Data.GetValueOrDefault("Safe")));return;
            case "CmdEquipSet":{var set=BotDocument.ReadSafeTree(await File.ReadAllTextAsync(OwnedFile("Sets",V("ItemName"),".gset"),run.Cancellation.Token));foreach(var item in Rows(set["Set"]))await Equip(run,Field(item,"Name"),true);return;}
            case "CmdUseBoost":{var item=(await Items(run)).FirstOrDefault(item=>Same(ItemName(item),V("ItemName"))&&Field(item,"sType","Category")=="ServerUse");if(item!=null)await Boost(run,item);return;}
            case "CmdGetDrop":await GetDrop(run,V("ItemName"));return;
            case "CmdWhitelist":await ChangeConfig(run,config=>{switch(Number(command,"State")){case 0:config.EnablePickup=true;break;case 1:config.EnablePickup=false;break;case 2:config.Drops.Clear();break;case 3:if(!config.Drops.Any(name=>Same(name,V("Item"))))config.Drops.Add(V("Item"));break;case 4:config.Drops.RemoveAll(name=>Same(name,V("Item")));break;}});return;
            case "CmdQuestlist":await ChangeConfig(run,config=>{int action=Number(command,"state");string id=V("QuestID");if(action==2)config.Quests.Clear();else if(action==1)config.Quests.RemoveAll(quest=>Field(Record(quest),"QuestID","Id")==id&&Field(Record(quest),"ItemId","ItemID")==V("ItemID"));else if(!config.Quests.Any(quest=>Field(Record(quest),"QuestID","Id")==id)){var quest=new Quest();quest.Data["QuestID"]=int.Parse(id);quest.Data["ItemId"]=V("ItemID");config.Quests.Add(quest);}});return;
            case "CmdToggleProvoke":await ChangeConfig(run,config=>config.ProvokeMonsters=Number(command,"Type")==0?false:Number(command,"Type")==1||!config.ProvokeMonsters);return;
            case "CmdToggleProvokeInMap":await ChangeConfig(run,config=>config.ProvokeAllMonster=Number(command,"Type")==0?false:Number(command,"Type")==1||!config.ProvokeAllMonster);run.ProvokePacket=V("ProvokePacket");return;
            case "CmdPacket":case "CmdPacket2":{string packet=await Packet(run,V("Packet"));await Call(run,Boolean(command.Data.GetValueOrDefault("Client"))?"sendClientPacket":"native.sendServerPacket",packet,packet.TrimStart().StartsWith('{')?"json":packet.TrimStart().StartsWith('<')?"xml":"str");await Delay(run,kind=="CmdPacket2"?Number(command,"Delay"):packet.Contains("%xt%zm%gar%")?700:2000);return;}
            case "CmdPacketlist2":run.PacketSpam=Number(command,"Type")==0?false:Number(command,"Type")==1||!run.PacketSpam;run.SpamPacket=V("Packet");run.SpamDelay=DelayValue(Number(command,"Delay"));return;
            case "CmdClientMessage":await Call(run,"sendClientPacket",Boolean(command.Data.GetValueOrDefault("IsWarning"))?"%xt%warning%-1%"+V("Messages")+"%":"%xt%server%-1%"+V("Messages")+"%","str");return;
            case "CmdLoadBot":{if(run.Calls.Count>=16)throw new InvalidOperationException("Nested bot limit exceeded.");string reference=V("BotFilePath");if(string.IsNullOrWhiteSpace(reference))reference=V("BotFileName");var next=BotDocument.Load(await File.ReadAllTextAsync(OwnedFile("Bots",reference,".gbot"),run.Cancellation.Token));ValidateFeatures(next);await run.Effects.WaitAsync(run.Cancellation.Token);try{run.Calls.Push((run.Config,run.Index,run.Name));run.Config=next;run.Index=-1;run.Delay=next.BotDelay;run.Name=Path.GetFileNameWithoutExtension(V("BotFileName","Nested bot"));run.Epoch++;}finally{run.Effects.Release();}return;}
            case "CmdReturn":if(run.Calls.TryPop(out var parent)){await run.Effects.WaitAsync(run.Cancellation.Token);try{run.Config=parent.config;run.Index=parent.index;run.Name=parent.name;run.Delay=run.Config.BotDelay;run.Epoch++;}finally{run.Effects.Release();}}return;
            default:throw new NotSupportedException();
        }
    }
    private async Task Log(Run run,string text){
        if(text.Contains("{CLEAR}",StringComparison.Ordinal)){lock(messages)messages.Clear();return;}
        foreach(var field in new[]{("USERNAME","Username"),("MAP","Map"),("ROOM_ID","RoomId"),("ROOM_NUM","RoomNumber"),("GOLD","Gold"),("LEVEL","Level"),("CELL","Cell"),("PAD","Pad"),("HEALTH","Health"),("MANA","Mana")})if(text.Contains("{"+field.Item1+"}"))text=text.Replace("{"+field.Item1+"}",(await Call(run,field.Item2)).ToString());
        text=text.Replace("{TIME}",DateTime.Now.ToString("HH:mm:ss")).Replace("{TIME: 12}",DateTime.Now.ToString("hh:mm:ss tt")).Replace("{TIME: 24}",DateTime.Now.ToString("HH:mm:ss"));
        var inventory=await Items(run);var factions=Rows(await Call(run,"GetFactions"));
        text=Regex.Replace(text,@"\{(ITEM MAX|ITEM|REP XP|REP CURRENT|REP REMAINING|REP REQUIRED|REP RANK|REP TOTAL|INT VALUE):\s*(.*?)\}",match=>{
            string key=match.Groups[1].Value.ToUpperInvariant(),name=match.Groups[2].Value;
            if(key=="INT VALUE")return run.Integers[name].ToString();
            var item=inventory.FirstOrDefault(item=>ItemName(item)==name);if(key=="ITEM")return Quantity(item).ToString();if(key=="ITEM MAX")return Integer(FieldToken(item,"iStk","MaxStack")).ToString();
            var raw=factions.FirstOrDefault(item=>Field(item,"sName","Name")==name);var faction=new Faction{TotalRep=Integer(FieldToken(raw,"iRep","TotalRep"))};
            return key switch{"REP XP"=>faction.Rep+"/"+faction.RequiredRep,"REP CURRENT"=>faction.Rep.ToString(),"REP REMAINING"=>faction.RemainingRep.ToString(),"REP REQUIRED"=>faction.RequiredRep.ToString(),"REP RANK"=>faction.Rank.ToString(),_=>faction.TotalRep.ToString()};
        },RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(100));Notice(text);
    }
}
