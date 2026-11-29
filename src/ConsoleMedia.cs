using System.Media;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;

namespace SteveBenchmark;

internal sealed record Preferences
{
    public string Endpoint {get;init;} = Environment.GetEnvironmentVariable("STEVE_BENCH_ENDPOINT")??"http://127.0.0.1:8888/v1";
    public string Folders {get;init;} = "";
    public string ManualIds {get;init;} = "";
    public string Network {get;init;} = "connected";
    public string Replay {get;init;} = "";
    public string KeyFile {get;init;} = "";
    public string KeyEndpoint {get;init;} = "";
    public int History {get;init;}
    public int StudioOrders {get;init;}=1;
    public string? StudioFile {get;init;}
    [JsonPropertyName("WorkOrderSeed")] public int? Seed {get;init;}
    [JsonPropertyName("Seed"),JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? LegacyHistorySeed {get;init;}
    public int Tokens {get;init;}=2048;
    public int Timeout {get;init;}=360;
    public bool Music {get;init;}=true;
    public BrainSettings Brain {get;init;}=new();
    public string Picker {get;init;}="auto";
    public string[] Excluded {get;init;}=[];
    internal static string StateDir=> File.Exists(Path.Combine(AppContext.BaseDirectory,"preferences.json")) || Directory.Exists(Path.Combine(AppContext.BaseDirectory,"runs"))
        ? AppContext.BaseDirectory : Path.Combine(ModelHub.Root,"state");
    static string FileName=>Path.Combine(StateDir,"preferences.json");
    internal static Preferences Load()
    {
        try
        {
            if(!File.Exists(FileName))return new();
            var prefs=Data.Read<Preferences>(FileName);
            var preferred=Environment.GetEnvironmentVariable("STEVE_BENCH_ENDPOINT");
            // The old app wrote 17 even when the user had never opened Advanced.
            return prefs with { Endpoint=string.IsNullOrWhiteSpace(preferred)?prefs.Endpoint:preferred,
                Seed=prefs.Seed ?? (prefs.LegacyHistorySeed is >=0 and not 17?prefs.LegacyHistorySeed:null),LegacyHistorySeed=null };
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException){return new();}
    }
    internal void Save(){Directory.CreateDirectory(StateDir);Data.Save(FileName,this);}
}

internal sealed class Soundtrack : IDisposable
{
    MemoryStream? pcm;SoundPlayer? player;
    internal bool Playing {get;private set;}
    internal void Set(bool on)
    {
        if(on==Playing)return;
        if(!on){player?.Stop();Playing=false;return;}
        if(player==null)
        {
            using var input=Application.GetResourceStream(new Uri("pack://application:,,,/SteveBenchmark;component/Assets/first-light.wav"))!.Stream;
            pcm=new MemoryStream();input.CopyTo(pcm);pcm.Position=0;
            player=new SoundPlayer(pcm);player.Load();
        }
        player.PlayLooping();Playing=true;
    }
    public void Dispose(){player?.Stop();player?.Dispose();pcm?.Dispose();}
}

internal sealed record RigSample(string Device,string Processor,int? Load,double? UsedGiB,double? TotalGiB);

internal sealed class RigMonitor : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct GpuMemory {public ulong Total,Free,Used;}
    [StructLayout(LayoutKind.Sequential)]
    struct Utilization {public uint Gpu,Memory;}
    [StructLayout(LayoutKind.Sequential)]
    struct SystemMemory {public uint Length,Load;public ulong Total,Available,Page,AvailPage,Virtual,AvailVirtual,Extended;}
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport("nvml.dll")]static extern int nvmlInit_v2();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport("nvml.dll")]static extern int nvmlShutdown();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport("nvml.dll")]static extern int nvmlDeviceGetHandleByIndex_v2(uint index,out IntPtr device);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport("nvml.dll",CharSet=CharSet.Ansi)]static extern int nvmlDeviceGetName(IntPtr d,StringBuilder name,uint length);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport("nvml.dll")]static extern int nvmlDeviceGetMemoryInfo(IntPtr d,out GpuMemory m);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport("nvml.dll")]static extern int nvmlDeviceGetUtilizationRates(IntPtr d,out Utilization u);
    [DllImport("kernel32.dll")]static extern bool GlobalMemoryStatusEx(ref SystemMemory m);
    [DllImport("kernel32.dll")]static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
    string device="System processor";IntPtr gpu;bool nvml,initialized;long lastIdle,lastTotal;
    internal RigSample Read()
    {
        if(!initialized)
        {
            initialized=true;
            try
            {
                nvml=nvmlInit_v2()==0;
                if(nvml && nvmlDeviceGetHandleByIndex_v2(0,out gpu)==0)
                {
                    var name=new StringBuilder(128); device=nvmlDeviceGetName(gpu,name,128)==0?name.ToString():"NVIDIA GPU";
                }
            }
            catch(Exception e)when(e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException){gpu=IntPtr.Zero;}
        }
        const double gib=1073741824.0;
        if(gpu!=IntPtr.Zero)
        {
            int? load=nvmlDeviceGetUtilizationRates(gpu,out var u)==0 && u.Gpu<=100?(int)u.Gpu:null;
            bool got=nvmlDeviceGetMemoryInfo(gpu,out var m)==0;
            return new(device,"GPU",load,got?m.Used/gib:null,got?m.Total/gib:null);
        }
        int? cpu=null;
        if(GetSystemTimes(out long idle,out long kernel,out long user))
        {
            long total=kernel+user;
            if(lastTotal!=0 && total>lastTotal)cpu=Math.Clamp((int)Math.Round(100.0*(1.0-(double)(idle-lastIdle)/(total-lastTotal))),0,100);
            lastIdle=idle;lastTotal=total;
        }
        var ram=new SystemMemory{Length=(uint)Marshal.SizeOf<SystemMemory>()};bool ok=GlobalMemoryStatusEx(ref ram);
        return new(device,"CPU",cpu,ok?(ram.Total-ram.Available)/gib:null,ok?ram.Total/gib:null);
    }
    public void Dispose(){if(nvml)nvmlShutdown();}
}

public sealed class MeterTrace : FrameworkElement
{
    readonly Queue<int?> samples=new();
    internal void Push(int? value){samples.Enqueue(value);while(samples.Count>48)samples.Dequeue();InvalidateVisual();}
    protected override void OnRender(DrawingContext dc)
    {
        double w=ActualWidth,h=ActualHeight;if(w<5||h<5)return;
        var grid=new Pen(new SolidColorBrush(Color.FromRgb(39,55,69)),.65);
        for(int i=0;i<3;i++)dc.DrawLine(grid,new(0,(h-2)*i/2+1),new(w,(h-2)*i/2+1));
        var ink=new SolidColorBrush(Color.FromRgb(110,244,209));var line=new Pen(ink,1.8);
        double dx=w/47.0;Point? previous=null;int slot=48-samples.Count;
        foreach(int? sample in samples)
        {
            if(sample.HasValue)
            {
                var p=new Point(slot*dx,1+(h-2)*(1-sample.Value/100.0));
                if(previous.HasValue)dc.DrawLine(line,previous.Value,p);
                if(slot==47)dc.DrawEllipse(ink,null,p,2.2,2.2);
                previous=p;
            }
            else previous=null;
            slot++;
        }
    }
}
