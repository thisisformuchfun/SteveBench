using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SteveBenchmark;

internal static class DesktopCheck
{
    static int CheckPortable(string executable,string home)
    {
        var state=Directory.CreateDirectory(Path.Combine(home,"state"));
        File.WriteAllText(Path.Combine(state.FullName,"preferences.json"),"{\"Music\":true,\"Network\":\"offline\"}");
        var start=new ProcessStartInfo(executable){UseShellExecute=false,WindowStyle=ProcessWindowStyle.Hidden};
        start.ArgumentList.Add("--direct-bench");
        start.Environment["STEVE_BENCH_HOME"]=home;
        using var app=Process.Start(start)??throw new InvalidOperationException("Packaged app failed to launch.");
        try
        {
            float peak=0;bool endpoint=false;var until=Stopwatch.StartNew();
            while(until.Elapsed.TotalSeconds<18 && peak<.002f)
            {
                if(app.HasExited)throw new InvalidOperationException("Packaged app exited during startup.");
                float? level=SessionAudio.Level(app.Id);endpoint|=level.HasValue;peak=Math.Max(peak,level??0);Thread.Sleep(100);
            }
            app.Refresh();
            Console.WriteLine($"Packaged startup audio session peak: {peak:F4}; output endpoint available: {endpoint}");
            if(app.MainWindowHandle==IntPtr.Zero || endpoint && peak<=.002f)throw new InvalidOperationException("The packaged dashboard did not open and play its score.");
            return 0;
        }
        finally{if(!app.HasExited){app.CloseMainWindow();if(!app.WaitForExit(5000))app.Kill(true);}}
    }
    static int CheckTransfer(string url,string target)
    {
        byte[] bytes=Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("verified-model-contents",4096)));
        string hash=Convert.ToHexString(SHA256.HashData(bytes));
        var method=typeof(Dashboard).Assembly.GetType("SteveBenchmark.ModelHub")!.GetMethod("VerifiedFile",BindingFlags.Static|BindingFlags.NonPublic)!;
        Task Verify(bool offline)=>(Task)method.Invoke(null,[url,target,(long)bytes.Length,hash,(Action<long>)(_=>{}),CancellationToken.None,offline,null])!;
        File.WriteAllBytes(target+".partial",bytes[..101]);Verify(false).GetAwaiter().GetResult();
        Verify(true).GetAwaiter().GetResult();
        if(!File.ReadAllBytes(target).SequenceEqual(bytes) || File.Exists(target+".partial"))throw new InvalidDataException("Range resume did not commit a complete file.");
        bytes[17]^=1;File.WriteAllBytes(target,bytes);
        try{Verify(true).GetAwaiter().GetResult();}catch(IOException){Console.WriteLine("Passed byte range resume, cached verification and offline rejection of a damaged file.");return 0;}
        throw new InvalidDataException("A changed local file passed its hash check.");
    }
    [STAThread]
    static int Main(string[] args)
    {
        if(args is ["--verify-transfer",var url,var target])return CheckTransfer(url,target);
        if(args is ["--verify-exe",var exe,var home])return CheckPortable(exe,home);
        if(args.Contains("--model"))
        {
            var entry=new System.Diagnostics.ProcessStartInfo(Environment.GetEnvironmentVariable("STEVE_TEST_PYTHON")!){UseShellExecute=false,CreateNoWindow=true};
            foreach(string a in new[]{"-B",Environment.GetEnvironmentVariable("STEVE_TEST_FIXTURE_FILE")!,"--fixture-child"}.Concat(args))entry.ArgumentList.Add(a);
            using var child=System.Diagnostics.Process.Start(entry)!;child.WaitForExit();return child.ExitCode;
        }
        if(args.Length<1)throw new ArgumentException("Supply a scripted fixture endpoint and optional preview path.");
        GraderAudit.CheckLogger();
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"preferences.json"),JsonSerializer.Serialize(new{Endpoint=args[0],Music=true,Network="offline"}));
        int result=1;
        app.Startup+=async (_,_)=>{
            Dashboard? window=null;
            try
            {
                window=new Dashboard{WindowStartupLocation=WindowStartupLocation.Manual,Left=-20000,Top=-20000,ShowInTaskbar=false,ShowActivated=false,Width=1100,Height=826};
                window.Show();
                T Get<T>(string name) where T:class=>(T)window.FindName(name);
                static void Check(bool ok,string what){if(!ok)throw new InvalidOperationException(what);}
                async Task Until(Func<bool> f,string what)
                {
                    var end=DateTime.UtcNow.AddSeconds(55);
                    while(!f()&&DateTime.UtcNow<end)await Task.Delay(80);
                    Check(f(),what);
                }
                await Until(()=>Get<StackPanel>("ModelChoices").Children.OfType<CheckBox>().Count(c=>c.Content.ToString()!.StartsWith("fixture-sunrise"))==2,"Two fixture services were not automatically discovered.");
                // Keep the test from ever submitting work to real models installed on this PC.
                foreach(var c in Get<StackPanel>("ModelChoices").Children.OfType<CheckBox>())c.IsChecked=c.Content.ToString()!.StartsWith("fixture-sunrise");
                Check(!Get<Expander>("Advanced").IsExpanded && Get<Button>("Primary").IsVisible,"One-button home");
                var studio=Get<Slider>("StudioDial");Check(studio.Value==1,"Default Studio work orders");
                studio.Value=3;Check(Get<TextBlock>("StudioLabel").Text.Contains("9 jobs"),"Studio order count");
                studio.Value=0;Check(Get<TextBlock>("StudioLabel").Text.Contains("Off"),"Core-only setting");studio.Value=1;
                var music=Get<CheckBox>("MusicSwitch");
                object sound=typeof(Dashboard).GetField("soundtrack",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(window)!;
                bool Playing()=>(bool)sound.GetType().GetProperty("Playing",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(sound)!;
                Check(Playing(),"The soundtrack starts on the home screen");
                float peak=0;bool endpoint=false;
                for(int i=0;i<55 && peak<.002f;i++){float? level=SessionAudio.Level(Environment.ProcessId);endpoint|=level.HasValue;peak=Math.Max(peak,level??0);await Task.Delay(80);}
                Console.WriteLine($"Startup audio session peak: {peak:F4}; output endpoint available: {endpoint}");
                if(endpoint)Check(peak>.002f,"No audio reached the Windows output session at boot");
                var picker=Get<ComboBox>("HubPicker");
                var small=picker.Items.Cast<object>().First(x=>x.ToString()!.Contains("SmolLM2-135M"));
                picker.SelectedItem=small;
                await Until(()=>Get<TextBlock>("FitCaption").Text.Contains("SmolLM2"),"Hub model fit");
                Check(!Get<Button>("Primary").IsEnabled,"An uncached model has no offline download action");
                var presets=Get<ListBox>("BrainPicker");Check(presets.Items.Count==4,"Four home presets");
                presets.SelectedIndex=3;Check(Get<TextBlock>("ContextDialLabel").Text.Contains("262"),"Context preset");
                presets.SelectedIndex=0;Check(Get<TextBlock>("OutputLabel").Text.Contains("1,024"),"Smooth preset applies to reply budget");
                Get<Slider>("MemoryDial").Value=1;Check(Get<TextBlock>("MemoryDialLabel").Text.Contains("1 GiB"),"Manual memory slider");
                presets.SelectedIndex=1;
                Get<ComboBox>("NetworkBox").SelectedIndex=0;
                await Until(()=>Get<Button>("Primary").IsEnabled && Get<TextBlock>("ActionText").Text=="Download & benchmark","Download action");
                if(args.Length>1)
                {
                    Shot(Path.Combine(Path.GetDirectoryName(args[1])!,"SteveBench-models.png"));
                    Get<Expander>("Advanced").IsExpanded=true;window.UpdateLayout();Get<TextBlock>("FitDetail").BringIntoView();window.UpdateLayout();
                    Shot(Path.Combine(Path.GetDirectoryName(args[1])!,"SteveBench-fit.png"));
                    Get<Expander>("Advanced").IsExpanded=false;Get<Button>("Primary").BringIntoView();window.UpdateLayout();
                }
                Get<ComboBox>("NetworkBox").SelectedIndex=1;picker.SelectedIndex=0;
                Get<Button>("Primary").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Until(()=>Get<ItemsControl>("LogItems").Items.Count>=2,"Live case results");
                Check(Get<ItemsControl>("NextItems").Items.Count>0,"Upcoming work");
                Check(Get<TextBlock>("ElapsedValue").Text!="00:00","Elapsed clock");
                Check(Playing(),"Starting the run plays the embedded score");
                music.IsChecked=false;Check(!Playing(),"Music toggle stops playback");
                music.IsChecked=true;Check(Playing(),"Music resumes");
                void Shot(string path)
                {
                    var client=(Panel)window.Content;
                    client.Background=window.Background;
                    window.UpdateLayout();
                    var shot=new RenderTargetBitmap((int)Math.Ceiling(client.ActualWidth),(int)Math.Ceiling(client.ActualHeight),96,96,PixelFormats.Pbgra32);
                    shot.Render(client);
                    using var file=File.Create(path);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(shot));png.Save(file);
                }
                if(args.Length>1)Shot(args[1]);
                await Until(()=>Get<TextBlock>("Headline").Text=="Run complete","Both models finish");
                Check(Playing(),"The radio continues between runs");music.IsChecked=false;Check(!Playing(),"Mute stops playback");
                var list=Get<ListView>("ResultsList");Check(list.Items.Count==2,"Side-by-side results");list.SelectedIndex=0;
                Check(Get<TextBox>("CheckDetails").Text.Contains("PASS"),"Stored acceptance checks");
                var runs=Directory.GetDirectories(Path.Combine(AppContext.BaseDirectory,"runs"));
                using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(runs.Single(),"comparison.json")));
                Check(doc.RootElement.EnumerateArray().All(m=>m.GetProperty("CorePercent").GetDouble()==100 && m.GetProperty("StudioSolved").GetInt32()==3),"Core and Studio desktop results");
                window.Close();window=new Dashboard{WindowStartupLocation=WindowStartupLocation.Manual,Left=-20000,Top=-20000,ShowInTaskbar=false,ShowActivated=false};window.Show();
                await Until(()=>Get<ItemsControl>("LogItems").Items.Count>0 && Get<ListView>("ResultsList").Items.Count==2,"Previous run restores on launch");
                Check(Get<CheckBox>("MusicSwitch").IsChecked==false,"Mute survives relaunch");
                var restoredPicker=Get<ComboBox>("HubPicker");
                restoredPicker.SelectedItem=restoredPicker.Items.Cast<object>().Single(x=>x.ToString()!.Contains("hub:desktop-fixture/cached-chat"));
                await Until(()=>Get<TextBlock>("FitCaption").Text.Contains("On disk") && Get<Button>("Primary").IsEnabled,"Cached Hub model ready offline");
                Get<Button>("Primary").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Until(()=>Get<TextBlock>("Headline").Text=="Run complete" && Get<ListView>("ResultsList").Items.Count==1,"One click on a cached Hub model completes a benchmark");
                var latest=Directory.GetDirectories(Path.Combine(AppContext.BaseDirectory,"runs")).Single(p=>p!=runs[0]);
                using var resultDoc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(latest,"comparison.json")));
                Check(resultDoc.RootElement[0].GetProperty("CoreSolved").GetInt32()==6 && resultDoc.RootElement[0].GetProperty("StudioSolved").GetInt32()==3,"Cached Hub model attribution and both tracks");
                result=0;Console.WriteLine("Passed one-button queue, picker, presets, sliders, offline Hub benchmark, startup audio, persisted mute, result history and relaunch.");
            }
            catch(Exception e){Console.Error.WriteLine(e);}
            finally{window?.Close();app.Shutdown();}
        };
        app.Run();return result;
    }
}
