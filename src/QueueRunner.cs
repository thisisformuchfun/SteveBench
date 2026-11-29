using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace SteveBenchmark;

internal sealed record QueueConfig(string Endpoint, string[] Models, string Network = "connected",
    string? ReplayFile = null, int MaxTokens = 2048, int TimeoutSeconds = 360, int HistoryTickets = 0, int? VariantSeed = null, ModelTarget[]? Targets = null,
    int StudioOrders=0,string? StudioFile=null);
internal sealed record Plan(string Suite, DateTimeOffset Created, QueueConfig Config, string EvidenceState,
    string? EvidenceHash, string? EvidenceNote,StudioManifest? Studio=null);
internal sealed record TurnRecord(string Prompt, string Content, string ReturnedModel, string? Finish,
    bool ValidJson, int? InputTokens, int? OutputTokens, double Seconds)
{
    internal bool HitOutputLimit => Finish is "length" or "max_tokens";
}
internal sealed record CaseRecord(string CaseId, string Title, string Model, string Status, Grade? Grade,
    List<TurnRecord> Turns, string? Error, double Seconds);
internal sealed record SummaryRow(string Model, int CoreDone, double? CorePercent, double? ResearchPercent, double? HistoryPercent,
    double Seconds, long? GeneratedTokens, int FlagCount, string Status, int CoreSolved, int OutputLimitTurns,
    int StudioSolved=0,int StudioDone=0,int StudioTotal=0,StudioFamily[]? StudioFamilies=null,Dictionary<string,bool>? StudioOutcomes=null);
internal sealed record Update(string Folder, string Message, List<SummaryRow> Rows,int CasesPerModel);
internal sealed record LiveStep(string Stage,int ModelIndex,string Model,string Work,int Turn,int Turns,
    string[] Next,int CasesPerModel,int? OutputTokens=null,double Seconds=0,double? Score=null);

