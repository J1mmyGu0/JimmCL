using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Reflection;
using System.Diagnostics;
using Newtonsoft.Json.Linq;

static class UpdateChecks
{
    const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    sealed class Fake:HttpMessageHandler {readonly byte[] bytes;public Fake(byte[] data){bytes=data;}protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(bytes)});}
    sealed class Routing:HttpMessageHandler
    {
        readonly Func<HttpRequestMessage,HttpResponseMessage> reply;
        public Routing(Func<HttpRequestMessage,HttpResponseMessage> reply){this.reply=reply;}
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)=>Task.FromResult(reply(request));
    }
    sealed class StallingStream:Stream
    {
        readonly byte[] data;readonly int firstChunk;int position;
        public StallingStream(byte[] data,int firstChunk){this.data=data;this.firstChunk=firstChunk;}
        public override bool CanRead=>true;
        public override bool CanSeek=>false;
        public override bool CanWrite=>false;
        public override long Length=>throw new NotSupportedException();
        public override long Position{get=>throw new NotSupportedException();set=>throw new NotSupportedException();}
        public override void Flush(){}
        public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
        public override void SetLength(long value)=>throw new NotSupportedException();
        public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
        public override int Read(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
        async Task<int> WaitAsync(CancellationToken token){await Task.Delay(Timeout.Infinite,token).ConfigureAwait(false);return 0;}
        public override Task<int> ReadAsync(byte[] buffer,int offset,int count,CancellationToken token)
        {
            if(position==0&&count>0){
                int length=Math.Min(Math.Min(firstChunk,count),data.Length);
                Array.Copy(data,position,buffer,offset,length);position+=length;return Task.FromResult(length);
            }
            return WaitAsync(token);
        }
    }
    public static void Run(Assembly asm,Action<bool,string> check){
        var runtime=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="PCL.ThemePort.Embedded.Runtime");var updater=runtime.GetType("ThemePort.AutoUpdater");
        var candidateType=updater.GetNestedType("Candidate");var parse=updater.GetMethod("ParseCandidate");var hash=updater.GetMethod("HashFile");
        string root=Path.GetFullPath("evidence/updater/"+Guid.NewGuid().ToString("N")+"/路径 with ' quote");Directory.CreateDirectory(root);
        byte[] payload=new byte[1048576];new Random(109).NextBytes(payload);payload[0]=77;payload[1]=90;
        string expectedFile=Path.Combine(root,"expected.bin");File.WriteAllBytes(expectedFile,payload);string digest=(string)hash.Invoke(null,new object[]{expectedFile});
        JObject Release(string tag="v1.3.008",string host="github.com") => new JObject {
            ["tag_name"]=tag,
            ["html_url"]=host=="github.com" ? $"https://github.com/J1mmyGu0/JimmCL/releases/tag/{tag}" : null,
            ["assets"]=new JArray(new JObject {
                ["name"]=$"JimmCL-{tag}.exe",
                ["browser_download_url"]=$"https://{host}/J1mmyGu0/JimmCL/releases/download/{tag}/JimmCL-{tag}.exe",
                ["size"]=payload.Length, ["digest"]="sha256:"+digest
            })
        };
        foreach(string host in new[]{"github.com","gitcode.com"}){
            object Candidate(string tag)=>parse.Invoke(null,new object[]{Release(tag,host).ToString()});
            check(Candidate("v1.3.0")==null && Candidate("v1.3.006")==null && Candidate("v1.3.007")==null &&
                  Candidate("v1.3.007b")==null && Candidate("v1.3.008b")==null && Candidate("v1.3.1-beta")==null,
                  "updater ignores older, parent, letter-suffixed fork and non-stable versions on "+host);
            foreach(string tag in new[]{"v1.3.008","v1.3.1"}){
                var next=Candidate(tag);
                check(next!=null && (string)candidateType.GetField("Version").GetValue(next)==tag &&
                      ((string)candidateType.GetField("Url").GetValue(next)).EndsWith("/JimmCL-"+tag+".exe",StringComparison.Ordinal),
                      "updater preserves the exact newer tag and asset on "+host+" "+tag);
            }
        }
        var valid=Release();var candidate=parse.Invoke(null,new object[]{valid.ToString()});check(candidate!=null,"updater selects a newer standalone EXE and GitHub SHA-256 digest");
        check((bool)updater.GetMethod("PreferGitCode").Invoke(null,new object[]{"CN"}) && !(bool)updater.GetMethod("PreferGitCode").Invoke(null,new object[]{"US"}),"China selects GitCode and overseas selects GitHub");
        var sourceOrder=updater.GetMethod("Sources",BindingFlags.NonPublic | BindingFlags.Static);
        var sourceEnum=sourceOrder.GetParameters()[0].ParameterType;
        string Order(string name,bool domestic)=>string.Join(",",((Array)sourceOrder.Invoke(null,new[]{Enum.Parse(sourceEnum,name),(object)domestic})).Cast<object>());
        check(Order("Automatic",true)=="GitCode,GitHub" && Order("Automatic",false)=="GitHub,GitCode" &&
              Order("GitHub",true)=="GitHub" && Order("GitCode",false)=="GitCode",
              "automatic detection chooses regional priority and pinned sources never fall back");
        const string notes = "Update dialogs show release notes.\r\n\r\n简体：显示更新内容\r\n\r\n繁體：顯示更新內容\r\n\r\nRemoved Herobrine. / 移除了 Herobrine";
        valid["body"] = notes;
        candidate = parse.Invoke(null, new object[] { valid.ToString() });
        check((string)candidateType.GetField("Notes").GetValue(candidate) == notes, "release metadata carries update notes");
        var select = updater.GetMethod("SelectReleaseNotes", BindingFlags.NonPublic | BindingFlags.Static);
        string NotesFor(string body, string lang) => (string)select.Invoke(null, new object[] { body, lang });
        check(NotesFor(notes, "en-US") == "Update dialogs show release notes." &&
              NotesFor(notes, "zh-CN") == "显示更新内容" && NotesFor(notes, "zh-TW") == "顯示更新內容",
              "each launcher language gets the matching release notes section");
        check(NotesFor(null, "en-US") == null && NotesFor(new string('a', 1000), "en-US").Length <= 721,
              "missing notes and oversized notes have safe dialog handling");
        var embedded = updater.GetMethod("EmbeddedNotes", BindingFlags.NonPublic | BindingFlags.Static);
        string version = (string)runtime.GetType("ThemePort.Customization").GetField("CurrentTag").GetRawConstantValue();
        string installedNotes = (string)embedded.Invoke(null, new object[] { version });
        if (installedNotes == null && version == "v1.3.007b")
            installedNotes = (string)embedded.Invoke(null, new object[] { "v1.3.007" });
        check(NotesFor(installedNotes, "en-US")?.Contains("expandable Minecraft version card") == true &&
              NotesFor(installedNotes, "zh-CN")?.Contains("Horizon 历史版本也回来了") == true &&
              NotesFor(installedNotes, "zh-TW")?.Contains("Horizon 歷史版本也回來了") == true &&
              installedNotes.Contains("Removed Herobrine.") &&
              embedded.Invoke(null, new object[] { "v0.0.0" }) == null,
              "fork preview retains embedded parent release notes without a network request until release metadata is updated");
        bool Rejected(JObject json){try{parse.Invoke(null,new object[]{json.ToString()});return false;}catch(TargetInvocationException){return true;}}
        var bad=Release();bad["assets"][0]["digest"]="sha256:bad";check(Rejected(bad),"updater rejects missing or invalid checksums");
        bad=Release();bad["assets"][0]["browser_download_url"]="https://example.invalid/JimmCL.exe";check(Rejected(bad),"updater rejects untrusted attachment destinations");
        bad=Release();bad["prerelease"]=true;check(parse.Invoke(null,new object[]{bad.ToString()})==null,"silent updater does not install previews");
        string staged=Path.Combine(root,"staged.exe");
        using(var client=new HttpClient(new Fake(payload)))((Task)updater.GetMethod("Download").Invoke(null,new object[]{candidate,client,staged})).GetAwaiter().GetResult();
        check((string)hash.Invoke(null,new object[]{staged})==digest,"downloaded update matches exact expected bytes");
        var damaged=(byte[])payload.Clone();damaged[100]^=1;string corrupt=Path.Combine(root,"corrupt.exe");bool failed=false;
        using(var client=new HttpClient(new Fake(damaged))){try{((Task)updater.GetMethod("Download").Invoke(null,new object[]{candidate,client,corrupt})).GetAwaiter().GetResult();}catch{failed=true;}}
        check(failed&&!File.Exists(corrupt),"corrupted download is rejected and removed");
        string target=Path.Combine(root,"Renamed Launcher.exe"),backup=Path.Combine(root,"previous.exe");File.WriteAllText(target,"old isolated launcher fixture");string old=(string)hash.Invoke(null,new object[]{target});
        string ps=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),@"WindowsPowerShell\v1.0\powershell.exe");
        using(var owner=Process.Start(new ProcessStartInfo(ps,"-NoProfile -NonInteractive -Command \"Start-Sleep -Milliseconds 700\""){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden})){
            var script=(string)updater.GetMethod("InstallerScript").Invoke(null,new object[]{staged,target,backup,old,digest,owner.Id,owner.StartTime.ToUniversalTime().Ticks});
            string path=Path.Combine(root,"install.ps1");File.WriteAllText(path,script,new System.Text.UTF8Encoding(true));
            using(var installer=Process.Start(new ProcessStartInfo(ps,"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \""+path+"\""){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden})){
                if(!installer.WaitForExit(15000)){installer.Kill();throw new Exception("Isolated update helper timeout");}
                check(installer.ExitCode==0,"hidden production update helper waits for owner and exits successfully");
            }
            check(owner.HasExited&&(string)hash.Invoke(null,new object[]{target})==digest&&File.ReadAllText(backup)=="old isolated launcher fixture","atomic update supports renamed EXEs, Unicode/spaces/quotes, and preserves rollback copy");
            check(!File.Exists(path)&&!File.Exists(staged),"successful updater cleans its owned staged files");
        }
        File.WriteAllBytes(staged,payload);File.WriteAllText(target,"a concurrent newer installation");string newer=(string)hash.Invoke(null,new object[]{target});
        string retry=Path.Combine(root,"stale.ps1");File.WriteAllText(retry,(string)updater.GetMethod("InstallerScript").Invoke(null,new object[]{staged,target,backup,old,digest,int.MaxValue,0L}),new System.Text.UTF8Encoding(true));
        using(var installer=Process.Start(new ProcessStartInfo(ps,"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \""+retry+"\""){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden})){
            if(!installer.WaitForExit(15000)){installer.Kill();throw new Exception("Stale helper timeout");}
            check(installer.ExitCode!=0&&(string)hash.Invoke(null,new object[]{target})==newer,"stale helper cannot overwrite a concurrent installation");
        }
        check((string)asm.GetType("PCL.Settings").GetMethod("GetDefault").Invoke(null,new object[]{"SystemJimmUpdateMode"})=="0","new update policy defaults to background download and install after exit");
        string progressPath=Path.Combine(root,"progress.exe");var seenProgress=new List<long>();
        using(var client=new HttpClient(new Routing(request=>new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(payload)})))
        {
            var core=updater.GetMethod("DownloadCore",BindingFlags.NonPublic|BindingFlags.Static);
            ((Task)core.Invoke(null,new object[]{candidate,client,progressPath,new Action<long>(seenProgress.Add),CancellationToken.None})).GetAwaiter().GetResult();
            check(File.Exists(progressPath)&&(string)hash.Invoke(null,new object[]{progressPath})==digest&&seenProgress.Count>0&&seenProgress.Last()==payload.Length,
                  "tracked self-update download reports byte progress up to the verified payload size");
        }
        string canceledPath=Path.Combine(root,"canceled.exe");var canceledProgress=new List<long>();
        using(var cancel=new CancellationTokenSource())
        using(var client=new HttpClient(new Routing(request=>new HttpResponseMessage(HttpStatusCode.OK){Content=new StreamContent(new StallingStream(payload,32768))})))
        {
            var core=updater.GetMethod("DownloadCore",BindingFlags.NonPublic|BindingFlags.Static);
            bool canceled=false;
            try{((Task)core.Invoke(null,new object[]{candidate,client,canceledPath,new Action<long>(bytes=>{canceledProgress.Add(bytes);cancel.Cancel();}),cancel.Token})).GetAwaiter().GetResult();}
            catch(OperationCanceledException){canceled=true;}
            check(canceled&&canceledProgress.Count==1&&canceledProgress[0]==32768&&!File.Exists(canceledPath),
                  "an in-flight update download stops on cancellation and removes its partial file");
        }
        using(var client=new HttpClient(new Routing(request=>request.RequestUri.Host=="github.com"
            ?new HttpResponseMessage(HttpStatusCode.InternalServerError){Content=new StringContent("mirror required")}
            :new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(payload)})))
        {
            string fallbackPath=Path.Combine(root,"fallback.exe");var fallbackProgress=new List<long>();
            var fallback=updater.GetMethod("DownloadWithFallback",BindingFlags.NonPublic|BindingFlags.Static);
            ((Task)fallback.Invoke(null,new object[]{candidate,client,fallbackPath,Enum.Parse(sourceEnum,"Automatic"),new Action<long>(fallbackProgress.Add),CancellationToken.None})).GetAwaiter().GetResult();
            check(File.Exists(fallbackPath)&&(string)hash.Invoke(null,new object[]{fallbackPath})==digest&&fallbackProgress.First()==0&&fallbackProgress.Last()==payload.Length,
                  "automatic mirror fallback restarts task progress and still verifies the downloaded update");
        }
        using(var main=new IsolatedMainHost(asm))
        {
            var modLoader=asm.GetType("PCL.ModLoader");
            var taskbar=(System.Collections.IEnumerable)modLoader.GetField("LoaderTaskbar",F).GetValue(null);
            List<object> Entries()=>taskbar.Cast<object>().ToList();
            bool HasDownloading()=>(bool)asm.GetType("PCL.ModNet").GetMethod("HasDownloadingTask",F).Invoke(null,new object[]{false});
            void RefreshProgress()=>modLoader.GetMethod("LoaderTaskbarProgressRefresh",F).Invoke(null,null);
            var form=asm.GetType("PCL.ModMain").GetField("FrmMain",F).GetValue(null);
            var button=form.GetType().GetProperty("BtnExtraDownload",F).GetValue(form);
            double ButtonProgress()=>Convert.ToDouble(button.GetType().GetProperty("Progress",F).GetValue(button));
            bool ShowCheck()=>(bool)form.GetType().GetMethod("BtnExtraDownload_ShowCheck",F).Invoke(form,null);
            var bridgeType=updater.GetNestedType("UpdateTaskBridge",BindingFlags.NonPublic);
            object[] NewTask(string title,string detail)
            {
                var before=Entries();
                var bridge=bridgeType.GetMethod("TryStart",F).Invoke(null,new object[]{title,detail,(long)payload.Length});
                check(bridge!=null,"self-update download creates a taskbar bridge entry");
                var entry=Entries().Except(before).Single();
                return new object[]{bridge,entry};
            }
            object ItemOf(object entry)=>((System.Collections.IEnumerable)entry.GetType().GetField("Loaders",F).GetValue(entry)).Cast<object>().Single();
            object StateOf(object value)=>value.GetType().GetProperty("State",F).GetValue(value);
            object[] started=NewTask("软件更新","正在后台下载 JimmCL v1.3.008 更新……");var bridge=started[0];var entry=started[1];var item=ItemOf(entry);
            check((string)entry.GetType().GetField("Name",F).GetValue(entry)=="软件更新"&&
                  (string)item.GetType().GetField("Name",F).GetValue(item)=="正在后台下载 JimmCL v1.3.008 更新……"&&
                  (int)StateOf(entry)==1&&(int)StateOf(item)==1,
                  "active self-update download is listed in task manager as an ordinary loading task");
            check(HasDownloading()&&ShowCheck(),"download floating button is shown while the self-update is downloading");
            bridgeType.GetMethod("Report",F).Invoke(bridge,new object[]{(long)(payload.Length/2)});
            check(Math.Abs(Convert.ToDouble(item.GetType().GetProperty("Progress",F).GetValue(item))-0.5)<0.001,
                  "self-update bridge forwards download progress to its task manager subtask");
            RefreshProgress();
            check(ButtonProgress()>0&&ButtonProgress()<1,"download floating button progress ring follows the self-update download");
            bridgeType.GetMethod("Complete",F).Invoke(bridge,null);
            check((int)StateOf(item)==2&&SpinWait.SpinUntil(()=>(int)StateOf(entry)==2,5000),
                  "completed self-update download marks the task and its taskbar entry finished");
            RefreshProgress();
            check(!Entries().Contains(entry)&&!HasDownloading()&&!ShowCheck(),
                  "finished self-update task leaves the taskbar and hides the download floating button");
            bridgeType.GetMethod("Dispose",F).Invoke(bridge,null);

            started=NewTask("软件更新","正在后台下载 JimmCL v1.3.008 更新……");bridge=started[0];entry=started[1];item=ItemOf(entry);
            bridgeType.GetMethod("Report",F).Invoke(bridge,new object[]{(long)131072});
            bridgeType.GetMethod("Fail",F).Invoke(bridge,new object[]{new InvalidDataException("Update SHA-256 mismatch")});
            var taskError=item.GetType().GetProperty("Error",F).GetValue(item);
            check((int)StateOf(item)==3&&taskError!=null&&taskError.ToString().Contains("Update SHA-256 mismatch")&&
                  SpinWait.SpinUntil(()=>(int)StateOf(entry)==3,5000)&&!((CancellationToken)bridgeType.GetProperty("Token",F).GetValue(bridge)).IsCancellationRequested,
                  "failed self-update download marks the task failed with its error instead of canceling it");
            RefreshProgress();
            check(!Entries().Contains(entry)&&!HasDownloading()&&!ShowCheck(),
                  "failed self-update task leaves the taskbar after its failure is recorded");
            bridgeType.GetMethod("Dispose",F).Invoke(bridge,null);

            started=NewTask("软件更新","正在后台下载 JimmCL v1.3.008 更新……");bridge=started[0];entry=started[1];item=ItemOf(entry);
            var token=(CancellationToken)bridgeType.GetProperty("Token",F).GetValue(bridge);
            entry.GetType().GetMethod("Cancel",F).Invoke(entry,null);
            check(SpinWait.SpinUntil(()=>token.IsCancellationRequested,5000)&&(bool)bridgeType.GetProperty("IsCanceled",F).GetValue(bridge)&&
                  SpinWait.SpinUntil(()=>(int)StateOf(item)==4,5000),
                  "canceling the self-update task from task manager cancels the updater cancellation token");
            RefreshProgress();
            check(!Entries().Contains(entry)&&!HasDownloading()&&!ShowCheck(),
                  "canceled self-update task leaves the taskbar");
            bridgeType.GetMethod("Dispose",F).Invoke(bridge,null);
        }
    }
}
