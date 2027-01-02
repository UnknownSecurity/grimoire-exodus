using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Grimoire.Native;

public sealed partial class BotEngine
{
    private static readonly Regex LegacyVariables=new(@"\[(.*?)\]",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
    private static readonly Regex LegacyArithmetic=new(@"\A[0-9+\-*/%.()\s]+\z",RegexOptions.CultureInvariant);
    private static readonly Regex LegacyNumericPrefix=new(@"\A\s*[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?",RegexOptions.CultureInvariant);
    private static bool IsLegacyStatement(string kind)=>kind is "CmdMonstersLessThan" or "CmdPlayerAuraLessThan" or "CmdTargetAuraLessThan" or "CmdTargetAuraGreaterThan" or "CmdTargetHealthLessThan" or "CmdVarEqualVar";
    private static int LegacyInteger(string value)=>int.TryParse(value,out var number)?number:0;

    private async Task<bool> LegacyStatement(Run run,NativeCommand command)
    {
        string kind=command.GetType().Name;
        if(kind=="CmdVarEqualVar")return string.Equals(await LegacyComparison(run,Text(command,"Value1")),await LegacyComparison(run,Text(command,"Value2")),StringComparison.Ordinal);
        string a=Value(run,Text(command,"Value1")),b=Value(run,Text(command,"Value2","false"));
        if(kind=="CmdMonstersLessThan")return Rows(await Call(run,"GetVisibleMonstersInCell")).Count < int.Parse(a);
        if(kind=="CmdTargetHealthLessThan"){
            if(!Truth(await Call(run,"HasTarget")))return !string.Equals(b,"false",StringComparison.OrdinalIgnoreCase);
            return Integer(await Call(run,"getGameObject","world.myAvatar.target.dataLeaf.intHP"))<=LegacyInteger(a);
        }
        int aura=await LegacyAura(run,kind=="CmdPlayerAuraLessThan",a),threshold=LegacyInteger(Value(run,Text(command,"Value2")));
        return kind=="CmdTargetAuraGreaterThan"?aura>threshold:aura<threshold;
    }

    private async Task<int> LegacyAura(Run run,bool self,string name)
    {
        if(!self&&!Truth(await Call(run,"HasTarget")))return 0;
        var value=await Call(run,"getGameObject",self?"world.myAvatar.dataLeaf.auras":"world.myAvatar.target.dataLeaf.auras");
        if(value is not JArray auras)return 0;
        int result=0;
        foreach(var aura in auras.OfType<JObject>()){
            if(aura["nam"]?.Type!=JTokenType.String||name==null||!string.Equals(LegacyAuraName(aura.Value<string>("nam")),LegacyAuraName(name),StringComparison.OrdinalIgnoreCase))continue;
            var scalar=aura["val"] as JValue;
            Match prefix=LegacyNumericPrefix.Match(Convert.ToString(scalar?.Value,CultureInfo.InvariantCulture)??string.Empty);
            result=prefix.Success&&double.TryParse(prefix.Value,NumberStyles.Float,CultureInfo.InvariantCulture,out double number)&&!double.IsInfinity(number)&&number>0?(int)Math.Min(int.MaxValue,Math.Ceiling(number)):1;
        }
        return result;
    }

    private static string LegacyAuraName(string value)
    {
        if(value==null)return null;
        int space=value.IndexOf(' ');
        return space<0?value:value.Remove(space,1);
    }

    private async Task<string> LegacyComparison(Run run,string value)
    {
        string result=value??string.Empty;
        if(result.Contains("{PLAYERNAME}"))result=result.Replace("{PLAYERNAME}",(await Call(run,"Username"))?.ToString()??string.Empty);
        // This legacy resolver has five expansion passes and ordinal comparison.
        // Keep it separate from the ordinary one-pass command value resolver.
        for(int depth=0;depth<5&&result.Length<=32768;depth++){
            string expanded;
            int available=32768-result.Length;
            try{
                expanded=LegacyVariables.Replace(result,match=>{
                    string key=match.Groups[1].Value;
                    if(!run.Variables.TryGetValue(key,out string text))text=run.Integers.TryGetValue(key,out int number)?number.ToString(CultureInfo.CurrentCulture):match.Value;
                    text??=string.Empty;
                    if(text.Length-match.Length>available)return match.Value;
                    available-=text.Length-match.Length;
                    return text;
                });
            }catch(RegexMatchTimeoutException){return result;}
            if(expanded==result)break;
            result=expanded;
        }
        if(result.Length<=4096&&LegacyArithmetic.IsMatch(result)&&LegacyBoundedNesting(result)){
            try{
                using var table=new DataTable();
                return Convert.ToString(table.Compute(result,string.Empty),CultureInfo.CurrentCulture);
            }catch(Exception error)when(error is EvaluateException or SyntaxErrorException or OverflowException or DivideByZeroException or FormatException){ }
        }
        return result;
    }

    private static bool LegacyBoundedNesting(string value)
    {
        int depth=0;
        foreach(char character in value){
            if(character=='('&&++depth>64)return false;
            if(character==')')depth--;
        }
        return true;
    }
}
