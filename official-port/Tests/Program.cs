using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Windows;
using Newtonsoft.Json.Linq;
using PCL;

class Program
{
    const BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static;
    static int checks;
    static void Check(bool value,string label){if(!value)throw new Exception("FAIL: "+label);checks++;Console.WriteLine("PASS: "+label);}
    static T Credential<T>(Type type,string name)
    {
        var field=type.GetField(name,Flags);if(field!=null)return (T)field.GetValue(null);
        return (T)type.GetProperty(name,Flags).GetValue(null);
    }
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            MeloongCore.Main.Init("PCLThemePortV2Tests");
            var app=(System.Windows.Application)Activator.CreateInstance(typeof(PCL.Application),true);
            typeof(PCL.Application).GetMethod("InitializeComponent").Invoke(app,null);

            var startup=typeof(PCL.Application).GetMethod("Application_Startup",BindingFlags.Instance|BindingFlags.NonPublic);
            app.Startup-=(StartupEventHandler)Delegate.CreateDelegate(typeof(StartupEventHandler),app,startup);
            var secret=typeof(FormMain).Assembly.GetType("PCL.ModSecret",true);
            var refresh=secret.GetMethod("ThemeRefresh",Flags);
            int[,] palettes={{0,210},{1,225},{2,225},{3,225},{4,225},{5,225},{6,225},{7,225},{8,225},{9,225},{10,225},{11,225},{13,225},{42,225}};
            for(int i=0;i<palettes.GetLength(0);i++){
                refresh.Invoke(null,new object[]{palettes[i,0]});
                Check((int)secret.GetField("ColorHue",Flags).GetValue(null)==palettes[i,1],"palette "+palettes[i,0]);
            }
            Settings.Set("UiLauncherHue",317);Settings.Set("UiLauncherSat",63);Settings.Set("UiLauncherLight",27);Settings.Set("UiLauncherDelta",155);
            refresh.Invoke(null,new object[]{14});
            Check((int)secret.GetField("ThemeNow",Flags).GetValue(null)==42,"custom palette falls back to Christmas Eve");
            refresh.Invoke(null,new object[]{12});int hue=(int)secret.GetField("ColorHue",Flags).GetValue(null);
            refresh.Invoke(null,new object[]{-1});
            Check((int)secret.GetField("ColorHue",Flags).GetValue(null)==225,"animated palette cannot bypass blue-only policy");
            var page=new PageSetupUI();ThemePort.Themes.ApplyUi(page);
            Check(((UIElement)page.FindName("PanLauncherHide")).Visibility==Visibility.Collapsed,"theme overlay hidden");
            Check(!((FrameworkElement)page.FindName("RadioLauncherTheme14")).IsEnabled,"custom theme disabled");
            var left=new PageDownloadLeft();
            var install=left.FindName("ItemInstall") as FrameworkElement;
            Check(install!=null && install.Visibility==Visibility.Visible,"original game download navigation visible");
            if(args.Length>0 && args[0]=="--ui"){
                var installPage=new PageDownloadInstall();
                Check(installPage.FindName("LoadMinecraft")!=null,"download page initializes without closed-download error");
                Console.WriteLine("TOTAL UI PASS: "+checks);app.Shutdown();Environment.Exit(0);return 0;
            }
            // Use the preserved client configuration only for its original services.
            // Never print credentials or device/user codes, and do not authenticate an account.
            string clientId=Credential<string>(secret,"OAuthClientId");
            Check(!string.IsNullOrWhiteSpace(clientId),"Microsoft client ID is configured");
            using(var client=new HttpClient()){
                client.Timeout=TimeSpan.FromSeconds(40);
                using(var response=client.PostAsync("https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode",new FormUrlEncodedContent(new Dictionary<string,string>{{"client_id",clientId},{"scope","XboxLive.signin offline_access"}})).GetAwaiter().GetResult()){
                    var body=JObject.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
                    Check(response.IsSuccessStatusCode && body["device_code"]!=null && body["user_code"]!=null,"Microsoft device authorization endpoint accepts configured client");
                }
                var request=new HttpRequestMessage(HttpMethod.Get,"https://api.curseforge.com/v1/mods/search?gameId=432&searchFilter=sodium&pageSize=1");
                var signer=secret.GetMethod("SecretHeadersSign",Flags);
                object[] signArgs={request.RequestUri.ToString(),request,false};signer.Invoke(null,signArgs);request=(HttpRequestMessage)signArgs[1];
                Check(request.Headers.Contains("x-api-key"),"CurseForge API header is configured");
                using(var response=client.SendAsync(request).GetAwaiter().GetResult()){
                    var body=JObject.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
                    Check(response.IsSuccessStatusCode && body["data"] is JArray && ((JArray)body["data"]).Count>0,"CurseForge authenticated resource search succeeds");
                }
            }
            // Exercise the launcher's own version list and download engine in the test directory.
            Settings.Set("ToolDownloadVersion",1);
            var loader=ModDownload.DlClientListLoader;
            loader.Start("",true);
            var timeout=DateTime.UtcNow.AddSeconds(100);
            while(loader.State==ModBase.LoadState.Loading && DateTime.UtcNow<timeout)Thread.Sleep(100);
            Check(loader.State==ModBase.LoadState.Finished,"PCL version list loader finishes");
            var version=loader.Output.Value["versions"].First(v=>(string)v["id"]=="1.12.2");
            string json;
            using(var client=new HttpClient())json=client.GetStringAsync((string)version["url"]).GetAwaiter().GetResult();
            var manifest=JObject.Parse(json);
            var download=manifest["downloads"]["client"];
            string target=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"download-check","1.12.2.jar");
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            var file=new ModNet.NetFile(new[]{(string)download["url"]},target,new MeloongCore.FileChecker{ActualSize=(long)download["size"],Hash=(string)download["sha1"]});
            var task=new ModNet.LoaderDownload("后台验证 Minecraft 下载",new List<ModNet.NetFile>{file});
            task.Start();timeout=DateTime.UtcNow.AddSeconds(150);
            while(task.State==ModBase.LoadState.Loading && DateTime.UtcNow<timeout)Thread.Sleep(100);
            Check(task.State==ModBase.LoadState.Finished,"PCL downloads Minecraft client file");
            using(var stream=File.OpenRead(target))using(var sha=SHA1.Create())Check(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").Equals((string)download["sha1"],StringComparison.OrdinalIgnoreCase),"downloaded client matches Mojang SHA-1");
            Console.WriteLine("TOTAL PASS: "+checks);
            app.Shutdown();Environment.Exit(0);return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex.GetType().Name+": "+ex.Message);Environment.Exit(1);return 1;}
    }
}
