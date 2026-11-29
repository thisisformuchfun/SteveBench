using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;

namespace SteveBenchmark;

internal sealed record AgentModel(string Key, string Label, bool Ready);
internal sealed record DesignResult(string Job, string Status, string Checks, int Tools, double Seconds);
internal sealed record AgentRunPath(string Path, string Label);

public partial class AgentWorkbench : Window
{
    readonly string package;
    readonly string runs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SteveBench", "rd-runs");
    readonly Dictionary<string,string> titles;
    string? activePath, displayed;
    bool closeAfterRun, stopRequested;

    internal static string? FindPackage()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "benchmark");
            if (File.Exists(Path.Combine(candidate, "run.py"))) return candidate;
        }
        return null;
    }

    internal static ProcessStartInfo Command(string package, IEnumerable<string> args)
    {
        var py = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".unsloth", "studio", "unsloth_studio", "Scripts", "python.exe");
        var info = new ProcessStartInfo(File.Exists(py) ? py : "python") { UseShellExecute=false, CreateNoWindow=true };
        info.ArgumentList.Add("-B");
        info.ArgumentList.Add(Path.Combine(package, "run.py"));
        foreach (var arg in args) info.ArgumentList.Add(arg);
        info.Environment["PYTHONIOENCODING"] = "utf-8";
        return info;
    }

    internal AgentWorkbench(string package)
    {
        this.package = package;
        var suite = JsonNode.Parse(File.ReadAllText(Path.Combine(package,"suite.json")))!;
        titles = suite["cases"]!.AsArray().ToDictionary(c => (string)c!["id"]!, c => (string)c!["title"]!);
        InitializeComponent();
        Loaded += async (_,_) => { LoadRuns(); await LoadModels(); };
        Closing += OnClosing;
    }

    async Task LoadModels()
    {
        if (activePath != null) return;
        RunButton.IsEnabled=false;
        try
        {
            var cmd=Command(package,["--list"]);
            cmd.RedirectStandardOutput=cmd.RedirectStandardError=true;
            using var child=Process.Start(cmd) ?? throw new IOException("Could not start the profile reader.");
            var stdout=child.StandardOutput.ReadToEndAsync();
            var stderr=child.StandardError.ReadToEndAsync();
            await child.WaitForExitAsync();
            if (child.ExitCode!=0) throw new IOException((await stderr).Trim());
            var models=JsonNode.Parse(await stdout)!.AsArray().Select(n => {
                bool ready=(bool)n!["ready"]!;
                return new AgentModel((string)n["key"]!, (string)n["name"]!+(ready?"":" · waiting for files"),ready);
            }).OrderByDescending(m=>m.Ready).ToList();
            var old=(ModelList.SelectedItem as AgentModel)?.Key;
            ModelList.ItemsSource=models;
            ModelList.SelectedItem=models.FirstOrDefault(m=>m.Key==old&&m.Ready)??models.FirstOrDefault(m=>m.Ready);
            SetSource();
        }
        catch(Exception e) { StateText.Text=e.Message; RunButton.IsEnabled=UseEndpoint.IsChecked==true; }
    }
    async void RefreshModels(object sender,RoutedEventArgs e) => await LoadModels();
    void SourceChanged(object sender,RoutedEventArgs e) { if (IsLoaded) SetSource(); }
    void SetSource()
    {
        bool external=UseEndpoint.IsChecked==true;
        ManagedSource.Visibility=external?Visibility.Collapsed:Visibility.Visible;
        ExternalSource.Visibility=external?Visibility.Visible:Visibility.Collapsed;
        RunButton.IsEnabled=external||ModelList.SelectedItem is AgentModel { Ready:true };
        StateText.Text=external?"Set the server to 131,072 context tokens and a 1,536-token thinking limit.":RunButton.IsEnabled?"Ready.":"Select a running endpoint or install a model.";
    }

    async void StartRun(object sender,RoutedEventArgs e)
    {
        if (activePath!=null) return;
        var args=new List<string>();
        if (UseEndpoint.IsChecked==true)
        {
            if (string.IsNullOrWhiteSpace(ServerModel.Text)) { StateText.Text="Enter the model ID from /v1/models."; return; }
            args.AddRange(["--endpoint",ServerAddress.Text.Trim(),"--server-model",ServerModel.Text.Trim()]);
        }
        else if (ModelList.SelectedItem is AgentModel {Ready:true} model) args.AddRange(["--models",model.Key]);
        else return;
        var dest=Path.Combine(runs,DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..8]);
        args.AddRange(["--harness",HarnessPick.SelectedIndex==0?"pi":"opencode","--out",dest,"--cancel-file",Path.Combine(dest,"cancel")]);
        activePath=displayed=dest;
        stopRequested=false;
        RunLog.Clear(); Scores.ItemsSource=null; Headline.Text="";
        SetupPanel.IsEnabled=RunButton.IsEnabled=Saved.IsEnabled=false;
        StopButton.IsEnabled=true; StateText.Text="Opening the model and workspace…";
        try
        {
            var cmd=Command(package,args);
            cmd.RedirectStandardOutput=cmd.RedirectStandardError=true;
            using var child=new Process { StartInfo=cmd };
            void Show(string? line)
            {
                if (string.IsNullOrWhiteSpace(line)) return;
                Dispatcher.BeginInvoke(new Action(()=>{
                    RunLog.AppendText(line+Environment.NewLine); RunLog.ScrollToEnd();
                    StateText.Text=line; if(stopRequested) RequestStop(); ReadScores(dest);
                }));
            }
            child.OutputDataReceived+=(_,e)=>Show(e.Data);child.ErrorDataReceived+=(_,e)=>Show(e.Data);
            if(!child.Start()) throw new IOException("Could not start the benchmark.");
            child.BeginOutputReadLine();child.BeginErrorReadLine();
            await child.WaitForExitAsync();
            ReadScores(dest);
            StateText.Text=child.ExitCode==0?"Complete. Open the run folder for the submitted designs and individual checks.":"Incomplete. The run log records where execution stopped.";
        }
        catch(Exception failure) {StateText.Text=failure.Message;}
        finally
        {
            activePath=null;
            SetupPanel.IsEnabled=RunButton.IsEnabled=Saved.IsEnabled=true;StopButton.IsEnabled=false;
            LoadRuns(dest);
            if(closeAfterRun) Close();
        }
    }

    void RequestStop()
    {
        if(activePath==null)return;
        stopRequested=true;StopButton.IsEnabled=false;StateText.Text="Stopping the harness…";
        if(Directory.Exists(activePath))File.WriteAllText(Path.Combine(activePath,"cancel"),"");
    }
    void StopRun(object sender,RoutedEventArgs e)=>RequestStop();
    void OnClosing(object? sender,CancelEventArgs e) {if(activePath!=null){e.Cancel=true;closeAfterRun=true;RequestStop();}}
    void LoadRuns(string? prefer=null)
    {
        var roots=new[]{runs,Path.Combine(package,"results")};
        var items=roots.Where(Directory.Exists).SelectMany(Directory.EnumerateDirectories).Where(p=>File.Exists(Path.Combine(p,"receipt.json")))
            .OrderByDescending(Directory.GetLastWriteTimeUtc).Select(p=>new AgentRunPath(p,Path.GetFileName(p))).ToList();
        Saved.ItemsSource=items;
        Saved.SelectedItem=items.FirstOrDefault(i=>i.Path==prefer)??items.FirstOrDefault();
    }
    void SelectRun(object sender,SelectionChangedEventArgs e) {if(Saved.SelectedItem is AgentRunPath item) ReadScores(item.Path);}
    void ReadScores(string dir)
    {
        var path=Path.Combine(dir,"receipt.json");
        if(!File.Exists(path)) return;
        try
        {
            var run=JsonNode.Parse(File.ReadAllText(path))!;
            if((string?)run["schema"]!="stevebench-rd-run/1")return;
            var rows=run["cases"]!.AsArray().OfType<JsonObject>().Select(c=>{
                var id=(string)c["id"]!;
                var checks=c["checks"] as JsonObject;
                return new DesignResult(titles.GetValueOrDefault(id,id),(string)c["status"]!,checks==null?"—":$"{checks.Count(k=>(bool)k.Value!)}/{checks.Count}",(int)c["tools"]!,(double)c["seconds"]!);
            }).ToList();
            int count=rows.Count(r=>r.Status=="resolved");
            var name=$"{run["model"]} · {run["harness"]}";
            Headline.Text=(string?)run["status"]=="complete"&&rows.Count==titles.Count
                ?$"{name}   {100.0*count/titles.Count:0.#}% resolved ({count}/{titles.Count})"
                :$"{name}   {rows.Count(r=>r.Status!="infrastructure")}/{titles.Count} designs graded";
            displayed=dir;Scores.ItemsSource=rows;FolderButton.IsEnabled=true;
        }
        catch(Exception e) when(e is IOException or JsonException or InvalidOperationException) {StateText.Text=e.Message;}
    }
    void OpenFolder(object sender,RoutedEventArgs e) {if(displayed!=null&&Directory.Exists(displayed))Process.Start(new ProcessStartInfo(displayed){UseShellExecute=true});}
    void OpenLeaderboard(object sender,RoutedEventArgs e) => Process.Start(new ProcessStartInfo("https://thisisformuchfun.github.io/SteveBench/#leaderboard"){UseShellExecute=true});
}