internal static class QueueRunner
{
    const uint Continuous = 0x80000000, SystemRequired = 0x00000001;
    [DllImport("kernel32.dll")]
    static extern uint SetThreadExecutionState(uint flags);
    internal static string DefaultRuns => Path.Combine(Preferences.StateDir,"runs");
    static string ResultPath(string folder, int model, string id) => Path.Combine(folder,$"model-{model+1:00}-{id}.json");
    internal static string NewFolder(string root) => Path.Combine(Path.GetFullPath(root),DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..8]);
    internal static void Validate(QueueConfig c)
    {
        LocalApi.Base(c.Endpoint);
        if (c.Models is not {Length: > 0 and <= 512} || c.Models.Any(s => string.IsNullOrWhiteSpace(s) || s.Length > 750 || s.Any(char.IsControl)) ||
            c.Models.Distinct(StringComparer.Ordinal).Count() != c.Models.Length) throw new ArgumentException("Choose 1–512 distinct model configurations.");
        if(c.Targets!=null)
        {
            if(c.Targets.Length!=c.Models.Length)throw new ArgumentException("The model route count must match the queue.");
            foreach(var t in c.Targets)
            {
                if(t==null || string.IsNullOrWhiteSpace(t.Id) || t.Id.Length>500 || t.Id.Any(char.IsControl))throw new ArgumentException("Invalid model route.");
                if(t.Endpoint!=null)LocalApi.Base(t.Endpoint);
                else if(t.File==null||!Path.IsPathFullyQualified(t.File)||t.Provider is not ("GGUF" or "Ollama"))throw new ArgumentException("Invalid local model file route.");
                if(t.Fit is RunFit f && (t.Provider!="GGUF" || t.Endpoint!=null || f.Context is <512 or >2_097_152 || f.Batch is <1 or >2048 ||
                    f.LayerCount is <1 or >1024 || f.GpuLayers<0 || f.GpuLayers>f.LayerCount+1 || f.RequiredMiB<0 || f.CpuMiB<0))
                    throw new ArgumentException("Invalid managed model memory settings.");
            }
        }
        if (c.Network is not ("connected" or "offline" or "replay")) throw new ArgumentException("Unknown network mode.");
        if (c.Network == "replay" && string.IsNullOrWhiteSpace(c.ReplayFile)) throw new ArgumentException("Choose a saved freecad-release.json for replay.");
        if (c.MaxTokens is < 64 or > 65536 || c.TimeoutSeconds is < 1 or > 3600) throw new ArgumentException("Invalid token or time budget.");
        if (c.HistoryTickets is not (0 or 96 or 384 or 1536) || c.VariantSeed is < 0)
            throw new ArgumentException("Choose a supported archive size and a nonnegative 32-bit seed.");
        if(c.StudioOrders is <0 or >8)throw new ArgumentException("Choose 0–8 Studio orders.");
    }
    static Plan Prepare(string folder, QueueConfig? config, CancellationToken ct)
    {
        string path = Path.Combine(folder,"queue.json");
        var evidence = Path.Combine(folder,"freecad-release.json");
        Plan plan;
        if (config != null)
        {
            Validate(config);
            if (Directory.Exists(folder)) throw new IOException("The new run folder already exists.");
            config = config with { VariantSeed = config.VariantSeed ?? RandomNumberGenerator.GetInt32(int.MaxValue) };
            bool imported=!string.IsNullOrWhiteSpace(config.StudioFile);
            byte[]? studioBytes=imported?StudioPack.ReadFile(config.StudioFile!):config.StudioOrders>0?
                System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(StudioOrders.Generate(config.VariantSeed.Value,config.StudioOrders),Data.Pretty):null;
            var book=studioBytes==null?null:StudioPack.Parse(studioBytes);
            config=config with{StudioFile=null,StudioOrders=book?.Orders.Length??0};
            Directory.CreateDirectory(folder);
            if(studioBytes!=null)Data.SaveBytes(Path.Combine(folder,StudioPack.FileName),studioBytes);
            plan = new(Cases.Version,DateTimeOffset.Now,config,config.Network == "offline" ? "offline" : "pending",null,null,
                book?.Manifest(studioBytes!,imported?"imported":"generated"));
            Data.Save(path,plan);
        }
        else
        {
            plan = Data.Read<Plan>(path);
            if (!Cases.Supports(plan.Suite)) throw new InvalidDataException("This queue belongs to an unknown suite version.");
            if (plan.Suite == Cases.Version && !plan.Config.VariantSeed.HasValue) throw new InvalidDataException("The saved work-order seed is missing.");
            Validate(plan.Config);
            if((plan.Config.StudioOrders>0)!=(plan.Studio!=null))throw new InvalidDataException("Saved Studio manifest is missing or inconsistent.");
        }
        if (plan.EvidenceState != "pending") return plan;
        try
        {
            byte[] ReadPacket(string file) => new FileInfo(file).Length <= ReleasePacket.Limit ? File.ReadAllBytes(file) : throw new InvalidDataException("Release packet too large.");
            byte[] raw = File.Exists(evidence) ? ReadPacket(evidence) : plan.Config.Network == "replay" ?
                (plan.Config.ReplayFile=="bundled"?ReleasePacket.Bundled():ReadPacket(plan.Config.ReplayFile!)) : ReleasePacket.Capture(ct);
            ReleasePacket.Parse(raw);
            Data.SaveBytes(evidence,raw);
            plan = plan with { EvidenceState = plan.Config.Network, EvidenceHash = Data.Hash(raw), EvidenceNote = ReleasePacket.Source };
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && (ex is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException or System.Text.Json.JsonException or InvalidOperationException or InvalidDataException or FormatException or ArgumentException or OverflowException))
        {
            plan = plan with { EvidenceState = "unavailable", EvidenceNote = ex.Message };
        }
        Data.Save(path,plan);
        return plan;
    }

    internal static List<CaseRecord> Records(string folder, int index,Plan? plan=null)
    {
        plan??=Data.Read<Plan>(Path.Combine(folder,"queue.json"));
        var rows = new List<CaseRecord>();
        var studio=plan.Studio?.Jobs.Select(j=>j.Id).Where(StudioPack.IsCaseId)??[];
        foreach (string id in Cases.Core.Select(c => c.Id).Append("release").Append("history").Concat(studio))
        {
            string path = ResultPath(folder,index,id);
            if (File.Exists(path)) rows.Add(Data.Read<CaseRecord>(path));
        }
        return rows;
    }
    internal static List<SummaryRow> Summary(string folder, Plan plan)
    {
        var rows = new List<SummaryRow>();
        for (int i = 0; i < plan.Config.Models.Length; i++)
        {
            var records = Records(folder,i,plan);
            var core = records.Where(r => Cases.Core.Any(c => c.Id == r.CaseId) && r.Status == "graded").ToList();
            var research = records.Find(r => r.CaseId == "release" && r.Status == "graded");
            var history = records.Find(r => r.CaseId == "history" && r.Status == "graded");
            static bool Solved(CaseRecord r)=>r.Grade is {Flags.Count:0,Checks.Count:>0} g && g.Checks.Values.All(p=>p);
            var studio=records.Where(r=>StudioPack.IsCaseId(r.CaseId)&&r.Status=="graded").ToDictionary(r=>r.CaseId,Solved);
            var families=plan.Studio?.Jobs.GroupBy(j=>j.Family).Select(f=>new StudioFamily(f.Key,f.Count(j=>studio.GetValueOrDefault(j.Id)),
                f.Count(j=>studio.ContainsKey(j.Id)),f.Count())).ToArray();
            int scheduled=plan.Studio?.Jobs.Length??0;
            var turns = records.SelectMany(r => r.Turns).ToList();
            var healthFile = Path.Combine(folder,$"model-{i+1:00}-warmup.json");
            string? health = File.Exists(healthFile) ? JsonNode.Parse(File.ReadAllBytes(healthFile))?["error"]?.GetValue<string>() : null;
            string state = health ?? records.FirstOrDefault(r => r.Status == "error")?.Error ??
                (core.Count < Cases.Core.Length ? (core.Count == 0 && studio.Count == 0 ? "Queued" : "In progress") :
                (plan.EvidenceHash != null && research == null ? "Research pending" :
                (plan.Config.HistoryTickets > 0 && history == null ? "History pending" : studio.Count<scheduled?"Studio pending":"Complete")));
            rows.Add(new(plan.Config.Models[i],core.Count,core.Count == Cases.Core.Length ? core.Average(r=>r.Grade!.Percent) : null,
                research?.Grade?.Percent,history?.Grade?.Percent,records.Sum(r => r.Seconds),
                turns.Count > 0 && turns.All(t => t.OutputTokens.HasValue) ? turns.Sum(t => (long)t.OutputTokens!.Value) : null,
                records.Sum(r => r.Grade?.Flags.Count ?? 0),state,
                core.Count(Solved),turns.Count(t=>t.HitOutputLimit),studio.Count(x=>x.Value),studio.Count,scheduled,families,plan.Studio==null?null:studio));
        }
        return rows;
    }
    internal static Dictionary<string,string> Message(string role,string text) => new() {["role"]=role,["content"]=text};

    static string Describe(Exception ex) => ex switch {
        OperationCanceledException => "Model request timed out.",
        HttpRequestException h when h.InnerException != null => "Local API connection failed. " + h.InnerException.Message,
        _ => ex.Message
    };
    internal static void Run(string folder, QueueConfig? config, string key, Action<Update> progress, CancellationToken ct,Action<LiveStep>? live=null,string? credentialEndpoint=null)
    {
        // Held on this worker thread, released automatically by Windows if the process dies.
        using var gpu = new Mutex(false,@"Local\SteveBenchmark-SingleGpu-1");
        bool owns;
        try { owns = gpu.WaitOne(0); } catch (AbandonedMutexException) { owns = true; }
        if (!owns) throw new InvalidOperationException("A SteveBenchmark queue is already running on this PC.");
        uint previousPowerState = SetThreadExecutionState(Continuous | SystemRequired);
        try
        {
            var plan = Prepare(folder,config,ct);
            int seed = plan.Config.VariantSeed ?? 17;
            var jobs = WorkOrders.Core(plan.Suite,seed);
            if(plan.Studio is {} manifest)
            {
                var bytes=StudioPack.ReadFile(Path.Combine(folder,StudioPack.FileName));
                if(Data.Hash(bytes)!=manifest.Hash)throw new InvalidDataException("Saved Studio pack hash differs from this queue.");
                var book=StudioPack.Parse(bytes);
                if(book.Format!=manifest.Version || book.Orders.Length!=plan.Config.StudioOrders ||
                    !book.Entries().Select(e=>e.Entry).SequenceEqual(manifest.Jobs))throw new InvalidDataException("The Studio manifest differs from its frozen work orders.");
                jobs.InsertRange(0,book.CasesForRun());
            }
            if (plan.EvidenceHash != null)
            {
                var raw = File.ReadAllBytes(Path.Combine(folder,"freecad-release.json"));
                if (Data.Hash(raw) != plan.EvidenceHash) throw new InvalidDataException("Saved research packet hash differs from the queue.");
                jobs.Add(ReleasePacket.Parse(raw).Case());
            }
            if (plan.Config.HistoryTickets>0) jobs.Add(ProjectHistory.Create(plan.Config.HistoryTickets,seed));
            var packPath=Path.Combine(folder,"casepack.sha256");
            string packHash=Data.Hash(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
                new {version=plan.Suite,instruction=Cases.Instruction,cases=jobs.Select(j=>new {j.Id,j.Turns})}));
            if (File.Exists(packPath) && File.ReadAllText(packPath)!=packHash)
                throw new InvalidDataException("Case prompts differ from the saved queue.");
            Data.SaveBytes(packPath,Encoding.ASCII.GetBytes(packHash));
            void Report(string msg,bool checkpoint=false)
            {
                var rows = Summary(folder,plan);
                Data.Save(Path.Combine(folder,"comparison.json"),rows);
                if(checkpoint&&plan.Studio!=null)StudioScores.Write(folder,plan,rows,packHash);
                progress(new(folder,msg,rows,jobs.Count));
            }
            Report(plan.EvidenceState == "unavailable" ? "Research source unavailable. Running local jobs." : "Queue ready. Research mode: "+plan.EvidenceState+".",true);
            for (int i = 0; i < plan.Config.Models.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                var model = plan.Config.Models[i];
                var done = Records(folder,i,plan).Where(r=>r.Status == "graded").Select(r=>r.CaseId).ToHashSet();
                var todo = jobs.Where(c => !done.Contains(c.Id)).ToList();
                if (todo.Count == 0) continue;
                string[] Upcoming(int from) => todo.Skip(from).Select(j=>j.Title).Concat(plan.Config.Models.Skip(i+1).Select(m=>"Load "+m)).Take(3).ToArray();
                void Pulse(string stage,string work,int turn,int total,string[] next,int? tokens=null,double seconds=0,double? score=null) =>
                    live?.Invoke(new(stage,i,model,work,turn,total,next,jobs.Count,tokens,seconds,score));
                Pulse("loading","Loading model",0,0,Upcoming(0));
                Report("Connecting to "+model+" …");
                var warmFile = Path.Combine(folder,$"model-{i+1:00}-warmup.json");
                var warm = Stopwatch.StartNew();
                List<CatalogItem> catalog;
                var target=plan.Config.Targets?[i]??new ModelTarget(model,"Local API",plan.Config.Endpoint);
                using var lease=new ModelLease();
                LocalApi? connection=null;
                try
                {
                    lease.Connect(target,credentialEndpoint??plan.Config.Endpoint,key,plan.Config,ct);
                    connection=new LocalApi(lease.Endpoint,lease.Key,plan.Config.TimeoutSeconds);
                    var before = LocalApi.Matches(connection.Catalog(ct),target.Id).ToList();
                    if (before.Count != 1) throw new InvalidOperationException("Model ID is absent or ambiguous in the local catalog.");
                    var echo = connection.Chat(target.Id,[Message("user","Reply READY.")],24,ct);
                    catalog = connection.Catalog(ct);
                    if (!LocalApi.MayIdentify(target.Id,echo.Model,catalog)) throw new InvalidOperationException("Could not verify the responding model against the local catalog.");
                    Data.Save(warmFile,new { requested=target.Id,returned=echo.Model,endpoint=lease.Endpoint,provider=target.Provider,seconds=warm.Elapsed.TotalSeconds,
                        inventory=LocalApi.Matches(catalog,target.Id),appliedFit=lease.AppliedFit,error=(string?)null });
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    string error=Describe(ex);
                    Data.Save(warmFile,new { requested=model,seconds=warm.Elapsed.TotalSeconds,error });
                    connection?.Dispose();Pulse("error",error,0,0,Upcoming(todo.Count));Report(model+" • "+error); continue;
                }
                catch {connection?.Dispose();throw;}
                using var api=connection!;
                int jobNumber=0;
                foreach (var job in todo)
                {
                    ct.ThrowIfCancellationRequested();
                    Report(model+" • "+job.Title);
                    var history = new List<Dictionary<string,string>> {Message("system",Cases.Instruction)};
                    var turns = new List<TurnRecord>(); var answers = new List<JsonObject?>();
                    var elapsed = Stopwatch.StartNew();
                    CaseRecord result;
                    string[] next=Upcoming(++jobNumber);
                    try
                    {
                        foreach (var prompt in job.Turns)
                        {
                            history.Add(Message("user",prompt));
                            Pulse("turn",job.Title,turns.Count+1,job.Turns.Length,next);
                            var timer = Stopwatch.StartNew();
                            var reply = api.Chat(target.Id,history,plan.Config.MaxTokens,ct);
                            if (!LocalApi.MayIdentify(target.Id,reply.Model,catalog)) throw new InvalidDataException("Model identity changed during the case.");
                            var answer = Data.Submission(reply.Content); answers.Add(answer);
                            turns.Add(new(prompt,reply.Content,reply.Model,reply.Finish,answer != null,reply.PromptTokens,reply.OutputTokens,timer.Elapsed.TotalSeconds));
                            history.Add(Message("assistant",reply.Content));
                            Pulse("reply",job.Title,turns.Count,job.Turns.Length,next,reply.OutputTokens,timer.Elapsed.TotalSeconds);
                        }
                        // A server can echo a bare repo for several quants. Check residency again before assigning credit.
                        catalog = api.Catalog(ct);
                        if (!LocalApi.MayIdentify(target.Id,turns[^1].ReturnedModel,catalog)) throw new InvalidDataException("Model residency could not be verified after the case.");
                        var (grade,final) = job.Evaluate(answers.ToArray());
                        if(StudioPack.IsCaseId(job.Id))
                            StudioPack.Export(folder,i,plan.Studio!.Jobs.Single(entry=>entry.Id==job.Id),final,grade);
                        if (job.Id == "fixture")
                        {
                            var projection=Path.Combine(folder,$"model-{i+1:00}-fixture-mm.dxf");
                            if (Cases.CuttingProfile(answers[^1]) is string profile)
                                Data.SaveBytes(projection,Encoding.ASCII.GetBytes(profile));
                            else if (File.Exists(projection)) File.Delete(projection);
                        }
                        result = new(job.Id,job.Title,model,"graded",grade,turns,null,elapsed.Elapsed.TotalSeconds);
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested)
                    {
                        result = new(job.Id,job.Title,model,"error",null,turns,Describe(ex),elapsed.Elapsed.TotalSeconds);
                    }
                    Data.Save(ResultPath(folder,i,job.Id),result);
                    Pulse(result.Status=="graded"?"graded":"error",job.Title,turns.Count,job.Turns.Length,next,null,result.Seconds,result.Grade?.Percent);
                    Report(model+" • "+job.Title+" • "+(result.Grade is Grade g ? $"{g.Percent:0.#}%" : result.Error),StudioPack.IsCaseId(job.Id));
                    if (result.Status == "error") break;
                }
            }
            Report("Queue finished. Research: "+plan.EvidenceState+". Incomplete models can be retried with Resume.",true);
        }
        finally
        {
            if (previousPowerState!=0) SetThreadExecutionState(previousPowerState | Continuous);
            gpu.ReleaseMutex();
        }
    }
}
