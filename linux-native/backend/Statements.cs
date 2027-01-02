using Newtonsoft.Json.Linq;

namespace Grimoire.Native;

public sealed partial class BotEngine
{
    private static readonly HashSet<string> StatementCommands=new(StringComparer.Ordinal){
        "CmdMonstersLessThan","CmdPlayerAuraLessThan","CmdTargetAuraLessThan","CmdTargetAuraGreaterThan","CmdTargetHealthLessThan","CmdVarEqualVar",
        "CmdAvailableMonstersGreaterThan","CmdAvailableMonstersLessThan","CmdVisibleMonstersGreaterThan","CmdVisibleMonstersLessThan","CmdCellIs","CmdCellIsNot","CmdEquipped","CmdNotEquipped","CmdFactionRankGreaterThan","CmdFactionRankLessThan","CmdGetClassWithVar","CmdGoldGreaterThan","CmdGoldLessThan","CmdHealthGreaterThan","CmdHealthLessThan","CmdHealthPercentageGreaterThan","CmdHealthPercentageLessThan","CmdInBank","CmdNotInBank","CmdInCombat","CmdNotInCombat","CmdInHouse","CmdNotInHouse","CmdInInventory","CmdNotInInventory","CmdInTemp","CmdNotInTemp","CmdIsMaxStack","CmdIsNotMaxStack","CmdIsMember","CmdIsNotMember","CmdItemPickupable","CmdItemNotPickupable","CmdLevelGreaterThan","CmdLevelLessThan","CmdLevelIs","CmdListInInv","CmdManaGreaterThan","CmdManaLessThan","CmdMapIs","CmdMapIsNot","CmdMonsterHealthGreaterThan","CmdMonsterHealthLessThan","CmdMonsterInRoom","CmdMonsterNotInRoom","CmdPlayerEquippedClass","CmdPlayerNotEquippedClass","CmdPlayerInCombat","CmdPlayerNotInCombat","CmdPlayerInRoom","CmdPlayerNotInRoom","CmdPlayerIsInCell","CmdPlayerIsNotInCell","CmdPlayerIsInMyCell","CmdPlayerIsNotInMyCell","CmdPlayersGreaterThan","CmdPlayersLessThan","CmdPlayersInCellGreaterThan","CmdPlayersInCellLessThan","CmdPlayersInMyCellGreaterThan","CmdPlayersInMyCellLessThan","CmdQuestAvailable","CmdQuestNotAvailable","CmdQuestCompleted","CmdQuestNotCompleted","CmdQuestInProgress","CmdQuestNotInProgress","CmdSkillIsAvailable","CmdSkillIsNotAvailable",
        "CmdPlayerAuraIsActive","CmdPlayerAuraIsNotActive","CmdPlayerAuraStringValIs","CmdPlayerAuraStringValIsNot","CmdPlayerAuraValIs","CmdPlayerAuraValIsNot","CmdPlayerAuraValIsGreaterThan","CmdPlayerAuraValIsLessThan","CmdTargetAuraIsActive","CmdTargetAuraIsNotActive","CmdTargetAuraStringValIs","CmdTargetAuraStringValIsNot","CmdTargetAuraValIs","CmdTargetAuraValIsNot","CmdTargetAuraValIsGreaterThan","CmdTargetAuraValIsLessThan"};
    private async Task<bool> Statement(Run run,NativeCommand command)
    {
        if(IsLegacyStatement(command.GetType().Name))return await LegacyStatement(run,command);
        string kind=command.GetType().Name,a=Value(run,Text(command,"Value1")),b=Value(run,Text(command,"Value2"));
        bool negative=kind.Contains("Not",StringComparison.Ordinal);bool result;
        if(kind=="CmdGetClassWithVar"){run.Variables[Text(command,"Value1")]=(await Call(run,"Class")).ToString();return true;}
        if(kind.Contains("Aura",StringComparison.Ordinal)){
            string target=kind.StartsWith("CmdPlayer",StringComparison.Ordinal)?"Self":"Target";
            if(kind.Contains("StringVal",StringComparison.Ordinal))result=Truth(await Call(run,"isAuraWithStrValActive",target,a,b));
            else if(kind.Contains("Val",StringComparison.Ordinal))result=Truth(await Call(run,"auraComparison",target,kind.Contains("Greater")?"Greater":kind.Contains("Less")?"Less":"Equal",a,int.Parse(b)));
            else result=Truth(await Call(run,"isAuraActive",target,a));return negative?!result:result;
        }
        if(kind.Contains("Quest",StringComparison.Ordinal)){await LoadQuest(run,a);result=Truth(await Call(run,kind.Contains("Available")?"IsAvailable":kind.Contains("Completed")?"CanComplete":"IsInProgress",a));return negative?!result:result;}
        if(kind.Contains("SkillIs",StringComparison.Ordinal)){result=Truth(await Call(run,"CheckSkillAvailability",a));return negative?!result:result;}
        if(kind is "CmdInCombat" or "CmdNotInCombat"){result=Integer(await Call(run,"State"))==2;return negative?!result:result;}
        if(kind is "CmdIsMember" or "CmdIsNotMember"){result=Truth(await Call(run,"IsMember"));return negative?!result:result;}
        if(kind is "CmdCellIs" or "CmdCellIsNot"){if(a is "Wait" or "Blank")a="Enter";result=Same((await Call(run,"Cell")).ToString(),a);return negative?!result:result;}
        if(kind is "CmdMapIs" or "CmdMapIsNot"){result=Same((await Call(run,"Map")).ToString().Split('-')[0],a.Split('-')[0]);return negative?!result:result;}
        if(kind is "CmdMonsterInRoom" or "CmdMonsterNotInRoom"){result=Truth(await Call(run,"IsMonsterAvailable",a));return negative?!result:result;}
        if(kind is "CmdItemPickupable" or "CmdItemNotPickupable"){result=Truth(await Call(run,"HasDrop",a));return negative?!result:result;}
        if(kind is "CmdInInventory" or "CmdNotInInventory" or "CmdInBank" or "CmdNotInBank" or "CmdInHouse" or "CmdNotInHouse" or "CmdInTemp" or "CmdNotInTemp"){
            var items=await Items(run,kind.Contains("Bank")?"Bank":kind.Contains("House")?"House":kind.Contains("Temp")?"Temp":"Inventory");result=Has(items,a,b);return negative?!result:result;}
        if(kind is "CmdEquipped" or "CmdNotEquipped"){var item=(await Items(run)).FirstOrDefault(item=>Same(ItemName(item),a));result=Boolean(FieldToken(item,"bEquip","IsEquipped"));return negative?!result:result;}
        if(kind is "CmdIsMaxStack" or "CmdIsNotMaxStack"){var item=(await Items(run)).FirstOrDefault(item=>Same(ItemName(item),a));result=item!=null&&Quantity(item)>=Integer(FieldToken(item,"iStk","MaxStack"));return negative?!result:result;}
        if(kind=="CmdListInInv"){var items=await Items(run);return run.Config.Items.All(name=>Has(items,name,"1"));}
        if(kind.Contains("EquippedClass")){result=Truth(await Call(run,"CheckPlayerClass",a,b));return negative?!result:result;}
        if(kind is "CmdPlayerInCombat" or "CmdPlayerNotInCombat"){result=Truth(await Call(run,"CheckPlayerInCombat",a));return negative?!result:result;}
        if(kind is "CmdPlayerInRoom" or "CmdPlayerNotInRoom"){result=Rows(await Call(run,"PlayersInMap")).Any(item=>Same(item.ToString(),a));return negative?!result:result;}
        if(kind.Contains("PlayerIs",StringComparison.Ordinal)){
            string cell=kind.Contains("MyCell")?(await Call(run,"Cell")).ToString():b;
            var players=Rows(await Call(run,"AvatarsInMap"));result=players.Any(player=>Field(player,"strFrame","Cell")==cell&&Same(Field(player,kind.Contains("MyCell")?"strUsername":"uoName",kind.Contains("MyCell")?"Username":"Name"),a));return negative?!result:result;
        }
        double value,threshold;
        if(kind.Contains("FactionRank")){var faction=Rows(await Call(run,"GetFactions")).FirstOrDefault(item=>Field(item,"sName","Name")==a);value=new Grimoire.Game.Data.Faction{TotalRep=Integer(FieldToken(faction,"iRep","TotalRep"))}.Rank;threshold=int.Parse(b,System.Globalization.CultureInfo.InvariantCulture);}
        else if(kind.Contains("MonsterHealth")){value=Numeric(await Call(run,"MonsterHealth",a));threshold=double.Parse(b,System.Globalization.CultureInfo.InvariantCulture);}
        else if(kind.Contains("PlayersIn",StringComparison.Ordinal)){string cell=kind.Contains("MyCell")?(await Call(run,"Cell")).ToString():a;value=Rows(await Call(run,"AvatarsInMap")).Count(player=>Same(Field(player,"strFrame","Cell"),cell));threshold=double.Parse(kind.Contains("MyCell")?a:b,System.Globalization.CultureInfo.InvariantCulture);}
        else if(kind.StartsWith("CmdPlayers",StringComparison.Ordinal)){value=Rows(await Call(run,"PlayersInMap")).Count;threshold=double.Parse(a,System.Globalization.CultureInfo.InvariantCulture);}
        else if(kind.Contains("Monsters",StringComparison.Ordinal)){value=Rows(await Call(run,kind.Contains("Visible")?"GetVisibleMonstersInCell":"GetMonstersInCell")).Count;threshold=double.Parse(a,System.Globalization.CultureInfo.InvariantCulture);}
        else{string field=kind.Contains("Gold")?"Gold":kind.Contains("Level")?"Level":kind.Contains("Mana")?"Mana":"Health";value=Numeric(await Call(run,field));if(kind.Contains("Percentage"))value=value/Math.Max(1,Numeric(await Call(run,"HealthMax")))*100;threshold=double.Parse(a,System.Globalization.CultureInfo.InvariantCulture);}
        return kind=="CmdLevelIs"?value==threshold:kind.Contains("GreaterThan")?value>threshold:value<threshold;
    }
}
