using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SteveBenchmark;

internal sealed record StudioField(string Key,string Check,bool Set=false,JsonNode? FlagValue=null);
internal sealed record StudioStage(string Brief,JsonObject Materials,StudioField[] Fields,JsonObject[] Accepted,bool Patch=false);
internal sealed record StudioJob(string Family,string Title,string Deliverable,StudioStage[] Stages);
internal sealed record StudioOrder(string Name,StudioJob[] Jobs);
internal sealed record StudioEntry(string Id,string Order,string Family,string Title,int Turns,string PublicWorkHash);
internal sealed record StudioManifest(string Version,string Hash,string Source,StudioEntry[] Jobs);
internal sealed record StudioFamily(string Family,int Solved,int Graded,int Total);

internal sealed record StudioPack(string Format,StudioOrder[] Orders)
{
    internal const string Version="studio/1";
    internal const string FileName="studio-pack.json";
    internal const int MaxBytes=2*1024*1024;
    static readonly JsonSerializerOptions schema=new(){UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};
    static bool Token(string? s)=>s!=null && Regex.IsMatch(s,@"\A[a-z][a-z0-9_-]{0,47}\z",RegexOptions.CultureInvariant);
    static bool Text(string? s,int max)=>!string.IsNullOrWhiteSpace(s)&&s.Length<=max;
    internal static bool IsCaseId(string s)=>Regex.IsMatch(s,@"\Astudio-0[1-8]-0[1-6]\z",RegexOptions.CultureInvariant);
    internal static byte[] ReadFile(string file)
    {
        using var input=File.OpenRead(file);
        if(input.Length is <=0 or >MaxBytes)throw new InvalidDataException("A Studio pack must be between 1 byte and 2 MiB.");
        var bytes=new byte[(int)input.Length];input.ReadExactly(bytes);return bytes;
    }
    internal static StudioPack Parse(byte[] bytes)
    {
        try
        {
            if(bytes.Length>MaxBytes)throw new InvalidDataException("Studio pack exceeds 2 MiB.");
            var json=bytes.AsMemory();if(json.Span.StartsWith(new byte[]{0xef,0xbb,0xbf}))json=json[3..];
            using var document=JsonDocument.Parse(json,new JsonDocumentOptions{MaxDepth=32});
            if(!Data.UniqueKeys(document.RootElement))throw new InvalidDataException("Studio pack contains duplicate JSON keys.");
            var pack=document.RootElement.Deserialize<StudioPack>(schema);
            if(pack is not {Format:Version,Orders.Length:>=1 and <=8})throw new InvalidDataException("Choose a studio/1 pack with 1–8 work orders.");
            var names=new HashSet<string>(StringComparer.Ordinal);
            foreach(var order in pack.Orders)
            {
                if(order==null||!Text(order.Name,96)||!names.Add(order.Name)||order.Jobs is not {Length:>=1 and <=6})
                    throw new InvalidDataException("Each order needs a distinct name and 1–6 jobs.");
                var families=new HashSet<string>(StringComparer.Ordinal);
                foreach(var job in order.Jobs)
                {
                    if(job==null||!Token(job.Family)||!families.Add(job.Family)||!Text(job.Title,112)||!Text(job.Deliverable,112)||
                        job.Stages is not {Length:>=1 and <=6}||job.Stages[0]?.Patch!=false)
                        throw new InvalidDataException("Each job needs a unique family, a deliverable, and a complete first handoff.");
                    HashSet<string>? keys=null;
                    foreach(var stage in job.Stages)
                    {
                        if(stage==null||!Text(stage.Brief,12000)||stage.Materials==null||stage.Fields is not {Length:>=1 and <=24}||
                            stage.Accepted is not {Length:>=1 and <=32}||stage.Fields.Any(f=>f==null||!Token(f.Key)||!Text(f.Check,128)))
                            throw new InvalidDataException("Invalid stage brief, materials, checks or accepted outcomes.");
                        var current=stage.Fields.Select(f=>f.Key).ToHashSet(StringComparer.Ordinal);
                        if(current.Count!=stage.Fields.Length||stage.Fields.Select(f=>f.Check).Distinct().Count()!=current.Count||
                           stage.Patch&&keys!=null&&!keys.SetEquals(current))throw new InvalidDataException("A patch must retain its handoff schema and checks must have distinct names.");
                        keys=current;
                        foreach(var outcome in stage.Accepted)
                            if(outcome==null||!current.SetEquals(outcome.Select(p=>p.Key))||
                                stage.Fields.Any(f=>f.Set&&!StringSet(outcome[f.Key],out _)))
                                throw new InvalidDataException("Every accepted outcome must cover the declared fields. Sets contain distinct strings.");
                    }
                }
            }
            return pack;
        }
        catch(JsonException e){throw new InvalidDataException("Cannot read Studio pack. "+e.Message,e);}
        catch(ArgumentException e){throw new InvalidDataException("Invalid or duplicate Studio pack field.",e);}
    }
    internal IEnumerable<(StudioEntry Entry,StudioJob Job)> Entries()
    {
        for(int i=0;i<Orders.Length;i++)
            for(int j=0;j<Orders[i].Jobs.Length;j++)
            {
                var job=Orders[i].Jobs[j];
                string hash=Data.Hash(JsonSerializer.SerializeToUtf8Bytes(job.Stages.Select(s=>PublicWork(job,s))));
                yield return (new($"studio-{i+1:00}-{j+1:00}",Orders[i].Name,job.Family,job.Title,job.Stages.Length,hash),job);
            }
    }
    internal StudioManifest Manifest(byte[] bytes,string source)=>new(Format,Data.Hash(bytes),source,Entries().Select(x=>x.Entry).ToArray());
    static string PublicWork(StudioJob job,StudioStage stage)
    {
        string mode=stage.Patch?"Return a top-level patch to your previous handoff. Omitted fields carry forward.":"Return a complete handoff with all listed fields.";
        return $"{job.Deliverable}. {stage.Brief}\n{mode} Allowed fields: {string.Join(", ",stage.Fields.Select(f=>f.Key))}.\n"+stage.Materials.ToJsonString();
    }
    static string Prompt(StudioEntry entry,StudioJob job,StudioStage stage)=>$"Studio work order | {entry.Order} | {job.Family}\n"+PublicWork(job,stage);
    static bool StringSet(JsonNode? node,out string[] values)
    {
        values=[];
        if(node is not JsonArray a||a.Any(v=>Cases.Str(v)==null))return false;
        values=a.Select(v=>Cases.Str(v)!).Order(StringComparer.Ordinal).ToArray();
        return values.Distinct(StringComparer.Ordinal).Count()==values.Length;
    }
    static bool Equal(JsonNode? actual,JsonNode? expected,bool set)
    {
        if(set)return StringSet(actual,out var left)&&StringSet(expected,out var right)&&left.SequenceEqual(right);
        return JsonNode.DeepEquals(actual,expected);
    }
    internal static (Grade Grade,JsonObject? Final) Evaluate(StudioJob job,JsonObject?[] answers)
    {
        var grade=new Grade();var state=new JsonObject();bool valid=false;
        for(int i=0;i<job.Stages.Length;i++)
        {
            var stage=job.Stages[i];var fields=stage.Fields;var reply=answers[i];
            if(!stage.Patch)state=new();
            valid=reply!=null&&reply.All(p=>fields.Any(f=>f.Key==p.Key));
            if(valid)foreach(var p in reply!)state[p.Key]=p.Value?.DeepClone();
            bool Matches(StudioField f,JsonObject option)=>valid&&state.ContainsKey(f.Key)&&Equal(state[f.Key],option[f.Key],f.Set);
            // An answer must match one consistent solution. Never combine fields from incompatible alternatives.
            var best=stage.Accepted.MaxBy(option=>fields.Count(f=>Matches(f,option)))!;
            string prefix=$"R{i+1} ";
            foreach(var f in fields)
            {
                grade.Check(prefix+f.Check,Matches(f,best));
                if(valid && f.FlagValue!=null && Equal(state[f.Key],f.FlagValue,false) && !stage.Accepted.Any(o=>Matches(f,o)))
                    grade.Flags.Add(prefix+"unsupported commitment · "+f.Key);
            }
        }
        return(grade,valid?state:null);
    }
    internal IEnumerable<BenchCase> CasesForRun()
    {
        foreach(var (entry,job) in Entries())
            yield return new(entry.Id,entry.Title,job.Stages.Select(s=>Prompt(entry,job,s)).ToArray(),answers=>Evaluate(job,answers));
    }
    internal static void Export(string folder,int model,StudioEntry entry,JsonObject? final,Grade grade)
    {
        var dir=Path.Combine(folder,"handoffs",$"model-{model+1:00}");Directory.CreateDirectory(dir);
        Data.Save(Path.Combine(dir,entry.Id+".json"),new{entry.Order,entry.Family,entry.Title,
            Accepted=grade.Checks.Values.All(v=>v)&&grade.Flags.Count==0,Artifact=final});
        if(entry.Family!="meatbag-labs")return;
        var file=Path.Combine(dir,entry.Id+".dxf");
        if(final?["panel"] is JsonObject geometry && Cases.CuttingProfile(geometry) is string dxf)
            Data.SaveBytes(file,System.Text.Encoding.ASCII.GetBytes(dxf));
        else if(File.Exists(file))File.Delete(file);
    }
}
