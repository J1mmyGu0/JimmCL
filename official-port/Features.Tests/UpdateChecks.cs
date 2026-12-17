using System;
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
    sealed class Fake:HttpMessageHandler {readonly byte[] bytes;public Fake(byte[] data){bytes=data;}protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(bytes)});}
    public static void Run(Assembly asm,Action<bool,string> check){
        var runtime=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="PCL.ThemePort.Embedded.Runtime");var updater=runtime.GetType("ThemePort.AutoUpdater");
        var candidateType=updater.GetNestedType("Candidate");var parse=updater.GetMethod("ParseCandidate");var hash=updater.GetMethod("HashFile");
        string root=Path.GetFullPath("evidence/updater/"+Guid.NewGuid().ToString("N")+"/路径 with ' quote");Directory.CreateDirectory(root);
        byte[] payload=new byte[1048576];new Random(109).NextBytes(payload);payload[0]=77;payload[1]=90;
        string expectedFile=Path.Combine(root,"expected.bin");File.WriteAllBytes(expectedFile,payload);string digest=(string)hash.Invoke(null,new object[]{expectedFile});
        JObject Release()=>new JObject{["tag_name"]="v1.1.2",["html_url"]="https://github.com/J1mmyGu0/JimmCL/releases/tag/v1.1.2",["assets"]=new JArray(new JObject{["name"]="JimmCL-v1.1.2.exe",["browser_download_url"]="https://github.com/J1mmyGu0/JimmCL/releases/download/v1.1.2/JimmCL-v1.1.2.exe",["size"]=payload.Length,["digest"]="sha256:"+digest})};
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
        check(NotesFor((string)embedded.Invoke(null, new object[] { version }), "en-US")?.Contains("dedicated update and language settings") == true &&
              embedded.Invoke(null, new object[] { "v0.0.0" }) == null,
              "installed update notes are embedded and tied to the running version without a network request");
        var mirror=Release();mirror["html_url"]=JValue.CreateNull();mirror["assets"][0]["browser_download_url"]="https://gitcode.com/J1mmyGu0/JimmCL/releases/download/v1.1.2/JimmCL-v1.1.2.exe";
        check(parse.Invoke(null,new object[]{mirror.ToString()})!=null,"anonymous GitCode release metadata retains mandatory SHA-256 verification");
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
    }
}
