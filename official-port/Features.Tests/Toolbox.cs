using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static class Toolbox
{
    const BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    static object Call(Type t,string name,params object[] args)=>t.GetMethod(name,Flags).Invoke(null,args);
    static IEnumerable<DependencyObject> Nodes(DependencyObject root){yield return root;foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())foreach(var value in Nodes(child))yield return value;}
    public static void Run(Assembly asm,Action<bool,string> check,bool preview)
    {
        var service=asm.GetType("PCL.ToolboxServices");var page=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageOtherTest"));
        page.GetType().GetMethod("MeLoaded",Flags).Invoke(page,null);
        foreach(var name in new[]{"BtnJrrp","BtnMemory","BtnClear","BtnClick","BtnDownloadStart","BtnDownloadOpen"})check(page.FindName(name)?.GetType().Name=="MyButton","toolbox native button: "+name);
        check(!Nodes(page).OfType<TextBlock>().Any(t=>t.Text.Contains("开源内容中不包含")),"toolbox placeholder replaced by functional page");
        var messages=(string[])Call(service,"GetCaveMessages");check(messages.Length>=700&&messages.All(s=>!string.IsNullOrWhiteSpace(s)),"original PCL echo corpus restored with attribution");
        var livePage=asm.GetType("PCL.PageOtherTest");
        check(!string.IsNullOrWhiteSpace((string)Call(livePage,"GetRandomCave"))&&!((string)Call(livePage,"GetRandomPresetHint")).Contains("开源内容中不包含"),"live echo and launch hint consumers return restored content");
        var day=new DateTime(2026,12,14);int fortune=(int)Call(service,"Fortune",day,"synthetic-test-user");
        check(fortune>=0&&fortune<=100&&fortune==(int)Call(service,"Fortune",day.AddHours(15),"synthetic-test-user"),"daily fortune stable within one day and within 0-100");
        var culture=Thread.CurrentThread.CurrentCulture;try{Thread.CurrentThread.CurrentCulture=new System.Globalization.CultureInfo("ar-SA");check((int)Call(service,"Fortune",day,"synthetic-test-user")==fortune,"daily fortune independent of selected regional format");}finally{Thread.CurrentThread.CurrentCulture=culture;}
        string folder=Path.GetFullPath(Path.Combine("evidence","toolbox-"+Guid.NewGuid().ToString("N")));Directory.CreateDirectory(folder);
        string hints=Path.Combine(folder,"hints.txt");File.WriteAllText(hints,"\r\n  \r\nMy custom hint\r\n",new UTF8Encoding(true));check((string)Call(service,"GetHintFromFile",hints)=="My custom hint","custom hints load from UTF-8 file and ignore blank lines");
        check((string)Call(service,"SuggestedFileName","https://example.invalid/a/test%20file.zip?token=synthetic")=="test file.zip","download filename excludes query data");
        foreach(string bad in new[]{"../save.dat","CON","nested/file.txt","C:\\outside.txt"}){
            bool rejected=false;try{Call(service,"CreateDownload","https://example.invalid/file",bad,folder);}catch(TargetInvocationException e){rejected=e.InnerException is ArgumentException;}check(rejected,"unsafe custom download filename rejected");
        }
        foreach(string bad in new[]{"file:///C:/a","ftp://example.invalid/a","not-a-url"}){
            bool rejected=false;try{Call(service,"CreateDownload",bad,"ok.bin",folder);}catch(TargetInvocationException e){rejected=e.InnerException is ArgumentException;}check(rejected,"non-HTTP download rejected");
        }
        Cleanup(service,folder,check);
        var operations=new List<int>();bool restored=false;
        Func<Action> acquire=()=>()=>restored=true;
        Call(service,"RunMemoryOperations",acquire,new Action<int>(operations.Add));
        check(restored&&operations.SequenceEqual(new[]{2,3,4}),"memory workflow runs original operations and restores privilege scope");
        restored=false;operations.Clear();bool failed=false;try{Call(service,"RunMemoryOperations",acquire,new Action<int>(i=>{operations.Add(i);if(i==3)throw new IOException("synthetic native failure");}));}catch(TargetInvocationException){failed=true;}
        check(failed&&restored&&operations.SequenceEqual(new[]{2,3}),"memory workflow restores privilege scope after native failure");
        if(!(bool)Call(service,"IsAdministrator")){bool denied=false;try{Call(service,"OptimizeSystemMemory");}catch(TargetInvocationException e){denied=e.InnerException is UnauthorizedAccessException;}check(denied,"non-admin memory path stops before native operations");}
        var target=new Border();var transform=new TranslateTransform(3,4);target.RenderTransform=transform;target.RenderTransformOrigin=new Point(.2,.3);
        for(int i=0;i<5;i++){var restore=(Action)Call(service,"ApplySurprise",target,i);restore();restore();check(ReferenceEquals(target.RenderTransform,transform)&&target.RenderTransformOrigin==new Point(.2,.3),"easter egg restores original UI transform");}
        Download(service,folder,check);
        check(!Nodes((FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageOtherAbout"))).Any(n=>n.GetType().Name=="MyCard"&&(string)n.GetType().GetProperty("Title").GetValue(n)=="法律信息"),"requested legal information card removed");
        var cavePage=asm.GetType("PCL.PageOtherTest");var cave=(FrameworkElement)Activator.CreateInstance(cavePage);var caveAni=(Array)cavePage.GetMethod("CaveAnimation",Flags).Invoke(cave,null);
        Func<object,string,object> field=(o,n)=>o.GetType().GetField(n,Flags).GetValue(o);Func<object,string> ename=v=>v.GetType().IsEnum?Enum.GetName(v.GetType(),v):v.ToString();
        check(caveAni.Length==14,"echo typing animation has 14 steps");
        double[] expect={-1,1,-1,0.9,-1,0.8,-1,0.7,-1,0.5,-1};int[] delays={0,30,70,85,125,145,165,195,210,235,250};
        bool opOk=true;for(int i=0;i<11;i++){var a=caveAni.GetValue(i);if(ename(field(a,"TypeMain"))!="Number"||ename(field(a,"TypeSub"))!="Opacity"||(int)field(a,"TimeTotal")!=5||(double)field(a,"Value")!=expect[i]||(double)field(a,"TimeFinished")!=-delays[i])opOk=false;}
        check(opOk,"echo typing flickers through 11 opacity steps with original PCL timing");
        var settle=caveAni.GetValue(11);check(ename(field(settle,"TypeMain"))=="Number"&&ename(field(settle,"TypeSub"))=="Opacity"&&(double)field(settle,"Value")==1&&(bool)field(settle,"IsAfter")&&(double)field(settle,"TimeFinished")==-400,"echo typing settles to opaque at 400 ms after previous steps");
        var type=caveAni.GetValue(12);check(ename(field(type,"TypeMain"))=="TextAppear"&&!((bool)field(type,"IsAfter"))&&(double)field(type,"TimeFinished")==-400,"echo typing types the new text at 60 ms per character after 400 ms delay");
        var code=caveAni.GetValue(13);check(ename(field(code,"TypeMain"))=="Code"&&(bool)field(code,"IsAfter"),"echo typing re-enables the card after the animation");
        check(page.FindName("BtnCave")==null&&page.FindName("CopyCave")==null,"echo card keeps the copy button removed");
        check((bool)field(cave,"IsCaveEnabled")==true,"echo card starts enabled");
        var clickArgs=new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,System.Windows.Input.MouseButton.Left);
        cavePage.GetMethod("CaveClick",Flags).Invoke(cave,new object[]{null,clickArgs});
        ((IDictionary)asm.GetType("PCL.ModAnimation").GetField("AniGroups",Flags).GetValue(null)).Remove("Cave");
        check((bool)field(cave,"IsCaveEnabled")==false&&(string)cave.FindName("LabCave").GetType().GetProperty("Text").GetValue(cave.FindName("LabCave"),null)=="点击这里查看原版 PCL 作者与网友们的回声洞留言。","echo click locks the card and restores the hint text while typing plays");
        if(preview){var surface=new Border{Background=Brushes.White,Child=page};surface.Measure(new Size(950,850));surface.Arrange(new Rect(0,0,950,850));surface.UpdateLayout();var bitmap=new RenderTargetBitmap(950,850,96,96,PixelFormats.Pbgra32);bitmap.Render(surface);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var output=File.Create("evidence/jimmcl-toolbox-preview.png"))encoder.Save(output);check(true,"toolbox page rendered offscreen using PCL controls");}
    }
    static void Cleanup(Type service,string folder,Action<bool,string> check)
    {
        string game=Path.Combine(folder,"game"),cache=Path.Combine(folder,"cache"),stash=Path.Combine(folder,"recycled");Directory.CreateDirectory(game);Directory.CreateDirectory(cache);Directory.CreateDirectory(stash);
        Action<string,string> Write=(p,s)=>{Directory.CreateDirectory(Path.GetDirectoryName(p));File.WriteAllText(p,s);};
        string[] removable={"logs/latest.log","versions/Demo/crash-reports/crash.txt","hs_err_pid123.log","versions/Demo/.mixin.out/Example.class"};
        foreach(string p in removable)Write(Path.Combine(game,p),"old diagnostics");
        string[] preserved={"saves/World/region/r.0.0.mca","mods/example.jar","config/options.json","screenshots/photo.png","PCL/Setup.ini","logs/accounts.json","logs/saves/world/level.dat","notes.txt"};
        foreach(string p in preserved)Write(Path.Combine(game,p),"keep exact bytes");
        Write(Path.Combine(cache,"Download/temporary.part"),"cache");Write(Path.Combine(cache,"Cache/Uuid/account.ini"),"keep-account-cache");
        File.SetLastWriteTimeUtc(Path.Combine(cache,"Download/temporary.part"),DateTime.UtcNow.AddDays(-2));
        Write(Path.Combine(cache,"Download/recent.part"),"recent-other-process-cache");
        var plan=(IList)Call(service,"BuildCleanupPlan",new[]{game},cache);
        check(plan.Count==removable.Length+1,"cleanup plan includes only known diagnostics and download cache");
        Write(Path.Combine(game,"logs/latest.log"),"new game log written after preview");
        var locked=new FileStream(Path.Combine(game,"hs_err_pid123.log"),FileMode.Open,FileAccess.Read,FileShare.None);
        long moved;try{moved=(long)Call(service,"ExecuteCleanup",plan,new Action<string>(p=>File.Move(p,Path.Combine(stash,Guid.NewGuid().ToString("N")))));}finally{locked.Dispose();}
        check(moved>0&&Directory.GetFiles(stash).Length==3,"cleanup executes isolated plan and skips changed or occupied files");
        check(preserved.All(p=>File.ReadAllText(Path.Combine(game,p))=="keep exact bytes")&&File.Exists(Path.Combine(cache,"Cache/Uuid/account.ini"))&&File.Exists(Path.Combine(cache,"Download/recent.part")),"cleanup preserves saves, mods, configuration, screenshots, recent cache and account data");
        check(File.ReadAllText(Path.Combine(game,"logs/latest.log")).Contains("after preview")&&File.Exists(Path.Combine(game,"hs_err_pid123.log")),"preview races and real file locks prevent deletion");
        check(!(bool)Call(service,"IsSafeChild",game,Path.Combine(folder,"outside.log"))&&!(bool)Call(service,"IsSafeChild",Path.GetPathRoot(game),game),"cleanup rejects outside-root paths and drive roots");
        var junctionRoot=Path.GetFullPath("evidence/toolbox-junction/root");var linked=Path.Combine(junctionRoot,"versions/Junction/private.log");
        check(File.Exists(linked)&&!(bool)Call(service,"IsSafeChild",junctionRoot,linked),"cleanup does not follow Windows directory junctions");
    }
    static void Download(Type service,string folder,Action<bool,string> check)
    {
        var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();int port=((IPEndPoint)listener.LocalEndpoint).Port;bool stopped=false;
        var bytes=Enumerable.Range(0,8192).Select(i=>(byte)(i%251)).ToArray();
        var server=Task.Run(()=>{try{while(!stopped)using(var client=listener.AcceptTcpClient()){client.ReceiveTimeout=5000;var stream=client.GetStream();var request=new StringBuilder();while(!request.ToString().EndsWith("\r\n\r\n")){int b=stream.ReadByte();if(b<0)break;request.Append((char)b);if(request.Length>65536)throw new IOException();}string text=request.ToString();bool head=text.StartsWith("HEAD ");var range=System.Text.RegularExpressions.Regex.Match(text,@"(?im)^Range:\s*bytes=(\d+)-(\d*)");int from=range.Success?int.Parse(range.Groups[1].Value):0;int to=range.Success&&range.Groups[2].Length>0?int.Parse(range.Groups[2].Value):bytes.Length-1;string header="HTTP/1.1 "+(range.Success?"206 Partial Content":"200 OK")+"\r\nContent-Length: "+(to-from+1)+"\r\nAccept-Ranges: bytes\r\nConnection: close\r\n"+(range.Success?"Content-Range: bytes "+from+"-"+to+"/"+bytes.Length+"\r\n":"")+"\r\n";var data=Encoding.ASCII.GetBytes(header);stream.Write(data,0,data.Length);if(!head)stream.Write(bytes,from,to-from+1);}}catch(SocketException){if(!stopped)throw;}});
        try{var download=Call(service,"CreateDownload","http://127.0.0.1:"+port+"/payload.bin","payload.bin",folder);download.GetType().GetMethod("Start").Invoke(download,new object[]{null,false});var watch=System.Diagnostics.Stopwatch.StartNew();string state;do{state=download.GetType().GetProperty("State").GetValue(download).ToString();if(state!="Loading")break;Thread.Sleep(30);}while(watch.Elapsed<TimeSpan.FromSeconds(30));if(state!="Finished")throw new Exception("Toolbox downloader state: "+state);check(File.ReadAllBytes(Path.Combine(folder,"payload.bin")).SequenceEqual(bytes),"production custom download uses PCL engine with exact HTTP payload");}
        finally{stopped=true;listener.Stop();server.GetAwaiter().GetResult();}
    }
}
