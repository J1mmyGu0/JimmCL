using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Newtonsoft.Json.Linq;
using PCL;

namespace ThemePort
{
    public static class AutoUpdater
    {
        internal enum UpdateSource { Automatic, GitHub, GitCode }

        public sealed class Candidate { public string Version,Url,Sha256,Notes; public long Size; }
        public const string GitCodeApi="https://api.gitcode.com/api/v5/repos/J1mmyGu0/JimmCL/releases/latest";
        public static bool PreferGitCode(string country) => string.Equals(country,"CN",StringComparison.OrdinalIgnoreCase);
        static async Task<bool> Domestic(HttpClient client) {
            try { using(var stop=new CancellationTokenSource(TimeSpan.FromSeconds(4))) {
                var response=await client.GetAsync("https://api.country.is/",stop.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                return PreferGitCode((string)JObject.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false))["country"]);
            }}catch{return System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName=="CN";}
        }
        internal static UpdateSource[] Sources(UpdateSource source, bool domestic)
        {
            if (source == UpdateSource.GitHub || source == UpdateSource.GitCode) return new[] { source };
            return domestic ? new[] { UpdateSource.GitCode, UpdateSource.GitHub } : new[] { UpdateSource.GitHub, UpdateSource.GitCode };
        }

        static async Task<(Candidate Candidate, UpdateSource Source)> Latest(HttpClient client, UpdateSource source)
        {
            bool automatic = source != UpdateSource.GitHub && source != UpdateSource.GitCode;
            bool domestic = automatic && await Domestic(client).ConfigureAwait(false);
            UpdateSource? reachable = null;
            foreach (var channel in Sources(source, domestic))
            {
                try
                {
                    string api = channel == UpdateSource.GitCode ? GitCodeApi : Customization.LatestApi;
                    var candidate = ParseCandidate(await client.GetStringAsync(api).ConfigureAwait(false));
                    if (candidate != null)
                    {
                        string host = channel == UpdateSource.GitCode ? "gitcode.com" : "github.com";
                        if (new Uri(candidate.Url).Host != host)
                            throw new InvalidDataException("Release attachment belongs to another update source");
                        return (candidate, channel);
                    }
                    if (!reachable.HasValue) reachable = channel;
                }
                catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException ||
                    ex is IOException || ex is Newtonsoft.Json.JsonException || ex is InvalidOperationException || ex is FormatException)
                {
                    // Try the alternate source only when automatic selection is enabled.
                }
            }
            if (reachable.HasValue) return (null, reachable.Value);
            throw new IOException("Update channels are unavailable");
        }

        static void ReportStatus(string status, UpdateSource? source = null)
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                var page = typeof(ModMain).Assembly.GetType("PCL.PageSetupUpdates");
                if (page == null) return;
                if (source.HasValue) page.GetProperty("DetectedSource").SetValue(null, (int)source.Value);
                page.GetMethod("ReportStatus").Invoke(null, new object[] { status });
            }));
        }

        static int checking;
        static string preparedTag;
        static string offeredTag;
        static DispatcherTimer timer;
        public static Candidate ParseCandidate(string json)
        {
            var identity=JObject.Parse(json);
            bool mirror=string.IsNullOrEmpty((string)identity["html_url"]);
            if(mirror)identity["html_url"]="https://github.com/J1mmyGu0/JimmCL/releases/tag/"+(string)identity["tag_name"];
            if(Customization.NewReleaseUrl(identity.ToString())==null)return null;
            var release=identity;string tag=(string)release["tag_name"];
            var page=new Uri((string)release["html_url"]);
            var segments=page.AbsolutePath.Split('/');
            if(segments.Length!=6||segments[1]!="J1mmyGu0"||segments[2]!="JimmCL"||segments[3]!="releases"||segments[4]!="tag"||segments[5]!=tag||page.UserInfo!=""||page.Query!="")throw new InvalidDataException("Invalid release identity");
            var asset=release["assets"]?.SingleOrDefault(a=>(string)a["name"]=="JimmCL-"+tag+".exe");
            if(asset==null)throw new InvalidDataException("The release has no standalone JimmCL EXE");
            string digest=(string)asset["digest"],url=(string)asset["browser_download_url"];
            if(digest==null||!System.Text.RegularExpressions.Regex.IsMatch(digest,@"^sha256:[a-fA-F0-9]{64}$"))throw new InvalidDataException("The release has no SHA-256 digest");
            var uri=new Uri(url);string expected="/"+segments[1]+"/"+segments[2]+"/releases/download/"+tag+"/JimmCL-"+tag+".exe";
            long size=(long?)asset["size"]??0;
            if(uri.Scheme!="https"||(uri.Host!="github.com"&&uri.Host!="gitcode.com")||uri.UserInfo!=""||uri.Query!=""||uri.Fragment!=""||uri.AbsolutePath!=expected||size<1024*1024||size>100*1024*1024)throw new InvalidDataException("Invalid release attachment");
            return new Candidate{Version=tag,Url=url,Sha256=digest.Substring(7).ToLowerInvariant(),Size=size,Notes=(string)release["body"]};
        }
        public static string HashFile(string path){using(var stream=File.OpenRead(path))using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();}
        public static async Task Download(Candidate candidate,HttpClient client,string destination)
        {
            bool created=false;
            try{
                using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(120)))
                using(var response=await client.GetAsync(candidate.Url,HttpCompletionOption.ResponseHeadersRead,timeout.Token).ConfigureAwait(false)){
                    response.EnsureSuccessStatusCode();
                    if(response.Content.Headers.ContentLength.HasValue&&response.Content.Headers.ContentLength.Value!=candidate.Size)throw new InvalidDataException("Update size mismatch");
                    using(var input=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using(var output=new FileStream(destination,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                        created=true;
                        var buffer=new byte[65536];long total=0;int count;
                        while((count=await input.ReadAsync(buffer,0,buffer.Length,timeout.Token).ConfigureAwait(false))>0){total+=count;if(total>candidate.Size)throw new InvalidDataException("Update is larger than advertised");await output.WriteAsync(buffer,0,count,timeout.Token).ConfigureAwait(false);}
                        if(total!=candidate.Size)throw new InvalidDataException("Update is incomplete");
                    }
                }
                if(HashFile(destination)!=candidate.Sha256)throw new InvalidDataException("Update SHA-256 mismatch");
                using(var file=File.OpenRead(destination)){if(file.ReadByte()!=77||file.ReadByte()!=90)throw new InvalidDataException("Update is not a Windows executable");}
            }catch{if(created&&File.Exists(destination))File.Delete(destination);throw;}
        }
        public static string InstallerScript(string staged,string target,string backup,string oldHash,string newHash,int ownerPid,long ownerStartTicks)
        {
            Func<string,string> quote=s=>"'"+s.Replace("'","''")+"'";
            return "$staged="+quote(staged)+"\n$target="+quote(target)+"\n$backup="+quote(backup)+"\n$oldHash="+quote(oldHash)+"\n$newHash="+quote(newHash)+"\n$ownerId="+ownerPid+"\n$ownerTicks="+ownerStartTicks+"\n"+@"
$ErrorActionPreference='Stop'
function Digest([string]$file) {
    $stream=[IO.File]::OpenRead($file)
    $sha=[Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','').ToLowerInvariant() }
    finally { $sha.Dispose();$stream.Dispose() }
}
$replacement=$target+'.jimmcl-update-'+[Guid]::NewGuid().ToString('N')
try {
    $owner=Get-Process -Id $ownerId -ErrorAction SilentlyContinue
    if($owner -and $owner.StartTime.ToUniversalTime().Ticks -eq $ownerTicks){$owner.WaitForExit()}
    if((Digest $staged) -ne $newHash){throw 'Staged update hash changed'}
    if((Digest $target) -ne $oldHash){throw 'Launcher changed while waiting; refusing replacement'}
    [IO.File]::Copy($staged,$replacement,$false)
    if((Digest $replacement) -ne $newHash){throw 'Replacement copy hash mismatch'}
    $installed=$false
    for($attempt=0;$attempt -lt 30;$attempt++){
        try{
            if((Digest $target) -ne $oldHash){throw 'Launcher changed'}
            [IO.File]::Replace($replacement,$target,$backup,$true)
            $installed=$true
            break
        }catch{if($attempt -eq 29){throw};Start-Sleep -Seconds 2}
    }
    if(-not $installed -or (Digest $target) -ne $newHash){throw 'Installed update verification failed'}
    Remove-Item -LiteralPath $staged
    Remove-Item -LiteralPath $PSCommandPath
} catch {
    $_.Exception.Message | Out-File -LiteralPath ($PSCommandPath+'.error.txt') -Encoding utf8
    exit 1
} finally {
    if(Test-Path -LiteralPath $replacement){Remove-Item -LiteralPath $replacement -ErrorAction SilentlyContinue}
}
";
        }
        public static void InstallAfterExit(Candidate candidate,string staged,string target)
        {
            var current=Process.GetCurrentProcess();string folder=Path.GetDirectoryName(staged);
            string helper=Path.Combine(folder,"install-after-exit.ps1"),backup=Path.Combine(folder,"previous-"+Path.GetFileName(target));
            File.WriteAllText(helper,InstallerScript(staged,target,backup,HashFile(target),candidate.Sha256,current.Id,current.StartTime.ToUniversalTime().Ticks),new System.Text.UTF8Encoding(true));
            string powershell=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),@"WindowsPowerShell\v1.0\powershell.exe");
            Process.Start(new ProcessStartInfo(powershell,"-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File \""+helper+"\""){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=folder});
        }
        static string UpdateText(string template, params object[] args)
        {
            var presentation = typeof(ModMain).Assembly.GetType("PCL.LauncherPresentation");
            var language = (string)presentation.GetMethod("CurrentLanguage").Invoke(null, null);
            var localized = (string)presentation.GetMethod("Translate").Invoke(null, new object[] { template, language });
            return string.Format(localized, args);
        }


        internal static string SelectReleaseNotes(string body, string language)
        {
            if (string.IsNullOrWhiteSpace(body)) return null;

            var sections = Regex.Split(body.Replace("\r\n", "\n").Replace('\r', '\n'),
                @"(?m)^[ \t]*(?:简体|简体中文|繁體|繁體中文|中文)[：:][ \t]*");
            var headers = Regex.Matches(body, @"(?m)^[ \t]*(简体|简体中文|繁體|繁體中文|中文)[：:]");
            string simplified = null, traditional = null;
            string Clean(string value) => Regex.Replace(value, @"(?m)^[ \t]*Removed Herobrine[^\n]*$", "").Trim();
            for (int i = 0; i < headers.Count; i++)
            {
                if (headers[i].Groups[1].Value.StartsWith("繁體")) traditional = Clean(sections[i + 1]);
                else simplified = Clean(sections[i + 1]);
            }

            string baseline = Clean(sections[0]);
            string notes = language == "zh-TW" ? traditional ?? simplified ?? baseline :
                language == "zh-CN" ? simplified ?? traditional ?? baseline : baseline;
            if (string.IsNullOrWhiteSpace(notes)) return null;

            notes = Regex.Replace(notes, @"\[(?<label>[^\]\r\n]+)\]\(https?://[^)\s]+\)", "$"+"{label}");
            int lineCount = notes.Count(c => c == '\n') + 1;
            var lines = notes.Split('\n').Take(10).ToArray();
            notes = string.Join("\n", lines);
            if (notes.Length > 720) return notes.Substring(0, 720).TrimEnd() + "…";
            return lines.Length < lineCount ? notes + "…" : notes;
        }

        internal static string EmbeddedNotes(string tag)
        {
            using (var stream = typeof(AutoUpdater).Assembly.GetManifestResourceStream("JimmCL.ReleaseNotes.json"))
            {
                if (stream == null) return null;
                using (var reader = new StreamReader(stream))
                {
                    var release = JObject.Parse(reader.ReadToEnd());
                    return (string)release["tag"] == tag ? (string)release["notes"] : null;
                }
            }
        }

        static string WithReleaseNotes(string message, string notes)
        {
            var presentation = typeof(ModMain).Assembly.GetType("PCL.LauncherPresentation");
            var language = (string)presentation.GetMethod("CurrentLanguage").Invoke(null, null);
            var summary = SelectReleaseNotes(notes, language);
            return message + "\n\n" + (summary == null ? UpdateText("暂无更新内容。") :
                UpdateText("更新内容") + "\n" + summary);
        }

        static string PreviousBackupVersion(string current)
        {
            // Older builds do not record the version they last ran.
            try
            {
                string target = ModBase.PathExe;
                string updates = Path.Combine(Path.GetDirectoryName(target), "JimmCL", "Updates");
                if (!Directory.Exists(updates)) return null;
                foreach (var backup in Directory.EnumerateDirectories(updates)
                    .Select(dir => new FileInfo(Path.Combine(dir, "previous-" + Path.GetFileName(target))))
                    .Where(file => file.Exists)
                    .OrderByDescending(file => file.LastWriteTimeUtc))
                {
                    var info = FileVersionInfo.GetVersionInfo(backup.FullName);
                    if (info.ProductName == "Jimm Craft Launcher" &&
                        Version.TryParse(info.ProductVersion, out var oldVersion) &&
                        oldVersion < new Version(current))
                        return info.ProductVersion;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        static void ShowInstalledVersion()
        {
            string current = Customization.CurrentTag.Substring(1);
            string previous = Settings.Get<string>("SystemJimmLastSeenVersion");
            if (previous == current) return;
            if (string.IsNullOrWhiteSpace(previous)) previous = PreviousBackupVersion(current);
            Settings.Set("SystemJimmLastSeenVersion", current);
            if (Version.TryParse(previous, out var oldVersion) && oldVersion < new Version(current))
                ModMain.MyMsgBox(WithReleaseNotes(UpdateText("JimmCL 已从 v{0} 更新到 v{1}。", previous, current), EmbeddedNotes(Customization.CurrentTag)),
                    UpdateText("更新完成"));
        }

        public static async Task Check(bool manual)
        {
            if(Customization.IsLocalPreview)return;
            if(Interlocked.Exchange(ref checking,1)!=0){if (manual) ModMain.Hint("正在检查或下载更新，请稍候。", ModMain.HintType.Blue, false);return;}
            try{
                int mode=Settings.Get<int>("SystemJimmUpdateMode");
                if(!manual&&(mode==2||Settings.Get<int>("SystemJimmTermsVersion")<1))return;
                using(var client=new HttpClient()){
                    client.Timeout=TimeSpan.FromSeconds(120);client.DefaultRequestHeaders.UserAgent.ParseAdd("JimmCL-Updater/"+Customization.CurrentTag.Substring(1));
                    var source = (UpdateSource)Settings.Get<int>("SystemJimmUpdateSource");
                    if (source != UpdateSource.GitHub && source != UpdateSource.GitCode) source = UpdateSource.Automatic;
                    ReportStatus("正在检查更新……");
                    var release = await Latest(client, source).ConfigureAwait(false);
                    var candidate = release.Candidate;
                    if (candidate == null)
                    {
                        const string upToDate = "当前已是本仓库的最新发布版本。";
                        ReportStatus(upToDate, release.Source);
                        if (manual) ModMain.Hint(upToDate, ModMain.HintType.Green, false);
                        return;
                    }
                    ReportStatus("发现新版本 · " + candidate.Version, release.Source);
                    if (preparedTag == candidate.Version)
                    {
                        string alreadyReady = UpdateText("JimmCL {0} 已下载并校验，关闭后重新打开即可完成更新。", candidate.Version);
                        ReportStatus(alreadyReady);
                        if (manual) ModMain.Hint(alreadyReady, ModMain.HintType.Green, false);
                        return;
                    }
                    bool ask = manual || mode == 1;
                    if (ask)
                    {
                        if (!manual && offeredTag == candidate.Version) return;
                        offeredTag = candidate.Version;
                        bool accepted = await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
                            ModMain.MyMsgBox(WithReleaseNotes(UpdateText("JimmCL {0} 可用。要下载并在退出后安装吗？", candidate.Version), candidate.Notes),
                                UpdateText("发现新版本"), UpdateText("下载更新"), UpdateText("稍后")) == 1).Task.ConfigureAwait(false);
                        if (!accepted) return;
                    }
                    string target=ModBase.PathExe;
                    string folder=Path.Combine(Path.GetDirectoryName(target),"JimmCL","Updates",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
                    string staged=Path.Combine(folder,"JimmCL-"+candidate.Version+".exe");
                    string downloading = UpdateText("正在后台下载 JimmCL {0} 更新……", candidate.Version);
                    ReportStatus(downloading);
                    ModMain.Hint(downloading, ModMain.HintType.Blue, false);
                    try { await Download(candidate,client,staged).ConfigureAwait(false); }
                    catch when (source == UpdateSource.Automatic) {
                        string alternate=candidate.Url.Contains("https://gitcode.com/")?candidate.Url.Replace("https://gitcode.com/","https://github.com/"):candidate.Url.Replace("https://github.com/","https://gitcode.com/");
                        await Download(new Candidate{Version=candidate.Version,Url=alternate,Sha256=candidate.Sha256,Size=candidate.Size},client,staged).ConfigureAwait(false);
                    }
                    // Do not stage silent installation after the user turns it off.
                    if(!ask&&Settings.Get<int>("SystemJimmUpdateMode")!=0){File.Delete(staged);return;}
                    InstallAfterExit(candidate,staged,target);preparedTag=candidate.Version;
                    string ready = UpdateText("JimmCL {0} 已下载并校验，关闭后重新打开即可完成更新。", candidate.Version);
                    ReportStatus(ready);
                    ModMain.Hint(ready, ModMain.HintType.Green, false);
                }
            }catch(Exception ex){
                ReportStatus("检查更新失败");
                if (manual) ModMain.Hint(UpdateText("检查更新失败") + " · " + ex.Message, ModMain.HintType.Red, false);
            }
            finally{Volatile.Write(ref checking,0);}
        }
        public static void Attach(FormMain main)
        {
            main.Loaded+=async (s,e)=>{if(timer!=null)return;ShowInstalledVersion();await Task.Delay(10000);if(!main.IsLoaded)return;
                timer=new DispatcherTimer{Interval=TimeSpan.FromHours(4)};timer.Tick+=async (sender,args)=>await Check(false);timer.Start();await Check(false);
            };
            main.Closed+=(s,e)=>timer?.Stop();
        }
    }
}
