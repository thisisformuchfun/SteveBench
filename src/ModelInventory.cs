using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SteveBenchmark;

internal sealed record ModelTarget(string Id, string Provider, string? Endpoint = null, string? File = null,RunFit? Fit = null);
internal sealed record FoundModel(ModelTarget Target, string? Requirement = null, bool Loaded = false)
{
    internal string Key => (Target.Endpoint ?? Target.File ?? "")+"|"+Target.Id;
    internal string Detail => Requirement ?? (Target.Endpoint == null ? "On disk · starts locally" : Loaded ? "Loaded" : "Local API");
}
internal sealed record Inventory(List<FoundModel> Models, List<string> Locked, List<string> Engines);

internal static class ModelInventory
{
    internal static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    static readonly (int Port,string Name)[] Known = [(8888,"Unsloth"),(8898,"Unsloth"),(11434,"Ollama"),(1234,"LM Studio"),(8080,"llama.cpp"),(8000,"Local API"),(5001,"KoboldCpp"),(1337,"Jan"),(4891,"GPT4All")];
    static readonly string[] Auxiliary = ["embedding","embed-text","-embed","mmproj","rerank","whisper","ggml-vocab","adapter","ngram-table","clip-vit","stable-diffusion"];
    internal static bool AuxiliaryName(string id) => Auxiliary.Any(s=>id.Contains(s,StringComparison.OrdinalIgnoreCase)) ||
        id.EndsWith(":cloud",StringComparison.OrdinalIgnoreCase) || id.EndsWith("-cloud",StringComparison.OrdinalIgnoreCase);
    internal static string? FindExe(string exe, params string[] known)
    {
        var paths=known.Concat((Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator).Where(Path.IsPathFullyQualified)
            .Select(p=>Path.Combine(p,exe)));
        return paths.FirstOrDefault(p=>Path.IsPathFullyQualified(p) && Path.GetFileName(p).Equals(exe,StringComparison.OrdinalIgnoreCase) && File.Exists(p));
    }
    internal static string? Llama() => Environment.GetEnvironmentVariable("STEVE_BENCH_RUNNER")=="managed"?
        RunnerSetup.Managed(true)??RunnerSetup.Managed(false):FindExe("llama-server.exe",Environment.GetEnvironmentVariable("LLAMA_SERVER_PATH")??"",
        Path.Combine(Home,@".unsloth\llama.cpp\build\bin\Release\llama-server.exe"),
        Path.Combine(Home,@".unsloth\llama.cpp\build\bin\llama-server.exe"),RunnerSetup.Managed(true)??"",RunnerSetup.Managed(false)??"");
    internal static string? Ollama() => FindExe("ollama.exe",Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Programs\Ollama\ollama.exe"));
    public static string Canonical(string s) => LocalApi.Base(s).AbsoluteUri.TrimEnd('/');
    sealed record ServerProfile(string File,int Port,string Provider);
    static List<ServerProfile> RunningProfiles()
    {
        var profiles=new List<ServerProfile>();
        // Ask only these two runtime processes for model/port metadata. Do not retain the command line or extract credentials.
        object? locator=null,services=null,query=null;
        static void Release(object? x){if(x!=null&&Marshal.IsComObject(x))Marshal.FinalReleaseComObject(x);}
        try
        {
            var type=Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
            if(type==null)return profiles;
            locator=Activator.CreateInstance(type)!;
            services=((dynamic)locator).ConnectServer(".",@"root\cimv2");
            query=((dynamic)services).ExecQuery("SELECT Name, CommandLine FROM Win32_Process WHERE Name='unsloth.exe' OR Name='llama-server.exe'");
            foreach(dynamic proc in (dynamic)query)
            {
                try
                {
                    string line=(string?)proc.CommandLine??"";
                    var model=Regex.Match(line,"(?:^|\\s)(?:--model|-m)(?:=|\\s+)(?:\"([^\"]+)\"|([^\\s\"]+))",RegexOptions.IgnoreCase);
                    var port=Regex.Match(line,@"(?:^|\s)--port(?:=|\s+)(\d+)",RegexOptions.IgnoreCase);
                    string file=model.Groups[1].Value+model.Groups[2].Value;
                    if(Path.IsPathFullyQualified(file)&&int.TryParse(port.Groups[1].Value,out int p)&&p is >0 and <=65535)
                        profiles.Add(new(Path.GetFullPath(file),p,((string)proc.Name).Equals("unsloth.exe",StringComparison.OrdinalIgnoreCase)?"Unsloth":"llama.cpp"));
                }finally{Release(proc);}
            }
        }catch(Exception e) when(e is COMException or UnauthorizedAccessException or System.Security.SecurityException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException){}
        finally{Release(query);Release(services);Release(locator);}
        return profiles;
    }
    static string? TryBase(string? input)
    {
        if(string.IsNullOrWhiteSpace(input)) return null;
        try
        {
            var s=input.Trim();
            if(!s.Contains("://")) s="http://"+s;
            if(!s.TrimEnd('/').EndsWith("/v1",StringComparison.Ordinal)) s=s.TrimEnd('/')+"/v1";
            return Canonical(s);
        }
        catch(ArgumentException) {return null;}
    }
    static IEnumerable<string> Endpoints(string? preferred,IReadOnlyList<ServerProfile> profiles,HashSet<int> privatePorts)
    {
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? x) {if(TryBase(x) is string u) seen.Add(u);}
        Add(preferred);
        foreach(string key in new[]{"STEVE_BENCH_ENDPOINT","OPENAI_BASE_URL","OLLAMA_HOST","LMSTUDIO_BASE_URL"}) Add(Environment.GetEnvironmentVariable(key));
        // The OS supplies listening sockets. Every HTTP destination is a literal loopback address.
        IPEndPoint[] listeners;
        try{listeners=IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(l=>l.Port>=1024 && !privatePorts.Contains(l.Port) &&
            (IPAddress.IsLoopback(l.Address)||l.Address.Equals(IPAddress.Any)||l.Address.Equals(IPAddress.IPv6Any))).ToArray();}
        catch(Exception e)when(e is NetworkInformationException or UnauthorizedAccessException or System.Security.SecurityException)
        {listeners=Known.Select(k=>new IPEndPoint(IPAddress.Loopback,k.Port)).ToArray();}
        foreach(var p in profiles.Where(p=>!privatePorts.Contains(p.Port)))Add($"http://127.0.0.1:{p.Port}/v1");
        foreach(var (port,_) in Known)
            if(listeners.Any(l=>l.Port==port)) Add($"http://127.0.0.1:{port}/v1");
        foreach(var item in listeners.OrderBy(l=>l.Port).Take(256))
        {
            var ip=item.Address;
            string host=ip.Equals(IPAddress.Any)?"127.0.0.1":ip.Equals(IPAddress.IPv6Any)||ip.Equals(IPAddress.IPv6Loopback)?"[::1]":ip.ToString();
            Add($"http://{host}:{item.Port}/v1");
        }
        return seen;
    }
    internal static Inventory Scan(string? preferred, string key, string? extra, CancellationToken ct)
    {
        var hits=new ConcurrentBag<FoundModel>(); var locked=new ConcurrentBag<string>();
        string? secretHost=TryBase(preferred);
        var profiles=RunningProfiles();
        var front=profiles.Where(p=>p.Provider=="Unsloth").Select(p=>p.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var privatePorts=profiles.Where(p=>p.Provider=="llama.cpp" && front.Contains(p.File)).Select(p=>p.Port).ToHashSet();
        profiles=profiles.Where(p=>!privatePorts.Contains(p.Port)).ToList();
        var probes=Endpoints(preferred,profiles,privatePorts).ToArray();
        Parallel.ForEach(probes,new ParallelOptions{CancellationToken=ct,MaxDegreeOfParallelism=12},url=>{
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromMilliseconds(url==secretHost?2200:1250));
            try
            {
                using var api=new LocalApi(url,url==secretHost?key:"",3);
                var rows=api.Catalog(deadline.Token);
                int port=new Uri(url).Port;
                var provider=profiles.FirstOrDefault(p=>p.Port==port)?.Provider??Known.FirstOrDefault(p=>p.Port==port).Name??"Local API";
                foreach(var row in rows)
                {
                    if(AuxiliaryName(row.Id)) continue;
                    var owner=row.Owner??"";
                    string label=owner.Contains("unsloth",StringComparison.OrdinalIgnoreCase)?"Unsloth":
                        owner.Contains("lmstudio",StringComparison.OrdinalIgnoreCase)?"LM Studio":
                        owner.Contains("llama.cpp",StringComparison.OrdinalIgnoreCase)?"llama.cpp":provider;
                    hits.Add(new(new(row.RequestId,label,url),null,row.Loaded==true));
                }
            }
            catch(HttpRequestException e) when(e.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            { if(profiles.Any(p=>p.Port==new Uri(url).Port)||Known.Any(k=>k.Port==new Uri(url).Port)||url==secretHost) locked.Add(url); }
            // Discovery also visits loopback services that return JSON for unrelated applications.
            catch(Exception e) when(e is HttpRequestException or OperationCanceledException or IOException or InvalidDataException or JsonException or InvalidOperationException or ArgumentException) { }
        });
        ct.ThrowIfCancellationRequested();
        var live=hits.OrderByDescending(m=>m.Target.Endpoint==secretHost).ThenBy(m=>m.Target.Endpoint,StringComparer.Ordinal)
            .DistinctBy(m=>(new Uri(m.Target.Endpoint!).Port,m.Target.Id)).OrderByDescending(m=>m.Loaded)
            .ThenBy(m=>m.Target.Provider=="Unsloth"?0:1).ThenBy(m=>m.Target.Id,StringComparer.OrdinalIgnoreCase).ToList();
        var busyFiles=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var p in profiles)
        {
            var localUrl=locked.FirstOrDefault(u=>new Uri(u).Port==p.Port);
            bool servedByApi=live.Any(m=>new Uri(m.Target.Endpoint!).Port==p.Port);
            if(!servedByApi && localUrl==null)continue;
            busyFiles.Add(p.File);
            if(!servedByApi)live.Add(new(new(Path.GetFileNameWithoutExtension(p.File),p.Provider,localUrl,p.File),"Local API key required",true));
        }
        // Suppress exact on-disk duplicates already exposed by a live catalog.
        var served=live.SelectMany(m=>new[]{m.Target.Id,Path.GetFileName(m.Target.Id),Path.GetFileNameWithoutExtension(m.Target.Id)})
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var local=DiskModels(extra,ct).Where(m=>m.Target.File is string f && !busyFiles.Contains(f) && !served.Contains(m.Target.Id) && !served.Contains(Path.GetFileName(f)))
            .DistinctBy(m=>m.Target.File,StringComparer.OrdinalIgnoreCase).OrderBy(m=>m.Requirement!=null).ThenBy(m=>m.Target.Id).ToList();
        var engines=new List<string>();
        if(FindExe("unsloth.exe",Path.Combine(Home,@".unsloth\studio\bin\unsloth.exe"))!=null) engines.Add("Unsloth");
        if(FindExe("lms.exe",Path.Combine(Home,@".lmstudio\bin\lms.exe"))!=null) engines.Add("LM Studio");
        if(Ollama()!=null)engines.Add("Ollama");
        return new([..live,..local],locked.Distinct().Order().ToList(),engines);
    }

