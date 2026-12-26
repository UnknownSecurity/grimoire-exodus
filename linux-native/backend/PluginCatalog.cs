using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using Newtonsoft.Json;

namespace Grimoire.Native;

public sealed class PluginCatalog
{
    private readonly string directory;
    private readonly SemaphoreSlim mutations=new(1,1);
    private sealed record Entry(string Id,string Name,string Sha256);
    public PluginCatalog(string directory){this.directory=directory;}
    private static string Id(string value)=>Guid.TryParseExact(value,"N",out _)?value:throw new InvalidOperationException("Invalid installed plugin.");
    private string FileFor(string id,string extension)=>Path.Combine(directory,Id(id)+extension);
    public object List(){if(!Directory.Exists(directory))return Array.Empty<object>();return Directory.EnumerateFiles(directory,"*.json").Take(64).Select(file=>{
        if(new FileInfo(file).LinkTarget!=null||new FileInfo(file).Length>4096)throw new InvalidOperationException("Invalid plugin catalog.");
        var entry=JsonConvert.DeserializeObject<Entry>(File.ReadAllText(file));Id(entry.Id);return (object)new{id=entry.Id,name=entry.Name};}).ToArray();}
    public static void Validate(byte[] bytes)
    {
        if(bytes==null||bytes.Length>4*1024*1024)throw new InvalidOperationException("Plugin binary is too large.");
        using var stream=new MemoryStream(bytes);using var pe=new PEReader(stream);
        if(!pe.HasMetadata||pe.PEHeaders.CorHeader==null)throw new InvalidOperationException("Import a managed SDK plugin.");
        var reader=pe.GetMetadataReader();if(!reader.IsAssembly)throw new InvalidOperationException("Invalid SDK assembly.");
        var forbidden=new HashSet<string>(StringComparer.OrdinalIgnoreCase){"Grimoire","System.Windows.Forms","System.Drawing","AxInterop.ShockwaveFlashObjects","Interop.ShockwaveFlashObjects"};
        foreach(var handle in reader.AssemblyReferences){string name=reader.GetString(reader.GetAssemblyReference(handle).Name);if(forbidden.Contains(name)||name.StartsWith("Microsoft.Web.WebView2",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("This Windows plugin needs porting to the native SDK.");}
    }
    public async Task<object> Install(string name,byte[] bytes)
    {
        name=PluginHost.Name(name);Validate(bytes);await mutations.WaitAsync();try{
            if(Directory.Exists(directory)&&Directory.EnumerateFiles(directory,"*.json").Take(64).Count()>=64)throw new InvalidOperationException("The plugin catalog is full.");
            string id=Guid.NewGuid().ToString("N");Directory.CreateDirectory(directory);
            string file=FileFor(id,".dll");await PluginHost.AtomicBytes(file,bytes);
            await PluginHost.AtomicText(FileFor(id,".json"),JsonConvert.SerializeObject(new Entry(id,name,Convert.ToHexString(SHA256.HashData(bytes)))));
            return new{id,name};
        }finally{mutations.Release();}
    }
    public (string name,byte[] bytes) Read(string id)
    {
        string metadata=FileFor(id,".json"),file=FileFor(id,".dll");
        if(new FileInfo(metadata).LinkTarget!=null||new FileInfo(metadata).Length>4096||new FileInfo(file).LinkTarget!=null||new FileInfo(file).Length>4*1024*1024)throw new InvalidOperationException("Invalid installed plugin.");
        var entry=JsonConvert.DeserializeObject<Entry>(File.ReadAllText(metadata));var bytes=File.ReadAllBytes(file);
        if(entry.Id!=id||Convert.ToHexString(SHA256.HashData(bytes))!=entry.Sha256)throw new InvalidOperationException("The installed plugin has changed. Import it again.");Validate(bytes);return (entry.Name,bytes);
    }
    public async Task Remove(string id){await mutations.WaitAsync();try{File.Delete(FileFor(id,".json"));File.Delete(FileFor(id,".dll"));}finally{mutations.Release();}}
}
