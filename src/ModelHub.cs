using System.Buffers;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SteveBenchmark;

internal sealed record HubFile(string Path,long Bytes,string Hash);
internal sealed record WeightSet(string Quant,int Bits,int Preference,HubFile[] Files)
{
    public long Bytes => Files.Sum(f=>f.Bytes);
}
internal sealed record HubCard(string Id,string Revision,int Rank,long Parameters,ModelShape Shape,WeightSet[] Weights);
internal sealed record CatalogSnapshot(DateTimeOffset Updated,HubCard[] Models);
internal sealed record Transfer(string Stage,long Done,long Total);

internal static class ModelHub
{
    internal static readonly string Root=Path.GetFullPath(Environment.GetEnvironmentVariable("STEVE_BENCH_HOME")??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SteveBench"));
    internal static readonly string ModelsDir=Path.Combine(Root,"models");
    static readonly string cache=Path.Combine(Root,"catalog-v1.json");
    static readonly HttpClient http=new(new SocketsHttpHandler{ConnectTimeout=TimeSpan.FromSeconds(12),PooledConnectionLifetime=TimeSpan.FromMinutes(5)})
        {Timeout=Timeout.InfiniteTimeSpan};
    static readonly HashSet<string> architectures;
    static ModelHub()
    {
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SteveBench/0.5");
        using var stream=typeof(ModelHub).Assembly.GetManifestResourceStream("SteveBenchmark.architectures.txt")!;
        using var reader=new StreamReader(stream);
        architectures=reader.ReadToEnd().Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
    }
    static readonly Regex part=new(@"^[a-zA-Z0-9_][a-zA-Z0-9._-]{0,180}$",RegexOptions.CultureInvariant);
    static readonly Regex deviceName=new(@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])($|\.)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex filename=new(@"(?:^|[-.])(?<q>Q[345]_K_[MLS]|Q[68]_K|Q[458]_0|IQ[34]_(?:XS|XXS|S|M))(?<split>-(?<index>\d{5})-of-(?<count>\d{5}))?\.gguf$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static bool Segment(string s)=>part.IsMatch(s)&&!s.Contains("..")&&!s.EndsWith('.')&&!deviceName.IsMatch(s);
    internal static bool RepoId(string s)=>s.Split('/') is [var org,var model] && Segment(org) && Segment(model);
    static bool Hex(string s,int n)=>s.Length==n&&s.All(char.IsAsciiHexDigit);
    static string Remote(string repo,string rev,string path)=>"https://huggingface.co/"+repo+"/resolve/"+rev+"/"+string.Join("/",path.Split('/').Select(Uri.EscapeDataString));
    static HubCard Starter()=>new("bartowski/SmolLM2-135M-Instruct-GGUF","09816acd5d99df7be770d85ea30822623dab342c",0,135_000_000,
        new(30,8192,40960),[new("Q4_K_M",4,0,[new("SmolLM2-135M-Instruct-Q4_K_M.gguf",105454432,"2e8040ceae7815abe0dcb3540b9995eaa1fa0d2ca9e797d0a635ae4433c68c2d")])]);
    internal static CatalogSnapshot Cached()
    {
        try{if(File.Exists(cache) && new FileInfo(cache).Length<8_000_000 && Data.Read<CatalogSnapshot>(cache) is { Models.Length:>0 } saved)return saved;}
        catch(Exception e)when(e is IOException or JsonException or UnauthorizedAccessException){}
        using var file=typeof(ModelHub).Assembly.GetManifestResourceStream("SteveBenchmark.catalog.json");
        if(file!=null && JsonSerializer.Deserialize<CatalogSnapshot>(file) is {Models.Length:>0} bundled)return bundled;
        return new(DateTimeOffset.UnixEpoch,[Starter()]);
    }
    static async Task<JsonNode> Json(string url,CancellationToken ct)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(22));
        using var reply=await http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,timeout.Token).ConfigureAwait(false);
        reply.EnsureSuccessStatusCode();await reply.Content.LoadIntoBufferAsync(12_000_000,timeout.Token).ConfigureAwait(false);
        return JsonNode.Parse(await reply.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false))??throw new InvalidDataException("Empty Hub metadata.");
    }
    internal static async Task<CatalogSnapshot> Refresh(CancellationToken ct)
    {
        const string url="https://huggingface.co/api/models?filter=gguf&pipeline_tag=text-generation&sort=trendingScore&direction=-1&limit=48&expand[]=gguf&expand[]=gated&expand[]=sha&expand[]=tags";
        var list=await Json(url,ct).ConfigureAwait(false) as JsonArray??throw new InvalidDataException("Missing Hugging Face trending list.");
        var requests=new List<(string Id,int Rank,string? Sha)>();
        int rank=0;
        foreach(var row in list.OfType<JsonObject>())
        {
            rank++;string? id=Cases.Str(row["id"]);var gg=row["gguf"];
            if(id==null || !RepoId(id) || gg==null || !architectures.Contains(Cases.Str(gg["architecture"])??"") || Cases.Str(gg["chat_template"]) is not {Length:>0} ||
                gg["total"]?.GetValue<long>()>180_000_000_000 || row["gated"]?.ToString() is string gate && !gate.Equals("false",StringComparison.OrdinalIgnoreCase) ||
                ModelInventory.AuxiliaryName(id) || Regex.IsMatch(id,"ternary|bonsai|GSQ-RCO|flash-next|DFlash",RegexOptions.IgnoreCase))continue;
            requests.Add((id,rank,Cases.Str(row["sha"])));if(requests.Count==18)break;
        }
        foreach(string id in new[]{Starter().Id,"unsloth/Qwen3-0.6B-GGUF","unsloth/Qwen3-8B-GGUF"})
            if(requests.All(r=>r.Id!=id))requests.Add((id,0,null));
        var cards=new System.Collections.Concurrent.ConcurrentBag<HubCard>();
        await Parallel.ForEachAsync(requests,new ParallelOptions{CancellationToken=ct,MaxDegreeOfParallelism=4},async (r,token)=>{
            try{cards.Add(await Describe(r.Id,r.Rank,r.Sha,token).ConfigureAwait(false));}
            catch(Exception e)when(!token.IsCancellationRequested && e is HttpRequestException or IOException or InvalidDataException or JsonException or InvalidOperationException or OperationCanceledException){}
        }).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if(!cards.Any(c=>c.Rank>0))throw new IOException("The live list is unavailable. The saved catalog is available.");
        if(!cards.Any(c=>c.Id==Starter().Id))cards.Add(Starter());
        var latest=new CatalogSnapshot(DateTimeOffset.UtcNow,cards.OrderBy(c=>c.Rank==0?int.MaxValue:c.Rank).ThenBy(c=>c.Parameters).ToArray());
        Directory.CreateDirectory(Root);Data.Save(cache,latest);return latest;
    }
    internal static async Task<HubCard> Describe(string id,int rank,string? revision,CancellationToken ct)
    {
        if(!RepoId(id) || revision!=null&&!Hex(revision,40))throw new ArgumentException("Use a public Hugging Face owner/repository ID.");
        var data=await Json("https://huggingface.co/api/models/"+id+(revision==null?"":"/revision/"+revision)+"?blobs=true",ct).ConfigureAwait(false);
        string sha=Cases.Str(data["sha"])??"";
        if(!Hex(sha,40) || revision!=null&&sha!=revision || data["siblings"] is not JsonArray files ||
            data["private"]?.GetValue<bool>()==true || data["gated"]?.ToString() is string g && !g.Equals("false",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a public, ungated GGUF repository.");
        var gg=data["gguf"];
        if(gg==null || !architectures.Contains(Cases.Str(gg["architecture"])??"") || Cases.Str(gg["chat_template"]) is not {Length:>0} || ModelInventory.AuxiliaryName(id))
            throw new InvalidDataException("This repository has no supported GGUF chat model.");
        if(files.Any(n=>Cases.Str(n?["rfilename"])?.EndsWith(".gguf_file",StringComparison.OrdinalIgnoreCase)==true))
            throw new InvalidDataException("This model needs architecture-specific sidecars. Open it in its local runtime.");
        var groups=new Dictionary<string,List<(HubFile File,Match Match)>>(StringComparer.OrdinalIgnoreCase);
        foreach(var f in files.OfType<JsonObject>())
        {
            string path=Cases.Str(f["rfilename"])??"",hash=Cases.Str(f["lfs"]?["sha256"])??"";
            long size=f["size"]?.GetValue<long>()??0;
            if(path.Length>380 || !path.Split('/').All(Segment) || ModelInventory.AuxiliaryName(path) ||
                Regex.IsMatch(path,"(?:^|[/_.-])(mtp|draft|imatrix)(?:[/_.-]|$)",RegexOptions.IgnoreCase) || !Hex(hash,64) || size is <=0 or >300_000_000_000)continue;
            var m=filename.Match(path);if(!m.Success)continue;
            string key=m.Groups["split"].Success?path.Remove(m.Groups["split"].Index,m.Groups["split"].Length):path;
            if(!groups.TryGetValue(key,out var v))groups[key]=v=[];v.Add((new(path,size,hash),m));
        }
        var weights=new List<WeightSet>();
        foreach(var group in groups.Values)
        {
            var ordered=group.OrderBy(x=>x.File.Path,StringComparer.Ordinal).ToArray();var m=ordered[0].Match;
            if(m.Groups["count"].Success && (!int.TryParse(m.Groups["count"].Value,out var count)||count!=ordered.Length ||
                ordered.Where((x,i)=>x.Match.Groups["count"].Value!=m.Groups["count"].Value || int.Parse(x.Match.Groups["index"].Value)!=i+1).Any()))continue;
            string quant=m.Groups["q"].Value.ToUpperInvariant();int bits=quant.First(char.IsAsciiDigit)-'0';
            int preference=quant.EndsWith("_K_M")||quant=="Q6_K"||quant=="Q8_0"?0:quant.StartsWith("IQ")?2:1;
            weights.Add(new(quant,bits,preference,ordered.Select(x=>x.File).ToArray()));
        }
        if(weights.Count==0)throw new InvalidDataException("No complete standard chat quantization is available.");
        var clean=weights.OrderBy(w=>w.Files[0].Path.Length).DistinctBy(w=>w.Quant).OrderBy(w=>w.Bytes).ToArray();
        long parameters=gg["total"]?.GetValue<long>()??0;var shape=ModelShape.Approx(parameters,gg["context_length"]?.GetValue<int>()??0);
        string sample=clean.OrderBy(w=>Math.Abs(4-w.Bits)).First().Files[0].Path;
        try
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(7));
            using var request=new HttpRequestMessage(HttpMethod.Get,Remote(id,sha,sample));request.Headers.Range=new RangeHeaderValue(0,131071);
            using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token).ConfigureAwait(false);response.EnsureSuccessStatusCode();
            using var stream=await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            var bytes=new byte[131072];int n=await stream.ReadAtLeastAsync(bytes,bytes.Length,false,timeout.Token).ConfigureAwait(false);
            using var prefix=new MemoryStream(bytes,0,n,false);shape=ModelShape.Read(prefix,shape);
        }catch(Exception e)when(!ct.IsCancellationRequested&&e is HttpRequestException or OperationCanceledException or IOException){}
        return new(id,sha,rank,parameters,shape,clean);
    }
    internal static string LocalFile(HubCard c,WeightSet w,HubFile f)
    {
        if(!RepoId(c.Id)||!Hex(c.Revision,40)||!Segment(w.Quant)||!f.Path.Split('/').All(Segment)||!Hex(f.Hash,64))
            throw new InvalidDataException("Invalid cached model metadata.");
        return Path.Combine(ModelsDir,c.Id.Replace('/','\\'),c.Revision,w.Quant,Path.GetFileName(f.Path));
    }
    internal static bool Installed(HubCard c,WeightSet w)=>w.Files.All(f=>new FileInfo(LocalFile(c,w,f)) is {Exists:true} i && i.Length==f.Bytes);
    internal static HubCard? Origin(string path)
    {
        if(!Path.GetFullPath(path).StartsWith(ModelsDir+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))return null;
        if(Path.GetRelativePath(ModelsDir,path).Split(Path.DirectorySeparatorChar) is not [var org,var model,var revision,var quant,_])return null;
        var card=SavedCard(org+"/"+model);
        if(card==null || card.Revision!=revision)return null;
        var weight=card.Weights.FirstOrDefault(w=>w.Quant==quant && LocalFile(card,w,w.Files[0]).Equals(path,StringComparison.OrdinalIgnoreCase));
        return weight==null?null:card with{Weights=[weight]};
    }
    internal static HubCard? SavedCard(string id)
    {
        if(!RepoId(id))return null;
        string path=Path.Combine(Root,"cards",id+".json");
        try{return File.Exists(path)?Data.Read<HubCard>(path):null;}
        catch(Exception e)when(e is IOException or JsonException){return null;}
    }
    internal static async Task<string> Fetch(HubCard c,WeightSet w,IProgress<Transfer>? progress,CancellationToken ct,bool offline=false)
    {
        long done=0;
        foreach(var f in w.Files)
        {
            string path=LocalFile(c,w,f);
            await VerifiedFile(Remote(c.Id,c.Revision,f.Path),path,f.Bytes,f.Hash,n=>progress?.Report(new("Model weights",done+n,w.Bytes)),ct,offline,
                ()=>progress?.Report(new("Checking SHA-256",done,w.Bytes))).ConfigureAwait(false);
            done+=f.Bytes;
        }
        string cardFile=Path.Combine(Root,"cards",c.Id+".json");
        Directory.CreateDirectory(Path.GetDirectoryName(cardFile)!);Data.Save(cardFile,c);
        return LocalFile(c,w,w.Files[0]);
    }
    internal static async Task VerifiedFile(string url,string path,long length,string hash,Action<long> progress,CancellationToken ct,bool offline=false,Action? verifying=null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Different processes may request the same quant. Only one writer owns the partial file.
        await using var guard=new FileStream(path+".lock",FileMode.OpenOrCreate,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose);
        async Task<bool> Matches(string file)
        {
            if(new FileInfo(file) is not {Exists:true} info || info.Length!=length)return false;
            verifying?.Invoke();
            await using var input=File.OpenRead(file);
            return Convert.ToHexString(await SHA256.HashDataAsync(input,ct).ConfigureAwait(false)).Equals(hash,StringComparison.OrdinalIgnoreCase);
        }
        if(await Matches(path).ConfigureAwait(false)){progress(length);return;}
        if(offline)throw new IOException("Connect once to download or repair this model, then it can run offline.");
        string partial=path+".partial";var existing=new FileInfo(partial);
        long offset=existing.Exists && existing.Length<=length?existing.Length:0;
        if(offset<length)
        {
            long remaining=length-offset;
            var drive=new DriveInfo(Path.GetPathRoot(path)!);
            if(drive.AvailableFreeSpace<remaining+16*ModelFit.MiB)throw new IOException("Insufficient disk space for "+ModelFit.Size(remaining)+".");
            using var request=new HttpRequestMessage(HttpMethod.Get,url);
            if(offset>0)request.Headers.Range=new RangeHeaderValue(offset,null);
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(75));
            using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,deadline.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if(response.StatusCode==HttpStatusCode.PartialContent)
            {
                if(response.Content.Headers.ContentRange is not { } range || range.From!=offset || range.Length!=length)throw new InvalidDataException("Incomplete download range from the Hub.");
            }else offset=0;
            await using var source=await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            await using var dest=new FileStream(partial,offset==0?FileMode.Create:FileMode.Append,FileAccess.Write,FileShare.None,131072,true);
            byte[] buffer=ArrayPool<byte>.Shared.Rent(131072);long last=Environment.TickCount64-200;
            try
            {
                int n;while((n=await source.ReadAsync(buffer.AsMemory(0,131072),deadline.Token).ConfigureAwait(false))>0)
                {
                    deadline.CancelAfter(TimeSpan.FromSeconds(75));if(offset+n>length)throw new InvalidDataException("Download exceeded its published size.");
                    await dest.WriteAsync(buffer.AsMemory(0,n),ct).ConfigureAwait(false);offset+=n;
                    if(Environment.TickCount64-last>=180){progress(offset);last=Environment.TickCount64;}
                }
                if(offset!=length)throw new EndOfStreamException("Download interrupted. Choose Get again to resume.");
            }finally{ArrayPool<byte>.Shared.Return(buffer);}
        }
        if(!await Matches(partial).ConfigureAwait(false)){File.Delete(partial);throw new InvalidDataException("The downloaded file failed its SHA-256 check. Retry the download.");}
        File.Move(partial,path,true);progress(length);
    }
}