    static string[] Children(string dir,bool folders)
    {
        try{return (folders?Directory.EnumerateDirectories(dir):Directory.EnumerateFiles(dir)).Take(2048).ToArray();}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException) {return [];}
    }
    static IEnumerable<string> Roots(string? extra)
    {
        yield return ModelHub.ModelsDir;
        foreach(var p in (extra??"").Split([';','\n','\r'],StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)) yield return p;
        foreach(var key in new[]{"STEVE_BENCH_MODEL_PATH","HF_HUB_CACHE","HUGGINGFACE_HUB_CACHE","LMSTUDIO_MODEL_DIR","LLAMA_CACHE"})
            foreach(var p in (Environment.GetEnvironmentVariable(key)??"").Split(Path.PathSeparator,StringSplitOptions.RemoveEmptyEntries))yield return p;
        if(Environment.GetEnvironmentVariable("HF_HOME") is string hf)yield return Path.Combine(hf,"hub");
        foreach(string d in new[]{@".lmstudio\models",@".cache\lm-studio\models",@".cache\huggingface\hub",@".cache\llama.cpp",@".unsloth\studio\models",@".unsloth\studio\exports",@"models"})
            yield return Path.Combine(Home,d);
        foreach(var settings in new[]{Path.Combine(Home,@".lmstudio\settings.json"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"LM Studio\settings.json")})
        {
            var obj=ReadSmall(settings);
            foreach(var field in new[]{"downloadsFolder","modelsDirectory","modelDirectory","modelDirectoryPath","modelsPath"})
                if(Cases.Str(obj?[field]) is string p && Path.IsPathFullyQualified(p)) yield return p;
        }
        foreach(var drive in DriveInfo.GetDrives().Where(d=>d.DriveType==DriveType.Fixed))
            foreach(var name in new[]{"models","LLMs","GGUF"})yield return Path.Combine(drive.Name,name);
        var app=new DirectoryInfo(AppContext.BaseDirectory);
        var parent=app.Name.Equals("app",StringComparison.OrdinalIgnoreCase)?app.Parent:app;
        var projects=parent?.Parent;
        if(parent!=null) yield return Path.Combine(parent.FullName,"models");
        if(projects?.Parent!=null)
            foreach(var project in Children(projects.FullName,true).Take(256))
                yield return Path.Combine(project,"models");
    }
    internal static JsonObject? ReadSmall(string file)
    {
        try {return new FileInfo(file) is {Exists:true,Length:>0 and <4194304} ? JsonNode.Parse(File.ReadAllBytes(file)) as JsonObject : null;}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or ArgumentException) {return null;}
    }
    static IEnumerable<FoundModel> DiskModels(string? extra,CancellationToken ct)
    {
        string? runner=Llama();
        var ollama=Environment.GetEnvironmentVariable("OLLAMA_MODELS")??Path.Combine(Home,@".ollama\models");
        var manifests=Path.Combine(ollama,"manifests");
        var roots=Roots(extra).Where(p=>Path.IsPathFullyQualified(p)&&Directory.Exists(p)).Append(manifests).Where(Directory.Exists);
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var pending=new Queue<(string,int)>();pending.Enqueue((root,0));int visited=0;
            while(pending.Count>0 && visited++<16000)
            {
                ct.ThrowIfCancellationRequested();
                var (dir,depth)=pending.Dequeue(); if(!seen.Add(Path.GetFullPath(dir)))continue;
                var files=Children(dir,false);
                if(root==manifests)
                {
                    foreach(var file in files)
                    {
                        var parts=Path.GetRelativePath(root,file).Split(Path.DirectorySeparatorChar);
                        if(parts.Length<4) continue;
                        var manifest=ReadSmall(file);
                        if(manifest?["layers"] is not JsonArray layers)continue;
                        var layer=layers.OfType<JsonObject>().FirstOrDefault(l=>Cases.Str(l["mediaType"])=="application/vnd.ollama.image.model");
                        string? digest=Cases.Str(layer?["digest"]);
                        if(digest==null || !Regex.IsMatch(digest,@"^sha256:[a-fA-F0-9]{64}$"))continue;
                        string id=(parts[1]=="library"?"":parts[1]+"/")+string.Join("/",parts[2..^1])+":"+parts[^1];
                        if(AuxiliaryName(id)) continue;
                        string? note=!File.Exists(Path.Combine(ollama,"blobs",digest.Replace(':','-')))?"Model blob is missing":Ollama()==null?"Ollama runtime required":null;
                        yield return new(new(id,"Ollama",null,file),note);
                    }
                }
                else
                {
                    foreach(var file in files.Where(f=>Path.GetExtension(f).Equals(".gguf",StringComparison.OrdinalIgnoreCase)))
                    {
                        var id=Path.GetFileNameWithoutExtension(file);if(AuxiliaryName(id))continue;
                        var split=Regex.Match(id,@"-(\d{5})-of-(\d{5})$",RegexOptions.IgnoreCase);
                        if(split.Success && split.Groups[1].Value!="00001")continue;
                        var meta=Gguf.Inspect(file);
                        if(meta==null)continue;
                        string? note=meta.Requirement;
                        if(split.Success && note==null)
                        {
                            int count=int.Parse(split.Groups[2].Value);
                            if(count>1024 || Enumerable.Range(1,count).Any(n=>!File.Exists(Path.Combine(dir,id[..split.Index]+$"-{n:00000}-of-{count:00000}.gguf"))))note="Missing model shard";
                        }
                        yield return new(new(id,"GGUF",null,file),note??(runner==null?"Start a local GGUF server":null));
                    }
                    var config=files.FirstOrDefault(p=>Path.GetFileName(p)=="config.json");
                    if(config!=null && files.Any(f=>f.EndsWith(".safetensors",StringComparison.OrdinalIgnoreCase)||f.EndsWith(".safetensors.index.json",StringComparison.OrdinalIgnoreCase)))
                    {
                        var obj=ReadSmall(config);
                        string architectures=obj?["architectures"]?.ToJsonString()??"";
                        if(architectures.Contains("CausalLM",StringComparison.OrdinalIgnoreCase)||architectures.Contains("ConditionalGeneration",StringComparison.OrdinalIgnoreCase))
                        {
                            var name=dir.Split(Path.DirectorySeparatorChar).LastOrDefault(n=>n.StartsWith("models--"))?.Replace("models--","").Replace("--","/")??new DirectoryInfo(dir).Name;
                            if(!AuxiliaryName(name))yield return new(new(name,"Transformers",null,config),"Start this model’s local API");
                        }
                    }
                }
                if(depth>=8)continue;
                foreach(var sub in Children(dir,true))
                {
                    string n=Path.GetFileName(sub);
                    if(n is ".git" or ".cache" or ".locks" or "blobs" or "node_modules" or "venv" or ".venv" or "recovery-adapter")continue;
                    try{if((File.GetAttributes(sub)&FileAttributes.ReparsePoint)!=0)continue;}
                    catch(Exception e)when(e is IOException or UnauthorizedAccessException){continue;}
                    pending.Enqueue((sub,depth+1));
                }
            }
        }
    }
}
