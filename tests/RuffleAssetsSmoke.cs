using Grimoire.Clients;
using Grimoire.Utils;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static class RuffleAssetsSmoke
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void Assert(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    private static readonly byte[] Payload = Encoding.ASCII.GetBytes("synthetic-public-image-bytes");
    private static readonly Dictionary<string,string> EmptyHeaders = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);

    private static int Main()
    {
        try { Run().GetAwaiter().GetResult(); Console.WriteLine("PASS: bounded streaming/framing, first bytes before EOF, range/encoding/status fidelity, cancellation, public-only cache isolation, quotas, expiry and privacy."); return 0; }
        catch(Exception error) { Console.Error.WriteLine(error.GetBaseException()); return 1; }
    }

    private static async Task Run()
    {
        await TestStreaming(); TestCacheQuotas();
        Uri publicUri=new Uri("https://game.aq.com/game/gamefiles/public.png");
        Assert(RuffleAssetCache.IsCandidate(publicUri,"GET",0,EmptyHeaders,new CookieContainer()),"A public candidate was not recognized.");
        foreach(string value in new[]{"https://example.invalid/game/gamefiles/a.png","http://game.aq.com/game/gamefiles/a.png","https://game.aq.com:8443/game/gamefiles/a.png","https://game.aq.com/game/gamefiles/a.png?v=1","https://game.aq.com/game/api/a.png","https://game.aq.com/game/gamefiles/a.php"})
            Assert(!RuffleAssetCache.IsCandidate(new Uri(value),"GET",0,EmptyHeaders,new CookieContainer()),"A nonpublic request became cache eligible.");
        foreach(string name in new[]{"Cookie","Authorization","Range","Cache-Control","If-None-Match"})
            Assert(!RuffleAssetCache.IsCandidate(publicUri,"GET",0,new Dictionary<string,string>{{name,"synthetic"}},new CookieContainer()),"Private/conditional input became cache eligible.");
        RuffleAssetOptions.Configure(new string[0]); Assert(!RuffleAssetOptions.PublicCacheEnabled,"The cache did not default off.");
        RuffleAssetOptions.Configure(new[]{"--ruffle-public-asset-cache"}); Assert(RuffleAssetOptions.PublicCacheEnabled,"The cache experiment flag was ignored.");
        RuffleAssetOptions.Configure(new string[0]);

        using(var server=new Upstream())
        using(var host=new Host(server,true))
        using(var other=new Host(server,true))
        using(var disabled=new Host(server,false))
        {
            await Get(host,"gamefiles/public.png"); await Until(()=>host.CacheEntries>0);
            Assert(Equal(await Get(host,"gamefiles/public.png"),Payload) && server.Count("/game/gamefiles/public.png")==1,"A warm public cache did not avoid the upstream request.");
            await Get(other,"gamefiles/public.png");
            Assert(server.Count("/game/gamefiles/public.png")==2,"Public cache bytes crossed client ownership.");
            await Get(disabled,"gamefiles/public.png"); await Get(disabled,"gamefiles/public.png");
            Assert(server.Count("/game/gamefiles/public.png")==4,"Disabled caching reused a response.");
            foreach(string route in new[]{"private.png","nostore.png","nocache.png","vary.png","old.png","age.png","nodate.png","wrong.png","public.png?v=1","data.php","cookie.png"})
            {
                string key="/game/gamefiles/"+route;
                await Get(host,"gamefiles/"+route); await Get(host,"gamefiles/"+route);
                Assert(server.Count(key)==2,"An ineligible response was retained by the public cache.");
            }
            Uri api=new Uri("https://game.aq.com/game/api/");
            Assert(host.Cookies.GetCookieHeader(api).Contains("fixture=synthetic"),"A candidate response lost its session cookie.");
            await Get(host,"api/public.png"); await Get(host,"api/public.png");
            Assert(server.Count("/game/api/public.png")==2,"An API route was cached.");
            await Get(host,"gamefiles/post.png",true); await Get(host,"gamefiles/post.png",true);
            Assert(server.Count("/game/gamefiles/post.png")==2 && server.PostBodySeen,"POST data was cached or changed in transit.");
            using(HttpWebResponse range=await Open(host,"gamefiles/range.png",false,true))
            {
                Assert(range.StatusCode==HttpStatusCode.PartialContent && range.Headers["Content-Range"]=="bytes 1-4/10","Range response metadata changed.");
                Assert(Encoding.ASCII.GetString(await ReadAll(range.GetResponseStream()))=="1234" && server.RangeSeen,"The Range header or body was not preserved.");
            }
            using(HttpWebResponse gzip=await Open(host,"gamefiles/gzip.png"))
            using(var decompressed=new GZipStream(gzip.GetResponseStream(),CompressionMode.Decompress))
            { Assert(gzip.ContentEncoding=="gzip" && Equal(await ReadAll(decompressed),Payload),"Encoded response bytes and headers diverged."); }
            using(HttpWebResponse error=await Open(host,"gamefiles/error.png"))
                Assert((int)error.StatusCode==404 && Equal(await ReadAll(error.GetResponseStream()),Payload),"An upstream error response changed.");
            using(HttpWebResponse redirect=await Open(host,"gamefiles/redirect.png"))
                Assert(redirect.Headers["Location"]==host.BaseUrl+"game/gamefiles/public.png","An allowed redirect escaped the local route.");
            using(HttpWebResponse redirect=await Open(host,"gamefiles/foreign.png"))
                Assert(redirect.Headers["Location"]==null,"A foreign redirect was exposed.");
            using(HttpWebResponse redirect=await Open(host,"gamefiles/downgrade.png"))
                Assert(redirect.Headers["Location"]==null,"An HTTPS downgrade redirect was exposed.");
            using(HttpWebResponse large=await Open(host,"gamefiles/oversized.png")) Assert((int)large.StatusCode==502,"An oversized declared response was admitted.");
            using(HttpWebResponse unknown=await Open(host,"gamefiles/unknown.png"))
                Assert(unknown.ContentLength==-1 && Equal(await ReadAll(unknown.GetResponseStream()),Payload),"Unknown-length chunked response changed.");
            for(int attempt=0;attempt<2;attempt++)
            {
                bool failed=false;
                try { await Get(host,"gamefiles/truncated.png"); } catch(IOException){failed=true;} catch(WebException){failed=true;}
                Assert(failed,"A truncated response appeared complete.");
            }
            Assert(server.Count("/game/gamefiles/truncated.png")==2,"An incomplete transfer was cached.");

            // The browser receives the first chunk before the synthetic origin permits EOF.
            using(HttpWebResponse streamed=await Open(host,"gamefiles/slow.png"))
            {
                byte[] first=new byte[3]; int read=await WithTimeout(streamed.GetResponseStream().ReadAsync(first,0,first.Length));
                Assert(read>0 && !server.ReleaseBody.Task.IsCompleted,"The adapter buffered the body until EOF.");
                server.ReleaseBody.TrySetResult(true);
                await ReadAll(streamed.GetResponseStream());
            }
            await Until(()=>host.CacheEntries>=1);
            host.Cookies.Add(new Uri("https://game.aq.com/"),new Cookie("session","synthetic","/"));
            int prior=server.Count("/game/gamefiles/public.png");
            await Get(host,"gamefiles/public.png"); await Get(host,"gamefiles/public.png");
            Assert(server.Count("/game/gamefiles/public.png")==prior+2,"A cookie-bearing client reused a public-cache entry.");
            int requests=server.Total;
            foreach(string route in new[]{"../outside","https://example.invalid/game/a.png","%252e%252e/outside"})
            {
                using(HttpWebResponse rejected=await Open(host,route)) Assert((int)rejected.StatusCode>=400,"An invalid origin/path was admitted.");
            }
            Assert(server.Total==requests,"An invalid route reached the transport factory.");
            using(HttpWebResponse runtime=await OpenLocal(host,"ruffle/ruffle.js"))
                Assert(runtime.ContentLength==new FileInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Ruffle","ruffle.js")).Length,"Pinned runtime streaming changed its length.");
            string report=host.Report();
            Assert(!report.Contains("public.png") && !report.Contains(host.Token) && !report.Contains("synthetic-public-image-bytes"),"Private routing/body data entered diagnostics.");
        }
        using(var server=new Upstream())
        using(var host=new Host(server,true))
        {
            Task<byte[]> pending=Get(host,"gamefiles/delete-race.png");
            await WithTimeout(server.CookieWaiting.Task);
            var official=new Uri("https://game.aq.com/game/");
            host.Cookies.Add(official,new Cookie("fixture","synthetic","/game/"));
            server.ReleaseCookie.TrySetResult(true); await pending;
            Assert(host.Cookies.GetCookieHeader(official).Length==0,"A concurrent candidate response lost a cookie deletion.");
        }
        using(var server=new Upstream())
        using(var host=new Host(server,true))
        {
            Task<HttpWebResponse> pending=Open(host,"gamefiles/stall.png");
            await WithTimeout(server.Stalled.Task); host.Dispose();
            bool cancelled=false;
            try { using(await WithTimeout(pending)){} } catch(WebException){cancelled=true;} catch(IOException){cancelled=true;}
            Assert(cancelled,"Disposal did not cancel the owned pending upstream request.");
        }
    }

    private static async Task TestStreaming()
    {
        var sink=new CountingSink();
        using(var source=new PatternStream(RuffleAssetStreaming.MaximumResponseBytes+1))
        {
            int forwarded=0; bool rejected=false;
            try { await RuffleAssetStreaming.CopyAsync(source,sink,-1,null,CancellationToken.None,n=>forwarded+=n); }
            catch(InvalidDataException){rejected=true;}
            Assert(rejected && forwarded==RuffleAssetStreaming.MaximumResponseBytes && source.LargestRead<=RuffleAssetStreaming.BufferBytes
                && !sink.FinalChunk,"The streaming ceiling or incomplete-message framing failed.");
        }
        bool oversized=false;
        try { await RuffleAssetStreaming.WriteHeadersAsync(sink,200,"OK","application/octet-stream",RuffleAssetStreaming.MaximumResponseBytes+1L,null,CancellationToken.None); }
        catch(InvalidDataException){oversized=true;}
        Assert(oversized,"An oversized response header escaped preflight.");
        using(var cancellation=new CancellationTokenSource())
        using(var gated=new GatedStream())
        {
            Task transfer=RuffleAssetStreaming.CopyAsync(gated,sink,-1,null,cancellation.Token,null);
            cancellation.Cancel(); bool stopped=false;
            try {await transfer;} catch(OperationCanceledException){stopped=true;}
            Assert(stopped,"A cancelled stream continued reading.");
        }
    }

    private static void TestCacheQuotas()
    {
        long fresh=Stopwatch.GetTimestamp()+Stopwatch.Frequency*60;
        using(var cache=new RuffleAssetCache(null))
        {
            for(int i=0;i<65;i++) using(var entry=cache.BeginCapture(1)) cache.Store("key-"+i,entry,"image/png",EmptyHeaders,fresh);
            using(var old=cache.Get("key-0")) Assert(old==null,"The cache entry LRU budget was exceeded.");
            using(var entry=cache.BeginCapture(1))
                Assert(cache.Store("expired",entry,"image/png",EmptyHeaders,Stopwatch.GetTimestamp()+Stopwatch.Frequency),"The expiry fixture did not publish.");
            Thread.Sleep(1100); using(var expired=cache.Get("expired")) Assert(expired==null,"An expired entry was reused.");
        }
        using(var cache=new RuffleAssetCache(null))
        {
            for(int i=0;i<17;i++) using(var entry=cache.BeginCapture(RuffleAssetCache.MaximumEntryBytes)) cache.Store("bytes-"+i,entry,"image/png",EmptyHeaders,fresh);
            using(var old=cache.Get("bytes-0")) Assert(old==null,"The per-client byte budget was exceeded.");
        }
        var held=new List<RuffleAssetCache.Entry>();
        using(var cache=new RuffleAssetCache(null))
        {
            for(int i=0;i<64;i++) held.Add(cache.BeginCapture(RuffleAssetCache.MaximumEntryBytes));
            Assert(cache.BeginCapture(1)==null,"The process capture budget was exceeded.");
            foreach(var entry in held) {Assert(entry!=null,"A bounded capture was rejected early.");entry.Dispose();}
        }
        using(var cache=new RuffleAssetCache(null))
        {
            held.Clear();
            for(int i=0;i<256;i++) held.Add(cache.BeginCapture(1));
            Assert(cache.BeginCapture(1)==null,"The process entry budget was exceeded.");
            foreach(var entry in held) {Assert(entry!=null,"A bounded entry reservation was rejected early.");entry.Dispose();}
        }
        using(var cache=new RuffleAssetCache(null))
        {
            using(var entry=cache.BeginCapture(10)) cache.Store("reader",entry,"image/png",EmptyHeaders,fresh);
            var reader=cache.Get("reader"); cache.Dispose();
            var quota=typeof(RuffleAssetCache).GetField("processBytes",BindingFlags.NonPublic|BindingFlags.Static);
            Assert((int)quota.GetValue(null)==10,"Disposal released bytes still held by an active reader.");
            reader.Dispose(); Assert((int)quota.GetValue(null)==0,"The cache leaked its process reservation.");
        }
    }

    private static async Task<T> WithTimeout<T>(Task<T> task)
    { if(await Task.WhenAny(task,Task.Delay(5000))!=task) throw new TimeoutException("The synthetic asset operation did not finish."); return await task; }
    private static async Task Until(Func<bool> done)
    { var watch=Stopwatch.StartNew();while(!done()&&watch.ElapsedMilliseconds<5000)await Task.Delay(5);Assert(done(),"Cache publication did not finish."); }
    private static bool Equal(byte[] a,byte[] b) {if(a.Length!=b.Length)return false;for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return false;return true;}
    private static async Task<byte[]> ReadAll(Stream stream)
    {using(var output=new MemoryStream()){await stream.CopyToAsync(output);return output.ToArray();}}
    private static async Task<byte[]> Get(Host host,string route,bool post=false)
    {using(HttpWebResponse response=await Open(host,route,post))return await ReadAll(response.GetResponseStream());}
    private static Task<HttpWebResponse> Open(Host host,string route,bool post=false,bool range=false) {return OpenLocal(host,"game/"+route,post,range);}
    private static async Task<HttpWebResponse> OpenLocal(Host host,string route,bool post=false,bool range=false)
    {
        var request=(HttpWebRequest)WebRequest.Create(host.BaseUrl+route);request.Proxy=null;request.AllowAutoRedirect=false;request.Timeout=5000;request.ReadWriteTimeout=5000;
        if(range)request.AddRange(1,4);
        if(post){request.Method="POST";request.ContentLength=4;using(Stream body=await request.GetRequestStreamAsync())await body.WriteAsync(new byte[]{1,2,3,4},0,4);}
        try{return (HttpWebResponse)await WithTimeout(request.GetResponseAsync());}catch(WebException error){if(error.Response==null)throw;return (HttpWebResponse)error.Response;}
    }

    private sealed class Host : IDisposable
    {
        private readonly Type type;
        private readonly object host,diagnostics;
        internal readonly string BaseUrl,Token;
        internal CookieContainer Cookies => (CookieContainer)type.GetField("cookies",Hidden).GetValue(host);
        internal int CacheEntries {get {object cache=type.GetField("assetCache",Hidden).GetValue(host);return cache==null?0:((IDictionary)cache.GetType().GetField("entries",Hidden).GetValue(cache)).Count;}}
        internal Host(Upstream server,bool enabled)
        {
            Assembly assembly=Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Grimoire Exodus.exe"));
            type=assembly.GetType("Grimoire.Clients.RuffleLocalHost",true);
            object map=Activator.CreateInstance(assembly.GetType("Grimoire.Clients.RuffleServerMap",true),true);
            Func<Uri,HttpWebRequest> factory=uri=>{var request=(HttpWebRequest)WebRequest.Create(new Uri(server.BaseUrl,uri.PathAndQuery));request.Proxy=null;return request;};
            host=Activator.CreateInstance(type,Hidden,null,new object[]{Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Ruffle"),new byte[]{1},"<html>__BASE_URL__</html>",map,0,enabled,factory},null);
            BaseUrl=(string)type.GetProperty("BaseUrl").GetValue(host);Token=(string)type.GetProperty("Token").GetValue(host);
            Type capture=assembly.GetType("Grimoire.Utils.PerformanceCapture");diagnostics=Activator.CreateInstance(capture);capture.GetMethod("Begin").Invoke(diagnostics,null);
            type.GetProperty("Diagnostics",Hidden).SetValue(host,diagnostics);
        }
        internal string Report(){return diagnostics.GetType().GetMethod("Snapshot").Invoke(diagnostics,null).ToString();}
        public void Dispose(){((IDisposable)host).Dispose();}
    }

    private sealed class Upstream : IDisposable
    {
        private readonly TcpListener listener=new TcpListener(IPAddress.Loopback,0);
        private readonly Dictionary<string,int> counts=new Dictionary<string,int>();
        private readonly List<TcpClient> clients=new List<TcpClient>();
        private bool stopped;
        internal readonly Uri BaseUrl;
        internal readonly TaskCompletionSource<bool> ReleaseBody=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource<bool> Stalled=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource<bool> CookieWaiting=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource<bool> ReleaseCookie=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool RangeSeen,PostBodySeen;
        internal int Count(string route){lock(counts){int n;return counts.TryGetValue(route,out n)?n:0;}}
        internal int Total {get{lock(counts){int n=0;foreach(int value in counts.Values)n+=value;return n;}}}
        internal Upstream(){listener.Start();BaseUrl=new Uri("http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port);_ = Accept();}
        private async Task Accept()
        {
            try {while(!stopped){TcpClient client=await listener.AcceptTcpClientAsync();lock(clients)clients.Add(client);_ = Serve(client);}}
            catch(ObjectDisposedException){}catch(SocketException){}
        }
        private async Task Serve(TcpClient client)
        {
            try
            {
                using(client)using(NetworkStream stream=client.GetStream())
                {
                    var input=new MemoryStream();byte[] one=new byte[1];string header="";
                    while(!header.EndsWith("\r\n\r\n",StringComparison.Ordinal)){if(await stream.ReadAsync(one,0,1)==0)return;input.WriteByte(one[0]);header=Encoding.ASCII.GetString(input.ToArray());if(input.Length>32768)return;}
                    string route=header.Split(' ')[1];lock(counts){int n;counts.TryGetValue(route,out n);counts[route]=n+1;}
                    if(header.StartsWith("POST ",StringComparison.Ordinal)){byte[] body=new byte[4];int n=0;while(n<4)n+=await stream.ReadAsync(body,n,4-n);PostBodySeen=Equal(body,new byte[]{1,2,3,4});}
                    if(route.EndsWith("stall.png")){Stalled.TrySetResult(true);await ReleaseBody.Task;return;}
                    string extra="Cache-Control: public, max-age=60\r\n",type="image/png",status="200 OK";byte[] bytes=Payload;
                    if(route.EndsWith("private.png"))extra="Cache-Control: public, private, max-age=60\r\n";
                    if(route.EndsWith("nostore.png"))extra="Cache-Control: public, no-store, max-age=60\r\n";
                    if(route.EndsWith("nocache.png"))extra="Cache-Control: public, no-cache, max-age=60\r\n";
                    if(route.EndsWith("vary.png"))extra+="Vary: Accept-Language\r\n";
                    if(route.EndsWith("cookie.png"))extra+="Set-Cookie: fixture=synthetic; Path=/game/\r\n";
                    if(route.EndsWith("delete-race.png")){CookieWaiting.TrySetResult(true);await ReleaseCookie.Task;extra+="Set-Cookie: fixture=; Expires=Thu, 01 Jan 1970 00:00:00 GMT; Path=/game/\r\n";}
                    if(route.EndsWith("age.png"))extra+="Age: 70\r\n";
                    if(route.EndsWith("wrong.png"))type="text/html";
                    if(route.EndsWith("gzip.png")){using(var output=new MemoryStream()){using(var zip=new GZipStream(output,CompressionMode.Compress,true))zip.Write(Payload,0,Payload.Length);bytes=output.ToArray();}extra+="Content-Encoding: gzip\r\n";}
                    if(route.EndsWith("range.png")){RangeSeen=header.Contains("Range: bytes=1-4");status="206 Partial Content";bytes=Encoding.ASCII.GetBytes("1234");extra+="Content-Range: bytes 1-4/10\r\nAccept-Ranges: bytes\r\n";}
                    if(route.EndsWith("error.png"))status="404 Not Found";
                    if(route.EndsWith("redirect.png")){status="302 Found";extra+="Location: https://game.aq.com/game/gamefiles/public.png\r\n";}
                    if(route.EndsWith("foreign.png")){status="302 Found";extra+="Location: https://example.invalid/game/a.png\r\n";}
                    if(route.EndsWith("downgrade.png")){status="302 Found";extra+="Location: http://game.aq.com/game/gamefiles/public.png\r\n";}
                    if(!route.EndsWith("nodate.png"))extra+="Date: "+(route.EndsWith("old.png")?DateTime.UtcNow.AddMinutes(-5):DateTime.UtcNow).ToString("R")+"\r\n";
                    bool unknown=route.EndsWith("unknown.png");
                    string length=unknown?"Transfer-Encoding: chunked\r\n":"Content-Length: "+(route.EndsWith("oversized.png")?67108865:route.EndsWith("truncated.png")?bytes.Length+10:bytes.Length)+"\r\n";
                    await Send(stream,Encoding.ASCII.GetBytes("HTTP/1.1 "+status+"\r\nConnection: close\r\nContent-Type: "+type+"\r\n"+extra+length+"\r\n"));
                    if(route.EndsWith("oversized.png"))return;
                    if(unknown){await Send(stream,Encoding.ASCII.GetBytes(bytes.Length.ToString("X")+"\r\n"));await Send(stream,bytes);await Send(stream,Encoding.ASCII.GetBytes("\r\n0\r\n\r\n"));}
                    else if(route.EndsWith("slow.png")){await stream.WriteAsync(bytes,0,3);await ReleaseBody.Task;await stream.WriteAsync(bytes,3,bytes.Length-3);}
                    else await Send(stream,bytes);
                }
            }
            catch(IOException){}catch(ObjectDisposedException){}finally{lock(clients)clients.Remove(client);}
        }
        private static Task Send(Stream stream,byte[] bytes){return stream.WriteAsync(bytes,0,bytes.Length);}
        public void Dispose(){stopped=true;ReleaseBody.TrySetResult(true);ReleaseCookie.TrySetResult(true);listener.Stop();lock(clients)foreach(var client in clients)client.Dispose();}
    }

    private sealed class PatternStream : MemoryStream
    {
        private int remaining;internal int LargestRead;
        internal PatternStream(int size){remaining=size;}
        public override Task<int> ReadAsync(byte[] buffer,int offset,int count,CancellationToken token){LargestRead=Math.Max(LargestRead,count);int n=Math.Min(count,remaining);Array.Clear(buffer,offset,n);remaining-=n;return Task.FromResult(n);}
    }
    private sealed class CountingSink : MemoryStream
    {
        internal bool FinalChunk;
        public override Task WriteAsync(byte[] buffer,int offset,int count,CancellationToken token){FinalChunk=count==5&&Encoding.ASCII.GetString(buffer,offset,count)=="0\r\n\r\n";return Task.FromResult(0);}
    }
    private sealed class GatedStream : MemoryStream
    {
        public override async Task<int> ReadAsync(byte[] buffer,int offset,int count,CancellationToken token){await Task.Delay(Timeout.Infinite,token);return 0;}
    }
}
