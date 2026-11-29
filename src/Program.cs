using System.Text.Json;
using System.Runtime.InteropServices;
using System.Windows;

namespace SteveBenchmark;

internal static class Program
{
    [DllImport("kernel32.dll")]static extern bool AttachConsole(uint process);
    [DllImport("kernel32.dll")]static extern IntPtr GetStdHandle(int handle);
    [STAThread]
    static int Main(string[] args)
    {
        if(args.Length==0 || args is ["--agent-bench"] or ["--direct-bench"])
        {
            var app=new Application();
            var package=AgentWorkbench.FindPackage();
            if(args is not ["--direct-bench"] && package==null)
            {
                MessageBox.Show("Extract the full SteveBench ZIP, including the benchmark folder.","SteveBench");
                return 1;
            }
            return app.Run(package!=null && args is not ["--direct-bench"] ? new AgentWorkbench(package) : new Dashboard());
        }
        try
        {
            // Explorer launches a GUI. A terminal launch without redirected handles inherits its console here.
            var stdout=GetStdHandle(-11);
            if(stdout==IntPtr.Zero || stdout==new IntPtr(-1))AttachConsole(uint.MaxValue);
            if(args[0] is "--agent-run" or "--legacy-agent-run" || args is ["--help"])
            {
                var package=AgentWorkbench.FindPackage()??throw new FileNotFoundException("Agent workbench package missing.");
                if(args[0]=="--legacy-agent-run") package=Path.GetFullPath(Path.Combine(package,"..","examples","career-finetunes","agent"));
                var options=args is ["--help"] ? new List<string>{"--help"} : args.Skip(1).ToList();
                int index=options.IndexOf("--cancel-file");
                bool ownsCancel=index<0;
                string cancel=ownsCancel?Path.Combine(Path.GetTempPath(),$"SteveBench-agent-{Guid.NewGuid():N}.stop"):
                    index+1<options.Count?Path.GetFullPath(options[index+1]):throw new ArgumentException("Supply a path for --cancel-file.");
                if(ownsCancel)options.AddRange(["--cancel-file",cancel]);
                var cmd=AgentWorkbench.Command(package,options);
                cmd.RedirectStandardOutput=cmd.RedirectStandardError=true;
                using var child=System.Diagnostics.Process.Start(cmd)??throw new IOException("Could not start the harness runner.");
                ConsoleCancelEventHandler stop=(_,e)=>{e.Cancel=true;File.WriteAllText(cancel,"");};
                Console.CancelKeyPress+=stop;
                try
                {
                    var stdoutCopy=child.StandardOutput.BaseStream.CopyToAsync(Console.OpenStandardOutput());
                    var stderrCopy=child.StandardError.BaseStream.CopyToAsync(Console.OpenStandardError());
                    Task.WaitAll(stdoutCopy,stderrCopy);
                    child.WaitForExit();return child.ExitCode;
                }
                finally
                {
                    Console.CancelKeyPress-=stop;
                    if(ownsCancel)File.Delete(cancel);
                }
            }
            var key=Environment.GetEnvironmentVariable("STEVE_BENCH_API_KEY")??"";
            using var cts=new CancellationTokenSource();
            Console.CancelKeyPress+=(_,e)=>{e.Cancel=true;cts.Cancel();};
            if(args[0] is "--studio-template" or "--studio-check" or "--studio-grade")return StudioCommands.Run(args);
            if(args[0] is "--catalog" or "--fetch" or "--fit" or "--grab-and-run" or "--install-runtime")
                return HubCommands.Execute(args,cts.Token).GetAwaiter().GetResult();
            if(args is ["--discover"])
            {
                var prefs=Preferences.Load();
                var inventory=ModelInventory.Scan(prefs.Endpoint,key,prefs.Folders,cts.Token);
                Console.WriteLine(JsonSerializer.Serialize(inventory,Data.Pretty));return 0;
            }
            if(args is ["--models",var endpoint])
            {
                using var api=new LocalApi(endpoint,key,20);
                foreach(var m in api.Catalog(cts.Token))Console.WriteLine(m.RequestId);
                return 0;
            }
            QueueConfig? config=null;string folder;
            if(args is ["--run",var file,var dest])
            {
                config=Data.Read<QueueConfig>(file);folder=Path.GetFullPath(dest);
                if(!string.IsNullOrWhiteSpace(config.StudioFile))config=config with{StudioFile=Path.GetFullPath(config.StudioFile,Path.GetDirectoryName(Path.GetFullPath(file))!)};
            }
            else if(args is ["--resume",var dir])folder=Path.GetFullPath(dir);
            else throw new ArgumentException(HubCommands.Help);
            Update? last=null;
            QueueRunner.Run(folder,config,key,u=>{last=u;Console.WriteLine(u.Message);},cts.Token);
            return last?.Rows.All(r=>r.Status=="Complete")==true?0:2;
        }
        catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}
    }
}
