using System.Globalization;
using Newtonsoft.Json.Linq;

namespace Grimoire.Native;

internal static class NativeDictionary
{
    public static JToken GetValueOrDefault(this IDictionary<string,JToken> values,string key)=>values.TryGetValue(key,out var value)?value:null;
}

public sealed partial class BotEngine
{
    private CancellationToken Token(Run run)=>serviceEpoch.Value.HasValue?run.ServiceCancellation.Token:run.Cancellation.Token;
    private async Task Delay(Run run,int milliseconds){await Task.Delay(Math.Max(10,DelayValue(milliseconds)),Token(run));await run.Gate.Task.WaitAsync(Token(run));}
    private static JToken FieldToken(JToken value,params string[] names){foreach(string name in names)if(value is JObject obj&&obj.TryGetValue(name,StringComparison.OrdinalIgnoreCase,out var result))return result;return null;}
    private static string Field(JToken value,params string[] names)=>FieldToken(value,names)?.ToString()??"";
    private static double Numeric(JToken value)=>double.TryParse(value?.ToString(),NumberStyles.Float,CultureInfo.InvariantCulture,out var result)&&double.IsFinite(result)?result:0;
    private static int Integer(JToken value)=>(int)Math.Clamp(Numeric(value),int.MinValue,int.MaxValue);
    private static bool Boolean(JToken value)=>Truth(value)||value?.ToString()=="1";
    private static JToken Record(NativeRecord value)=>value==null?new JObject():JObject.FromObject(value.Data);
    private static JArray Rows(JToken value){if(value is JArray array)return array;if(value is JObject obj&&obj["$values"] is JArray wrapped)return wrapped;if(value is JObject)return new JArray(value.Children<JProperty>().Select(property=>property.Value));return new JArray();}
    private static string ItemName(JToken item)=>Field(item,"sName","Name");
    private static string ItemId(JToken item)=>Field(item,"ItemID","Id","id");
    private static int Quantity(JToken item)=>Integer(FieldToken(item,"iQty","Quantity"));
    private static bool Same(string left,string right)=>string.Equals(left,right,StringComparison.OrdinalIgnoreCase);
    private static bool Has(JArray items,string name,string quantity="*"){var item=items.FirstOrDefault(item=>Same(ItemName(item),name));return item!=null&&(quantity=="*"||Quantity(item)>=int.Parse(quantity,CultureInfo.InvariantCulture));}
    private async Task<JArray> Items(Run run,string kind="Inventory")=>Rows(await Call(run,kind switch{"Bank"=>"GetBankItems","Temp"=>"GetTempItems","House"=>"GetHouseItems",_=>"GetInventoryItems"}));
    private async Task ChangeConfig(Run run,Action<Grimoire.Botting.Configuration> action){await run.Effects.WaitAsync(run.Cancellation.Token);try{var next=run.Config.NativeCopy();action(next);ValidateFeatures(next);run.Config=next;run.Epoch++;}finally{run.Effects.Release();}}
    private async Task MoveOut(Run run){if(Integer(await Call(run,"State"))==2){await Call(run,"Jump",(await Call(run,"Cell")).ToString(),(await Call(run,"Pad")).ToString());await Until(run,async()=>Integer(await Call(run,"State"))!=2);}}
    private async Task ActionReady(Run run,string action)=>await Until(run,async()=>Truth(await Call(run,"IsActionAvailable",action)));
    private async Task LoadQuest(Run run,string id){if(!Rows(await Call(run,"GetQuestTree")).Any(item=>Field(item,"QuestID","Id")==id)){await Call(run,"LoadQuest",id);await Until(run,async()=>Rows(await Call(run,"GetQuestTree")).Any(item=>Field(item,"QuestID","Id")==id));}}
    private async Task AcceptQuest(Run run,string id){await LoadQuest(run,id);if(!Truth(await Call(run,"IsInProgress",id))){await ActionReady(run,"acceptQuest");await Call(run,"Accept",id);await Until(run,async()=>Truth(await Call(run,"IsInProgress",id)));}}
    private async Task CompleteQuest(Run run,string id,string item){try{await LoadQuest(run,id);if(!Truth(await Call(run,"CanComplete",id)))return;if(run.Config.ExitCombatBeforeQuest)await MoveOut(run);await ActionReady(run,"tryQuestComplete");await Call(run,"Complete",id,string.IsNullOrEmpty(item)?"-1":item,false);await Until(run,async()=>!Truth(await Call(run,"IsInProgress",id)));}catch(TimeoutException)when(run.Config.RelogUponQuestFailure){run.RelogRequested=true;if(serviceEpoch.Value.HasValue)throw new ServiceChangedException();await Connected(run);throw new RestartCommandException();}}
    private static bool NeedsGame(Grimoire.Botting.IBotCommand command)=>!Control.Contains(command.GetType().Name)&&command.GetType().Name is not("CmdBlank2" or "CmdBlank3" or "CmdClearTemp" or "CmdStopBotWithMessage" or "CmdBeep" or "CmdLoadBot" or "CmdReturn" or "CmdWhitelist" or "CmdSkillSet");
}
