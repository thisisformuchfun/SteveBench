using System.Runtime.InteropServices;
using System.Text;

namespace SteveBenchmark;

internal sealed record MachineMemory(string Device, int VramMiB, int FreeVramMiB, int RamMiB, int FreeRamMiB)
{
    internal bool Gpu => VramMiB >= 768;
    internal int Capacity => Gpu ? VramMiB : RamMiB;
    [StructLayout(LayoutKind.Sequential)]
    struct Memory { public uint Length,Load; public ulong Total,Available,Page,FreePage,Virtual,FreeVirtual,Extended; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Memory m);
    [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid iid,out IntPtr factory);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Adapter { [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Name; public uint Vendor,Device,Sub,Revision; public nuint Dedicated,System,Shared; public long Luid; public uint Flags; }
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Enumerate(IntPtr factory,uint index,out IntPtr adapter);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Description(IntPtr adapter,out Adapter desc);
    static T Method<T>(IntPtr instance,int slot) where T:Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance),slot*IntPtr.Size));
    internal static MachineMemory Detect()
    {
        var m=new Memory{Length=(uint)Marshal.SizeOf<Memory>()};
        GlobalMemoryStatusEx(ref m);
        int ram=(int)(m.Total>>20),free=(int)(m.Available>>20);
        using var monitor=new RigMonitor();
        var sample=monitor.Read();
        if(sample.Processor=="GPU" && sample.TotalGiB is double total && sample.UsedGiB is double used)
            return new(sample.Device,(int)Math.Round(total*1024),(int)Math.Max(0,(total-used)*1024),ram,free);
        var result=new MachineMemory("System RAM",0,0,ram,free);
        var iid=new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        if(CreateDXGIFactory1(ref iid,out var factory)<0)return result;
        try
        {
            var enumerate=Method<Enumerate>(factory,12);
            for(uint i=0;i<32 && enumerate(factory,i,out var adapter)==0;i++)
            {
                try
                {
                    if(Method<Description>(adapter,10)(adapter,out var d)!=0 || (d.Flags&2)!=0)continue;
                    int size=(int)(d.Dedicated>>20);
                    if(size>=768 && size>result.VramMiB)result=result with { Device=d.Name,VramMiB=size,FreeVramMiB=-1 };
                }finally{Marshal.Release(adapter);}
            }
        }finally{Marshal.Release(factory);}
        return result;
    }
}

internal sealed record ModelShape(int Layers,int Context,int KvBytesPerToken,bool FromHeader=false)
{
    // F16 keys and values, one sequence. More unusual/hybrid architectures get a conservative planning estimate.
    internal static ModelShape Approx(long parameters,int context) =>
        new(parameters<2_000_000_000?24:parameters<15_000_000_000?36:64,
            context>0?Math.Min(context,2_097_152):8192,
            parameters<2_000_000_000?65536:parameters<15_000_000_000?163840:327680);

