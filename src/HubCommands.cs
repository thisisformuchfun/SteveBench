using System.Globalization;
using System.Text.Json;

namespace SteveBenchmark;

internal static class HubCommands
{
    internal const string Help="""
        SteveBench for Windows
          --agent-bench                                    Open the OpenCode and Pi desktop workbench.
          --agent-run [--help | --list | options]          Run local coding harnesses on files and revisions.
          --direct-bench                                   Open the direct-chat dashboard.
          --catalog [--refresh | --offline]                List compatible trending and starter models.
          --fit OWNER/REPO [options]                       Estimate a quant and memory settings.
          --fetch OWNER/REPO [options]                     Verify or download model weights.
          --grab-and-run OWNER/REPO [options]              Get weights, install the runner if needed, and benchmark.
          --install-runtime [--offline]                    Prepare the local llama.cpp runtime.
          --studio-template NEW_FILE [--orders N] [--seed N]  Export editable work orders and host-side checks.
          --studio-check FILE                              Validate and identify an offline work-order pack.
          --studio-grade FILE JOB SUBMISSION [...]         Grade saved revisions for one Studio job.
        Options: --preset smooth|balanced|big|context   --vram GIB   --context TOKENS
                 --bits 3|4|5|6|8   --batch N   --output-tokens N   --timeout SECONDS
                 --offline (cached files only)   --local-cases (skip online research)
                 --out NEW_RUN_FOLDER
                 --studio-orders 0..8   --studio-pack FILE   --seed N  (benchmark runs)
        Existing queues: --discover | --models BASE_URL | --run CONFIG NEW_FOLDER | --resume RUN_FOLDER
        """;
    internal static async Task<ModelTarget> Prepare(HubCard card,FitChoice selected,MachineMemory rig,bool offline,IProgress<Transfer>? progress,CancellationToken ct)
    {
        if(!selected.Eligible)throw new IOException(selected.Reason);
        await RunnerSetup.Ensure(rig,offline,progress,ct,true).ConfigureAwait(false);
        string file=await ModelHub.Fetch(card,selected.Weight,progress,ct,offline).ConfigureAwait(false);
        return new(Path.GetFileNameWithoutExtension(file),"GGUF",null,file,selected.Run);
    }
    internal static async Task<int> Execute(string[] args,CancellationToken ct)
    {
        string command=args[0];
        if(command=="--help"){Console.WriteLine(Help);return 0;}
        bool needsModel=command is "--fetch" or "--fit" or "--grab-and-run";
        string? id=needsModel && args.Length>1?args[1]:null;
        if(needsModel && (id==null || !ModelHub.RepoId(id)))throw new ArgumentException("Choose a Hugging Face model ID such as bartowski/SmolLM2-135M-Instruct-GGUF.");
        bool refresh=false,offline=false,local=false;string? dest=null;
        var tuning=new BrainSettings();int? requestedOutput=null,seed=null;int timeout=360,orders=1;string? studioFile=null;
        for(int i=needsModel?2:1;i<args.Length;i++)
        {
            string Next()=>++i<args.Length?args[i]:throw new ArgumentException("Missing option value.");
            int Number(int min,int max){if(!int.TryParse(Next(),out int n)||n<min||n>max)throw new ArgumentException($"Expected a value from {min} to {max}.");return n;}
            switch(args[i])
            {
                case "--refresh":refresh=true;break;case "--offline":offline=true;break;case "--local-cases":local=true;break;
                case "--out":dest=Next();break;
                case "--studio-orders" when command=="--grab-and-run":orders=Number(0,8);break;
                case "--studio-pack" when command=="--grab-and-run":studioFile=Path.GetFullPath(Next());break;
                case "--seed" when command=="--grab-and-run":seed=Number(0,int.MaxValue);break;
                case "--preset":tuning=tuning with{Preset=Next()};break;
                case "--vram":
                    if(!double.TryParse(Next(),NumberStyles.Float,CultureInfo.InvariantCulture,out var gib)||!double.IsFinite(gib)||gib is <.25 or >2048)throw new ArgumentException("Invalid memory budget in GiB.");
                    tuning=tuning with{BudgetMiB=(int)(gib*1024)};break;
                case "--context":tuning=tuning with{Context=Number(512,2_097_152)};break;
                case "--batch":tuning=tuning with{Batch=Number(1,2048)};break;
                case "--bits":int b=Number(3,8);if(!BrainSettings.Precisions.Contains(b))throw new ArgumentException("Choose 3, 4, 5, 6 or 8 bits.");tuning=tuning with{Bits=b};break;
                case "--output-tokens":requestedOutput=Number(64,65536);break;case "--timeout":timeout=Number(1,3600);break;
                default:throw new ArgumentException("Unknown option "+args[i]);
            }
        }
        if(offline && refresh)throw new ArgumentException("Catalog refresh requires a connection.");
        var rig=MachineMemory.Detect();_=tuning.Resolve(rig);int output=requestedOutput??tuning.ReplyTokens;
        string last="";var progress=new InlineProgress<Transfer>(t=>{
            string msg=$"{t.Stage} · {(t.Total==0?0:100*t.Done/t.Total)}%";if(msg!=last){Console.Error.WriteLine(msg);last=msg;}
        });
        if(command=="--install-runtime"){Console.WriteLine(await RunnerSetup.Ensure(rig,offline,progress,ct,true));return 0;}
        var catalog=ModelHub.Cached();
        if(refresh || !offline && command=="--catalog" && DateTimeOffset.UtcNow-catalog.Updated>TimeSpan.FromHours(12))
        {
            try{catalog=await ModelHub.Refresh(ct);}
            catch(Exception e)when(!refresh&&!ct.IsCancellationRequested){Console.Error.WriteLine("Using saved catalog. "+e.Message);}
        }
        if(command=="--catalog")
        {
            var models=catalog.Models.Select(c=>{var fit=ModelFit.Select(c,tuning,rig,ModelFit.MinimumContext(0,output),offline);
                return new{c.Id,c.Rank,fit.Weight.Quant,DownloadBytes=fit.Weight.Bytes,fit.Eligible,fit.FullGpu,fit.Run.Context,fit.Run.RequiredMiB,fit.Run.CpuMiB,fit.Reason};});
            Console.WriteLine(JsonSerializer.Serialize(new{catalog.Updated,rig.Device,models},Data.Pretty));return 0;
        }
        var card=offline?ModelHub.SavedCard(id!):null;
        card??=catalog.Models.FirstOrDefault(c=>c.Id.Equals(id,StringComparison.OrdinalIgnoreCase));
        if(card==null)
        {
            if(offline)throw new IOException("This repository is missing from the offline catalog.");
            card=await ModelHub.Describe(id!,0,null,ct);
        }
        var choice=ModelFit.Select(card,tuning,rig,ModelFit.MinimumContext(0,output),offline);
        if(command=="--fit"){Console.WriteLine(JsonSerializer.Serialize(new{Model=card.Id,card.Revision,card.Shape,choice.Weight.Quant,choice.Weight.Bytes,choice.Run,choice.Eligible,choice.Reason},Data.Pretty));return 0;}
        if(!choice.Eligible)throw new IOException(choice.Reason);
        if(command=="--fetch"){Console.WriteLine(await ModelHub.Fetch(card,choice.Weight,progress,ct,offline));return 0;}
        if(studioFile!=null)_=StudioPack.Parse(StudioPack.ReadFile(studioFile));
        var target=await Prepare(card,choice,rig,offline,progress,ct);
        string folder=dest==null?QueueRunner.NewFolder(QueueRunner.DefaultRuns):Path.GetFullPath(dest);
        var config=new QueueConfig("http://127.0.0.1:8888/v1",[target.Id],offline||local?"offline":"connected",MaxTokens:output,
            TimeoutSeconds:timeout,VariantSeed:seed,Targets:[target],StudioOrders:orders,StudioFile:studioFile);
        Update? lastUpdate=null;Console.WriteLine(folder);
        QueueRunner.Run(folder,config,"",u=>{lastUpdate=u;Console.WriteLine(u.Message);},ct);
        return lastUpdate?.Rows.All(r=>r.Status=="Complete")==true?0:2;
    }
}
internal sealed class InlineProgress<T>(Action<T> report):IProgress<T>{public void Report(T value)=>report(value);}
