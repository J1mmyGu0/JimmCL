using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Newtonsoft.Json.Linq;
using PCL;

class Program
{
    static int checks;
    static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS "+label);checks++;}
    static byte[] Png(int width=64,int height=64){var bmp=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,new byte[width*height*4],width*4);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));using(var stream=new MemoryStream()){encoder.Save(stream);return stream.ToArray();}}
    const string Uuid="00000000000000000000000000000001";
    static readonly string Hash=SkinHash();
    static string SkinHash(){using(var sha=System.Security.Cryptography.SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Png())).Replace("-","").ToLowerInvariant();}
    static LittleSkinEntry Entry()=>new LittleSkinEntry{Id=15433,Name="Test skin",Author="Artist",AuthorId=14674,Likes=122865,Model="alex",Hash=Hash};
    static string PageJson=>new JObject{["next_page_url"]="https://littleskin.cn/skinlib/list?page=2",["data"]=new JArray(new JObject{["tid"]=15433,["name"]="Test skin",["nickname"]="Artist",["uploader"]=14674,["likes"]=122865,["type"]="alex"})}.ToString();
    class Handler:HttpMessageHandler
    {
        public int Posts,Requests,Active,Peak,CapeChanges;public HttpMethod LastCapeAction;public bool FailBackup,WrongAccount,Unauthorized,DefaultSkin,Tamper;public byte[] LivePreview;public string Root;public string Variant;public bool BackupBeforePost;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Interlocked.Increment(ref Requests);var active=Interlocked.Increment(ref Active);Peak=Math.Max(Peak,active);
            try{
                await Task.Delay(15,ct);
                bool auth=request.RequestUri.Host=="api.minecraftservices.com";
                Check((request.Headers.Authorization!=null)==auth,"bearer scoped to Minecraft Services");
                if(auth&&Unauthorized)return new HttpResponseMessage(HttpStatusCode.Unauthorized);
                if(request.Method==HttpMethod.Post){Posts++;Variant=await request.Content.ReadAsStringAsync();BackupBeforePost=Directory.GetFiles(Root,"restore.json",SearchOption.AllDirectories).Length>0&&(DefaultSkin||Directory.GetFiles(Root,"previous.png",SearchOption.AllDirectories).Length>0);}
                var path=request.RequestUri.AbsolutePath;
                if(path=="/minecraft/profile/capes/active"){CapeChanges++;LastCapeAction=request.Method;return new HttpResponseMessage(HttpStatusCode.NoContent);}
                if(path=="/minecraft/profile"||request.Method==HttpMethod.Post){return Json(new JObject{["id"]=WrongAccount?new string('2',32):Uuid,["capes"]=new JArray(new JObject{["id"]="cape-fixture"}),["skins"]=DefaultSkin?new JArray():new JArray(new JObject{["state"]="ACTIVE",["url"]="http://textures.minecraft.net/texture/old",["variant"]="CLASSIC"})}.ToString());}
                if(path.StartsWith("/skinlib/list"))return Json(PageJson);
                if(path.StartsWith("/skinlib/info"))return Json(new JObject{["tid"]=15433,["hash"]=Hash,["type"]="alex",["public"]=true,["name"]="Test skin",["uploader"]=14674,["likes"]=122865}.ToString());
                if(path=="/texture/old"&&FailBackup)throw new IOException("simulated backup failure");
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(Tamper&&path.StartsWith("/textures/")?new byte[30]:path.StartsWith("/preview/")&&LivePreview!=null?LivePreview:Png())};
            }finally{Interlocked.Decrement(ref Active);}
        }
        static HttpResponseMessage Json(string text)=>new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(text)};
    }
    static void Reject(Action action,string label){try{action();}catch{Check(true,label);return;}throw new Exception(label);}
    static void PumpUntil(Func<bool> done){var deadline=DateTime.UtcNow.AddSeconds(15);while(!done()&&DateTime.UtcNow<deadline){var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>frame.Continue=false));Dispatcher.PushFrame(frame);Thread.Sleep(10);}Check(done(),"UI operation completed without blocking dispatcher");}
    static IEnumerable<DependencyObject> Descendants(DependencyObject obj){yield return obj;foreach(var child in LogicalTreeHelper.GetChildren(obj).OfType<DependencyObject>())foreach(var item in Descendants(child))yield return item;}
    static T Field<T>(object obj,string name)=>(T)obj.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(obj);
    static void Snapshot(FrameworkElement element,string path,int width,int height,Action inspect=null){var surface=new Border{Background=new SolidColorBrush(Color.FromRgb(245,245,245)),Child=element};element=surface;element.Measure(new Size(width,height));element.Arrange(new Rect(0,0,width,height));element.UpdateLayout();inspect?.Invoke();var image=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);image.Render(element);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));using(var f=File.Create(path))png.Save(f);surface.Child=null;}
    [STAThread]static int Main(string[] args)
    {
        // The runner directory is isolated from the user's launcher/account files.
        try{
            var app=(PCL.Application)Activator.CreateInstance(typeof(PCL.Application),true);app.InitializeComponent();
            var flags=BindingFlags.Instance|BindingFlags.NonPublic;
            typeof(System.Windows.Application).GetField("_startupUri", flags).SetValue(app, null);
            app.Startup-=(StartupEventHandler)Delegate.CreateDelegate(typeof(StartupEventHandler),app,typeof(PCL.Application).GetMethod("Application_Startup",flags));
            app.DispatcherUnhandledException-=(DispatcherUnhandledExceptionEventHandler)Delegate.CreateDelegate(typeof(DispatcherUnhandledExceptionEventHandler),app,typeof(PCL.Application).GetMethod("Application_DispatcherUnhandledException",flags));
            var core=typeof(PCL.Application).Assembly.GetReferencedAssemblies().Single(n=>n.Name=="MeloongCore");Assembly.Load(core).GetType("MeloongCore.Main").GetMethod("Init").Invoke(null,new object[]{"JimmCL"});
            var root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"cases-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
            Check(LittleSkinService.SearchUrl(" a & 中 ","likes",1).Contains("a%20%26%20%E4%B8%AD"),"search term encoded as data");
            Reject(()=>LittleSkinService.SearchUrl("","random",1),"unsupported sort rejected");
            byte[] texture = new byte[64 * 64 * 4];
            void Pixel(int x, int y, byte red, byte blue)
            {
                int offset = (y * 64 + x) * 4;
                texture[offset] = blue;
                texture[offset + 2] = red;
                texture[offset + 3] = 255;
            }
            for (int y = 8; y < 16; y++)
                for (int x = 0; x < 8; x++) {
                    Pixel(8 + x, y, 255, 0);
                    Pixel(24 + x, y, 0, 255);
                    if (x < 2) {
                        Pixel(40 + x, y, 0, 0);
                        texture[(y * 64 + 40 + x) * 4 + 1] = 255;
                    }
                }
            var encoded = new PngBitmapEncoder();
            encoded.Frames.Add(BitmapFrame.Create(BitmapSource.Create(64, 64, 96, 96, PixelFormats.Bgra32, null, texture, 256)));
            using (var buffer = new MemoryStream()) {
                encoded.Save(buffer);
                var preview = Task.Run(() => Wardrobe.Render(buffer.ToArray(), true)).GetAwaiter().GetResult();
                int stride = preview.PixelWidth * 4;
                var pixels = new byte[stride * preview.PixelHeight];
                preview.CopyPixels(pixels, stride, 0);
                bool front = false, back = false, outer = false;
                for (int i = 0; i < pixels.Length; i += 4) {
                    int x = (i % stride) / 4;
                    front |= x < preview.PixelWidth / 2 && pixels[i + 2] > 220;
                    back |= x >= preview.PixelWidth / 2 && pixels[i] > 220;
                    outer |= x < preview.PixelWidth / 2 && pixels[i + 1] > 220;
                }
                Check(front && back && outer, "wardrobe renders both angles and transparent outer-layer details");
                var detail = new PageWardrobe(new Wardrobe.SkinItem { Name = "Wardrobe test", Preview = preview }, 0);
                Snapshot(detail, Path.Combine(root, "wardrobe-detail.png"), 810, 420);
            }
            Check(Wardrobe.Render(Png(64,32), false).PixelHeight == 280, "legacy skin renders with mirrored limbs");
            var wardrobePage = new PageWardrobe();
            Check(wardrobePage.Sidebar.Children.Count == 1 && wardrobePage.Sidebar.Width >= 145, "wardrobe uses a full-width native sidebar");
            var page=LittleSkinService.ParsePage(PageJson);Check(page.HasNext&&page.Entries.Single().Model=="alex"&&page.Entries[0].Likes==122865,"public metadata and cursor parsed");
            Check(PageDownloadSkin.ColumnCount(600)==2&&PageDownloadSkin.ColumnCount(760)==3&&PageDownloadSkin.ColumnCount(1000)==4,"responsive two/three/four column layout");
            LittleSkinService.ValidateSkin(Png());LittleSkinService.ValidateSkin(Png(64,32));Check(true,"both Java PNG dimensions accepted");
            Reject(()=>LittleSkinService.ValidateSkin(Png(128,128)),"HD skins cannot be uploaded to Java");Reject(()=>LittleSkinService.ValidateSkin(new byte[32]),"non-PNG rejected");
            var handler=new Handler{Root=root};using(var service=new LittleSkinService(handler)){
                service.ChangeCape("cape-fixture", "test-token", Uuid, CancellationToken.None, () => true).GetAwaiter().GetResult();
                Check(handler.LastCapeAction == HttpMethod.Put, "owned cape equips via Minecraft Services");
                service.ChangeCape(null, "test-token", Uuid, CancellationToken.None, () => true).GetAwaiter().GetResult();
                Check(handler.LastCapeAction == HttpMethod.Delete, "active cape can be removed");
                Reject(() => service.ChangeCape("unowned", "test-token", Uuid, CancellationToken.None, () => true).GetAwaiter().GetResult(), "unowned capes cannot be equipped");
                Check(handler.CapeChanges == 2, "cape mutations are restricted to the selected account");
                var backup=service.Apply(Entry(),"test-token",Uuid,root,CancellationToken.None).GetAwaiter().GetResult();
                Check(handler.Posts==1&&handler.BackupBeforePost,"old PNG and recovery metadata durable before mutation");
                Check(handler.Variant.Contains("slim")&&handler.Variant.Contains("skin.png"),"Alex uploads with slim multipart model");
                Check(File.ReadAllBytes(Path.Combine(backup,"previous.png")).SequenceEqual(Png()),"backup PNG preserved exactly");
                Check(!File.ReadAllText(Path.Combine(backup,"restore.json")).Contains("test-token"),"backup contains no bearer token");
                var before=handler.Requests;Reject(()=>service.Apply(Entry(),"",Uuid,root,CancellationToken.None).GetAwaiter().GetResult(),"offline request blocked");Check(handler.Requests==before,"offline gate makes no network request");
                handler.Tamper=true;Reject(()=>service.Apply(Entry(),"test-token",Uuid,root,CancellationToken.None).GetAwaiter().GetResult(),"skin checksum mismatch rejected");Check(handler.Posts==1,"corrupt download cannot mutate skin");handler.Tamper=false;
                handler.FailBackup=true;Reject(()=>service.Apply(Entry(),"test-token",Uuid,root,CancellationToken.None).GetAwaiter().GetResult(),"backup failure surfaced");Check(handler.Posts==1,"backup failure prevents upload");handler.FailBackup=false;
                handler.WrongAccount=true;Reject(()=>service.Apply(Entry(),"test-token",Uuid,root,CancellationToken.None).GetAwaiter().GetResult(),"profile mismatch rejected");Check(handler.Posts==1,"account mismatch prevents upload");handler.WrongAccount=false;
                Reject(()=>service.Apply(Entry(),"test-token",Uuid,root,CancellationToken.None,()=>false).GetAwaiter().GetResult(),"account switch before upload rejected");Check(handler.Posts==1,"account switch prevents mutation");
                handler.Unauthorized=true;Reject(()=>service.Apply(Entry(),"test-token",Uuid,root,CancellationToken.None).GetAwaiter().GetResult(),"expired login reported without retry loop");Check(handler.Posts==1,"unauthorized profile cannot mutate skin");handler.Unauthorized=false;
                handler.DefaultSkin=true;backup=service.Apply(Entry(),"test-token",Uuid,root,CancellationToken.None).GetAwaiter().GetResult();Check(JObject.Parse(File.ReadAllText(Path.Combine(backup,"restore.json")))["restoreDefault"].Value<bool>(),"default skin recovery state retained");
                using(var cts=new CancellationTokenSource()){cts.Cancel();Reject(()=>service.Search("","likes",1,cts.Token).GetAwaiter().GetResult(),"cancelled search aborts");}
                var tasks=Enumerable.Range(1,12).Select(i=>service.Image(i,false,CancellationToken.None)).ToArray();Task.WhenAll(tasks).GetAwaiter().GetResult();Check(handler.Peak<=4,"preview download concurrency bounded at four");
                before=handler.Requests;service.Image(1,false,CancellationToken.None).GetAwaiter().GetResult();Check(handler.Requests==before,"decoded previews cached");
            }
            byte[] livePreview=null;if(args.Contains("--live")){using(var live=new LittleSkinService()){var results=live.Search("","likes",1,CancellationToken.None).GetAwaiter().GetResult();Check(results.Entries.Count>0&&results.Entries[0].Id==15433,"live LittleSkin default favorites ordering");var entry=live.Details(results.Entries[0],CancellationToken.None).GetAwaiter().GetResult();var png=live.SkinFile(entry,CancellationToken.None).GetAwaiter().GetResult();LittleSkinService.ValidateSkin(png);Check(true,"live public skin metadata and raw Java PNG");Snapshot(new PageWardrobe(new Wardrobe.SkinItem { Name=entry.Name, Preview=Wardrobe.Render(png,entry.Model=="alex") },0),Path.Combine(root,"wardrobe-live-detail.png"),810,420);var preview=live.Image(entry.Id,false,CancellationToken.None).GetAwaiter().GetResult();var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(preview));using(var output=new MemoryStream()){encoder.Save(output);livePreview=output.ToArray();}Check(preview.PixelWidth>64,"live static front/back preview");var searched=live.Search("彩虹人","likes",1,CancellationToken.None).GetAwaiter().GetResult();Check(searched.Entries.Any(e=>e.Id==15433),"live name search");}}
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var priorConsent = Settings.Get<int>("SystemJimmResourceTermsVersion");
            try {
                Settings.Set("SystemJimmResourceTermsVersion", 0);
                Check(!JimmTerms.EnsureResourceTermsAccepted(() => 2), "decline blocks resource entry");
                Check(!JimmTerms.EnsureResourceTermsAccepted(() => 0), "dismissal leaves resource entry blocked");
                Check(Settings.Get<int>("SystemJimmResourceTermsVersion") == 0, "declining does not store consent");
                Check(JimmTerms.EnsureResourceTermsAccepted(() => 1), "explicit consent allows resource entry");
                Check(JimmTerms.EnsureResourceTermsAccepted(() => throw new Exception("already accepted")), "acceptance suppresses later prompts");
            } finally {
                Settings.Set("SystemJimmResourceTermsVersion", priorConsent);
            }
            var left=new PageDownloadLeft();Check(left.PageGet(FormMain.PageSubType.DownloadSkin) is PageDownloadSkin,"skin route resolves through resource navigation");var skinNav=left.GetType().GetMethod("ResourceNavItem",BindingFlags.Instance|BindingFlags.NonPublic);Check(ReferenceEquals(skinNav.Invoke(left,new object[]{FormMain.PageSubType.DownloadSkin}),left.FindName("ItemSkin")),"skin navigation tag matches public page enum");
            foreach (var name in new[] { "ItemWorld", "ItemPlugin", "ItemSkin" }) {
                var item = (MyListItem)left.FindName(name);
                Check(item.Buttons.Cast<MyIconButton>().Any(), name + " has a native hover refresh action");
            }
            var uiHandler=new Handler{Root=root,LivePreview=livePreview};using(var service=new LittleSkinService(uiHandler)){
                var browse=new PageDownloadSkin(service);browse.RefreshSkins();PumpUntil(()=>Field<UniformGrid>(browse,"Tiles").Children.Count==1);
                Snapshot(browse,Path.Combine(root,"skins-grid.png"),680,650);
                var detail=new PageSkinDetail(Entry(),service);detail.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));PumpUntil(()=>Field<Image>(detail,"Preview").Source!=null);
                var source = Field<MyComboBox>(browse, "SourceBox");
                Check(source.SelectedItem is MyComboBoxItem provider && (string)provider.Content == "LittleSkin", "LittleSkin is selected in the source menu");
                Check(Descendants(browse).OfType<MyCard>().Any(card => card.Title == "搜索皮肤"), "skin search filters are inside the resource-style card");
                Snapshot(detail,Path.Combine(root,"skin-detail.png"),1000,620);
                var preview = Field<Image>(detail, "Preview");
                double largeLimit = preview.MaxHeight;
                Snapshot(detail,Path.Combine(root,"skin-detail-minimum.png"),810,420, () => {
                    var bounds = preview.TransformToAncestor(detail).TransformBounds(new Rect(preview.RenderSize));
                    Check(preview.MaxHeight < largeLimit && bounds.Height > 0 && bounds.Bottom <= 420 &&
                        preview.Stretch == Stretch.Uniform, $"minimum-window detail fits the full proportional preview inside the viewport ({preview.MaxHeight}, {largeLimit}, {bounds}, {detail.ActualHeight})");
                });
                Check(Field<MyButton>(detail,"ApplyButton").GetType().Name=="MyButton","detail actions use native launcher controls");
                Console.WriteLine("ARTIFACTS "+root);
            }
            if(args.Contains("--live")){
                using(var live=new LittleSkinService()){
                    var browse=new PageDownloadSkin(live);browse.RefreshSkins();PumpUntil(()=>Field<bool>(browse,"HasResults"));
                    var tiles=Field<UniformGrid>(browse,"Tiles");Check(tiles.Children.Count>1,"live public grid contains multiple skins");
                    var image=Descendants(tiles.Children[0]).OfType<Image>().First();Check(image.Source!=null,"live grid static preview displayed");
                    Snapshot(browse,Path.Combine(root,"live-grid-two.png"),600,900);
                    Snapshot(browse,Path.Combine(root,"live-grid-four.png"),1050,900);
                    var entry=new LittleSkinEntry{Id=15433,Name="彩虹人【外国搬运】",Author="wacks",AuthorId=14674,Likes=122865,Model="alex"};
                    var detail=new PageSkinDetail(entry,live);detail.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));PumpUntil(()=>Field<Image>(detail,"Avatar").Source!=null);
                    Snapshot(detail,Path.Combine(root,"live-detail.png"),1000,620);
                    var installed=typeof(LauncherPresentation).GetField("Installed",BindingFlags.Static|BindingFlags.NonPublic);var oldInstalled=installed.GetValue(null);var oldLanguage=Settings.Get<string>("UiPresentationLanguage");
                    try{
                        installed.SetValue(null,true);Settings.Set("UiPresentationLanguage","en-US");LauncherPresentation.ApplyTree(detail);LauncherPresentation.ApplyTree(browse);
                        Check(Field<MyButton>(detail,"ApplyButton").Text=="Apply skin","detail uses English native button captions");
                        Check(((MyComboBoxItem)Field<MyComboBox>(browse,"SortBox").Items[0]).Content.ToString()=="Most favorites","sort choices localized in English");
                        Snapshot(detail,Path.Combine(root,"live-detail-en.png"),1000,620);
                        Settings.Set("UiPresentationLanguage","zh-CN");LauncherPresentation.ApplyTree(detail);Check(Field<MyButton>(detail,"ApplyButton").Text=="应用皮肤","native captions restore Chinese after language switch");
                    }finally{Settings.Set("UiPresentationLanguage",oldLanguage);installed.SetValue(null,oldInstalled);}

                }
            }
            var presentation=typeof(LauncherPresentation);foreach(var locale in new[]{"en-US","zh-CN","zh-TW"})Check(!string.IsNullOrWhiteSpace(LauncherPresentation.Translate("应用皮肤",locale)),"skin captions available in "+locale);
            Check(LauncherPresentation.Translate("资源","en-US")=="Resources","top-level Resources localized");
            Console.WriteLine("TOTAL "+checks);Environment.Exit(0);return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex.GetType().FullName+": "+ex.Message+"\n"+ex.StackTrace);if(ex.InnerException!=null)Console.Error.WriteLine(ex.InnerException.GetType().FullName+": "+ex.InnerException.Message);Environment.Exit(1);return 1;}
    }
}