    internal static ModelShape Read(Stream stream,ModelShape fallback)
    {
        try
        {
            using var r=new BinaryReader(stream,Encoding.UTF8,leaveOpen:true);
            if(r.ReadUInt32()!=0x46554747 || r.ReadUInt32() is not (2 or 3))return fallback;
            r.ReadUInt64();ulong count=r.ReadUInt64();
            string Text(){ulong n=r.ReadUInt64();if(n>65536)throw new InvalidDataException();var b=r.ReadBytes((int)n);if(b.Length!=(int)n)throw new EndOfStreamException();return Encoding.UTF8.GetString(b);}
            void Skip(ulong n){if(n>long.MaxValue || (long)n>stream.Length-stream.Position)throw new EndOfStreamException();stream.Position+=(long)n;}
            int Width(uint t)=>t switch{0 or 1 or 7=>1,2 or 3=>2,4 or 5 or 6=>4,10 or 11 or 12=>8,_=>throw new InvalidDataException()};
            string arch="";var fields=new Dictionary<string,int>();
            for(ulong i=0;i<Math.Min(count,4096ul);i++)
            {
                string key=Text();uint kind=r.ReadUInt32();
                if(key.StartsWith("tokenizer.",StringComparison.Ordinal))break;
                if(kind==8){if(key=="general.architecture")arch=Text();else Skip(r.ReadUInt64());}
                else if(kind==9)
                {
                    uint type=r.ReadUInt32();ulong length=r.ReadUInt64();
                    if(type==8){if(length>32768)break;for(ulong j=0;j<length;j++)Skip(r.ReadUInt64());}
                    else Skip(checked(length*(ulong)Width(type)));
                }
                else if(kind is 4 or 5)fields[key]=r.ReadInt32();
                else Skip((ulong)Width(kind));
            }
            int F(string k,int def=0)=>fields.GetValueOrDefault(arch+"."+k,def);
            int layers=F("block_count"),heads=F("attention.head_count"),width=F("embedding_length");
            int ctx=F("context_length",fallback.Context);
            if(layers is <1 or >1024 || heads<=0 || width<=0)return fallback with {Context=ctx>0?ctx:fallback.Context};
            int kv=F("attention.head_count_kv",heads);
            long bytes=(long)layers*kv*(F("attention.key_length",width/heads)+F("attention.value_length",width/heads))*2;
            if(bytes is <=0 or >16_777_216)return fallback;
            return new(layers,Math.Clamp(ctx,512,2_097_152),(int)bytes,true);
        }catch(Exception e)when(e is IOException or InvalidDataException or OverflowException or ArgumentException){return fallback;}
    }
}

internal sealed record BrainSettings(string Preset="balanced",int BudgetMiB=0,int Context=0,int Bits=0,int Batch=0)
{
    internal static readonly string[] Ids=["smooth","balanced","big","context"];
    internal static readonly string[] Names=["Smoothbrain","Balanced Brain","Big Brain","Context Goblin"];
    internal static readonly int[] Contexts=[2048,4096,8192,16384,32768,65536,131072,262144];
    internal static readonly int[] Precisions=[3,4,5,6,8];
    internal static readonly int[] Batches=[32,64,128,256,512,1024];
    internal int ReplyTokens=>Preset switch{"smooth"=>1024,"big"=>4096,_=>2048};
    internal BrainSettings Resolve(MachineMemory machine)
    {
        int i=Array.IndexOf(Ids,Preset);if(i<0)throw new ArgumentException("Choose smooth, balanced, big or context.");
        int available=Math.Max(256,machine.Capacity);
        int budget=BudgetMiB>0?BudgetMiB:(int)(available*(i switch{0=>.60,1=>.80,_=>.90})/256)*256;
        return this with { BudgetMiB=Math.Clamp(budget,256,available),
            Context=Context>0?Context:i switch{0=>4096,1=>8192,2=>16384,_=>262144},
            Bits=Bits>0?Bits:i switch{0=>4,1=>5,2=>8,_=>4},Batch=Batch>0?Batch:i switch{0=>64,1=>256,2=>512,_=>128} };
    }
}

internal sealed record RunFit(string Preset,int Context,int Batch,int GpuLayers,int BudgetMiB,string Quant,int LayerCount,
    int RequiredMiB,int CpuMiB,string? Repo=null,string? Revision=null);
