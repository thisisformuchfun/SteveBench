using System.IO.Compression;
using System.Runtime.InteropServices;

namespace SteveBenchmark;

internal static class RunnerSetup
{
    const string Build="b12818";
    static string Folder(bool gpu)=>Path.Combine(ModelHub.Root,"runtime",Build,gpu?"vulkan":"cpu");
    internal static string? Managed(bool gpu)
    {
        var folder=Folder(gpu);
        if(!Directory.Exists(folder))return null;
        return Directory.EnumerateFiles(folder,"llama-server.exe",SearchOption.AllDirectories).FirstOrDefault();
    }
    internal static string? ForHub()
    {
        string? specified=Environment.GetEnvironmentVariable("LLAMA_SERVER_PATH");
        if(Environment.GetEnvironmentVariable("STEVE_BENCH_RUNNER")!="managed" && specified!=null && Path.IsPathFullyQualified(specified) &&
            Path.GetFileName(specified).Equals("llama-server.exe",StringComparison.OrdinalIgnoreCase) && File.Exists(specified))return specified;
        return Managed(true)??Managed(false);
    }
    internal static async Task<string> Ensure(MachineMemory rig,bool offline,IProgress<Transfer>? progress,CancellationToken ct,bool hub=false)
    {
        string? existing=hub?ForHub():ModelInventory.Llama();if(existing!=null)return existing;
        if(hub&&offline&&ModelInventory.Llama() is string local)return local;
        if(offline)throw new IOException("Connect once to install the local inference runtime.");
        if(RuntimeInformation.OSArchitecture!=Architecture.X64)throw new PlatformNotSupportedException("Install a native llama-server and add it to PATH on this Windows architecture.");
        string variant=rig.Gpu?"vulkan":"cpu",folder=Folder(rig.Gpu),parent=Path.GetDirectoryName(folder)!;
        Directory.CreateDirectory(parent);
        using var guard=new FileStream(Path.Combine(parent,variant+".install-lock"),FileMode.OpenOrCreate,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose);
        if(Managed(rig.Gpu) is string ready)return ready;
        string name=$"llama-{Build}-bin-win-{variant}-x64.zip";
        long size=rig.Gpu?39346797:25368893;
        string hash=rig.Gpu?"b4ae261e98b2d74a2fa2167175d5f5441a3219fb2592228d207223cb5e961982":"cc1e850be7b46be0e1e425c7c6df7eb2608970748862fd120611a1cd263e9d94";
        string archive=Path.Combine(parent,name);
        await ModelHub.VerifiedFile("https://github.com/ggml-org/llama.cpp/releases/download/"+Build+"/"+name,archive,size,hash,
            n=>progress?.Report(new("Local inference runtime",n,size)),ct).ConfigureAwait(false);
        string temp=Path.GetFullPath(Path.Combine(parent,"unpack-"+Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(temp);
        try
        {
            using var zip=ZipFile.OpenRead(archive);
            if(zip.Entries.Count>2048 || zip.Entries.Sum(e=>e.Length)>1_500_000_000)throw new InvalidDataException("Unexpected runtime archive.");
            foreach(var e in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                string to=Path.GetFullPath(Path.Combine(temp,e.FullName));
                if(!to.StartsWith(temp+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase) ||
                    (e.ExternalAttributes>>16 & 0xf000)==0xa000)throw new InvalidDataException("Unexpected runtime archive path.");
                if(e.Name.Length==0)continue;
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);e.ExtractToFile(to);
            }
            if(!Directory.EnumerateFiles(temp,"llama-server.exe",SearchOption.AllDirectories).Any())throw new InvalidDataException("The runtime archive is missing llama-server.");
            Directory.Move(temp,folder);
        }finally{if(Directory.Exists(temp) && Path.GetDirectoryName(temp)==Path.GetFullPath(parent))Directory.Delete(temp,true);}
        return Managed(rig.Gpu)??throw new IOException("Local runner installation failed.");
    }
}
