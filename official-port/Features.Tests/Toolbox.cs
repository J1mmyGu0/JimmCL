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
        VerifyCave(page,asm,check);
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
        if(preview){var surface=new Border{Background=Brushes.White,Child=page};surface.Measure(new Size(950,850));surface.Arrange(new Rect(0,0,950,850));surface.UpdateLayout();var bitmap=new RenderTargetBitmap(950,850,96,96,PixelFormats.Pbgra32);bitmap.Render(surface);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var output=File.Create("evidence/jimmcl-toolbox-preview.png"))encoder.Save(output);check(true,"toolbox page rendered offscreen using PCL controls");}
    }
    static void VerifyCave(FrameworkElement page,Assembly asm,Action<bool,string> check)
    {
        var label=(TextBlock)page.FindName("LabCave");
        var initial=label.Text;
        var click=page.GetType().GetMethod("CaveClick",Flags);
        var busy=page.GetType().GetField("CaveAnimating",Flags);
        var name=(string)page.GetType().GetField("CaveAnimationName",Flags).GetValue(page);
        var animation=asm.GetType("PCL.ModAnimation");
        var tick=animation.GetMethod("AniTimer",Flags);
        var lastTick=animation.GetField("AniLastTick",Flags);
        var previousTick=lastTick.GetValue(null);
        var args=new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,System.Windows.Input.MouseButton.Left);
        try
        {
            click.Invoke(page,new object[]{null,args});
            check((bool)busy.GetValue(page)&&label.Text==initial,"echo text waits for the first animation phase");
            lastTick.SetValue(null,Convert.ChangeType(1e14,lastTick.FieldType));
            for(int frame=0;frame<10;frame++)tick.Invoke(null,new object[]{16d});
            check((bool)busy.GetValue(page)&&label.Text==initial,"echo keeps prior text during flicker");
            for(int frame=0;frame<1600&&(bool)busy.GetValue(page);frame++)tick.Invoke(null,new object[]{16d});
            check(!(bool)busy.GetValue(page)&&label.Opacity==1&&label.Text!=initial&&!string.IsNullOrEmpty(label.Text),"echo reveals the new message and unlocks clicking");
            click.Invoke(page,new object[]{null,args});
            check((bool)busy.GetValue(page),"echo accepts another click after typing finishes");
        }
        finally
        {
            animation.GetMethod("AniStop",Flags).Invoke(null,new object[]{name});
            lastTick.SetValue(null,previousTick);
        }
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