internal sealed record FitChoice(WeightSet Weight,RunFit Run,bool Eligible,bool FullGpu,string? Reason);
internal static class ModelFit
{
    internal const long MiB=1048576;
    internal static int MinimumContext(int history,int output)=> (history switch {1536=>126976,384=>30720,96=>6144,_=>1024})+output;
    internal static string Size(long bytes)=> bytes>=MiB*1024?$"{bytes/(MiB*1024.0):0.##} GiB":$"{bytes/(double)MiB:0.#} MiB";
    internal static RunFit ForFile(string path,BrainSettings tuning,MachineMemory rig,int minimum)
    {
        if(ModelHub.Origin(path) is HubCard source)
        {
            var known=Select(source,tuning,rig,minimum);
            if(!known.Eligible)throw new IOException(known.Reason);
            return known.Run;
        }
        long size=new FileInfo(path).Length;
        var shard=System.Text.RegularExpressions.Regex.Match(path,@"-00001-of-(\d{5})\.gguf$",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if(shard.Success)
            for(int i=2;i<=int.Parse(shard.Groups[1].Value);i++)size+=new FileInfo(path[..shard.Index]+$"-{i:00000}-of-{shard.Groups[1].Value}.gguf").Length;
        using var file=File.OpenRead(path);
        var shape=ModelShape.Read(file,ModelShape.Approx(size*2,0));
        var p=tuning.Resolve(rig);var weight=new WeightSet("On disk",p.Bits,0,[new(Path.GetFileName(path),size,"")]);
        var choice=Select(new("", "",0,size*2,shape,[weight]),tuning,rig,minimum);
        if(!choice.Eligible)throw new IOException(choice.Reason);
        return choice.Run with{Repo=null,Revision=null};
    }
    internal static FitChoice Select(HubCard card,BrainSettings tuning,MachineMemory machine,int minimum=2048,bool offline=false)
    {
        var p=tuning.Resolve(machine);var shape=card.Shape;
        int context=Math.Min(Math.Max(p.Context,minimum),shape.Context);
        var installed=offline?card.Weights.Where(w=>ModelHub.Installed(card,w)).ToArray():[];
        var ordered=(installed.Length>0?installed:card.Weights).OrderBy(w=>Math.Abs(w.Bits-p.Bits)).ThenByDescending(w=>w.Bits).ThenBy(w=>w.Preference).ToArray();
        FitChoice? first=null;
        foreach(int ctx in ContextOptions())
        {
            foreach(var w in ordered)
            {
                var item=Calculate(w,shape,p,machine,ctx,card.Id,card.Revision,minimum);
                if(item.Eligible && (item.FullGpu||!machine.Gpu))return item;
                if(first==null || !first.Eligible && item.Eligible)first=item;
            }
        }
        return first??throw new InvalidDataException("No supported GGUF weights in this model.");
        IEnumerable<int> ContextOptions()
        {
            yield return context;
            if(p.Preset=="context" && tuning.Context==0)
                foreach(int step in BrainSettings.Contexts.Reverse().Where(x=>x<context && x>=minimum))yield return step;
        }
    }
    internal static FitChoice Calculate(WeightSet weight,ModelShape shape,BrainSettings p,MachineMemory m,int ctx,string? repo,string? rev,int minimum)
    {
        int weights=(int)Math.Ceiling(weight.Bytes/(double)MiB);
        int kv=(int)Math.Ceiling((long)shape.KvBytesPerToken*ctx/(double)MiB);
        int buffers=320+p.Batch; // compute graph and workspace allowance for one sequence
        int need=checked(weights+kv+buffers);
        int layers=m.Gpu?Math.Clamp((int)Math.Floor((p.BudgetMiB-buffers)/(double)Math.Max(1,weights+kv)*shape.Layers),0,shape.Layers):0;
        double share=layers/(double)shape.Layers;
        int cpu=(int)Math.Ceiling((weights+kv)*(1-share))+256+(layers==0?buffers:0);
        int gpu=layers==0?0:(int)Math.Ceiling((weights+kv)*share)+buffers;
        string? reason=ctx<minimum?"This model’s native context is too short for this run.":
            (!m.Gpu && need+256>p.BudgetMiB) || cpu>Math.Max(0,m.FreeRamMiB-512)?"This model needs more available system RAM.":null;
        return new(weight,new(p.Preset,ctx,p.Batch,layers==shape.Layers?shape.Layers+1:layers,p.BudgetMiB,weight.Quant,shape.Layers,gpu,cpu,repo,rev),
            reason==null,m.Gpu && layers==shape.Layers,reason);
    }
}
