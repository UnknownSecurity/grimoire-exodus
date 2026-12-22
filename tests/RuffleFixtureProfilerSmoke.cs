using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;

internal static class RuffleFixtureProfilerSmoke
{
    private static void Assert(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
    private static JObject Node(int id,string name,params int[] children)
    {
        return new JObject{["id"]=id,["callFrame"]=new JObject{["functionName"]=name,["url"]="private-profile-url-marker"},["children"]=new JArray(children)};
    }
    private static int Main()
    {
        try
        {
            var symbols=new Dictionary<int,string>{
                [0]="ruffle_core[0123456789abcdef]::avm2::activation::Activation::run_actions",
                [1]="ruffle_render_wgpu[0123456789abcdef]::surface::Surface::draw_commands",
                [2]="<gc_arena[0123456789abcdef]::context::Context>::sweep_one",
                [3]="core::ptr::copy"
            };
            var profile=new JObject{
                ["startTime"]=0,["endTime"]=28000,
                ["nodes"]=new JArray(Node(1,"(root)",2,4,6,7,8,9),Node(2,"wasm-function[0]",3),Node(3,"wasm-function[3]"),
                    Node(4,symbols[1],5),Node(5,"__wbg_drawElements_hash"),Node(6,"wasm-function[2]"),Node(7,"(garbage collector)"),Node(8,"(idle)"),Node(9,"private-profile-function-marker")),
                ["samples"]=new JArray(3,4,5,6,7,8,9),["timeDeltas"]=new JArray(1000,2000,3000,4000,5000,6000,7000)
            };
            var result=RuffleFixtureProfiler.SummarizeCpu(profile,symbols);
            var buckets=(JObject)result["exclusiveStackAttributionMs"];
            Assert(buckets.Value<double>("avm2-cpu")==4 && buckets.Value<double>("render-cpu")==4 && buckets.Value<double>("webgl-api-cpu")==4,"CPU stack attribution lost the innermost semantic frame.");
            Assert(buckets.Value<double>("ruffle-arena-collection")==4 && buckets.Value<double>("v8-gc")==4 && buckets.Value<double>("idle")==4,"Ruffle arena, V8 GC and idle attribution were conflated.");
            Assert(result.Value<double>("sampledWallMs")==28 && !result.ToString().Contains("private-profile-"),"CPU summary double-counted samples or exported raw private metadata.");
            Assert(RuffleFixtureProfiler.SymbolGroup("<gc_arena::context::Context as gc_arena::collect::Trace>::trace::<Object>")=="ruffle-arena-collection","Generic collection trace was missed.");
            Assert(RuffleFixtureProfiler.SymbolGroup("gc_arena::collect::Collect::new")=="ruffle-arena-other","Arena allocation was mislabeled as a collection pause.");
            Assert(RuffleFixtureProfiler.TraceGroup("V8.GC_SCAVENGER")=="v8-gc" && RuffleFixtureProfiler.TraceGroup("private-profile-marker")==null,"Trace name allowlist failed.");
            var reordered=(JObject)profile.DeepClone();reordered["timeDeltas"][2]=-1000;
            Assert(RuffleFixtureProfiler.SummarizeCpu(reordered,symbols).Value<int>("outOfOrderTimestampDeltas")==1,"Valid out-of-order CDP samples were not handled explicitly.");
            foreach(string mode in new[]{"counts","node","delta","cycle","duplicate","window"})
            {
                var bad=(JObject)profile.DeepClone();
                switch(mode){case "counts":((JArray)bad["timeDeltas"]).RemoveAt(0);break;case "node":bad["samples"][0]=999;break;
                    case "delta":bad["timeDeltas"][0]=-120000001;break;case "cycle":bad["nodes"][2]["children"]=new JArray(2);break;
                    case "duplicate":bad["nodes"][1]["id"]=1;break;case "window":bad["endTime"]=0;break;}
                bool failed=false;try{RuffleFixtureProfiler.SummarizeCpu(bad,symbols);}catch(InvalidDataException){failed=true;}
                Assert(failed,"Invalid CPU profile was accepted: "+mode);
            }
            string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"profile-symbol-fixture-"+Guid.NewGuid().ToString("N")+".wasm");
            try
            {
                // wasm v1, custom name section, one function named abc at index 7.
                File.WriteAllBytes(path,new byte[]{0,97,115,109,1,0,0,0,0,13,4,110,97,109,101,1,6,1,7,3,97,98,99});
                Assert(RuffleFixtureProfiler.ReadSymbols(path)[7]=="abc","Pinned Wasm function index mapping failed.");
                File.WriteAllBytes(path,new byte[]{0,97,115,109,1,0,0,0,0,255,255,255,255,127});
                bool failed=false;try{RuffleFixtureProfiler.ReadSymbols(path);}catch(InvalidDataException){failed=true;}
                Assert(failed,"Overflowing Wasm section length was accepted.");
            }
            finally{if(File.Exists(path))File.Delete(path);}
            Console.WriteLine("PASS: bounded CPU stack/symbol attribution, distinct GC domains, malformed profile rejection and private metadata exclusion.");
            return 0;
        }
        catch(Exception exception){Console.Error.WriteLine(exception.GetBaseException().Message);return 1;}
    }
}
