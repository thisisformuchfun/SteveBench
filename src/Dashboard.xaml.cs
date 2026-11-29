using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace SteveBenchmark;

internal sealed record ConsoleRow(string Stamp,string Text,string Value="",string Color="#83F5D8",string? Hint=null);
internal sealed record ResultView(int Index,string Model,string Studio,string Core,string Solved,string Cases,string Research,string History,int Flags,string Time,string Tokens,string Status);
internal sealed record SavedRun(string Folder,string Label);

public partial class Dashboard : Window
{
    readonly CancellationTokenSource lifetime=new();
    readonly Soundtrack soundtrack=new();
    readonly RigMonitor monitor=new();
    readonly Stopwatch elapsed=new();
    readonly DispatcherTimer tick=new(){Interval=TimeSpan.FromMilliseconds(350)};
    readonly List<ConsoleRow> log=[];
    readonly HashSet<string> excluded=new(StringComparer.OrdinalIgnoreCase);
    Inventory inventory=new([],[],[]);
    Preferences prefs=Preferences.Load();
    CancellationTokenSource? active;
    bool initialized,scanning,scanAgain,armed,closing,finished,readingGpu,haveInventory,buildingChoices;
    DateTime nextScan,nextGpu;
    List<SummaryRow> rows=[];
    string? folder,packet;
    string keyFile="",keyEndpoint="",passwordEndpoint="";
    int casesPerModel=Cases.Core.Length;
    string[] queueLabels=[];
    double progressFraction;
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr window,int attr,ref int value,int size);

    public Dashboard()
    {
        InitializeComponent();
        AgentLink.Visibility=AgentWorkbench.FindPackage()==null?Visibility.Collapsed:Visibility.Visible;
        var work=SystemParameters.WorkArea;Width=Math.Min(Width,work.Width-16);Height=Math.Min(Height,work.Height-18);
        SourceInitialized+=(_,_)=>{int dark=1;DwmSetWindowAttribute(new WindowInteropHelper(this).Handle,20,ref dark,4);};
        EndpointBox.Text=prefs.Endpoint;KeyBox.Password=Environment.GetEnvironmentVariable("STEVE_BENCH_API_KEY")??"";
        passwordEndpoint=prefs.Endpoint;keyFile=prefs.KeyFile;keyEndpoint=prefs.KeyEndpoint;
        KeyBox.PasswordChanged+=(_,_)=>{try{passwordEndpoint=ModelInventory.Canonical(EndpointBox.Text);}catch(ArgumentException){passwordEndpoint="";}};
        KeyBox.KeyDown+=async (_,e)=>{if(e.Key!=System.Windows.Input.Key.Enter)return;e.Handled=true;
            try{SaveChoices();await Scan(true);}catch(Exception ex){ConfigError(ex);}};
        FoldersBox.Text=prefs.Folders;ManualBox.Text=prefs.ManualIds;packet=prefs.Replay;
        NetworkBox.SelectedIndex=Math.Max(0,Array.IndexOf(new[]{"connected","offline","replay"},prefs.Network));
        InitPicker();SeedBox.Text=prefs.Seed.ToString();
        MusicSwitch.IsChecked=prefs.Music;excluded.UnionWith(prefs.Excluded??[]);
        NetworkBox.SelectionChanged+=(_,_)=>{PacketButton.Visibility=NetworkBox.SelectedIndex==2?Visibility.Visible:Visibility.Collapsed;OptionsLabel();ConnectionChanged();};
        PacketButton.Visibility=NetworkBox.SelectedIndex==2?Visibility.Visible:Visibility.Collapsed;
        Hero.SizeChanged+=(_,_)=>{HeroCopy.Width=Math.Max(310,Hero.ActualWidth*.49);Headline.FontSize=Math.Clamp(Hero.ActualWidth/18.3,36,55);
            ProgressFill.Width=Hero.ActualWidth*progressFraction;};
        Loaded+=async (_,_)=>{
            initialized=true;PlayMusic();OptionsLabel();tick.Start();RefreshSaved(true);_=StartPicker();await Scan();
        };
        tick.Tick+=async (_,_)=>{
            if(closing)return;
            if(active!=null)ElapsedValue.Text=Duration(elapsed.Elapsed);
            var now=DateTime.UtcNow;
            if(now>=nextGpu && !readingGpu){nextGpu=now.AddSeconds(2);_=SampleHardware();}
            if(active==null && acquiring==null && !scanning && now>=nextScan)await Scan();
            if(rig!=null && Online && !closing && feedRequest==null && DateTimeOffset.UtcNow>=nextFeed)_=RefreshFeed(false);
        };
        Closed+=(_,_)=>{
            closing=true;armed=false;tick.Stop();active?.Cancel();lifetime.Cancel();soundtrack.Dispose();
            if(!readingGpu)monitor.Dispose();
            try{SaveChoices();}catch(Exception){/* The user can close with an unfinished numeric edit. */}
        };
    }

    static string Duration(TimeSpan t)=>t.TotalHours>=1?$"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}":$"{(int)t.TotalMinutes:00}:{t.Seconds:00}";
    static string Percent(double? x)=>x.HasValue?$"{x:0.#}%":"—";
    async Task SampleHardware()
    {
        readingGpu=true;
        try
        {
            var sample=await Task.Run(monitor.Read);
            if(closing)return;
            DeviceText.Text=sample.Device.ToUpperInvariant();LoadLabel.Text=sample.Processor+" LOAD";
            MemoryLabel.Text=sample.Processor=="GPU"?"VRAM IN USE":"RAM IN USE";
            LoadValue.Text=sample.Load.HasValue?sample.Load+"%":"—";Trace.Push(sample.Load);
            MemoryValue.Text=sample.UsedGiB?.ToString("0.0")??"—";MemoryUnit.Text=sample.TotalGiB.HasValue?$" / {sample.TotalGiB:0.#} GiB":"";
            TelemetryNote.Text="LIVE  /  "+DateTime.Now.ToString("HH:mm:ss");
        }
        catch(Exception e)when(e is DllNotFoundException or EntryPointNotFoundException or ExternalException){TelemetryNote.Text="Hardware counters unavailable";}
        finally{readingGpu=false;if(closing)monitor.Dispose();}
    }
    void OptionsLabel()
    {
        if(OptionsSummary!=null)OptionsSummary.Text=(NetworkBox.SelectedIndex switch{1=>"Offline",2=>"Replay",_=>"Connected"})+
            "   /   "+(MusicSwitch.IsChecked==true?"Music on":"Music off");
    }
    Preferences ReadChoices()
    {
        int Number(TextBox b,int lo,int hi,string name)=>int.TryParse(b.Text,out var n)&&n>=lo&&n<=hi?n:
            throw new ArgumentException($"{name} must be between {lo} and {hi}.");
        return new() {Endpoint=ModelInventory.Canonical(EndpointBox.Text.Trim()),Folders=FoldersBox.Text,ManualIds=ManualBox.Text,
            Network=new[]{"connected","offline","replay"}[Math.Max(0,NetworkBox.SelectedIndex)],Replay=packet??"",KeyFile=keyFile,KeyEndpoint=keyEndpoint,
            History=Archive,Tokens=ReplyLimit,Timeout=timeoutSteps[(int)TimeoutDial.Value],Brain=brain,Picker=pick,
            StudioOrders=(int)StudioDial.Value,StudioFile=studioFile,
            Seed=string.IsNullOrWhiteSpace(SeedBox.Text)?null:Number(SeedBox,0,int.MaxValue,"Variant seed"),Music=MusicSwitch.IsChecked==true,Excluded=excluded.ToArray()};
    }
    void SaveChoices(){prefs=ReadChoices();prefs.Save();}
    void ConfigError(Exception e){Notice.Text=e.Message;SetSubline(e.Message);Advanced.IsExpanded=true;}
    void SetSubline(string text){Subline.Text=text;Subline.ToolTip=text;}
    void MusicChanged(object sender,RoutedEventArgs e)
    {
        if(!initialized)return;OptionsLabel();PlayMusic();
        try{prefs=prefs with{Music=MusicSwitch.IsChecked==true};prefs.Save();}catch(IOException ex){Notice.Text=ex.Message;}
    }
    void PlayMusic()
    {
        try{soundtrack.Set(!closing && MusicSwitch.IsChecked==true);}
        catch(Exception e){Notice.Text="Audio playback unavailable. "+e.Message;}
    }
    void AdvancedExpanded(object sender,RoutedEventArgs e){if(initialized)Dispatcher.BeginInvoke(()=>Advanced.BringIntoView(),DispatcherPriority.Loaded);}
    async void AdvancedCollapsed(object sender,RoutedEventArgs e)
    {
        if(!initialized||closing||active!=null)return;
        try{SaveChoices();Notice.Text="";await Scan(true);}catch(Exception ex){ConfigError(ex);}
    }
    async void ScanClick(object sender,RoutedEventArgs e)
    {
        try{SaveChoices();Notice.Text="";await Scan(true);}catch(Exception ex){ConfigError(ex);}
    }
    void ChoosePacket(object sender,RoutedEventArgs e)
    {
        var d=new OpenFileDialog{Filter="Release packet (*.json)|*.json",Title="Choose release packet",FileName="freecad-release.json"};
        string dir=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"..","evidence"));if(Directory.Exists(dir))d.InitialDirectory=dir;
        if(d.ShowDialog(this)==true){packet=d.FileName;Notice.Text="Replay packet · "+Path.GetFileName(packet);}
    }
    string LocalKey(string endpoint)
    {
        string u=ModelInventory.Canonical(endpoint);
        if(KeyBox.Password.Length>0 && passwordEndpoint.TrimEnd('/')==u)return KeyBox.Password;
        if(keyEndpoint!=u || string.IsNullOrEmpty(keyFile))return "";
        var info=new FileInfo(keyFile);
        if(!info.Exists || info.Length is <1 or >8192)throw new InvalidDataException("Choose an available local API key file in Advanced controls.");
        string value=File.ReadAllText(keyFile).Trim();
        if(value.Length==0 || value.Any(char.IsWhiteSpace) || value.Any(char.IsControl))throw new InvalidDataException("Choose a plain-text file containing a single local API key.");
        return value;
    }
    async void ChooseKey(object sender,RoutedEventArgs e)
    {
        var d=new OpenFileDialog{Title="Choose a local API key for "+EndpointBox.Text,Filter="Local API key|*.*"};
        string keys=Path.Combine(ModelInventory.Home,@".unsloth\studio\auth");
        if(inventory.Locked.Any(u=>u==EndpointBox.Text.TrimEnd('/')) && Directory.Exists(keys))d.InitialDirectory=keys;
        if(d.ShowDialog(this)!=true)return;
        try
        {
            string u=ModelInventory.Canonical(EndpointBox.Text);
            keyFile=d.FileName;keyEndpoint=u;KeyBox.Clear();
            _=LocalKey(u);SaveChoices();Notice.Text="Key file linked to "+u;await Scan(true);
        }
        catch(Exception ex){keyFile=keyEndpoint="";ConfigError(ex);}
    }
    string? LockedSource()=>PickedLocal() is FoundModel chosen ? (chosen.Requirement=="Local API key required"?chosen.Target.Endpoint:null) : inventory.Models.FirstOrDefault(m=>m.Requirement=="Local API key required")?.Target.Endpoint??inventory.Locked.FirstOrDefault();
    async Task Scan(bool again=false)
    {
        if(active!=null||acquiring!=null||closing)return;
        if(scanning){scanAgain|=again;return;}
        scanning=true;ScanButton.IsEnabled=false;
        try
        {
            do
            {
                scanAgain=false;var p=prefs;var secret=LocalKey(p.Endpoint);
                var found=await Task.Run(()=>ModelInventory.Scan(p.Endpoint,secret,p.Folders,lifetime.Token),lifetime.Token);
                if(closing)return;
                inventory=found;haveInventory=true;BindChoices();RebindPicker();if(!finished||armed)Idle();
            }while(scanAgain&&!closing);
        }
        catch(OperationCanceledException)when(lifetime.IsCancellationRequested){}
        catch(Exception e){if(!closing){Notice.Text="Model discovery · "+e.Message;SetSubline(Notice.Text);}}
        finally{scanning=false;ScanButton.IsEnabled=true;nextScan=DateTime.UtcNow.AddSeconds(armed?12:45);}
        if(armed&&!closing && active==null && Selected().Count>0)await Launch();
        else if(armed && !closing && active==null && RemoteSelection()!=null){armed=false;Idle();}
    }
    List<ModelTarget> Selected()
    {
        if(pick.StartsWith("hub:",StringComparison.Ordinal))return [];
        if(PickedLocal() is FoundModel chosen)return CanUse(chosen)?[chosen.Target]:[];
        string[] manual=prefs.ManualIds.Split(['\n','\r'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        if(manual.Length>0)return manual.Distinct(StringComparer.Ordinal).Select(id=>new ModelTarget(id,"Local API",prefs.Endpoint)).ToList();
        return inventory.Models.Where(m=>CanUse(m) && !excluded.Contains(m.Key)).Select(m=>m.Target).ToList();
    }
    void BindChoices()
    {
        buildingChoices=true;ModelChoices.Children.Clear();
        foreach(var m in inventory.Models)
        {
            var check=new CheckBox{Content=$"{m.Target.Id}  ·  {m.Target.Provider}  ·  {m.Detail}",IsChecked=m.Requirement==null && !excluded.Contains(m.Key),
                IsEnabled=CanUse(m),ToolTip=m.Target.Endpoint??m.Target.File,Tag=m.Key};
            check.IsChecked=CanUse(m)&&!excluded.Contains(m.Key);
            check.Checked+=ToggleModel;check.Unchecked+=ToggleModel;ModelChoices.Children.Add(check);
        }
        var pieces=new List<string>();
        if(inventory.Engines.Count>0)pieces.Add("Installed: "+string.Join(", ",inventory.Engines));
        if(inventory.Locked.Count>0)pieces.Add("Local API key required at "+string.Join(", ",inventory.Locked));
        if(inventory.Models.Count==0)pieces.Add("No local chat models found");
        InstalledText.Text=string.Join("  ·  ",pieces);buildingChoices=false;
    }
    void ToggleModel(object sender,RoutedEventArgs e)
    {
        if(buildingChoices||sender is not CheckBox c||c.Tag is not string id)return;
        if(c.IsChecked==true)excluded.Remove(id);else excluded.Add(id);
        if(active==null&&!finished)Idle();
    }
    void SetPrimary(string text,bool stop=false)
    {
        ActionText.Text=text;AutomationProperties.SetName(Primary,text);
        ActionIcon.Data=Geometry.Parse(stop?"M0,0 L10,0 10,10 0,10 Z":"M0,0 L10,6 0,12 Z");
        Primary.Background=stop?(Brush)FindResource("Peach"):(Brush)FindResource("Mint");
    }
    void Idle()
    {
        if(active!=null||acquiring!=null||closing)return;
        Primary.IsEnabled=true;UpdateFit();
        if(rig==null && pick.StartsWith("hub:",StringComparison.Ordinal))
        {
            Headline.Text="Checking hardware";SetSubline("Reading GPU and system memory for this model.");
            SetPrimary("Checking fit");Primary.IsEnabled=false;return;
        }
        if(RemoteSelection() is {} remote && !armed){HeroKicker.Text="HUGGING FACE   /   LOCAL INFERENCE";SetOfferHome(remote.Card,remote.Fit);return;}
        var selected=Selected();int n=selected.Count;
        HeroKicker.Text="LOCAL MODEL BENCHMARK";HeroKicker.ToolTip=null;
        Headline.Text=armed?"Standing by":n>0?"Ready to run":haveInventory?"On standby":"Finding models";
        if(n>0)
        {
            int providers=selected.Select(t=>t.Endpoint??t.Provider).Distinct().Count();
            SetSubline(n==1?selected[0].Id+"  ·  "+selected[0].Provider:$"{n} local models ready  ·  {providers} inference source{(providers==1?"":"s")}");
            SetNext(FirstJobs(),$"{n} MODEL{(n==1?"":"S")}");
        }
        else
        {
            var unavailable=inventory.Models.FirstOrDefault(m=>m.Requirement!=null);
            string msg=unavailable!=null?$"{unavailable.Requirement} · {unavailable.Target.Id}":
                inventory.Locked.Count>0?"A local API needs a key in Advanced controls.":
                inventory.Models.Count>0?"Select a local model in Advanced controls.":"Waiting for a local model or inference server.";
            SetSubline(msg);
            if(LockedSource() is string source)
            {
                var provider=inventory.Models.FirstOrDefault(m=>m.Target.Endpoint==source)?.Target.Provider??"Local API";
                HeroKicker.Text=provider.ToUpperInvariant()+"   /   "+new Uri(source).Authority;
                if(!armed)Headline.Text="Ready to connect";
                SetNext(FirstJobs(),"AFTER CONNECT");
            }
            else SetNext([],armed?"ARMED":"",armed?"The queue starts when a selected model is ready.":unavailable?.Requirement??"The next detected model can run the bench.");
        }
        SetPrimary(armed?"Cancel wait":n==0&&LockedSource()!=null?"Connect local API":"Run benchmark",armed);
    }
    void SetNext(IEnumerable<string> titles,string label,string empty="")
    {
        var items=titles.Take(3).Select((s,i)=>new ConsoleRow((i+1).ToString("00"),s,"","",s)).ToList();
        NextItems.ItemsSource=items;NextCount.Text=label;NextEmpty.Text=empty;
        NextEmpty.Visibility=items.Count==0?Visibility.Visible:Visibility.Collapsed;
    }
    void AnimateRun(bool on)
    {
        SweepPosition.BeginAnimation(TranslateTransform.XProperty,null);
        Sweep.Visibility=on&&SystemParameters.ClientAreaAnimation?Visibility.Visible:Visibility.Collapsed;
        if(Sweep.Visibility!=Visibility.Visible)return;
        var animation=new DoubleAnimation(-85,Math.Max(1,Hero.ActualWidth),TimeSpan.FromSeconds(3.2)){RepeatBehavior=RepeatBehavior.Forever};
        Timeline.SetDesiredFrameRate(animation,12);SweepPosition.BeginAnimation(TranslateTransform.XProperty,animation);
    }
    async void PrimaryClick(object sender,RoutedEventArgs e)
    {
        if(acquiring!=null){acquiring.Cancel();return;}
        if(active!=null){active.Cancel();Primary.IsEnabled=false;Headline.Text="Stopping";SetSubline("Saving completed cases.");return;}
        if(armed){armed=false;Idle();return;}
        if(rig==null && pick.StartsWith("hub:",StringComparison.Ordinal))return;
        try{SaveChoices();}catch(Exception ex){ConfigError(ex);return;}
        if(RemoteSelection() is {} remote){await Acquire(remote.Card,remote.Fit);return;}
        if(Selected().Count==0 && LockedSource() is string locked)
        {
            if(EndpointBox.Text.TrimEnd('/')!=locked){KeyBox.Clear();EndpointBox.Text=locked;}
            try{SaveChoices();}catch(Exception ex){ConfigError(ex);return;}
            armed=true;Idle();Advanced.IsExpanded=true;Notice.Text="This server requires its local API key. Paste it and press Enter, or choose its key file to start.";
            KeyBox.Focus();return;
        }
        finished=false;armed=true;Idle();
        if(scanning){scanAgain=true;return;}
        if(Selected().Count>0)await Launch();else await Scan(true);
    }
    async Task Launch(List<ModelTarget>? explicitTargets=null)
    {
        var targets=explicitTargets??Selected();if(targets.Count==0||active!=null||acquiring!=null)return;
        if(targets.Any(t=>t.Endpoint==null&&t.Provider=="GGUF"&&t.Fit==null))
        {
            using var setup=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);acquiring=setup;armed=false;
            ConfigPanel.IsEnabled=QuickPanel.IsEnabled=false;SetPrimary("Cancel preparation",true);
            try
            {
                rig??=await Task.Run(MachineMemory.Detect);var device=rig;
                if(ModelInventory.Llama()==null){Headline.Text="Installing local runner";await RunnerSetup.Ensure(device,!Online,
                    new Progress<Transfer>(p=>{if(!closing&&acquiring==setup)SetSubline(p.Stage+"  ·  "+ModelFit.Size(p.Done)+" / "+ModelFit.Size(p.Total));}),setup.Token);}
                var tuning=brain;int minimum=Minimum;
                targets=await Task.Run(()=>targets.Select(t=>t.Endpoint==null&&t.Provider=="GGUF"&&t.Fit==null?
                    t with{Fit=ModelFit.ForFile(t.File!,tuning,device,minimum)}:t).ToList(),setup.Token);
                setup.Token.ThrowIfCancellationRequested();
            }
            catch(Exception ex){acquiring=null;if(!closing){Idle();SetSubline(ex is OperationCanceledException?"Preparation cancelled.":ex.Message);}return;}
            finally{acquiring=null;if(!closing)ConfigPanel.IsEnabled=QuickPanel.IsEnabled=true;}
            if(closing)return;
        }
        var dup=targets.GroupBy(t=>t.Id,StringComparer.Ordinal).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
        var labels=targets.Select(t=>dup.Contains(t.Id)?$"{t.Id} · {t.Provider} {(t.Endpoint!=null?new Uri(t.Endpoint).Port.ToString():Data.Hash(System.Text.Encoding.UTF8.GetBytes(t.File!))[..6])}":t.Id).ToArray();
        var replay=string.IsNullOrWhiteSpace(prefs.Replay)?"bundled":prefs.Replay;
        var config=new QueueConfig(prefs.Endpoint,labels,prefs.Network,replay,prefs.Tokens,prefs.Timeout,prefs.History,prefs.Seed,targets.ToArray(),prefs.StudioOrders,prefs.StudioFile);
        try{QueueRunner.Validate(config);}catch(Exception ex){armed=false;ConfigError(ex);return;}
        await Run(QueueRunner.NewFolder(QueueRunner.DefaultRuns),config);
    }
    async Task Run(string path,QueueConfig? config)
    {
        if(active!=null)return;
        QueueConfig run;
        try{run=config??Data.Read<Plan>(Path.Combine(path,"queue.json")).Config;}
        catch(Exception ex){ConfigError(ex);return;}
        string key;
        try{key=LocalKey(prefs.Endpoint);}catch(Exception ex){ConfigError(ex);return;}
        using var cts=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        active=cts;armed=false;finished=false;queueLabels=run.Models;casesPerModel=0;
        log.Clear();rows=[];folder=path;CheckDetails.Visibility=Visibility.Collapsed;ResultsSection.Visibility=Visibility.Collapsed;
        ConfigPanel.IsEnabled=QuickPanel.IsEnabled=false;Notice.Text="";SetPrimary("Stop benchmark",true);Primary.IsEnabled=true;
        Headline.Text="Preparing the run";SetSubline(run.Network=="connected"?"Capturing the shared research packet…":"Opening the local case pack…");
        SetNext(["Open saved work orders","Verify model identity"],"QUEUED");DrawLog();ShowProgress(0);
        RateValue.Text="—";elapsed.Restart();ElapsedValue.Text="00:00";AnimateRun(true);
        void OnUi(Action a){if(!closing && !Dispatcher.HasShutdownStarted)Dispatcher.Invoke(()=>{if(!closing)a();});}
        try
        {
            string credentialEndpoint=prefs.Endpoint;
            await Task.Run(()=>QueueRunner.Run(path,config,key,u=>OnUi(()=>UpdateRows(u)),cts.Token,s=>OnUi(()=>OnStep(s)),credentialEndpoint),cts.Token);
            if(closing)return;
            int complete=rows.Count(r=>r.Status=="Complete");
            Headline.Text=complete==rows.Count?"Run complete":"Run finished";
            SetSubline($"{complete} of {rows.Count} models completed  ·  {rows.Sum(r=>r.FlagCount)} evidence flags");
            SetNext([], "FINISHED",complete==rows.Count?"All queued cases have finished.":"Incomplete models can be retried from Saved runs.");
        }
        catch(OperationCanceledException)when(cts.IsCancellationRequested)
        {
            if(!closing){Headline.Text="Run stopped";SetSubline("Completed cases are saved.");SetNext([],"PAUSED","Resume this queue in Advanced controls.");}
        }
        catch(Exception ex)
        {
            if(!closing){Headline.Text="Run interrupted";SetSubline(ex.Message);Notice.Text=ex.Message;SetNext([],"","Review the run log or change the local source.");}
        }
        finally
        {
            active=null;elapsed.Stop();
            if(!closing){AnimateRun(false);HeroKicker.Text="LOCAL MODEL BENCHMARK";HeroKicker.ToolTip=null;
                ElapsedValue.Text=Duration(elapsed.Elapsed);finished=true;ConfigPanel.IsEnabled=QuickPanel.IsEnabled=true;SetPrimary("Run again");
                Primary.IsEnabled=true;RefreshSaved(false);nextScan=DateTime.UtcNow.AddSeconds(15);}
        }
    }
    void OnStep(LiveStep s)
    {
        casesPerModel=s.CasesPerModel;string index=$"MODEL {s.ModelIndex+1:D2} / {queueLabels.Length:D2}";
        if(s.Stage=="loading"){HeroKicker.Text=index+"   /   "+s.Model;HeroKicker.ToolTip=s.Model;Headline.Text="Loading model";SetSubline("Opening the local model and verifying its identity…");SetNext(s.Next,index);}
        if(s.Stage=="turn")
        {
            Headline.Text="Benchmark running";
            SetSubline($"{s.Work}  ·  turn {s.Turn} of {s.Turns}");
            var next=s.Turn<s.Turns?new[]{$"{s.Work} · turn {s.Turn+1}"}.Concat(s.Next):s.Next;
            SetNext(next,index,"Final case in this queue.");
        }
        if(s.Stage=="reply")RateValue.Text=s.OutputTokens.HasValue&&s.Seconds>0?(s.OutputTokens.Value/s.Seconds).ToString("0.#"):"—";
        if(s.Stage is "graded" or "error")
        {
            var line=new ConsoleRow(DateTime.Now.ToString("HH:mm:ss"),s.Work,s.Stage=="error"?"ERR":Percent(s.Score),
                s.Stage=="error"?"#FFA17E":s.Score>=80?"#83F5D8":"#FFD098",s.Model+" · "+s.Work);
            log.Insert(0,line);DrawLog();
        }
    }
    void ShowProgress(double fraction){progressFraction=Math.Clamp(fraction,0,1);ProgressFill.Width=Math.Max(0,Hero.ActualWidth*progressFraction);}
    int Graded()=>rows.Sum(r=>r.CoreDone+r.StudioDone+(r.HistoryPercent.HasValue?1:0)+(r.ResearchPercent.HasValue?1:0));
    void DrawLog()
    {
        LogItems.ItemsSource=log.Take(3).ToList();LogEmpty.Visibility=log.Count==0?Visibility.Visible:Visibility.Collapsed;
        if(active!=null){LogEmpty.Text="Waiting for the first completed case.";LogCount.Text=casesPerModel==0?"PREPARING":$"{Graded()} / {queueLabels.Length*casesPerModel} GRADED";}
    }
    void UpdateRows(Update u)
    {
        folder=u.Folder;rows=u.Rows;casesPerModel=u.CasesPerModel;
        if(active!=null){LogCount.Text=$"{Graded()} / {rows.Count*casesPerModel} GRADED";ShowProgress((double)Graded()/Math.Max(1,rows.Count*casesPerModel));}
        if(rows.Any(r=>r.StudioDone>0||r.CorePercent.HasValue||r.Status is not ("Queued" or "In progress" or "Research pending" or "History pending" or "Studio pending")))BindResults("CURRENT RUN");
    }
    void BindResults(string stamp)
    {
        int selected=ResultsList.SelectedIndex;
        ResultsList.ItemsSource=rows.Select((r,i)=>new ResultView(i,r.Model,r.StudioTotal==0||r.StudioDone==0?"—":r.StudioSolved+"/"+r.StudioDone,Percent(r.CorePercent),r.CoreDone>0?r.CoreSolved+"/6":"—",r.CoreDone+"/6",Percent(r.ResearchPercent),Percent(r.HistoryPercent),
            r.FlagCount,Duration(TimeSpan.FromSeconds(r.Seconds)),r.GeneratedTokens?.ToString("N0")??"—",r.Status)).ToArray();
        ResultSource.Text=stamp;ResultsSection.Visibility=rows.Count>0?Visibility.Visible:Visibility.Collapsed;
        if(selected>=0&&selected<rows.Count)ResultsList.SelectedIndex=selected;
    }
    void ResultSelected(object sender,SelectionChangedEventArgs e)
    {
        CheckDetails.Visibility=Visibility.Collapsed;
        if(folder==null || ResultsList.SelectedItem is not ResultView view)return;
        try
        {
            var records=QueueRunner.Records(folder,view.Index);
            var families=rows[view.Index].StudioFamilies;
            string overview=families is {Length:>0}?string.Join("\n",families.Select(f=>$"{f.Family}   {f.Solved}/{f.Total} solved · {f.Graded} graded"))+"\n\n":"";
            var report=Path.Combine(folder,"studio-report.json");
            if(families is {Length:>0} && File.Exists(report))
            {
                using var doc=System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(report));
                var review=doc.RootElement.GetProperty("coverage").EnumerateArray().Where(f=>f.GetProperty("reviewForHarderOrders").GetBoolean())
                    .Select(f=>f.GetProperty("family").GetString()).ToArray();
                if(review.Length>0)overview+="All models cleared three or more distinct packets. Try harder orders for "+string.Join(", ",review)+".\n\n";
            }
            CheckDetails.Text=overview+string.Join("\n\n",records.Select(r=>r.Title+"   "+(r.Grade==null?r.Error:Percent(r.Grade.Percent))+
                (r.Turns.Any(t=>t.HitOutputLimit)?"\n  Output token limit reached on "+r.Turns.Count(t=>t.HitOutputLimit)+" of "+r.Turns.Count+" turns":"")+
                (r.CaseId=="history"&&r.Turns.Count>0?"\n  Largest input reported by server: "+(r.Turns.Max(t=>t.InputTokens)?.ToString("N0")??"unknown")+" tokens":"")+
                (r.Grade==null?"":"\n"+string.Join("\n",r.Grade.Flags.Select(f=>"  FLAG  "+f).Concat(r.Grade.Checks.Select(k=>(k.Value?"  PASS  ":"  FAIL  ")+k.Key))))));
            if(CheckDetails.Text.Length>0)CheckDetails.Visibility=Visibility.Visible;
        }catch(Exception ex){Notice.Text=ex.Message;}
    }
    void RefreshSaved(bool loadLatest)
    {
        if(!Directory.Exists(QueueRunner.DefaultRuns))return;
        try
        {
            var recent=new List<SavedRun>();
            foreach(var dir in Directory.GetDirectories(QueueRunner.DefaultRuns).OrderByDescending(d=>Directory.GetLastWriteTimeUtc(d)).Take(30))
            {
                try{var p=Data.Read<Plan>(Path.Combine(dir,"queue.json"));if(Cases.Supports(p.Suite) && p.Config?.Models is {Length:>0})recent.Add(new(dir,$"{p.Created.ToLocalTime():MMM d, HH:mm}  ·  {p.Config.Models.Length} model(s)  ·  v{p.Suite}"));}
                catch(Exception e)when(e is IOException or System.Text.Json.JsonException or InvalidDataException){}
            }
            SavedRuns.ItemsSource=recent;SavedRuns.SelectedIndex=recent.Count==0?-1:0;
            if(loadLatest&&recent.Count>0)ShowSaved(recent[0].Folder,true);
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException){Notice.Text=ex.Message;}
    }
    void ShowSaved(string path,bool startup=false)
    {
        var plan=Data.Read<Plan>(Path.Combine(path,"queue.json"));
        if(!Cases.Supports(plan.Suite))throw new InvalidDataException("This run uses an unknown case pack.");
        folder=path;rows=QueueRunner.Summary(path,plan);log.Clear();
        var files=new DirectoryInfo(path).GetFiles("model-*.json").Where(f=>!f.Name.EndsWith("-warmup.json")).OrderByDescending(f=>f.LastWriteTimeUtc).Take(3);
        foreach(var f in files)
        {
            var r=Data.Read<CaseRecord>(f.FullName);
            log.Add(new(f.LastWriteTime.ToString("HH:mm:ss"),r.Title,r.Grade==null?"ERR":Percent(r.Grade.Percent),r.Grade==null?"#FFAD89":"#83F5D8",r.Model+" · "+r.Title));
        }
        DrawLog();LogCount.Text=plan.Created.ToLocalTime().ToString("MMM d  HH:mm").ToUpperInvariant();
        BindResults("SAVED  /  v"+plan.Suite+(plan.Suite==Cases.Version?"  /  SEED "+plan.Config.VariantSeed:"  /  FIXED CORE"));
        if(!startup){Headline.Text="Saved run";SetSubline(plan.Created.ToLocalTime().ToString("f")+"  ·  "+rows.Count+" model(s)");}
    }
    void ViewSaved(object sender,RoutedEventArgs e){if(SavedRuns.SelectedItem is SavedRun r)try{ShowSaved(r.Folder);}catch(Exception ex){ConfigError(ex);}}
    async void ResumeSaved(object sender,RoutedEventArgs e)
    {
        if(SavedRuns.SelectedItem is not SavedRun r)return;
        try{SaveChoices();await Run(r.Folder,null);}catch(Exception ex){ConfigError(ex);}
    }
    void BrowseSaved(object sender,RoutedEventArgs e)
    {
        var d=new OpenFolderDialog{Title="Choose a run containing queue.json"};
        if(Directory.Exists(QueueRunner.DefaultRuns))d.InitialDirectory=QueueRunner.DefaultRuns;
        if(d.ShowDialog(this)!=true)return;
        try{ShowSaved(d.FolderName);SavedRuns.ItemsSource=new[]{new SavedRun(d.FolderName,Path.GetFileName(d.FolderName))};SavedRuns.SelectedIndex=0;}
        catch(Exception ex){ConfigError(ex);}
    }
    void ShowFolder(object sender,RoutedEventArgs e)
    {
        string? path=(SavedRuns.SelectedItem as SavedRun)?.Folder??folder;if(path==null||!Directory.Exists(path))return;
        Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
    }
    void OpenAgentWorkbench(object sender,RoutedEventArgs e)
    {
        if(AgentWorkbench.FindPackage() is string package)new AgentWorkbench(package){Owner=this}.Show();
    }
}
