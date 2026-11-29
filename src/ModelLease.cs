using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SteveBenchmark;

internal sealed record Gguf(string? Requirement,string? Table,string? Adapter)
{
    internal static Gguf? Inspect(string path)
    {
        try
        {
            using var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            using var r=new BinaryReader(f,Encoding.UTF8);
            if(r.ReadUInt32()!=0x46554747 || r.ReadUInt32() is not (2 or 3))return null;
            ulong tensors=r.ReadUInt64(), fields=r.ReadUInt64();
            if(tensors==0||fields>65536)return null;
            string ReadStr()
            {
                ulong n=r.ReadUInt64(); if(n>32768||n>(ulong)(f.Length-f.Position))throw new InvalidDataException();
                return Encoding.UTF8.GetString(r.ReadBytes((int)n));
            }
            void Skip(ulong size)
            {
                if(size>(ulong)(f.Length-f.Position))throw new EndOfStreamException();
                f.Seek((long)size,SeekOrigin.Current);
            }
            int Width(uint kind)=>kind switch {0 or 1 or 7=>1,2 or 3=>2,4 or 5 or 6=>4,10 or 11 or 12=>8,_=>throw new InvalidDataException()};
            string? arch=null;bool ple=false;
            for(ulong i=0;i<fields;i++)
            {
                string k=ReadStr();uint t=r.ReadUInt32();
                if(k.Contains(".ple.",StringComparison.OrdinalIgnoreCase))ple=true;
                if(k.StartsWith("tokenizer.ggml.") && arch!=null)break;
                if(t==8)
                {
                    if(k=="general.architecture")arch=ReadStr();
                    else if(k=="general.type"){if(ReadStr()!="model")return null;}
                    else Skip(r.ReadUInt64());
                }
                else if(t==9)
                {
                    uint elem=r.ReadUInt32();ulong count=r.ReadUInt64();
                    if(elem==8){if(count>500000)throw new InvalidDataException();for(ulong j=0;j<count;j++)Skip(r.ReadUInt64());}
                    else Skip(checked((ulong)Width(elem)*count));
                }
                else Skip((ulong)Width(t));
            }
            if(arch==null||arch.StartsWith("clip",StringComparison.OrdinalIgnoreCase)||arch.Contains("bert",StringComparison.OrdinalIgnoreCase))return null;
            if(!ple)return new(null,null,null);
            string dir=Path.GetDirectoryName(path)!;
            var tables=Directory.EnumerateFiles(dir,"*ngram*").Where(p=>p.EndsWith(".gguf_file",StringComparison.OrdinalIgnoreCase)||p.EndsWith(".gguf",StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            var adapters=Path.Combine(dir,"recovery-adapter");
            var files=Directory.Exists(adapters)?Directory.GetFiles(adapters,"*.gguf"):[];
            return new(tables.Length==0?"Waiting for n-gram table":tables.Length>1?"Select the correct table in Unsloth":null,
                tables.FirstOrDefault(),files.Length==1?files[0]:null);
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or OverflowException or InvalidDataException){return null;}
    }
}

// Only a process started by this queue enters its Windows job. Closing the job also cleans up after a crash.
internal sealed class ModelLease : IDisposable
{
    internal string Endpoint {get;private set;}="";
    internal string Key {get;private set;}="";
    internal RunFit? AppliedFit {get;private set;}
    Process? process;
    SafeFileHandle? job;
    [StructLayout(LayoutKind.Sequential)]
    struct Limits {public long ProcessTime,JobTime;public uint Flags;public nuint Min,Max;public uint Active;public nuint Affinity;public uint Priority,Scheduling;}
    [StructLayout(LayoutKind.Sequential)]
    struct JobInfo {public Limits Basic;public ulong ReadOps,WriteOps,OtherOps,ReadBytes,WriteBytes,OtherBytes;public nuint ProcessMemory,JobMemory,PeakProcess,PeakJob;}
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateJobObject(IntPtr attributes,string? name);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool SetInformationJobObject(SafeFileHandle h,int kind,ref JobInfo info,int size);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool AssignProcessToJobObject(SafeFileHandle h,IntPtr process);
    internal void Connect(ModelTarget t,string credentialEndpoint,string key,QueueConfig c,CancellationToken ct)
    {
        if(t.Endpoint!=null)
        {
            Endpoint=ModelInventory.Canonical(t.Endpoint);
            Key=Endpoint==ModelInventory.Canonical(credentialEndpoint)?key:"";return;
        }
        if(t.File==null || !Path.IsPathFullyQualified(t.File) || !File.Exists(t.File))throw new IOException("Cached model file is unavailable.");
        var l=new TcpListener(IPAddress.Loopback,0);l.Start();int port=((IPEndPoint)l.LocalEndpoint).Port;l.Stop();
        Endpoint=$"http://127.0.0.1:{port}/v1";
        var start=new ProcessStartInfo {UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
            RedirectStandardError=true,RedirectStandardOutput=true};
        start.Environment.Remove("STEVE_BENCH_API_KEY");
        start.Environment.Remove("OLLAMA_API_KEY");
        if(t.Provider=="GGUF")
        {
            var meta=Gguf.Inspect(t.File)??throw new InvalidDataException("This file is not a supported GGUF language model.");
            if(meta.Requirement!=null)throw new InvalidDataException(meta.Requirement);
            start.FileName=(t.Fit?.Repo!=null?RunnerSetup.ForHub():null)??ModelInventory.Llama()??throw new FileNotFoundException("A local llama-server runtime is required.");
            Key=Guid.NewGuid().ToString("N");
            int ctx=(c.HistoryTickets switch {1536=>131072,384=>32768,_=>8192})+Math.Max(0,c.MaxTokens-2048);
            if(t.Fit is RunFit fit)
            {
                var rig=MachineMemory.Detect();
                int layers=fit.GpuLayers;int free=rig.FreeVramMiB;
                if(!rig.Gpu)layers=0;
                else if(free>=0 && fit.RequiredMiB>Math.Max(0,free-256))
                {
                    double fraction=Math.Clamp((free-256.0-(320+fit.Batch))/Math.Max(1,fit.RequiredMiB-(320+fit.Batch)),0,1);
                    layers=(int)Math.Floor(Math.Min(fit.LayerCount,layers)*fraction);
                }
                int moved=(int)Math.Ceiling(fit.RequiredMiB*(1.0-layers/(double)Math.Max(1,fit.GpuLayers)));
                if(fit.CpuMiB+Math.Max(0,moved)>Math.Max(0,rig.FreeRamMiB-256))throw new IOException("Available GPU and system memory changed. Close another model or lower the context slider.");
                AppliedFit=fit with{GpuLayers=layers,RequiredMiB=Math.Max(0,fit.RequiredMiB-moved),CpuMiB=fit.CpuMiB+Math.Max(0,moved)};
                ctx=fit.Context;
                foreach(string arg in new[]{"--n-gpu-layers",layers.ToString(),"--batch-size",fit.Batch.ToString(),"--ubatch-size",Math.Min(512,fit.Batch).ToString()})start.ArgumentList.Add(arg);
            }
            foreach(var a in new[]{"--model",t.File,"--alias",t.Id,"--host","127.0.0.1","--port",port.ToString(),"--ctx-size",ctx.ToString(),"--parallel","1","--api-key",Key})start.ArgumentList.Add(a);
            if(meta.Table!=null){start.ArgumentList.Add("--ple");start.ArgumentList.Add(meta.Table);}
            if(meta.Adapter!=null){start.ArgumentList.Add("--lora");start.ArgumentList.Add(meta.Adapter);}
            start.Environment["HF_HUB_OFFLINE"]="1";
        }
        else if(t.Provider=="Ollama")
        {
            var parent=new FileInfo(t.File).Directory;
            while(parent!=null && parent.Name!="manifests")parent=parent.Parent;
            if(parent?.Parent==null)throw new InvalidDataException("Invalid local Ollama manifest.");
            start.FileName=ModelInventory.Ollama()??throw new FileNotFoundException("Ollama is required.");
            start.ArgumentList.Add("serve");start.Environment["OLLAMA_HOST"]=$"127.0.0.1:{port}";
            start.Environment["OLLAMA_MODELS"]=parent.Parent.FullName;start.Environment["OLLAMA_NO_CLOUD"]="1";
        }
        else throw new InvalidOperationException("Load this model in a local inference server.");
        start.WorkingDirectory=Path.GetDirectoryName(start.FileName)!;
        job=CreateJobObject(IntPtr.Zero,null);var info=new JobInfo{Basic=new Limits{Flags=0x2000}};
        if(job.IsInvalid||!SetInformationJobObject(job,9,ref info,Marshal.SizeOf<JobInfo>()))throw new IOException("Could not create the local runner's process job.");
        process=Process.Start(start)??throw new IOException("Local model runner did not start.");
        if(!AssignProcessToJobObject(job,process.Handle))throw new IOException("Could not attach the local runner to its process job.");
        process.BeginOutputReadLine();process.BeginErrorReadLine();
        var watch=Stopwatch.StartNew();
        using var api=new LocalApi(Endpoint,Key,2);
        while(watch.Elapsed.TotalSeconds<c.TimeoutSeconds)
        {
            ct.ThrowIfCancellationRequested();
            if(process.HasExited)throw new IOException("Local runner exited during model loading (code "+process.ExitCode+").");
            try{if(LocalApi.Matches(api.Catalog(ct),t.Id).Any())return;}
            catch(Exception e)when(e is HttpRequestException or OperationCanceledException or IOException){ct.ThrowIfCancellationRequested();}
            Task.Delay(350,ct).GetAwaiter().GetResult();
        }
        throw new TimeoutException("The local model did not become ready in time.");
    }
    public void Dispose()
    {
        job?.Dispose();
        if(process!=null)
        {
            try{if(!process.HasExited){process.Kill(true);process.WaitForExit(3000);}}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
            process.Dispose();
        }
    }
}
