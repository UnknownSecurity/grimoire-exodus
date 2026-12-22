using Microsoft.Web.WebView2.Core;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// Test-only instrumentation. No remote-debugging port, raw URLs, trace args,
// heap snapshots or arbitrary JS function names are written to a report.
internal sealed class RuffleFixtureProfiler : IDisposable
{
    private readonly CoreWebView2 core;
    private readonly CoreWebView2DevToolsProtocolEventReceiver traceEvents, traceComplete;
    private readonly Dictionary<string, double> traceMs = new Dictionary<string, double>();
    private readonly Dictionary<string, int> traceCounts = new Dictionary<string, int>();
    private readonly Dictionary<int, string> symbols = new Dictionary<int, string>();
    private readonly HashSet<string> pinnedScripts = new HashSet<string>(StringComparer.Ordinal);
    private readonly Dictionary<string, Stack<Tuple<string,double>>> traceStacks = new Dictionary<string, Stack<Tuple<string,double>>>();
    private int traceCount, ignoredEvents;
    private bool tracing, sampling, completed, truncated, dataLoss;
    private JObject memoryBefore;
    private string wasmHash;
    internal RuffleFixtureProfiler(CoreWebView2 core)
    {
        this.core=core;
        var source=new Uri(core.Source);
        if(source.Scheme!="http" || source.Host!="127.0.0.1" || !Regex.IsMatch(source.AbsolutePath,@"^/[A-Za-z0-9_-]{16,128}/index\.html$"))
            throw new InvalidOperationException("Profiling is restricted to the isolated loopback fixture.");
        traceEvents=core.GetDevToolsProtocolEventReceiver("Tracing.dataCollected");
        traceComplete=core.GetDevToolsProtocolEventReceiver("Tracing.tracingComplete");
        traceEvents.DevToolsProtocolEventReceived+=OnTrace;
        traceComplete.DevToolsProtocolEventReceived+=OnTraceComplete;
        var resources=Call("Runtime.evaluate",new JObject { ["expression"]="performance.getEntriesByType('resource').map(e=>new URL(e.name).pathname.split('/').pop()).filter(n=>/^[A-Za-z0-9_.-]+\\.wasm$/.test(n)).slice(0,4)", ["returnByValue"]=true });
        var names=((JArray)resources["result"]?["value"] ?? new JArray()).Select(value=>value.Value<string>()).Distinct().ToArray();
        if(names.Length==1)
        {
            Type availability=typeof(Grimoire.Clients.ClientSession).Assembly.GetType("Grimoire.Clients.RuffleEngineAvailability",true);
            bool approved=(bool)availability.GetMethod("IsRequiredRuntimeFile",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{names[0]});
            if(!approved) throw new InvalidDataException("The loaded profiling module is not allowlisted.");
            string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Ruffle",names[0]);
            using(var hash=SHA256.Create())using(var stream=File.OpenRead(path)) wasmHash=BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","");
            Type catalog=typeof(Grimoire.Clients.ClientSession).Assembly.GetType("Grimoire.Clients.RuffleRuntimeCatalog",true);
            object selected=catalog.GetProperty("Selected",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null,null);
            var pinned=(IDictionary<string,string>)selected.GetType().GetProperty("Files",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(selected,null);
            if(!pinned.ContainsKey(names[0]) || pinned[names[0]]!=wasmHash)throw new InvalidDataException("Profiling module pin mismatch.");
            foreach(string name in pinned.Keys.Where(value=>value.EndsWith(".js",StringComparison.Ordinal)))pinnedScripts.Add(new Uri(source,"ruffle/"+name).AbsoluteUri);
            foreach(var pair in ReadSymbols(path)) symbols.Add(pair.Key,pair.Value);
        }
    }
    internal void Start()
    {
        memoryBefore=Heap();
        Call("Profiler.enable");
        Call("Profiler.setSamplingInterval",new JObject{["interval"]=2000});
        Call("Tracing.start",new JObject {
            ["transferMode"]="ReportEvents",
            ["traceConfig"]=new JObject {
                ["recordMode"]="recordUntilFull",["traceBufferSizeInKb"]=8192,
                ["includedCategories"]=new JArray("devtools.timeline","v8","disabled-by-default-v8.gc","gpu","cc"),
                ["excludedCategories"]=new JArray("*")
            }
        });
        tracing=true;
        Call("Profiler.start"); sampling=true;
    }
    internal JObject Stop()
    {
        var cpu=Call("Profiler.stop"); sampling=false;
        Call("Tracing.end"); tracing=false;
        WaitUntil(()=>completed,15000,"Browser trace completion");
        var result=SummarizeCpu((JObject)cpu["profile"],symbols,pinnedScripts,core.Source);
        var trace=new JObject();
        foreach(string key in traceCounts.Keys.OrderBy(value=>value,StringComparer.Ordinal))
            trace[key]=new JObject{["count"]=traceCounts[key],["inclusiveDurationMs"]=traceMs[key]};
        result["trace"]=trace; result["traceEventsSeen"]=traceCount;
        result["traceEventsNotGrouped"]=ignoredEvents; result["traceTruncated"]=truncated || dataLoss;
        result["memoryBefore"]=memoryBefore; result["memoryAfter"]=Heap();
        result["wasmSha256"]=wasmHash; result["wasmFunctionNamesAvailable"]=symbols.Count;
        return result;
    }
    private JObject Heap()
    {
        var data=Call("Runtime.getHeapUsage"); var clean=new JObject();
        foreach(string key in new[]{"usedSize","totalSize","embedderHeapUsedSize","backingStorageSize"})
        {
            double value;
            if(data[key]!=null && double.TryParse(data[key].ToString(),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out value)
                && !double.IsNaN(value) && !double.IsInfinity(value) && value>=0) clean[key]=value;
        }
        return clean;
    }
    private void OnTrace(object sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs args)
    {
        if(truncated) return;
        if(args.ParameterObjectAsJson.Length>8*1024*1024){truncated=true;return;}
        var batch=JObject.Parse(args.ParameterObjectAsJson)["value"] as JArray;
        if(batch==null){truncated=true;return;}
        foreach(JObject item in batch)
        {
            if(++traceCount>250000){truncated=true;return;}
            string group=TraceGroup(item.Value<string>("name")),phase=item.Value<string>("ph");
            if(phase=="B" || phase=="E")
            {
                string thread=(item.Value<long?>("pid") ?? 0)+":"+(item.Value<long?>("tid") ?? 0);
                if(!traceStacks.ContainsKey(thread)) { if(traceStacks.Count>=256){truncated=true;return;} traceStacks[thread]=new Stack<Tuple<string,double>>(); }
                var stack=traceStacks[thread];double time=item.Value<double?>("ts") ?? -1;
                if(double.IsNaN(time) || double.IsInfinity(time) || time<0){ignoredEvents++;continue;}
                if(phase=="B") {if(stack.Count>=256){truncated=true;return;}stack.Push(Tuple.Create(group,time));}
                else if(stack.Count!=0) {var start=stack.Pop();AddTrace(start.Item1,time-start.Item2);}
                else ignoredEvents++;
                continue;
            }
            double duration=item.Value<double?>("dur") ?? 0;
            if(phase=="X")AddTrace(group,duration);else ignoredEvents++;
        }
    }
    private void AddTrace(string group,double duration)
    {
        if(group==null || double.IsNaN(duration) || double.IsInfinity(duration) || duration<0 || duration>120000000){ignoredEvents++;return;}
        if(!traceCounts.ContainsKey(group)){traceCounts[group]=0;traceMs[group]=0;}
        traceCounts[group]++;traceMs[group]+=duration/1000;
    }
    private void OnTraceComplete(object sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs args)
    { dataLoss=JObject.Parse(args.ParameterObjectAsJson).Value<bool?>("dataLossOccurred") ?? false; completed=true; }
    internal static string TraceGroup(string name)
    {
        if(string.IsNullOrEmpty(name))return null;
        if(name.StartsWith("V8.GC",StringComparison.Ordinal) || name=="MajorGC" || name=="MinorGC")return "v8-gc";
        if(name=="Paint" || name=="RasterTask" || name=="PrePaint" || name=="UpdateLayerTree" || name=="Layerize")return "paint-raster";
        if(name=="DrawFrame" || name=="CompositeLayers" || name=="BeginMainThreadFrame")return "compositor-cpu";
        if(name=="GPUTask" || name=="GpuTask")return "gpu-process-task-cpu";
        if(name=="FunctionCall" || name=="EvaluateScript")return "script-invocations";
        return null;
    }
    internal static JObject SummarizeCpu(JObject profile, IDictionary<int,string> symbols, HashSet<string> scripts=null,string hostPage=null)
    {
        if(profile==null)throw new InvalidDataException("CPU profile unavailable.");
        var nodes=profile["nodes"] as JArray;var samples=profile["samples"] as JArray;var deltas=profile["timeDeltas"] as JArray;
        if(nodes==null || samples==null || deltas==null || nodes.Count>100000 || samples.Count==0 || samples.Count>60000 || samples.Count!=deltas.Count)
            throw new InvalidDataException("CPU profile exceeded bounds or lost samples.");
        var lookup=new Dictionary<int,JObject>();var parents=new Dictionary<int,int>();
        foreach(JObject node in nodes)
        {
            int id=node.Value<int>("id");if(lookup.ContainsKey(id))throw new InvalidDataException("Duplicate CPU node.");lookup[id]=node;
            foreach(var child in node["children"] as JArray ?? new JArray())
            {int key=child.Value<int>();if(parents.ContainsKey(key))throw new InvalidDataException("Ambiguous CPU parent.");parents[key]=id;}
        }
        var groups=new Dictionary<string,double>();var counts=new Dictionary<string,int>();var top=new Dictionary<string,double>();
        double start=profile.Value<double>("startTime"),end=profile.Value<double>("endTime");
        if(double.IsNaN(start) || double.IsNaN(end) || double.IsInfinity(start) || double.IsInfinity(end) || start<0 || end<=start || end-start>120000000)
            throw new InvalidDataException("Invalid CPU profile window.");
        double total=(end-start)/1000,weight=total/samples.Count,time=start;int resolved=0,unresolved=0,reordered=0;
        var ordered=new List<Tuple<double,int,int>>();
        for(int i=0;i<samples.Count;i++)
        {
            double delta=deltas[i].Value<double>();
            if(double.IsNaN(delta) || double.IsInfinity(delta) || Math.Abs(delta)>120000000)throw new InvalidDataException("CPU sample timing is outside bounds.");
            if(delta<0)reordered++;
            time+=delta;
            if(time<start-1000 || time>end+1000)throw new InvalidDataException("CPU sample timestamp is outside the profile window.");
            ordered.Add(Tuple.Create(time,i,samples[i].Value<int>()));
        }
        // CDP samples can arrive out of timestamp order. Reconstruct/sort the
        // paired timestamps as DevTools does; estimate self time from hit share,
        // rather than charging a signed inter-sample delta to the wrong frame.
        var known=new HashSet<string>(symbols.Values,StringComparer.Ordinal);
        foreach(var sample in ordered.OrderBy(value=>value.Item1).ThenBy(value=>value.Item2))
        {
            int current=sample.Item3;
            if(!lookup.ContainsKey(current))throw new InvalidDataException("CPU sample references an unavailable node.");
            string group=null,leaf=null,jsFallback=null;int depth=0;bool wasm=false;
            var visited=new HashSet<int>();
            while(true)
            {
                if(++depth>256 || !visited.Add(current) || !lookup.ContainsKey(current))throw new InvalidDataException("Invalid CPU stack.");
                string name=lookup[current]["callFrame"]?.Value<string>("functionName") ?? "";
                string url=lookup[current]["callFrame"]?.Value<string>("url");
                if(jsFallback==null && scripts!=null && scripts.Contains(url ?? ""))jsFallback="js-runtime-glue";
                if(jsFallback==null && hostPage!=null && url==hostPage)jsFallback="host-page-js";
                string trusted=Resolve(name,symbols,known);
                if(trusted!=null)
                {
                    wasm=true;if(leaf==null)leaf=trusted;
                    group=SymbolGroup(trusted);
                }
                else if(name=="(idle)")group="idle";
                else if(name=="(garbage collector)")group="v8-gc";
                else if(name=="(program)")group="browser-program-unattributed";
                else if(IsWebGl(name))group="webgl-api-cpu";
                else if(name.StartsWith("wasm-function[",StringComparison.Ordinal))wasm=true;
                if(group!=null || !parents.ContainsKey(current))break;
                current=parents[current];
            }
            group=group ?? (wasm?"wasm-unattributed":jsFallback ?? "js-native-unattributed");
            if(!groups.ContainsKey(group)){groups[group]=0;counts[group]=0;}groups[group]+=weight;counts[group]++;
            if(leaf!=null)
            {
                resolved++;string label=SafeSymbol(leaf);
                if(!top.ContainsKey(label) && top.Count>=4096)throw new InvalidDataException("CPU symbol summary exceeded bounds.");
                if(!top.ContainsKey(label))top[label]=0;top[label]+=weight;
            }
            else if(wasm)unresolved++;
        }
        var buckets=new JObject();foreach(var pair in groups.OrderBy(pair=>pair.Key,StringComparer.Ordinal))buckets[pair.Key]=pair.Value;
        var hits=new JObject();foreach(var pair in counts.OrderBy(pair=>pair.Key,StringComparer.Ordinal))hits[pair.Key]=pair.Value;
        var hottest=new JArray(top.OrderByDescending(pair=>pair.Value).ThenBy(pair=>pair.Key,StringComparer.Ordinal).Take(20)
            .Select(pair=>new JObject{["symbol"]=pair.Key,["estimatedMs"]=pair.Value}));
        return new JObject{["protocol"]=1,["samplingIntervalUs"]=2000,["sampleCount"]=samples.Count,["sampledWallMs"]=total,
            ["outOfOrderTimestampDeltas"]=reordered,["timeEstimate"]="profile-duration-times-sample-share",
            ["resolvedWasmSamples"]=resolved,["unresolvedWasmSamples"]=unresolved,["exclusiveStackAttributionMs"]=buckets,
            ["exclusiveStackSamples"]=hits,["topWasmLeafSymbols"]=hottest};
    }
    private static string Resolve(string name,IDictionary<int,string> symbols,HashSet<string> known)
    {
        if(known.Contains(name))return name;
        if(name.StartsWith("$",StringComparison.Ordinal) && known.Contains(name.Substring(1)))return name.Substring(1);
        var match=Regex.Match(name,@"^\$?wasm-function\[(\d+)\](?::.*)?$");int index;string value;
        return match.Success && int.TryParse(match.Groups[1].Value,out index) && symbols.TryGetValue(index,out value)?value:null;
    }
    private static bool IsWebGl(string name)
        =>Regex.IsMatch(name,@"^(?:__wbg_)?(?:drawElements|drawArrays|texImage2D|texSubImage2D|readPixels|finish|flush|clientWaitSync|bufferData|blitFramebuffer)(?:_|$)");
    private static string Normalize(string name)=>Regex.Replace(name,@"\[[a-f0-9]{16}\]","");
    internal static string SymbolGroup(string name)
    {
        name=Normalize(name);
        if(name.Contains("gc_arena") && Regex.IsMatch(name,@"::(?:collect|sweep|mark|trace)[A-Za-z_]*(?=::<|[<(]|$)"))return "ruffle-arena-collection";
        if(name.Contains("gc_arena"))return "ruffle-arena-other";
        if(name.Contains("ruffle_render") || name.Contains("wgpu") || name.Contains("glow::"))return "render-cpu";
        if(name.Contains("ruffle_core::display_object") || name.Contains("ruffle_core::render"))return "display-list-cpu";
        if(name.Contains("ruffle_core::avm2"))return "avm2-cpu";
        return null;
    }
    private static string SafeSymbol(string name)
    {
        name=Normalize(name);
        return name.Length<=300 && Regex.IsMatch(name,@"^[A-Za-z0-9_:<> ,&\[\]().*+!$#;=-]+$")?name:"(long-or-nonportable-pinned-symbol)";
    }
    private JObject Call(string method,JObject parameters=null)
    {
        var task=core.CallDevToolsProtocolMethodAsync(method,(parameters ?? new JObject()).ToString(Newtonsoft.Json.Formatting.None));
        WaitUntil(()=>task.IsCompleted,15000,"Fixture profiling protocol call");
        string json=task.GetAwaiter().GetResult();
        if(json.Length>16*1024*1024)throw new InvalidDataException("Profiling response exceeded its safety limit.");
        return JObject.Parse(json);
    }
    private static void WaitUntil(Func<bool> ready,int limit,string operation)
    {var watch=Stopwatch.StartNew();while(!ready() && watch.ElapsedMilliseconds<limit){Application.DoEvents();Thread.Sleep(1);}if(!ready())throw new TimeoutException(operation+" timed out.");}
    internal static Dictionary<int,string> ReadSymbols(string path)
    {
        if(new FileInfo(path).Length>64*1024*1024)throw new InvalidDataException("Profiling module too large.");
        byte[] bytes=File.ReadAllBytes(path);var result=new Dictionary<int,string>();int position=8;
        if(bytes.Length<8 || bytes[0]!=0 || bytes[1]!=97 || bytes[2]!=115 || bytes[3]!=109)throw new InvalidDataException("Invalid profiling module.");
        while(position<bytes.Length)
        {
            int kind=bytes[position++],length=Leb(bytes,ref position);int end=checked(position+length);
            if(end>bytes.Length)throw new InvalidDataException("Truncated profiling module.");
            if(kind==0)
            {
                string section=Text(bytes,ref position,end);
                if(section=="name")while(position<end)
                {
                    int id=bytes[position++],size=Leb(bytes,ref position),subEnd=checked(position+size);
                    if(subEnd>end)throw new InvalidDataException("Invalid profiling names.");
                    if(id==1)
                    {
                        int count=Leb(bytes,ref position);if(count>100000)throw new InvalidDataException("Too many profiling symbols.");
                        for(int i=0;i<count;i++){int index=Leb(bytes,ref position);string name=Text(bytes,ref position,subEnd);if(name.Length<=16384)result.Add(index,name);}
                    }
                    position=subEnd;
                }
            }
            position=end;
        }
        return result;
    }
    private static int Leb(byte[] data,ref int position)
    {
        uint value=0;
        for(int shift=0;shift<35;shift+=7){if(position>=data.Length)throw new InvalidDataException("Truncated profiling integer.");byte next=data[position++];if(shift==28 && (next&248)!=0)throw new InvalidDataException("Profiling integer overflow.");value|=(uint)(next&127)<<shift;if((next&128)==0){if(value>int.MaxValue)throw new InvalidDataException("Profiling integer overflow.");return (int)value;}}
        throw new InvalidDataException("Invalid profiling integer.");
    }
    private static string Text(byte[] data,ref int position,int end)
    {int length=Leb(data,ref position);if(length>end-position)throw new InvalidDataException("Truncated profiling string.");string value=Encoding.UTF8.GetString(data,position,length);position+=length;return value;}
    public void Dispose()
    {
        try {if(sampling)Call("Profiler.stop");if(tracing)Call("Tracing.end");}catch(Exception){/* Owned test surface is closing. */}
        traceEvents.DevToolsProtocolEventReceived-=OnTrace;traceComplete.DevToolsProtocolEventReceived-=OnTraceComplete;
    }
}
