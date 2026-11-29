using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;

namespace SteveBenchmark;

internal sealed record AgentModel(string Key,string Label,bool Ready);
internal sealed record AgentResult(string Model,string Job,string Harness,string WholeJob,string Accepted,int Tools,string Peak,string Status);
internal sealed record AgentRunPath(string Path,string Label);

public partial class AgentWorkbench : Window
{
    readonly string package;
    readonly string runs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SteveBench","agent-runs");
    string? activePath, displayed, privatePack;
    bool closeAfterRun, stopRequested;
    static readonly int[] contexts = [32768,65536,131072,262144,1000000];

    internal static string? FindPackage()
    {
        for(var dir=new DirectoryInfo(AppContext.BaseDirectory); dir!=null; dir=dir.Parent)
        {
            string file=Path.Combine(dir.FullName,"examples","career-finetunes","agent","run.py");
            if(File.Exists(file)) return Path.GetDirectoryName(file);
        }
        return null;
    }
    internal static ProcessStartInfo Command(string package,IEnumerable<string> args)
    {
        var py=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".unsloth","studio","unsloth_studio","Scripts","python.exe");
        var info=new ProcessStartInfo(File.Exists(py)?py:"python"){UseShellExecute=false,CreateNoWindow=true};
        info.ArgumentList.Add("-B"); info.ArgumentList.Add(Path.Combine(package,"run.py"));
        foreach(string arg in args) info.ArgumentList.Add(arg);
        info.Environment["PYTHONIOENCODING"]="utf-8";
        return info;
    }
    internal AgentWorkbench(string package)
    {
        this.package=package;
        InitializeComponent();
        Loaded+=async (_,_)=>{LoadRuns();await LoadModels();};
        Closing+=OnClosing;
    }
    async Task LoadModels()
    {
        if(activePath!=null)return;
        RunButton.IsEnabled=false;
        try
        {
            var cmd=Command(package,["--list"]);cmd.RedirectStandardOutput=cmd.RedirectStandardError=true;
            using var proc=Process.Start(cmd)??throw new IOException("Could not start the local profile reader.");
            var stdout=proc.StandardOutput.ReadToEndAsync();var stderr=proc.StandardError.ReadToEndAsync();
            await proc.WaitForExitAsync();
            if(proc.ExitCode!=0) throw new IOException((await stderr).Trim());
            var models=JsonNode.Parse(await stdout)!.AsArray().Select(n=>{
                bool ready=n!["ready"]!.GetValue<bool>();
                return new AgentModel((string)n["key"]!, (string)n["name"]!+(ready?"":" · waiting for files"),ready);
            }).OrderByDescending(m=>m.Ready).ToList();
            var old=ModelList.SelectedItems.Cast<AgentModel>().Select(m=>m.Key).ToHashSet();
            ModelList.ItemsSource=models;
            foreach(var m in models.Where(m=>m.Ready&&old.Contains(m.Key)))ModelList.SelectedItems.Add(m);
            if(ModelList.SelectedItems.Count==0)ModelList.SelectedItem=models.FirstOrDefault(m=>m.Ready&&m.Key=="qfn")??models.FirstOrDefault(m=>m.Ready);
            RunButton.IsEnabled=UseEndpoint.IsChecked==true||models.Any(m=>m.Ready);
            StateText.Text=RunButton.IsEnabled?"Ready. Each update allows 16 model requests and 4,096 output tokens per request.":"Waiting for a complete local model.";
        }
        catch(Exception e){StateText.Text=e.Message;}
    }
    async void RefreshModels(object sender,RoutedEventArgs e)=>await LoadModels();
    void SourceChanged(object sender,RoutedEventArgs e)
    {
        if(!IsLoaded)return;
        bool external=UseEndpoint.IsChecked==true;
        ManagedSource.Visibility=external?Visibility.Collapsed:Visibility.Visible;
        ExternalSource.Visibility=external?Visibility.Visible:Visibility.Collapsed;
        Thinking.IsEnabled=!external;
        if(external)Thinking.SelectedIndex=0;
        RunButton.IsEnabled=external||ModelList.Items.Cast<AgentModel>().Any(m=>m.Ready);
        StateText.Text=external?"The running server controls its context and reasoning settings.":"Ready to use the local Unsloth profiles.";
    }
    void SuiteChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!IsLoaded)return;
        if(SuitePick.SelectedIndex==2)
        {
            var picker=new Microsoft.Win32.OpenFileDialog{Title="Choose a Studio work order pack",Filter="Studio JSON (*.json)|*.json"};
            if(picker.ShowDialog(this)!=true){SuitePick.SelectedIndex=0;return;}
            privatePack=picker.FileName;StateText.Text=Path.GetFileName(privatePack);
        }
        bool kit=SuitePick.SelectedIndex==0;
        Records.IsEnabled=Briefing.IsEnabled=kit;
        if(!kit)Briefing.SelectedIndex=1;
    }
    async void StartRun(object sender,RoutedEventArgs e)
    {
        if(activePath!=null)return;
        var models=ModelList.SelectedItems.Cast<AgentModel>().Where(m=>m.Ready).Select(m=>m.Key).ToArray();
        var harnesses=new List<string>();
        if(OpenCodeBox.IsChecked==true)harnesses.Add("opencode");
        if(PiBox.IsChecked==true)harnesses.Add("pi");
        bool external=UseEndpoint.IsChecked==true;
        if((!external&&models.Length==0)||harnesses.Count==0){StateText.Text="Choose a local model and a coding harness.";return;}
        if(external&&(string.IsNullOrWhiteSpace(ServerAddress.Text)||string.IsNullOrWhiteSpace(ServerModel.Text))){StateText.Text="Enter a loopback API address and its model ID.";return;}
        int count=1536;
        if(SuitePick.SelectedIndex==0&&(!int.TryParse(Records.Text,out count)||count is <32 or >35000)){StateText.Text="Choose 32 to 35,000 project records.";return;}
        int context=contexts[ContextPick.SelectedIndex];
        if(!external&&context==1000000&&models.Any(m=>m!="qfn")){StateText.Text="The one-million-token profile requires Flash Next.";return;}
        string dest=Path.Combine(runs,DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..8]);
        var args=new List<string>();
        if(external)args.AddRange(["--endpoint",ServerAddress.Text.Trim(),"--server-model",ServerModel.Text.Trim()]);
        else {args.Add("--models");args.AddRange(models);}
        args.Add("--harness");args.AddRange(harnesses);
        args.AddRange(["--context",context.ToString(),"--records",count.ToString(),"--briefing",Briefing.SelectedIndex==0?"archive":"files",
            "--thinking",new[]{"model","on","off"}[Thinking.SelectedIndex],"--out",dest,"--cancel-file",Path.Combine(dest,"cancel")]);
        if(SuitePick.SelectedIndex>0)args.AddRange(["--pack",SuitePick.SelectedIndex==1?Path.GetFullPath(Path.Combine(package,"..","work-orders.json")):privatePack!]);
        activePath=displayed=dest;stopRequested=false;RunLog.Clear();Scores.ItemsSource=null;
        SetupPanel.IsEnabled=SuitePick.IsEnabled=RunButton.IsEnabled=Saved.IsEnabled=false;StopButton.IsEnabled=true;
        StateText.Text="Verifying the local model and project environment…";
        try
        {
            var cmd=Command(package,args);cmd.RedirectStandardOutput=cmd.RedirectStandardError=true;
            using var proc=new Process{StartInfo=cmd};
            void Show(string? line)
            {
                if(string.IsNullOrWhiteSpace(line))return;
                Dispatcher.BeginInvoke(new Action(()=>{
                    RunLog.AppendText(line+Environment.NewLine);RunLog.ScrollToEnd();StateText.Text=line;
                    if(stopRequested)RequestStop();
                    ReadScores(dest);
                }));
            }
            proc.OutputDataReceived+=(_,e)=>Show(e.Data);proc.ErrorDataReceived+=(_,e)=>Show(e.Data);
            if(!proc.Start())throw new IOException("Could not start the harness runner.");
            proc.BeginOutputReadLine();proc.BeginErrorReadLine();await proc.WaitForExitAsync();
            ReadScores(dest);
            StateText.Text=proc.ExitCode==0?"Completed. The run folder contains transcripts, workspaces and grading evidence.":"Run ended. Review the run log and saved status.";
        }
        catch(Exception failure){StateText.Text=failure.Message;}
        finally
        {
            activePath=null;SetupPanel.IsEnabled=SuitePick.IsEnabled=RunButton.IsEnabled=Saved.IsEnabled=true;StopButton.IsEnabled=false;
            LoadRuns(dest);
            if(closeAfterRun)Close();
        }
    }
    void RequestStop()
    {
        if(activePath==null)return;
        stopRequested=true;StopButton.IsEnabled=false;StateText.Text="Stopping the active harness…";
        if(Directory.Exists(activePath))File.WriteAllText(Path.Combine(activePath,"cancel"),"");
    }
    void OnClosing(object? sender,CancelEventArgs e){if(activePath!=null){e.Cancel=true;closeAfterRun=true;RequestStop();}}
    void StopRun(object sender,RoutedEventArgs e)=>RequestStop();
    void OpenDirect(object sender,RoutedEventArgs e)=>new Dashboard{Owner=this}.Show();
    void LoadRuns(string? prefer=null)
    {
        var roots=new[]{runs,Path.GetFullPath(Path.Combine(package,"..","results"))};
        var items=roots.Where(Directory.Exists).SelectMany(Directory.EnumerateDirectories)
            .Where(p=>File.Exists(Path.Combine(p,"run.json"))).OrderByDescending(Directory.GetLastWriteTimeUtc)
            .Select(p=>new AgentRunPath(p,Path.GetFileName(p))).ToList();
        Saved.ItemsSource=items;Saved.SelectedItem=items.FirstOrDefault(i=>i.Path==prefer)??items.FirstOrDefault();
    }
    void SelectRun(object sender,SelectionChangedEventArgs e){if(Saved.SelectedItem is AgentRunPath r)ReadScores(r.Path);}
    void ReadScores(string dir)
    {
        string file=Path.Combine(dir,"run.json");
        if(!File.Exists(file))return;
        try
        {
            var root=JsonNode.Parse(File.ReadAllText(file));
            if(root?["schema"]?.GetValue<string>()!="stevebench-agent/1")return;
            var rows=new List<AgentResult>();
            foreach(var c in root["cells"]!.AsArray().OfType<JsonObject>())
            {
                var stages=c["stages"]!.AsArray().OfType<JsonObject>().ToArray();
                var graded=stages.Select(s=>s["grade"]).OfType<JsonObject>().ToArray();
                int total=c["job_updates"]?.GetValue<int>()??(root["work_order"]?.GetValue<string>()=="kit-release/1"?4:0);
                int accepted=graded.Count(g=>g["accepted"]!.GetValue<bool>());
                string whole=total>0&&graded.Length==total?(accepted==total?"Passed":"Failed"):"Incomplete";
                var inputs=stages.SelectMany(s=>s["requests"]!.AsArray()).Select(r=>r?["input_tokens"]?.GetValue<int>()??0);
                int peak=inputs.DefaultIfEmpty(0).Max();
                rows.Add(new((string)c["model"]!,c["job"]?.GetValue<string>()??"kit-release",(string)c["harness"]!,
                    whole,$"{accepted}/{graded.Length}",stages.Sum(s=>s["tools"]!.AsArray().Count),
                    peak>0?peak.ToString("N0"):"—",(string)c["status"]!));
            }
            displayed=dir;Scores.ItemsSource=rows;FolderButton.IsEnabled=true;
        }
        catch(Exception e)when(e is IOException or JsonException or InvalidOperationException){StateText.Text=e.Message;}
    }
    void OpenFolder(object sender,RoutedEventArgs e)
    {
        if(displayed!=null&&Directory.Exists(displayed))Process.Start(new ProcessStartInfo(displayed){UseShellExecute=true});
    }
}
