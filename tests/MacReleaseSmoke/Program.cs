using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using HamsterWeazle;
using HamsterWeazle.Services;

internal static class Probe
{
    static int Checks;
    static void Check(bool passed, string reason) { if(!passed) throw new Exception(reason); Checks++; }
    static string Sha(string p)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))).ToLowerInvariant();
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            string rid = RuntimeInformation.RuntimeIdentifier;
            Check(RuntimeInformation.IsOSPlatform(OSPlatform.OSX) && rid is "osx-x64" or "osx-arm64", "Actual Mac runtime");
            bool intel = RuntimeInformation.ProcessArchitecture == Architecture.X64;
            Check(rid == (intel ? "osx-x64" : "osx-arm64"), "Native runtime architecture");
            string asset = "HamsterWeazle-Mac-" + (intel ? "Intel" : "AppleSilicon") + ".zip";
            string version = args[0];
            args = args[1..];
            var asm=typeof(MainWindow).Assembly;
            Check(UpdateChecker.CurrentAppVersion()==version,"Actual application assembly version");
            Check(Sha(asm.Location)==Sha(args[1]),"Exact packaged application assembly loaded");
            if(args[0]=="--live")
            {
                var release=UpdateChecker.GetLatestAppReleaseAsync().GetAwaiter().GetResult();
                Check(release!=null&&release.TagName==version&&release.AssetName==asset,"Actual updater chooses current release");
                Check(UpdateChecker.IsNewer(release!.TagName,"1.5.10")&&!UpdateChecker.IsNewer(release.TagName,version),"Old version updates and current version stays current");
                Check(release.DownloadUrl==args[2],"Actual updater chooses the exact published object");
                UpdateChecker.DownloadAsync(release.DownloadUrl,args[3]).GetAwaiter().GetResult();
                Check(Sha(args[3])==args[4]&&new FileInfo(args[3]).Length==long.Parse(args[5]),"Full hosted download verified");
                Console.WriteLine(JsonSerializer.Serialize(new{passed=true,version=version,rid,checks=Checks,actualCompiledUpdaterInvoked=true,downloadedArchive=args[3],sha256=args[4],bytes=long.Parse(args[5]),installed=false,physicalHardwareTested=false}));
                return 0;
            }
            var settingsPath=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            Check(Path.GetFullPath(settingsPath).StartsWith(args[2]+Path.DirectorySeparatorChar),"Settings stayed in the isolated external profile");
            AppBuilder.Configure<App>().UseSkia()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .WithInterFont().SetupWithoutStarting();
            var window=new MainWindow();
            Check(window.FindControl<Button>("BtnBuyMeACoffee")?.Content?.ToString()=="Buy Me a Coffee","Visible support button");
            Check(window.FindControl<ToggleButton>("TabRead")!=null&&window.FindControl<ToggleButton>("TabWrite")!=null&&window.FindControl<ToggleButton>("TabTools")!=null,"Workbench operation rail");
            Check(window.FindControl<CheckBox>("ChkTrackMap")?.IsChecked==false&&window.FindControl<Border>("TrackMapPanel")?.IsVisible==false,"Track map starts off");
            Check(window.FindControl<ToggleButton>("BtnSettings")!=null&&window.FindControl<ContentControl>("SettingsHost")!=null,"Inline settings workspace");
            Check(window.FindControl<ComboBox>("CboDrive")!.Items.OfType<ComboBoxItem>().Select(x=>x.Tag?.ToString())
                .SequenceEqual(new[]{"","A","B","0","1","2","3"}),"Auto, PC and Shugart selections");
            Check(window.FindControl<Button>("BtnAlign")?.Tag?.ToString()=="align" &&
                  window.FindControl<Button>("BtnPreserve")?.Tag?.ToString()=="preserve","Alignment and preservation");
            Check(window.FindControl<Button>("BtnSwitchGw")?.Content?.ToString()=="Use preview tools...","Configured tools by default");
            Check(window.FindControl<CheckBox>("ChkReverse")?.IsChecked==false &&
                  window.FindControl<ComboBox>("CboSeek")?.SelectedIndex==0,"Conservative read defaults");
            window.Measure(new Size(1240,860));window.Arrange(new Rect(0,0,1240,860));
            Check(double.IsFinite(window.Bounds.Width)&&window.Bounds.Width>0,"Layout arranged");
            foreach(var theme in new[]{"Light","Dark","Amiga"})
            { App.SwitchTheme(theme);window.Measure(new Size(1240,860));Check(Application.Current!.Styles.Count>=2,"Theme loaded: "+theme); }
            Check(CfgParser.Parse().Count>10,"Embedded format definitions load");
            var s=SettingsManager.Load();Check(!s.ShowTrackMap,"Fresh settings retain uncluttered default");
            s.Retries=7;s.Theme="Light";SettingsManager.Save(s);Check(SettingsManager.Load().Retries==7&&SettingsManager.Load().Theme=="Light","Settings roundtrip in isolated test profile");
            var ctor=typeof(ImageToolsDialog).GetConstructor(BindingFlags.Instance|BindingFlags.NonPublic,null,new[]{typeof(string),typeof(Action)},null)!;
            var tools=(Window)ctor.Invoke(new object?[]{null,(Action)(()=>{})});tools.Measure(new Size(820,520));tools.Arrange(new Rect(0,0,820,520));Check(tools.Title=="Disk Image Tools","DOS tools window initializes");
            var update=typeof(UpdateChecker).GetMethod("GetAppPlatformKey",BindingFlags.Static|BindingFlags.NonPublic)!;
            Check((string)update.Invoke(null,null)! == (intel ? "mac_intel" : "mac_apple_silicon"),"Actual updater architecture routing");
            Check(UpdateChecker.IsNewer(version,"1.5.10")&&!UpdateChecker.IsNewer(version,version),"Actual updater version ordering");
            var output=new{passed=true,version=version,rid,checks=Checks,appAssemblySha256=Sha(asm.Location),loadedAppAssembly=asm.Location,headlessAvaloniaLayout=true,manualPickerTested=false,physicalIntelAcceptance=false,physicalHardwareTested=false};
            File.WriteAllText(args[3],JsonSerializer.Serialize(output,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(JsonSerializer.Serialize(output));
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
