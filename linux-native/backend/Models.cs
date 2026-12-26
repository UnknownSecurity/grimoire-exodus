using Grimoire.Botting;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Grimoire.Native
{
    public class NativeRecord
    {
        [JsonExtensionData] public IDictionary<string,JToken> Data { get; set; } = new Dictionary<string,JToken>();
    }
    public class NativeCommand : NativeRecord, IBotCommand
    {
        public Task Execute(IBotEngine instance) => throw new NotSupportedException("Use the native executor registry.");
    }
    public static class BotDocument
    {
        public static Configuration Load(string text)
        {
            ReadSafeTree(text);
            var config=JsonConvert.DeserializeObject<Configuration>(text,BotJson.CreateSettings());
            if(config?.Commands==null || config.Commands.Count>20000 || config.Commands.Any(command=>command==null))throw new InvalidOperationException("Invalid bot commands.");
            if(config.BotDelay<0 || config.BotDelay>3600000)throw new InvalidOperationException("Invalid bot delay.");
            return config;
        }
        public static JToken ReadSafeTree(string text)
        {
            if(text==null || text.Length>8*1024*1024)throw new InvalidOperationException("Bot file is too large.");
            using var reader=new JsonTextReader(new StringReader(text)){MaxDepth=128};
            var raw=JToken.Load(reader,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});
            while(reader.Read())if(reader.TokenType!=JsonToken.Comment)throw new InvalidOperationException("Unexpected trailing bot data.");
            ValidateMetadata(raw,0);
            return raw;
        }
        private static void ValidateMetadata(JToken token,int depth)
        {
            if(depth>128)throw new InvalidOperationException("Bot nesting is too deep.");
            if(token is JObject obj && obj.TryGetValue("$type",out var metadata))
            {
                if(metadata.Type!=JTokenType.String)throw new InvalidOperationException("Invalid type metadata.");
                string name=(string)metadata;int level=0,split=-1;
                for(int index=0;index<name.Length;index++){if(name[index]=='[')level++;if(name[index]==']')level--;if(name[index]==','&&level==0){split=index;break;}}
                BotJson.CreateSettings().SerializationBinder.BindToType(split<0?null:name.Substring(split+1).Trim(),split<0?name:name.Substring(0,split));
            }
            foreach(var child in token is JObject record?record.Properties().Select(property=>property.Value):token.Children())ValidateMetadata(child,depth+1);
        }
        public static string Save(Configuration configuration)=>JsonConvert.SerializeObject(configuration,Formatting.Indented,BotJson.CreateSettings());
    }
}
namespace Grimoire.Game
{
    public sealed class GameSessionState
    {
        private static readonly AsyncLocal<GameSessionState> State=new();
        public static GameSessionState Current => State.Value ??=new GameSessionState();
        public static void Reset()=>State.Value=new GameSessionState();
        public Grimoire.Botting.Configuration DefaultConfiguration { get; }=new Grimoire.Botting.Configuration();
        public Dictionary<string,int> TempValues { get; }=new();
        public Dictionary<string,string> TempVariables { get; }=new();
    }
}
namespace Grimoire.UI
{
    public interface ISetInterface {}
    public class SetItem : Grimoire.Native.NativeRecord {}
    public class Item : Grimoire.Native.NativeRecord,ISetInterface {}
}
