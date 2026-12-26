using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Grimoire.PluginSdk;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Newtonsoft.Json.Linq;

namespace Grimoire.Native;

public sealed class PluginHost
{
    private readonly string directory;
    private readonly BotEngine bot;
    private readonly Func<string,string,object[],CancellationToken,Task<JToken>> game;
    private readonly Dictionary<string,Build> builds=new();
    private readonly Queue<string> output=new();
    private readonly object sync=new();
    private readonly SemaphoreSlim transitions=new(1,1);
    private Task running=Task.CompletedTask;
    private CancellationTokenSource cancellation;
    private string state="Idle",runId;
    private sealed record Build(string Name,byte[] Bytes,object[] Diagnostics,bool Success);
    public PluginHost(string directory,BotEngine bot,Func<string,string,object[],CancellationToken,Task<JToken>> game){this.directory=directory;this.bot=bot;this.game=game;}
    public const string Template="using System.Threading;\nusing System.Threading.Tasks;\nusing Grimoire.PluginSdk;\n\n[PluginEntry]\npublic sealed class MyPlugin : PluginBase\n{\n    public override string Name => \"MyPlugin\";\n    public override async Task RunAsync(CancellationToken token)\n    {\n        var snapshot = await Context.Bot.GetSnapshotAsync();\n        Context.Log(snapshot.IsRunning ? \"Bot is running.\" : \"Bot is stopped.\");\n    }\n    public override Task TestAsync(CancellationToken token)\n    {\n        Context.Log(\"SDK self-test completed.\");\n        return Task.CompletedTask;\n    }\n}\n";
    public static string Name(string name){if(name==null||!System.Text.RegularExpressions.Regex.IsMatch(name,@"\A[A-Za-z][A-Za-z0-9_-]{0,63}\z"))throw new InvalidOperationException("Use a project name with letters, numbers, underscores, or hyphens.");return name;}
    public object Project(string name){name=Name(name);string file=Path.Combine(directory,"Sources",name+".cs");return new{name,source=File.Exists(file)?File.ReadAllText(file):Template};}
    public async Task Save(string name,string source){name=Name(name);ValidateSource(source);await AtomicText(Path.Combine(directory,"Sources",name+".cs"),source);}
    private static void ValidateSource(string source){if(source==null||Encoding.UTF8.GetByteCount(source)>256*1024)throw new InvalidOperationException("Plugin source is too large.");}
    public object Compile(string name,string source)
    {
        name=Name(name);ValidateSource(source);
        var syntax=CSharpSyntaxTree.ParseText(source,new CSharpParseOptions(LanguageVersion.CSharp7_3));
        var trusted=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator);
        var references=trusted.Append(typeof(IPlugin).Assembly.Location).Distinct().Select(file=>MetadataReference.CreateFromFile(file));
        var compilation=CSharpCompilation.Create("NativePlugin_"+Guid.NewGuid().ToString("N"),new[]{syntax},references,new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,optimizationLevel:OptimizationLevel.Release));
        using var bytes=new MemoryStream();var result=compilation.Emit(bytes);
        var diagnostics=result.Diagnostics.Where(item=>item.Severity!=DiagnosticSeverity.Hidden).Take(200).Select(item=>{
            var span=item.Location.GetLineSpan();return (object)new{Id=item.Id,Severity=item.Severity.ToString(),Message=item.GetMessage(),Line=span.StartLinePosition.Line+1,Column=span.StartLinePosition.Character+1,EndLine=span.EndLinePosition.Line+1,EndColumn=span.EndLinePosition.Character+1};}).ToArray();
        var id=Guid.NewGuid().ToString("N");lock(sync){if(builds.Count>=8)builds.Remove(builds.Keys.First());builds[id]=new(name,result.Success?bytes.ToArray():Array.Empty<byte>(),diagnostics,result.Success);}
        return new{buildId=id};
    }
    private Build GetBuild(string id){lock(sync)return builds.TryGetValue(id??"",out var build)?build:throw new InvalidOperationException("Compile the plugin again.");}
    public object BuildStatus(string id){var build=GetBuild(id);return new{complete=true,success=build.Success,diagnostics=build.Diagnostics};}
    public object Check(string name,string source){var result=JObject.FromObject(Compile(name,source));var build=GetBuild((string)result["buildId"]);return new{diagnostics=build.Diagnostics};}
    public byte[] Export(string id){var build=GetBuild(id);if(!build.Success)throw new InvalidOperationException("Build the plugin successfully before exporting.");return build.Bytes;}
    public object UseInstalled(string name,byte[] bytes){PluginCatalog.Validate(bytes);string id=Guid.NewGuid().ToString("N");lock(sync){if(builds.Count>=8)builds.Remove(builds.Keys.First());builds[id]=new(name,bytes,Array.Empty<object>(),true);}return new{buildId=id};}
    public object Status(){lock(sync)return new{state,output=output.ToArray(),runId};}
    private void Log(string text){lock(sync){output.Enqueue((text??"").Substring(0,Math.Min(1024,(text??"").Length)));while(output.Count>200)output.Dequeue();}}
    public async Task Start(string buildId,string session,bool test)
    {
        var build=GetBuild(buildId);if(!build.Success)throw new InvalidOperationException("Build the plugin successfully before running.");
        if(!test&&!Guid.TryParse(session,out _))throw new InvalidOperationException("Select a native client.");
        await transitions.WaitAsync();try{
            if(!running.IsCompleted)throw new InvalidOperationException("Stop the current plugin before starting another.");
            if(!test&&!bot.IsSessionActive(session))throw new InvalidOperationException("The selected client has ended.");
            cancellation?.Dispose();cancellation=test?new():CancellationTokenSource.CreateLinkedTokenSource(bot.SessionLifetime(session));var token=cancellation.Token;runId=Guid.NewGuid().ToString("N");lock(sync){output.Clear();state="Running";}
            running=Task.Run(async()=>{
                var load=new AssemblyLoadContext("NativePlugin_"+runId,true);IPlugin plugin=null;
                try{
                    load.Resolving+=(_,name)=>name.Name==typeof(IPlugin).Assembly.GetName().Name?typeof(IPlugin).Assembly:null;
                    using var source=new MemoryStream(build.Bytes);var assembly=load.LoadFromStream(source);
                    var entries=assembly.GetTypes().Where(type=>!type.IsAbstract&&typeof(IPlugin).IsAssignableFrom(type)&&type.GetCustomAttribute<PluginEntryAttribute>()!=null).ToArray();
                    if(entries.Length!=1)throw new InvalidOperationException();
                    plugin=(IPlugin)Activator.CreateInstance(entries[0]);
                    var context=new Context(this,bot,game,build.Name,session,test,token);
                    plugin.Initialize(context);
                    if(test)await plugin.TestAsync(token);else await plugin.RunAsync(token);
                    lock(sync)state=token.IsCancellationRequested?"Stopped":"Completed";
                }catch(OperationCanceledException)when(token.IsCancellationRequested){lock(sync)state="Stopped";}
                catch{lock(sync)state="Failed";Log("Plugin failed. Review its source and native SDK compatibility.");}
                finally{try{plugin?.Dispose();}catch{Log("Plugin cleanup failed.");}load.Unload();}
            });
        }finally{transitions.Release();}
    }
    public async Task Stop(){await transitions.WaitAsync();try{if(!running.IsCompleted){lock(sync)state="Stopping";cancellation.Cancel();try{await running.WaitAsync(TimeSpan.FromSeconds(2));}catch(TimeoutException){}}}finally{transitions.Release();}}
    public static async Task AtomicText(string file,string text)
        => await AtomicBytes(file,new UTF8Encoding(false).GetBytes(text));
    public static async Task AtomicBytes(string file,byte[] bytes)
    {
        string folder=Path.GetDirectoryName(file);if(OperatingSystem.IsWindows())Directory.CreateDirectory(folder);else Directory.CreateDirectory(folder,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
        string temporary=Path.Combine(folder,".native-"+Guid.NewGuid().ToString("N"));
        try{var options=new FileStreamOptions{Mode=FileMode.CreateNew,Access=FileAccess.Write,Share=FileShare.None,Options=FileOptions.Asynchronous};if(!OperatingSystem.IsWindows())options.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;await using(var stream=new FileStream(temporary,options)){await stream.WriteAsync(bytes);stream.Flush(true);}File.Move(temporary,file,true);}finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
    private sealed class Context : IPluginContext,IPluginServices,IGameStateService,IPluginStorage,IBotService
    {
        private readonly PluginHost host;private readonly BotEngine bot;private readonly Func<string,string,object[],CancellationToken,Task<JToken>> game;
        private readonly bool test;private readonly string session,plugin;private bool simulatedRunning;
        public Context(PluginHost host,BotEngine bot,Func<string,string,object[],CancellationToken,Task<JToken>> game,string plugin,string session,bool test,CancellationToken token){this.host=host;this.bot=bot;this.game=game;this.plugin=plugin;this.session=session;this.test=test;LifetimeToken=token;Directory.CreateDirectory(DataDirectory);if(!OperatingSystem.IsWindows())File.SetUnixFileMode(DataDirectory,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);}
        public string ApiVersion=>"1.1";public bool IsTestMode=>test;public Guid? SessionId=>Guid.TryParse(session,out var id)?id:null;
        public string DataDirectory=>Path.Combine(host.directory,"Data",plugin);
        public IBotService Bot=>this;public IGameStateService Game=>this;public IPluginStorage Storage=>this;public CancellationToken LifetimeToken{get;}
        public void Log(string text)=>host.Log(text);
        public async Task DelayAsync(int milliseconds,CancellationToken token){if(milliseconds<0||milliseconds>3600000)throw new ArgumentOutOfRangeException();using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,LifetimeToken);await Task.Delay(milliseconds,linked.Token);}
        public async Task<BotSnapshot> GetSnapshotAsync(){LifetimeToken.ThrowIfCancellationRequested();var snapshot=JObject.FromObject(bot.Snapshot());var gameState=await ((IGameStateService)this).GetSnapshotAsync(LifetimeToken);return new(){ObservedAtUtc=DateTimeOffset.UtcNow,SessionId=SessionId,IsReady=test||gameState.IsReady,IsLoggedIn=test||gameState.IsLoggedIn,Name=test?"Simulated Bot":(string)snapshot["name"],IsRunning=test?simulatedRunning:(bool)snapshot["running"],CommandIndex=test?0:(int)snapshot["index"],CommandCount=test?1:(int)snapshot["commandCount"]};}
        public async Task LoadAsync(string file){LifetimeToken.ThrowIfCancellationRequested();if(test)return;string folder=Path.GetFullPath(Path.Combine(host.directory,"..","Bots"))+Path.DirectorySeparatorChar;string full=Path.GetFullPath(Path.Combine(folder,file));if(!full.StartsWith(folder,StringComparison.Ordinal)||!string.Equals(Path.GetExtension(full),".gbot",StringComparison.OrdinalIgnoreCase)||new FileInfo(full).LinkTarget!=null)throw new InvalidOperationException("Plugin bots must be imported into native Bot storage first.");await bot.LoadAsync(await File.ReadAllTextAsync(full,LifetimeToken),Path.GetFileName(full),session,LifetimeToken);}
        public async Task StartAsync(){LifetimeToken.ThrowIfCancellationRequested();if(test)simulatedRunning=true;else await bot.StartAsync(session,false,LifetimeToken);}
        public async Task StopAsync(){LifetimeToken.ThrowIfCancellationRequested();if(test)simulatedRunning=false;else await bot.StopAsync(session,LifetimeToken);}
        public async Task PauseAsync(){LifetimeToken.ThrowIfCancellationRequested();if(test)simulatedRunning=false;else await bot.PauseAsync(session,LifetimeToken);}
        public async Task ResumeAsync(){LifetimeToken.ThrowIfCancellationRequested();if(test)simulatedRunning=true;else await bot.StartAsync(session,true,LifetimeToken);}
        Task<GameSnapshot> IGameStateService.GetSnapshotAsync(CancellationToken token){token.ThrowIfCancellationRequested();LifetimeToken.ThrowIfCancellationRequested();return Task.FromResult(test?new GameSnapshot{SessionId=SessionId,ObservedAtUtc=DateTimeOffset.UtcNow,Engine="Simulated",IsReady=true,IsLoggedIn=true}:bot.ReadGameState(session));}
        private string StoragePath(string key){if(key==null||key.Length>PluginStorageLimits.MaximumKeyCharacters||!System.Text.RegularExpressions.Regex.IsMatch(key,@"\A[A-Za-z0-9][A-Za-z0-9_.-]*\z")||key.Contains(".."))throw new ArgumentException("Use a leaf storage key.");return Path.Combine(DataDirectory,key);}
        public async Task<string> ReadTextAsync(string key,CancellationToken token){token.ThrowIfCancellationRequested();LifetimeToken.ThrowIfCancellationRequested();string file=StoragePath(key);if(!File.Exists(file))return null;var info=new FileInfo(file);if(info.LinkTarget!=null||info.Length>PluginStorageLimits.MaximumBytes)throw new InvalidOperationException("Invalid plugin storage file.");return await File.ReadAllTextAsync(file,token);}
        public async Task WriteTextAsync(string key,string value,CancellationToken token){token.ThrowIfCancellationRequested();LifetimeToken.ThrowIfCancellationRequested();if(value==null||Encoding.UTF8.GetByteCount(value)>PluginStorageLimits.MaximumBytes)throw new ArgumentException("Plugin storage limit exceeded.");await AtomicText(StoragePath(key),value);}
        public Task DeleteAsync(string key,CancellationToken token){token.ThrowIfCancellationRequested();LifetimeToken.ThrowIfCancellationRequested();File.Delete(StoragePath(key));return Task.CompletedTask;}
    }
}
