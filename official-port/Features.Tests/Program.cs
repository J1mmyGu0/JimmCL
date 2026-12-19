using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Net.Http;
using Newtonsoft.Json.Linq;

class Program
{
    const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    static int checks;
    static void Check(bool condition,string name){if(!condition)throw new Exception(name);checks++;Console.WriteLine("PASS "+name);}
    [STAThread]static int Main(string[] args){
      int exitStatus=1;var saved=new Dictionary<string,object>();Type settings=null;MethodInfo set=null;MethodInfo get=null;
      try{
        var asm=Assembly.LoadFrom(Path.GetFullPath(args[0]));
        Check(asm.GetManifestResourceNames().Contains("PCL.SourceBase.json"),"compiled original-source provenance embedded");
        Check(!asm.GetReferencedAssemblies().Any(n=>n.Name.StartsWith("PCL.Core")||n.Name.Contains("CeRepair")),"no CE runtime or core referenced");
        var app=(Application)Activator.CreateInstance(asm.GetType("PCL.Application"),true);app.GetType().GetMethod("InitializeComponent").Invoke(app,null);
        // UI action checks pump the dispatcher; never let that start the real
        // launcher, acquire its singleton or open windows in this test host.
        app.Startup-=(StartupEventHandler)Delegate.CreateDelegate(typeof(StartupEventHandler),app,app.GetType().GetMethod("Application_Startup",F));
        app.DispatcherUnhandledException-=(System.Windows.Threading.DispatcherUnhandledExceptionEventHandler)Delegate.CreateDelegate(typeof(System.Windows.Threading.DispatcherUnhandledExceptionEventHandler),app,app.GetType().GetMethod("Application_DispatcherUnhandledException",F));
        // Match production core identity without running startup or showing a window.
        var coreIdentity=asm.GetReferencedAssemblies().Single(n=>n.Name=="MeloongCore");
        Assembly.Load(coreIdentity).GetType("MeloongCore.Main").GetMethod("Init").Invoke(null,new object[]{"JimmCL"});

        if (args.Contains("--lunar-preview") || args.Contains("--lunar"))
        {
            var lunar = asm.GetType("PCL.LunarIntegration");
            var exe = (string)lunar.GetMethod("FindLauncher").Invoke(null, null);
            Check(File.Exists(exe), "Lunar launcher resolves from the installed Windows protocol");
            var profiles = ((IEnumerable)lunar.GetMethod("ReadProfiles").Invoke(null, new object[] { null })).Cast<object>().ToList();
            Check(profiles.Count > 0, "installed Lunar profiles are readable");
            foreach (string gameVersion in new[] {"1.8.9", "26.3", "1.12.2", "1.16.5", "1.17.1", "1.18.2", "1.19.4", "1.20.6", "1.21.11", "1.7.10"})
                Check(profiles.Any(item => (string)item.GetType().GetField("GameVersion").GetValue(item) == gameVersion), "existing Lunar profile " + gameVersion);
            var known = profiles.First(item => (string)item.GetType().GetField("GameVersion").GetValue(item) == "26.3");
            var definition = (System.Threading.Tasks.Task<(string,string,string,string)>)lunar.GetMethod("VersionDefinition").Invoke(null, new[]{known});
            var info = definition.GetAwaiter().GetResult();
            Check(info.Item1 == "The 2026 Game Drops" && info.Item2.Length > 40 && info.Item3 == "Lunar + Fabric", "overview uses official series and module descriptions");
            using (var http = new HttpClient()) {
                var manifest = http.GetStringAsync("https://launcherupdates.lunarclientcdn.com/latest-ow.yml").GetAwaiter().GetResult();
                var installer = ((Uri,byte[]))lunar.GetMethod("InstallerInfo").Invoke(null, new object[] {manifest});
                Check(installer.Item1.Host == "launcherupdates.lunarclientcdn.com" && installer.Item2.Length == 64,
                      "official Windows installer feed supplies a trusted URL and SHA-512");
                using (var head = new HttpRequestMessage(HttpMethod.Head, installer.Item1))
                using (var response = http.SendAsync(head).GetAwaiter().GetResult())
                    Check(response.IsSuccessStatusCode && response.RequestMessage.RequestUri.Host == "launcher-releases.lunarclientprod.com",
                          "official Windows installer URL resolves without a browser");
                var download = (System.Threading.Tasks.Task<string>)lunar.GetMethod("DownloadInstaller").Invoke(null, null);
                var installerFile = download.GetAwaiter().GetResult();
                Check(File.Exists(installerFile) && new FileInfo(installerFile).Length > 100000, "official installer was downloaded and verified against the SHA-512 feed without running it");
                File.Delete(installerFile);
                Directory.Delete(Path.GetDirectoryName(installerFile));
            }
            var id = Guid.Parse("01234567-89ab-cdef-0123-456789abcdef");
            Check((string)lunar.GetMethod("LaunchArguments").Invoke(null, new object[] { id }) ==
                  "--launch=01234567-89ab-cdef-0123-456789abcdef --show-window", "opens saved profiles via Lunar CLI");
            var sidebar = (FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageDownloadLeft"));
            var lunarItem = (FrameworkElement)sidebar.FindName("ItemLunar");
            var minecraft = (FrameworkElement)sidebar.FindName("ItemInstall");
            var sidebarIcon = (Image)lunarItem.GetType().GetField("PathLogo").GetValue(lunarItem);
            Check(sidebarIcon.Source is DrawingImage && sidebarIcon.Source.IsFrozen && sidebarIcon.Width >= 22,
                  "Lunar sidebar uses the shared frozen Lunar mark");
            var menu = (Panel)lunarItem.Parent;
            var horizonItem = (FrameworkElement)sidebar.FindName("ItemHorizon");
            Check(menu.Children.IndexOf(horizonItem) == menu.Children.IndexOf(minecraft) + 1 &&
                  menu.Children.IndexOf(lunarItem) == menu.Children.IndexOf(horizonItem) + 1,
                  "Horizon sits directly under Minecraft and Lunar follows it in Resources");
            var sub = asm.GetType("PCL.FormMain+PageSubType");
            var resourceNavItem = sidebar.GetType().GetMethod("ResourceNavItem", F);
            Check(ReferenceEquals(resourceNavItem.Invoke(sidebar, new object[]{Enum.Parse(sub, "DownloadMod")}), sidebar.FindName("ItemMod")),
                  "Get mods selects the Mod resource tab even with Lunar inserted");
            var resourcePage = (FrameworkElement)sidebar.GetType().GetMethod("PageGet").Invoke(sidebar, new object[] { Enum.Parse(sub, "DownloadLunar") });
            Check(!Descendants(resourcePage).OfType<Image>().Skip(1).Any(), "Lunar in Resources is an introduction, not a version list");
            var projectButton=Descendants(resourcePage).OfType<FrameworkElement>().Single(child=>child.Name=="NoMoreLunarPlusProject");
            Check(projectButton.GetType().Name=="MyButton" &&
                  (string)resourcePage.GetType().GetField("NoMoreLunarPlusUrl",F).GetRawConstantValue()=="https://github.com/Zyhloh/NoMoreLunarPlus" &&
                  ((string)resourcePage.GetType().GetField("NoMoreLunarPlusNotice",F).GetRawConstantValue()).Contains("第三方"),
                  "Lunar tools use a native button with a third-party notice and the original project destination");
            var lunarList = Activator.CreateInstance(asm.GetType("PCL.LunarVersionList"));
            using (var hosted = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("JimmCL Lunar offscreen test") {
                WindowStyle = unchecked((int)0x80000000), Width = 640, Height = 440
            }))
            {
                var rootControl = (FrameworkElement)lunarList;
                hosted.RootVisual = rootControl;
                rootControl.Measure(new Size(640,440));
                rootControl.Arrange(new Rect(0,0,640,440));
                rootControl.UpdateLayout();
                var viewer = (ScrollViewer)((ContentControl)lunarList).Content;
                viewer.ApplyTemplate();
                viewer.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                Check(viewer.Template.FindName("PART_VerticalScrollBar", viewer)?.GetType().Name == "MyScrollBar",
                      "Lunar version page loads with the PCL scroll bar in a hosted WPF visual");
                hosted.RootVisual = null;
            }
            var typed = lunar.GetMethod("ReadProfiles").Invoke(null, new object[] { null });
            lunarList.GetType().GetMethod("Render", F | BindingFlags.DeclaredOnly).Invoke(lunarList, new object[]{typed, null});
            var rows = (Panel)lunarList.GetType().GetField("Rows", F).GetValue(lunarList);
            Check(rows.Children.Count == profiles.Count && rows.Children.Cast<FrameworkElement>().All(row =>
                  ReferenceEquals(((Image)row.GetType().GetField("PathLogo").GetValue(row)).Source, sidebarIcon.Source)),
                  "Lunar version picker displays all local profiles with Lunar icons");
            var favoriteId = (Guid)known.GetType().GetField("Id").GetValue(known);
            var parseFavorites = lunar.GetMethod("ParseFavorites", F);
            var favorites = (HashSet<Guid>)parseFavorites.Invoke(null, new object[] { $"bad|{favoriteId:D}|{favoriteId:D}" });
            Check(favorites.SetEquals(new[]{favoriteId}), "Lunar favorites persist by profile GUID and deduplicate stored IDs");
            var render = lunarList.GetType().GetMethod("Render", F | BindingFlags.DeclaredOnly);
            var starredRows = (Panel)lunarList.GetType().GetField("StarredRows", F).GetValue(lunarList);
            render.Invoke(lunarList, new object[]{typed, favorites});
            Check(starredRows.Children.Count == 1 && rows.Children.Count == profiles.Count &&
                  (Guid)known.GetType().GetField("Id").GetValue(((FrameworkElement)starredRows.Children[0]).Tag) == favoriteId,
                  "Lunar favorite appears at the top and stays in the regular list");
            render.Invoke(lunarList, new object[]{typed, new HashSet<Guid>()});
            Check(starredRows.Children.Count == 0, "Lunar favorites card clears when the profile is unstarred");

            var manager = Activator.CreateInstance(asm.GetType("PCL.PageLunarManage"), known);
            var managerSidebar = (Panel)manager.GetType().GetField("Sidebar").GetValue(manager);
            var managerTabs = ((Panel)managerSidebar.Children[0]).Children;
            Check(managerTabs.Count == 2 && managerTabs.Cast<FrameworkElement>().Select(item => (string)item.GetType().GetProperty("Title").GetValue(item)).SequenceEqual(new[]{"概览","Mod 管理"}),
                  "Lunar manager only exposes Overview and Mods");
            var pclLogo = asm.GetType("PCL.ModBase+Logo");
            Check(managerTabs.Cast<FrameworkElement>().Select(item => (string)item.GetType().GetProperty("Logo").GetValue(item)).SequenceEqual(new[]{
                (string)pclLogo.GetField("InstanceOverview").GetRawConstantValue(), (string)pclLogo.GetField("InstanceMods").GetRawConstantValue()}),
                "Lunar tabs use the original PCL glyphs");
            var refreshButtons = (IEnumerable)managerTabs[1].GetType().GetProperty("Buttons").GetValue(managerTabs[1]);
            var refresh = refreshButtons.Cast<object>().Single();
            Check((string)refresh.GetType().GetProperty("Logo").GetValue(refresh) ==
                  Geometry.Parse((string)pclLogo.GetField("IconButtonRefresh").GetRawConstantValue()).ToString(), "Lunar Mods shows the original hover refresh button");
            var fixture = Path.Combine(Path.GetTempPath(), "jimmcl-lunar-mod-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(fixture);
            try
            {
                var src = Path.Combine(fixture, "example.jar");
                var modsRoot = Path.Combine(fixture, "Lunar custom mods");
                var modFolder = Path.Combine(modsRoot, "fabric-26.3");
                var sandboxProfile = Activator.CreateInstance(known.GetType(), Guid.NewGuid(), "Isolated Lunar", "26.3", "fabric", modsRoot);
                var destination = asm.GetType("PCL.PageDownloadResourceDetail").GetMethod("LunarDownloadFolder", F);
                var kind = destination.GetParameters()[0].ParameterType;
                var modKind = Enum.Parse(kind, "Mod");
                var packKind = Enum.Parse(kind, "ResourcePack");
                Check((string)destination.Invoke(null, new[]{modKind, sandboxProfile}) == modFolder,
                      "community Mod downloads default to the selected Lunar profile’s custom mods folder");
                var otherFolder = Path.Combine(fixture, "Other Lunar profile");
                var otherProfile = Activator.CreateInstance(known.GetType(), Guid.NewGuid(), "Other Lunar", "1.21.11", "fabric", otherFolder);
                Check((string)destination.Invoke(null, new[]{modKind, otherProfile}) == Path.Combine(otherFolder, "fabric-1.21.11") &&
                      destination.Invoke(null, new[]{packKind, sandboxProfile}) == null &&
                      destination.Invoke(null, new object[]{modKind, null}) == null,
                      "changing Lunar profiles changes the folder without affecting ordinary Mods or resource packs");
                var invalidProfile = Activator.CreateInstance(known.GetType(), Guid.NewGuid(), "Relative", "26.3", "fabric", "mods");
                Check(destination.Invoke(null, new[]{modKind, invalidProfile}) == null, "unconfigured Lunar mods path is never resolved against JimmCL’s working directory");
                var forgeProfile = Activator.CreateInstance(known.GetType(), Guid.NewGuid(), "Forge Lunar", "1.8.9", "forge", modsRoot);
                var ichorProfile = Activator.CreateInstance(known.GetType(), Guid.NewGuid(), "Base Lunar", "1.8.9", "lunar", modsRoot);
                Check((string)destination.Invoke(null, new[]{modKind, forgeProfile}) == Path.Combine(modsRoot, "forge-1.8.9") &&
                      (string)destination.Invoke(null, new[]{modKind, ichorProfile}) == Path.Combine(modsRoot, "ichor-1.8.9"),
                      "Lunar’s launcher-specific mod folder is partitioned by module and game version");
                var liveJar = Environment.GetEnvironmentVariable("JIMMCL_TEST_LUNAR_MOD");
                if (string.IsNullOrEmpty(liveJar))
                {
                    using (var jar = new System.IO.Compression.ZipArchive(File.Create(src), System.IO.Compression.ZipArchiveMode.Create))
                    using (var metadata = new StreamWriter(jar.CreateEntry("fabric.mod.json").Open()))
                        metadata.Write("{\"schemaVersion\":1,\"id\":\"test_mod\",\"version\":\"1.0.0\",\"name\":\"Test Mod\"}");
                }
                else
                {
                    File.Copy(liveJar, src);
                }
                var sandbox = (FrameworkElement)Activator.CreateInstance(manager.GetType(), sandboxProfile);
                sandbox.GetType().GetMethod("ShowMods", F).Invoke(sandbox, null);
                var native = (FrameworkElement)sandbox.GetType().GetProperty("ActiveMods", F).GetValue(sandbox);
                var nativeType = native.GetType();
                Check(nativeType.Name == "PageInstanceMod", "Lunar embeds the standard JimmCL Mod manager");
                nativeType.GetMethod("InstallFolderMods", F).Invoke(null, new object[] { new[]{src}, modFolder });
                var copied = Path.Combine(modFolder, "example.jar");
                Check(File.Exists(copied) && File.ReadAllBytes(copied).SequenceEqual(File.ReadAllBytes(src)), "standard Mod install writes only to the selected Lunar mods folder");
                using (var host = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("JimmCL Mod manager test") {
                    WindowStyle = unchecked((int)0x80000000), Width = 860, Height = 520
                }))
                {
                    host.RootVisual = sandbox;
                    sandbox.Measure(new Size(860,520));
                    sandbox.Arrange(new Rect(0,0,860,520));
                    sandbox.UpdateLayout();
                    nativeType.GetMethod("ReloadModList").Invoke(native, new object[]{true});
                    var loader = nativeType.GetField("FolderLoader", F).GetValue(native);
                    var frame = new System.Windows.Threading.DispatcherFrame();
                    var deadline = DateTime.UtcNow.AddSeconds(12);
                    var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
                    timer.Tick += (sender, trigger) => {
                        if (loader.GetType().GetField("Output").GetValue(loader) != null || DateTime.UtcNow >= deadline) frame.Continue = false;
                    };
                    timer.Start(); System.Windows.Threading.Dispatcher.PushFrame(frame); timer.Stop();
                    var files = loader.GetType().GetField("Output").GetValue(loader);
                    Check(files != null && ((IList)files).Count == 1, "native manager loads the installed Lunar jar");
                    nativeType.GetMethod("LoadUIFromLoaderOutput", F).Invoke(native, null);
                    var modPanel = (Panel)native.FindName("PanList");
                    var row = (FrameworkElement)modPanel.Children[0];
                    Check(((FrameworkElement)native.FindName("BtnManageDownload")).Visibility == Visibility.Visible,
                          "the native Get mods button is visible for a Lunar Fabric profile");
                    if (!string.IsNullOrEmpty(liveJar))
                    {
                        var entry = ((IList)files)[0];
                        var projectProperty = entry.GetType().GetProperty("Project");
                        var metadataFrame = new System.Windows.Threading.DispatcherFrame();
                        deadline = DateTime.UtcNow.AddSeconds(40);
                        var metadataTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
                        metadataTimer.Tick += (sender, trigger) => {
                            if (projectProperty.GetValue(entry) != null || DateTime.UtcNow >= deadline) metadataFrame.Continue = false;
                        };
                        metadataTimer.Start();
                        System.Windows.Threading.Dispatcher.PushFrame(metadataFrame);
                        metadataTimer.Stop();
                        var project = projectProperty.GetValue(entry);
                        Check(project != null, "native online loader identifies the Lunar Mod by file hash");
                        var projectType = project.GetType();
                        var name = (string)projectType.GetProperty("TranslatedName").GetValue(project);
                        Check(!string.IsNullOrWhiteSpace(name) && name != (string)projectType.GetField("RawName").GetValue(project),
                              "known Lunar Mod resolves to its PCL translated name (" + name + ")");
                        var logo = (string)projectType.GetField("LogoUrl").GetValue(project);
                        Check(Uri.TryCreate(logo, UriKind.Absolute, out _), "known Lunar Mod resolves to its project icon");
                    }
                    var swipe = row.GetType().GetMethod("Button_MouseSwipe", F);
                    var swipeStart = row.GetType().GetMethod("Button_MouseSwipeStart", F);
                    var card = (FrameworkElement)native.FindName("CardSelect");
                    swipeStart.Invoke(row, new object[]{row, new RoutedEventArgs()});
                    Check(!card.IsHitTestVisible, "drag selection contacts the owning Lunar Mod manager without a standalone vanilla page");
                    swipe.Invoke(row, new object[]{row, new RoutedEventArgs()});
                    Check(card.IsHitTestVisible, "hover and releasing drag restore the owning Lunar Mod manager without a null reference");
                    var toggle = nativeType.GetMethod("EDMods", F);
                    toggle.Invoke(native, new object[]{files, false});
                    Check(!File.Exists(copied) && File.Exists(copied + ".disabled"), "native disable renames the Lunar jar");
                    toggle.Invoke(native, new object[]{files, true});
                    Check(File.Exists(copied) && !File.Exists(copied + ".disabled"), "native enable restores the Lunar jar");
                    host.RootVisual = null;
                }
            }
            finally { Directory.Delete(fixture, true); }
            var runtime = Assembly.Load("PCL.ThemePort.Embedded.Runtime");
            Check((bool)runtime.GetType("ThemePort.Customization").GetField("IsLocalPreview").GetValue(null) == args.Contains("--lunar-preview"), "package uses its expected update policy");
            exitStatus = 0;
            return 0;
        }
        var product=asm.GetType("PCL.JimmBranding");
        Check((string)product.GetField("ProductName").GetRawConstantValue()=="Jimm Craft Launcher"&&(string)product.GetField("ProductVersion").GetRawConstantValue()=="1.2.6","JimmCL product identity and version embedded");
        Check((string)product.GetField("VersionLabel").GetRawConstantValue()=="1.2.6 (PCL 2.99.1.1)","product version displays upstream version separately");
        var fileInfo=System.Diagnostics.FileVersionInfo.GetVersionInfo(Path.GetFullPath(args[0]));
        Check(fileInfo.ProductName=="Jimm Craft Launcher"&&fileInfo.FileVersion=="1.2.6.0"&&fileInfo.ProductVersion=="1.2.6","Windows EXE metadata matches the release");
        var about=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageOtherAbout"));
        about.GetType().GetMethod("PageOtherAbout_Loaded",F).Invoke(about,new object[]{about,new RoutedEventArgs()});
        var author=about.FindName("ItemAboutJimmAuthor");
        Check((string)author.GetType().GetProperty("Title").GetValue(author)=="叶满径"&&(string)author.GetType().GetProperty("Info").GetValue(author)=="Jimm Craft Launcher的开发者","about page identifies requested developer and biography");
        var ownAvatar=(Image)about.FindName("ImageAboutJimmAuthor");
        Check(((System.Windows.Media.Imaging.BitmapSource)ownAvatar.Source).PixelWidth==1080,"supplied developer avatar loads from embedded resources");
        var aboutVersion=(TextBlock)about.FindName("LabAboutVersion");
        Check(aboutVersion.Text.Contains("1.2.6 (PCL 2.99.1.1)"),"live about page resolves correct product and base versions");
        Check(Descendants(about).Any(e=>e.GetType().Name=="MyListItem"&&(string)e.GetType().GetProperty("Title").GetValue(e)=="龙腾猫跃"),"original author attribution remains visible");
        using(var icon=Application.GetResourceStream(new Uri("pack://application:,,,/Plain Craft Launcher 2;component/Images/Branding/JimmCL.ico")).Stream){var header=new byte[6];icon.Read(header,0,6);Check(header[2]==1&&header[4]==7,"new J icon embeds seven Windows icon resolutions");}
        if(args.Contains("--preview")){
          var surface=new Border{Background=Brushes.White,Child=about};surface.Measure(new Size(1000,650));surface.Arrange(new Rect(0,0,1000,650));surface.UpdateLayout();
          var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(1000,650,96,96,PixelFormats.Pbgra32);bitmap.Render(surface);
          var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));using(var output=File.Create(Path.GetFullPath("evidence/jimmcl-about-preview.png")))encoder.Save(output);
          Check(true,"about layout rendered offscreen without opening launcher");
        }
        settings=asm.GetType("PCL.Settings");set=settings.GetMethod("Set",F);get=settings.GetMethods(F).Single(m=>m.Name=="Get"&&m.IsGenericMethodDefinition&&m.GetParameters().Length==2).MakeGenericMethod(typeof(string));
        foreach(var key in new[]{"SystemJimmUpdateSource","UiPresentationLanguage","UiPresentationRegion","UiGlobalFont","UiMotdFont","CacheDownloadFolder","UiLogoType","UiLogoLeft","UiLogoText","SystemLastVersionReg","LaunchArgumentIndieV2","SystemJimmTermsVersion","SystemEulaVersion"})saved[key]=get.Invoke(null,new object[]{key,null});
        Action<string,object> Set=(key,value)=>set.Invoke(null,new object[]{key,value,null});
        var presentation=asm.GetType("PCL.LauncherPresentation");
        Check((string)presentation.GetMethod("Translate").Invoke(null,new object[]{"启动","en-US"})=="Launch","English launch caption");
        var traditional=(string)presentation.GetMethod("Translate").Invoke(null,new object[]{"下载","zh-TW"});Console.WriteLine("Traditional mapping code points: "+string.Join(",",traditional.Select(c=>((int)c).ToString("X4"))));
        Check(traditional=="下載","traditional Chinese conversion");
        var setupLeft=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageSetupLeft"));
        var updatesNav=setupLeft.FindName("ItemUpdates");
        var updateGlyph=(string)updatesNav.GetType().GetProperty("Logo").GetValue(updatesNav);
        var standardRefresh=(string)asm.GetType("PCL.ModBase+Logo").GetField("IconButtonRefresh").GetRawConstantValue();
        Check(updateGlyph==standardRefresh,"software update tab uses the native refresh icon");
        var setupPageGet=setupLeft.GetType().GetMethod("PageGet");
        var setupSubtype=setupPageGet.GetParameters()[0].ParameterType;
        FrameworkElement SetupPage(string page) => (FrameworkElement)setupPageGet.Invoke(setupLeft,new object[]{Enum.Parse(setupSubtype,page)});
        var panel=SetupPage("SetupLanguage");
        var root=new Window {Content=panel};
        presentation.GetMethod("Initialize").Invoke(null,new object[]{root});
        if(args.Contains("--export-lifecycle")){Set("UiPresentationLanguage","en-US");presentation.GetMethod("ApplyAll").Invoke(null,null);var sourceIndex=Array.IndexOf(args,"--source-layout");ExportLifecycle.Run(asm,Check,sourceIndex<0?null:args[sourceIndex+1]);exitStatus=0;return 0;}
        var language=Descendants(panel).OfType<ComboBox>().Single(c=>c.Name=="PresentationLanguage");
        var region=Descendants(panel).OfType<ComboBox>().Single(c=>c.Name=="PresentationRegion");
        Check(language.GetType().Name=="MyComboBox"&&region.GetType().Name=="MyComboBox"&&language.Items.Cast<object>().All(i=>i.GetType().Name=="MyComboBoxItem"),"new selectors use native PCL controls and stable item objects");
        for(int cycle=0;cycle<3;cycle++){
          foreach(int index in new[]{3,2,1,0,3}){
            language.SelectedIndex=index;
            Check(language.SelectedIndex==index&&region.SelectedIndex>=0,"actual language SelectionChanged preserves selections");
          }
        }
        region.SelectedIndex=-1;language.SelectedIndex=-1;
        region.SelectedIndex=3;language.SelectedIndex=3;
        Check((string)get.Invoke(null,new object[]{"UiPresentationLanguage",null})=="en-US","transient missing selection safely ignored");
        var setup=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageSetupUI"));
        var setupPanel=(StackPanel)setup.FindName("PanMain");presentation.GetMethod("InstallSettings").Invoke(null,new object[]{setupPanel});
        presentation.GetMethod("ApplyTree").Invoke(null,new object[]{setup});
        Check(!Descendants(setup).OfType<ComboBox>().Any(c=>c.Name=="PresentationLanguage") &&
              Descendants(setup).OfType<ComboBox>().Any(c=>c.Name=="UiGlobalFont"),"personalization keeps fonts and language has its own page");
        var setupAgain=(FrameworkElement)Activator.CreateInstance(panel.GetType());
        Check(Descendants(setupAgain).OfType<ComboBox>().Single(c=>c.Name=="PresentationLanguage").SelectedIndex==3 &&
              Descendants(setupAgain).OfType<ComboBox>().Single(c=>c.Name=="PresentationRegion").SelectedIndex==3,
              "independent language page restores saved language and region");
        var updates=SetupPage("SetupUpdates");
        var updateSource=Descendants(updates).OfType<ComboBox>().Single(c=>c.Name=="SystemJimmUpdateSource");
        Check(updateSource.Items.Count==3 && Descendants(updates).OfType<ComboBox>().Any(c=>c.Name=="SystemJimmUpdateMode"),
              "independent update page exposes three sources and separate automatic policy");
        Check(!Descendants(SetupPage("SetupSystem")).OfType<ComboBox>().Any(c=>c.Name=="ComboSystemUpdate"),
              "update settings were moved out of Other");
        updateSource.SelectedIndex=0;
        updateSource.SelectedIndex=2;
        Check((string)get.Invoke(null,new object[]{"SystemJimmUpdateSource",null})=="2","update source selector saves GitCode");
        updates.GetType().GetMethod("ReportStatus").Invoke(null,new object[]{"正在检查更新……"});
        Check((string)updates.GetType().GetProperty("Status").GetValue(null)=="正在检查更新……","updater status is published to its dedicated page");
        Check(Descendants(panel).Where(x=>x is Button||x is TextBox||x is ComboBox).All(x=>x.GetType().Name.StartsWith("My")),"new settings have no stock Windows buttons or selectors");
        var label=new TextBlock{Text="下载"};Set("UiPresentationLanguage","en-US");Set("UiGlobalFont","Consolas");presentation.GetMethod("ApplyTree").Invoke(null,new object[]{label});
        Check(label.Text=="Download"&&label.FontFamily.Source=="Consolas","live English and global font apply");
        var input=new TextBox{Text="下载"};presentation.GetMethod("ApplyTree").Invoke(null,new object[]{input});Check(input.Text=="下载","language switching does not translate user input");
        var bound=new TextBlock();bound.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding("Caption"){Source=new {Caption="下载"}});presentation.GetMethod("ApplyTree").Invoke(null,new object[]{bound});Check(System.Windows.Data.BindingOperations.IsDataBound(bound,TextBlock.TextProperty),"language switching preserves WPF bindings");
        Set("UiPresentationLanguage","zh-CN");Set("UiGlobalFont","");presentation.GetMethod("ApplyTree").Invoke(null,new object[]{label});Check(label.Text=="下载"&&label.FontFamily.Source!="Consolas","language and default font restore");
        var motd=new TextBlock{Text="Example server",Tag="PCL.MOTD"};Set("UiGlobalFont","Arial");Set("UiMotdFont","Consolas");presentation.GetMethod("ApplyTree").Invoke(null,new object[]{motd});Check(motd.FontFamily.Source=="Consolas","MOTD font independent from global font");
        var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);listener.Start();int statusPort=((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        var serve=System.Threading.Tasks.Task.Run(()=>{using(var peer=listener.AcceptTcpClient())using(var stream=peer.GetStream()){
            int length=ReadVar(stream);for(int i=0;i<length;i++)if(stream.ReadByte()<0)throw new EndOfStreamException();
            Check(stream.ReadByte()==1&&stream.ReadByte()==0,"MOTD query uses Minecraft status request");
            var json=System.Text.Encoding.UTF8.GetBytes("{\"description\":{\"text\":\"Minecraft \",\"extra\":[{\"text\":\"hello\"}]}}");
            using(var packet=new MemoryStream()){WriteVar(packet,0);WriteVar(packet,json.Length);packet.Write(json,0,json.Length);WriteVar(stream,(int)packet.Length);packet.Position=0;packet.CopyTo(stream);}
        }});
        try{Check((string)presentation.GetMethod("QueryMotd").Invoke(null,new object[]{"127.0.0.1:"+statusPort})=="Minecraft hello","actual MOTD consumer reads server text components");serve.GetAwaiter().GetResult();}finally{listener.Stop();}
        var link=asm.GetType("PCL.LinkCompatibility");
        var configuration=(JObject)link.GetMethod("BuildConfiguration").Invoke(null,null);
        Check(((string)configuration["Downloads"][0]).StartsWith("https://github.com/EasyTier/EasyTier/")&&((string)configuration["ZipSha256"]).Length==64,"independent public EasyTier download has pinned checksum");
        for(int i=0;i<100;i++){
            var room=link.GetMethod("CreateLegacyCE").Invoke(null,new object[]{25565+i});var code=(string)room.GetType().GetField("Code").GetValue(room);
            var parsed=link.GetMethod("ParseLegacyCE").Invoke(null,new object[]{code});
            if(parsed==null||(int)parsed.GetType().GetField("Port").GetValue(parsed)!=25565+i)throw new Exception("Invite round trip failed");
        }Check(true,"100 legacy CE invite round trips preserve ports");
        foreach(var bad in new[]{"", "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", "../../file", "I000000000", "P1234-HELLO-WORLD-02000"})Check(link.GetMethod("ParseLegacyCE").Invoke(null,new object[]{bad})==null,"invalid/non-CE code rejected");
        var independent=asm.GetType("PCL.IndependentLink");
        for(int i=0;i<100;i++){
          var room=independent.GetMethod("CreateRoom").Invoke(null,null);string code=(string)room.GetType().GetField("Code").GetValue(room);
          var parsed=independent.GetMethod("ParseRoom").Invoke(null,new object[]{code});
          if(parsed==null||code.Length!=21||!((string)parsed.GetType().GetField("NetworkName").GetValue(parsed)).StartsWith("scaffolding-mc-"))throw new Exception("U/ invite round trip");
        }Check(true,"100 modern U/ invites preserve Scaffolding credentials and checksum");
        Check(independent.GetMethod("ParseRoom").Invoke(null,new object[]{"U/0000-0000-0000-0001"})==null,"modern invite bad checksum rejected");
        var originalRoom=independent.GetMethod("ParseRoom").Invoke(null,new object[]{"P63DD-ABCDE-FGH1J-02001"});
        Check(originalRoom!=null&&(int)originalRoom.GetType().GetField("Port").GetValue(originalRoom)==25565,"original PCL invite credentials and game port retained without official discovery");
        Check(!configuration.ToString().Contains("DiscoverPeer")&&!configuration.ToString().Contains("meloong"),"official PCL discovery and mandatory peer settings removed");
        foreach(var bad in new[]{"tcp://host:123; --arg", "http://host:3", "tcp://host:123/path", "tcp://user:pass@host:123"}){
          bool rejected=false;try{independent.GetMethod("ParseNodes").Invoke(null,new object[]{bad});}catch(TargetInvocationException ex){rejected=ex.InnerException is ArgumentException;}Check(rejected,"invalid or injectable node address rejected");
        }
        var linkPage=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageLinkMain"));
        Check(linkPage.FindName("TextNodes")!=null&&linkPage.FindName("BtnCreate").GetType().Name=="MyButton"&&linkPage.FindName("TextInvite").GetType().Name=="MyTextBox","independent multiplayer page uses native PCL controls");
        language.ApplyTemplate();
        Check(language.Template!=null,"native PCL selector template is available without Windows chrome");
        if(args.Contains("--install")){
          var install=(System.Threading.Tasks.Task<string>)independent.GetMethod("EnsureEngineAsync").Invoke(null,new object[]{System.Threading.CancellationToken.None});
          var engineDirectory=install.GetAwaiter().GetResult();
          Check(File.Exists(Path.Combine(engineDirectory,"verified.json"))&&File.Exists(Path.Combine(engineDirectory,"easytier-cli.exe")),"production engine installer downloads pinned ZIP and verifies cache");
          var repeat=(System.Threading.Tasks.Task<string>)independent.GetMethod("EnsureEngineAsync").Invoke(null,new object[]{System.Threading.CancellationToken.None});
          Check(repeat.GetAwaiter().GetResult()==engineDirectory,"verified engine cache reopens without downloading again");
        }
        var core=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="PCLCS");var types=core.GetType("PCLCS.ResourceTypes");
        var search=asm.GetType("PCL.ResourceSearcher+SearchRequest");var storageType=asm.GetType("PCL.ResourceSearcher+SearchResult");
        foreach(var name in new[]{"Map","Plugin"}){
            var request=Activator.CreateInstance(search,new object[]{Enum.Parse(types,name),Activator.CreateInstance(storageType),40});
            string address=(string)search.GetMethod("GetCurseForgeAddress").Invoke(request,new object[]{"",false});
            Check(address.Contains(name=="Map"?"classId=17":"classId=5"),name+" CurseForge category");
            if(name=="Plugin")Check(((string)search.GetMethod("GetModrinthAddress").Invoke(request,new object[]{"",false})).Contains("categories:paper"),"plugin source uses server-loader filters");
        }
        Check(asm.GetType("PCL.PageDownloadWorld")!=null&&asm.GetType("PCL.PageDownloadPlugin")!=null,"new resource pages compiled into original application");
        foreach(var name in new[]{"PageDownloadWorld","PageDownloadPlugin"}){
            var page=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL."+name));var content=(FrameworkElement)page.FindName("Content");
            Check(content!=null&&Convert.ToInt32(content.GetType().GetProperty("PageType").GetValue(content,null))==(name=="PageDownloadWorld"?64:32),name+" live WPF page initializes correct resource type");
        }
        Check(asm.GetType("PCL.ModJarInJar")==null,"CE nested-mod manager not present");
        if(args.Contains("--network"))using(var client=new HttpClient()){
            client.Timeout=TimeSpan.FromSeconds(30);client.DefaultRequestHeaders.UserAgent.ParseAdd("PCL-Source-Port/4");
            var signer=asm.GetType("PCL.ModSecret").GetMethod("SecretHeadersSign",F);
            Func<string,JObject> Fetch=url=>{var req=new HttpRequestMessage(HttpMethod.Get,url);if(url.Contains("curseforge")){object[] signed={url,req,false};signer.Invoke(null,signed);req=(HttpRequestMessage)signed[1];}using(var response=client.SendAsync(req).GetAwaiter().GetResult()){response.EnsureSuccessStatusCode();return JObject.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());}};
            foreach(var name in new[]{"Map","Plugin"}){
                var request=Activator.CreateInstance(search,new object[]{Enum.Parse(types,name),Activator.CreateInstance(storageType),40});
                var address=(string)search.GetMethod("GetCurseForgeAddress").Invoke(request,new object[]{"",false});
                var data=(JArray)Fetch(address)["data"];Check(data.Count>0,name+" authenticated search returns results");
                var parsed=Activator.CreateInstance(asm.GetType("PCL.ResourceProject"),data[0]);
                var parsedTypes=Convert.ToInt32(parsed.GetType().GetField("Types").GetValue(parsed));
                Check((parsedTypes&Convert.ToInt32(Enum.Parse(types,name)))!=0,name+" projects retain resource classification");
                var files=(JArray)Fetch("https://api.curseforge.com/v1/mods/"+data[0]["id"]+"/files?pageSize=10")["data"];
                Check(files.Count>0,name+" file versions available");
                var file=asm.GetType("PCL.ResourceVersion").GetMethod("FromPlatformJson").Invoke(null,new object[]{files[0],Enum.Parse(types,name)});
                Check(Convert.ToInt32(file.GetType().GetField("ResourceType").GetValue(file))==Convert.ToInt32(Enum.Parse(types,name)),name+" download version type preserved");
            }
            var pluginRequest=Activator.CreateInstance(search,new object[]{Enum.Parse(types,"Plugin"),Activator.CreateInstance(storageType),40});
            var mr=Fetch((string)search.GetMethod("GetModrinthAddress").Invoke(pluginRequest,new object[]{"",false}));
            Check(((JArray)mr["hits"]).Count>0,"Modrinth plugin search returns results");
            var mrProject=Activator.CreateInstance(asm.GetType("PCL.ResourceProject"),mr["hits"][0]);
            Check((Convert.ToInt32(mrProject.GetType().GetField("Types").GetValue(mrProject))&32)!=0,"Modrinth plugin projects survive source filtering");
        }
        int engineIndex=Array.IndexOf(args,"--engine");if(engineIndex>=0)Transport.Run(asm,args[engineIndex+1],Check);
        if(engineIndex>=0&&args.Contains("--public"))Transport.RunPublic(asm,args[engineIndex+1],Check);
        EnglishCoverage.Run(asm,Set,Check,args.Contains("--preview"));
        HelpChecks.Run(asm,Set,Check,args.Contains("--preview"));
        UpdateChecks.Run(asm,Check);
        ModifyMetadataChecks.Run(asm,Check);
        ExportLifecycle.Run(asm,Check);
        PresentationRegression.Run(asm,Set,Check,args.Contains("--preview"));
        HotReloadChecks.Run(asm,Set,Check);
        TitleBarLayout.Run(asm,Set,Check,args.Contains("--preview"));
        DistributionChecks.Run(asm,args[0],Set,Check,args.Contains("--preview"));
        WorldInstallation.Run(asm, Check);
        HorizonChecks.Run(asm, Check, args.Contains("--network"), args.Contains("--horizon-integration"), args.Contains("--horizon-force-fallback"));
        Toolbox.Run(asm,Check,args.Contains("--preview"));
        Console.WriteLine("FEATURE CHECKS: "+checks);exitStatus=0;return 0;
      }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
      finally{
        if(set!=null)foreach(var pair in saved)try{set.Invoke(null,new object[]{pair.Key,pair.Value,null});}catch{}
        // Dispatcher-backed action tests need an orderly WPF shutdown. An abrupt
        // Environment.Exit can fail in native COM/RPC teardown after UI callbacks.
        Application.Current?.Shutdown(exitStatus);
        System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
        var terminator=new System.Threading.Thread(()=>Environment.Exit(exitStatus));
        terminator.SetApartmentState(System.Threading.ApartmentState.MTA);
        terminator.Start();
      }
    }
    static void WriteVar(Stream stream,int value){do{int b=value&127;value>>=7;stream.WriteByte((byte)(b|(value>0?128:0)));}while(value>0);}
    static int ReadVar(Stream stream){int result=0;for(int i=0;i<5;i++){int b=stream.ReadByte();if(b<0)throw new EndOfStreamException();result|=(b&127)<<(i*7);if((b&128)==0)return result;}throw new InvalidDataException();}
    static IEnumerable<DependencyObject> Descendants(DependencyObject node){yield return node;foreach(var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())foreach(var value in Descendants(child))yield return value;}
}

