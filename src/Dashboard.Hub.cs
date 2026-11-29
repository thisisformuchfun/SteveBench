using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace SteveBenchmark;

internal sealed record PickItem(string Key,string Label);

public partial class Dashboard
{
    MachineMemory? rig;
    CatalogSnapshot catalogue=ModelHub.Cached();
    BrainSettings brain=new();
    string pick="auto",feedError="";
    bool bindingPicker,dialsBusy;
    CancellationTokenSource? feedRequest,acquiring;
    DateTimeOffset nextFeed;
    int[] replySteps=[],timeoutSteps=[];
    string? studioFile;
    string[] studioPreview=[];
    static readonly int[] histories=[0,96,384,1536];
    bool Online => NetworkBox.SelectedIndex==0;
    int ReplyLimit=>replySteps[(int)OutputDial.Value];
    int Archive=>histories[(int)HistoryDial.Value];
    int Minimum=>ModelFit.MinimumContext(Archive,ReplyLimit);
    void InitPicker()
    {
        brain=prefs.Brain??new();if(!BrainSettings.Ids.Contains(brain.Preset))brain=new();
        pick=prefs.Picker??"auto";dialsBusy=true;
        BrainPicker.ItemsSource=BrainSettings.Names;BrainPicker.SelectedIndex=Array.IndexOf(BrainSettings.Ids,brain.Preset);
        replySteps=new[]{64,128,256,512,1024,2048,4096,8192,16384,32768,65536,Math.Clamp(prefs.Tokens,64,65536)}.Distinct().Order().ToArray();
        timeoutSteps=new[]{15,30,60,120,180,240,360,600,900,1800,3600,Math.Clamp(prefs.Timeout,1,3600)}.Distinct().Order().ToArray();
        OutputDial.Maximum=replySteps.Length-1;TimeoutDial.Maximum=timeoutSteps.Length-1;
        OutputDial.Value=Math.Max(0,Array.IndexOf(replySteps,prefs.Tokens));TimeoutDial.Value=Math.Max(0,Array.IndexOf(timeoutSteps,prefs.Timeout));
        HistoryDial.Value=Math.Max(0,Array.IndexOf(histories,prefs.History));dialsBusy=false;
        studioFile=prefs.StudioFile;StudioDial.Value=Math.Clamp(prefs.StudioOrders,0,8);
        RebindPicker();UpdateLimitLabels();
    }
    async Task StartPicker()
    {
        try{rig=await Task.Run(MachineMemory.Detect);if(closing)return;SetDials();RebindPicker();UpdatedSetup();}
        catch(Exception e){if(!closing){FeedNote.Text="Hardware detection · "+e.Message;}}
        if(!closing)await RefreshFeed(false);
    }
    void RebindPicker()
    {
        var list=new List<PickItem>{new("auto","Auto · local queue first")};
        foreach(var m in inventory.Models)list.Add(new("local:"+m.Key,m.Target.Id+" · "+m.Target.Provider));
        foreach(var m in catalogue.Models.OrderBy(c=>c.Rank==0?int.MaxValue:c.Rank))
        {
            string name=m.Id.Split('/')[1];
            if(name.EndsWith("-GGUF",StringComparison.OrdinalIgnoreCase))name=name[..^5];
            list.Add(new("hub:"+m.Id,(m.Rank>0?$"Trending #{m.Rank}":"Starter")+" · "+name));
        }
        bindingPicker=true;HubPicker.ItemsSource=list;
        HubPicker.SelectedItem=list.Find(i=>i.Key==pick)??list[0];
        if(haveInventory && list.All(i=>i.Key!=pick))pick="auto";
        bindingPicker=false;
    }
    void PickerChanged(object sender,SelectionChangedEventArgs e)
    {
        if(bindingPicker || !initialized || HubPicker.SelectedItem is not PickItem item)return;
        pick=item.Key;armed=false;finished=false;RememberBrain();Idle();
    }
    void RememberBrain()
    {
        try{prefs=prefs with{Brain=brain,Picker=pick};prefs.Save();}
        catch(IOException ex){Notice.Text=ex.Message;}
    }
    void PresetChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!initialized || dialsBusy || BrainPicker.SelectedIndex<0)return;
        brain=new(BrainSettings.Ids[BrainPicker.SelectedIndex]);SetDials();
        dialsBusy=true;OutputDial.Value=Array.IndexOf(replySteps,brain.ReplyTokens);dialsBusy=false;
        UpdateLimitLabels();RememberBrain();UpdatedSetup();
    }
    void SetDials()
    {
        if(rig==null)return;var p=brain.Resolve(rig);dialsBusy=true;
        MemoryDial.Maximum=Math.Max(.25,rig.Capacity/1024.0);MemoryDial.Value=p.BudgetMiB/1024.0;
        ContextDial.Value=Math.Max(0,Array.IndexOf(BrainSettings.Contexts,p.Context));
        BitsDial.Value=Math.Max(0,Array.IndexOf(BrainSettings.Precisions,p.Bits));BatchDial.Value=Math.Max(0,Array.IndexOf(BrainSettings.Batches,p.Batch));
        dialsBusy=false;LabelDials();
    }
    void DialChanged(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if(!initialized || dialsBusy || rig==null)return;
        if(sender==MemoryDial)brain=brain with{BudgetMiB=(int)Math.Round(MemoryDial.Value*1024)};
        if(sender==ContextDial)brain=brain with{Context=BrainSettings.Contexts[(int)ContextDial.Value]};
        if(sender==BitsDial)brain=brain with{Bits=BrainSettings.Precisions[(int)BitsDial.Value]};
        if(sender==BatchDial)brain=brain with{Batch=BrainSettings.Batches[(int)BatchDial.Value]};
        LabelDials();UpdatedSetup();
    }
    void LabelDials()
    {
        MemoryDialLabel.Text=$"{(rig?.Gpu==true?"VRAM":"RAM")} budget  ·  {MemoryDial.Value:0.##} GiB";
        ContextDialLabel.Text=$"Context window  ·  {BrainSettings.Contexts[(int)ContextDial.Value]:N0} tokens";
        BitsDialLabel.Text=$"Weight precision preference  ·  {BrainSettings.Precisions[(int)BitsDial.Value]} bit";
        BatchDialLabel.Text=$"Prompt batch  ·  {BrainSettings.Batches[(int)BatchDial.Value]} tokens";
    }
    void UpdateLimitLabels(){OutputDial.ToolTip=OutputLabel.Text=$"Reply limit  ·  {ReplyLimit:N0} tokens";TimeoutLabel.Text="Time per reply  ·  "+timeoutSteps[(int)TimeoutDial.Value]+" s";
        HistoryLabel.Text="Project history  ·  "+(Archive==0?"Off":Archive.ToString("N0")+" tickets");
        StudioLabel.Text=studioFile!=null?"Studio pack  ·  "+Path.GetFileName(studioFile):StudioDial.Value==0?"Studio work orders  ·  Off":
            $"Studio work orders  ·  {StudioDial.Value:0} per family  /  {3*StudioDial.Value:0} jobs";
        StudioDial.IsEnabled=studioFile==null;StudioReset.Visibility=studioFile==null?Visibility.Collapsed:Visibility.Visible;}
    void ChooseStudio(object sender,RoutedEventArgs e)
    {
        var dialog=new Microsoft.Win32.OpenFileDialog{Title="Choose local Studio work orders",Filter="Studio work orders (*.json)|*.json"};
        if(dialog.ShowDialog(this)!=true)return;
        try
        {
            var pack=StudioPack.Parse(StudioPack.ReadFile(dialog.FileName));
            studioFile=dialog.FileName;studioPreview=pack.Entries().Take(3).Select(x=>x.Entry.Title).ToArray();
            UpdateLimitLabels();UpdatedSetup();
        }
        catch(Exception ex){ConfigError(ex);}
    }
    void ResetStudio(object sender,RoutedEventArgs e){studioFile=null;studioPreview=[];UpdateLimitLabels();UpdatedSetup();}
    IEnumerable<string> FirstJobs()
    {
        if(studioFile!=null)return studioPreview.Length>0?studioPreview:["Open the frozen Studio work orders"];
        return StudioDial.Value>0?StudioOrders.Titles:Cases.Core.Take(3).Select(c=>c.Title);
    }
    void LimitsChanged(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if(!initialized||dialsBusy||replySteps.Length==0)return;UpdateLimitLabels();UpdatedSetup();
    }
    void UpdatedSetup(){if(active==null && acquiring==null && !finished)Idle();else UpdateFit();}
    void ConnectionChanged()
    {
        if(!Online)feedRequest?.Cancel();
        if(initialized){RebindPicker();UpdatedSetup();if(Online)_=RefreshFeed(false);}
    }
    async Task RefreshFeed(bool force)
    {
        if(!Online || closing || feedRequest!=null)return;
        if(!force && DateTimeOffset.UtcNow-catalogue.Updated<TimeSpan.FromHours(12))
        { nextFeed=catalogue.Updated.AddHours(12);UpdateFeedLabel();return; }
        if(!force && DateTimeOffset.UtcNow<nextFeed)return;
        using var cts=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);feedRequest=cts;
        FeedNote.Text="Refreshing Hugging Face trending…";CatalogRefresh.IsEnabled=false;
        try
        {
            var fresh=await ModelHub.Refresh(cts.Token);
            if(!closing && Online){catalogue=fresh;feedError="";RebindPicker();UpdatedSetup();}
        }
        catch(OperationCanceledException)when(cts.IsCancellationRequested){}
        catch(Exception ex){feedError=ex.Message;}
        finally{feedRequest=null;nextFeed=DateTimeOffset.UtcNow.Add(feedError.Length>0?TimeSpan.FromMinutes(15):TimeSpan.FromHours(12));
            if(!closing){CatalogRefresh.IsEnabled=Online;UpdateFeedLabel();}}
    }
    void UpdateFeedLabel()
    {
        if(feedRequest!=null)return;
        string stamp=catalogue.Updated==DateTimeOffset.UnixEpoch?"Bundled starter":$"Catalog · {catalogue.Updated.ToLocalTime():MMM d, HH:mm}";
        FeedNote.Text=stamp+(Online?(feedError==""?"  ·  updates every 12 h":"  ·  refresh unavailable, using saved list"):"  ·  offline");
        FeedNote.ToolTip=feedError;CatalogRefresh.IsEnabled=Online;
    }
    async void RefreshCatalogClick(object sender,RoutedEventArgs e)=>await RefreshFeed(true);
    FoundModel? PickedLocal()=>pick.StartsWith("local:",StringComparison.Ordinal)?inventory.Models.Find(m=>m.Key==pick[6..]):null;
    bool CanUse(FoundModel m)=>m.Requirement==null || Online && m.Requirement=="Start a local GGUF server";
    (HubCard Card,FitChoice Fit)? RemoteSelection()
    {
        if(rig==null)return null;
        if(pick.StartsWith("hub:",StringComparison.Ordinal))
        {
            var c=(!Online?ModelHub.SavedCard(pick[4..]):null)??catalogue.Models.FirstOrDefault(c=>c.Id==pick[4..]);
            return c==null?null:(c,ModelFit.Select(c,brain,rig,Minimum,!Online));
        }
        if(pick!="auto" || !haveInventory || Selected().Count>0 || LockedSource()!=null)return null;
        // Within the memory budget, speed favours small weights, quality favours larger models, and context favours reach.
        var offers=catalogue.Models.Select(c=>(Card:c,Fit:ModelFit.Select(c,brain,rig,Minimum,!Online)))
            .Where(v=>v.Fit.Eligible && (Online || ModelHub.Installed(v.Card,v.Fit.Weight))).ToList();
        if(offers.Count==0)return null;
        long goal=brain.Preset=="smooth"?1_000_000_000L:(long)(brain.Resolve(rig).BudgetMiB*1_000_000.0*(brain.Preset=="big"?1.45:.72));
        return offers.OrderByDescending(o=>o.Fit.FullGpu && (rig.FreeVramMiB<0 || o.Fit.Run.RequiredMiB<=rig.FreeVramMiB))
            .ThenByDescending(o=>o.Fit.FullGpu).ThenByDescending(o=>brain.Preset=="context"?o.Fit.Run.Context:0)
            .ThenBy(o=>Math.Abs(Math.Log(Math.Max(1,o.Card.Parameters)/(double)goal)))
            .ThenBy(o=>o.Card.Rank==0?int.MaxValue:o.Card.Rank).First();
    }
    void OpenHubPage(object sender,RoutedEventArgs e)
    {
        string? id=RemoteSelection()?.Card.Id;
        Process.Start(new ProcessStartInfo(id!=null&&ModelHub.RepoId(id)?"https://huggingface.co/"+id:"https://huggingface.co/docs/hub/hardware"){UseShellExecute=true});
    }
    void UpdateFit()
    {
        UpdateFeedLabel();if(rig==null)return;
        var offer=RemoteSelection();
        if(offer is { } o)
        {
            var fit=o.Fit;var r=fit.Run;bool local=ModelHub.Installed(o.Card,fit.Weight);
            FitCaption.Text=$"{o.Card.Id}   ·   {fit.Weight.Quant}   ·   {(local?"On disk":ModelFit.Size(fit.Weight.Bytes)+" download")}   ·   {r.Context:N0} ctx";
            string place=rig.Gpu?(fit.FullGpu?"GPU fit":"GPU + RAM"):"CPU / RAM";
            string need=rig.Gpu?$"{r.RequiredMiB/1024.0:0.#} GiB VRAM + {r.CpuMiB/1024.0:0.#} GiB RAM":$"{r.CpuMiB/1024.0:0.#} GiB RAM";
            FitDetail.Text=fit.Reason??$"{place}  ·  estimated {need}  ·  {r.GpuLayers}/{r.LayerCount+1} offload layers. "+
                (o.Card.Shape.FromHeader?"GGUF header + Hub file sizes.":"Hub file sizes + approximate cache allowance.")+
                (rig.Gpu && rig.FreeVramMiB>=0?$" {rig.FreeVramMiB/1024.0:0.#} GiB free at detection.":"");
            FitCaption.Text+="   ·   "+(fit.Eligible?place:fit.Reason);
            FitBar.Value=Math.Clamp(100.0*(rig.Gpu?r.RequiredMiB:r.CpuMiB)/r.BudgetMiB,0,100);
        }
        else
        {
            var targets=Selected();bool external=targets.Count>0 && targets.All(t=>t.Endpoint!=null || t.Provider=="Ollama");
            FitCaption.Text=external?$"Local server settings   ·   {ReplyLimit:N0} reply tokens   ·   {targets.Count} selected":
                $"{rig.Device}   ·   {brain.Resolve(rig).BudgetMiB/1024.0:0.#} GiB budget   ·   {brain.Resolve(rig).Context:N0} ctx";
            FitDetail.Text=external?"This server controls its own context, quantization and VRAM. Select a Hugging Face model to tune the local runner.":
                "Managed GGUF runs apply these sliders. Choose a Hub model to preview its weight and cache estimate.";
            FitBar.Value=0;
        }
    }
    void SetOfferHome(HubCard card,FitChoice choice)
    {
        bool cached=ModelHub.Installed(card,choice.Weight);
        bool can=choice.Eligible && (Online||cached) && (Online||ModelInventory.Llama()!=null);
        Headline.Text=can?(cached?"Ready to run":"Ready to download"):"Model on standby";
        SetSubline(!choice.Eligible?choice.Reason!:!Online && !cached?"Connect to download this model.":!Online && ModelInventory.Llama()==null?"Connect once to install the local runner.":
            card.Id+"  ·  "+choice.Weight.Quant+(cached?"":"  ·  "+ModelFit.Size(choice.Weight.Bytes)));
        SetPrimary(cached?"Run benchmark":"Download & benchmark");Primary.IsEnabled=can;
        SetNext(FirstJobs(),"1 MODEL");
    }
    async Task Acquire(HubCard c,FitChoice choice)
    {
        if(acquiring!=null||active!=null||rig==null)return;
        using var cts=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);acquiring=cts;armed=false;finished=false;
        ConfigPanel.IsEnabled=QuickPanel.IsEnabled=false;bool cached=ModelHub.Installed(c,choice.Weight);
        SetPrimary(cached?"Cancel preparation":"Cancel download",true);Primary.IsEnabled=true;
        Headline.Text=cached?"Checking local model":"Getting your model";SetSubline(c.Id+"  ·  "+choice.Weight.Quant);AnimateRun(true);
        ModelTarget? target=null;string? issue=null;
        var progress=new Progress<Transfer>(p=>{if(closing||acquiring!=cts)return;double pct=p.Total==0?0:p.Done/(double)p.Total;
            ShowProgress(pct);SetSubline($"{p.Stage}  ·  {ModelFit.Size(p.Done)} / {ModelFit.Size(p.Total)}  ·  {pct:P0}");});
        try{target=await HubCommands.Prepare(c,choice,rig,!Online,progress,cts.Token);}
        catch(OperationCanceledException)when(cts.IsCancellationRequested){issue="Download paused. Press the main button to resume.";}
        catch(Exception ex){issue=ex.Message;}
        finally{acquiring=null;if(!closing){ConfigPanel.IsEnabled=QuickPanel.IsEnabled=true;AnimateRun(false);ShowProgress(0);}}
        if(closing)return;
        if(target!=null){await Launch([target]);return;}
        Idle();SetSubline(issue??"Download paused.");Notice.Text=Subline.Text;
    }
}
