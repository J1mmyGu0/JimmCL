using System.Text;
using System.Text.RegularExpressions;

namespace JimmCL.Desktop.Game;

internal sealed class GameWindowExit(int code) : InvalidOperationException(
    $"Minecraft exited before a game window appeared (exit code {code}).")
{
    internal int ExitCode { get; } = code;
}

// Bound to the instance and process at launch, even when the user switches
// versions before the game exits. No account, command line or raw log export.
internal sealed record CrashSession(string Folder,DateTime StartedUtc,int Pid,string? Output,Task Drain,
    string Game,string Loader)
{
    // latest.log and vanilla crash reports do not identify the process. If
    // launches overlap, only the private console log and PID-specific JVM
    // report can safely be attributed to either of them.
    private static readonly List<WeakReference<CrashSession>> Active = [];
    private volatile bool shared;
    internal CrashSession Track()
    {
        lock (Active)
        {
            Active.RemoveAll(entry => !entry.TryGetTarget(out _));
            foreach (var entry in Active)
                if (entry.TryGetTarget(out var other) && string.Equals(Path.TrimEndingDirectorySeparator(other.Folder),
                    Path.TrimEndingDirectorySeparator(Folder),OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                    ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                    shared = other.shared = true;
            Active.Add(new(this));
        }
        return this;
    }

    internal void Untrack()
    {
        lock (Active) Active.RemoveAll(entry => !entry.TryGetTarget(out var target) || ReferenceEquals(target,this));
    }

    internal async Task<CrashReport?> InspectAsync(int code,bool startup,string data,string language,CancellationToken token)
    {
        try
        {
            try { await Drain.WaitAsync(TimeSpan.FromSeconds(2),token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or UnauthorizedAccessException) { }
            return await Task.Run(() => Inspect(code,startup,data,language,token),token).ConfigureAwait(false);
        }
        finally { Untrack(); }
    }

    static bool LocalDirectory(string path) => Directory.Exists(path) &&
        !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);

    private CrashReport? Inspect(int code,bool startup,string data,string language,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // SIGINT, SIGTERM and CTRL_C_EXIT are typically intentional stops.
        if (code is 130 or 143 or unchecked((int)0xC000013A)) return null;
        var sources = new List<string>();
        var logs = new StringBuilder();
        bool Fresh(FileInfo file) => file.Exists && !file.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
            file.Length > 0 && file.LastWriteTimeUtc >= StartedUtc && file.LastWriteTimeUtc < DateTime.UtcNow.AddSeconds(3);
        bool Read(string path,string label,bool includeStart=false)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var file = new FileInfo(path);
                if (!LocalDirectory(file.DirectoryName!) || !Fresh(file)) return false;
                using var input = file.Open(FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete);
                const int limit = 256*1024;
                var buffer = new byte[(int)Math.Min(input.Length,limit)];
                if (includeStart && input.Length > limit)
                {
                    int n = input.ReadAtLeast(buffer,limit/2,throwOnEndOfStream:false);
                    logs.AppendLine(Encoding.UTF8.GetString(buffer,0,n));
                    input.Position = input.Length-limit/2;
                }
                else if (input.Length > limit) input.Position = input.Length-limit;
                int count = input.ReadAtLeast(buffer,(int)Math.Min(buffer.Length,input.Length-input.Position),throwOnEndOfStream:false);
                logs.AppendLine(Encoding.UTF8.GetString(buffer,0,count));
                sources.Add(label);
                return true;
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException or ArgumentException) { return false; }
        }

        string reports = Path.Combine(Folder,"crash-reports");
        bool dedicated = Read(Path.Combine(Folder,$"hs_err_pid{Pid}.log"),"hs_err_pid.log",true);
        try
        {
            if (!shared && LocalDirectory(reports))
            {
                var latest = new DirectoryInfo(reports).EnumerateFiles("crash-*.txt",SearchOption.TopDirectoryOnly)
                    .Where(f => !f.Name.EndsWith("-server.txt",StringComparison.OrdinalIgnoreCase) && Fresh(f))
                    .MaxBy(f => f.LastWriteTimeUtc);
                if (latest != null) dedicated |= Read(latest.FullName,"crash-reports",true);
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException) { }
        if (code == 0)
        {
            if (!dedicated) return null;
            var dedicatedText = logs.ToString();
            if (!dedicatedText.Contains("---- Minecraft Crash Report ----",StringComparison.OrdinalIgnoreCase) &&
                !dedicatedText.Contains("A fatal error has been detected",StringComparison.OrdinalIgnoreCase)) return null;
        }
        if (Output != null) Read(Output,"JimmCL.log");
        if (!shared) Read(Path.Combine(Folder,"logs","latest.log"),"latest.log");
        token.ThrowIfCancellationRequested();
        var finding = CrashAnalysis.Analyze(logs.ToString(),code,language);
        var report = CrashReport.Create(finding,code,startup,Game,Loader,sources,language);
        try
        {
            string folder = Path.Combine(data,"CrashReports");
            Directory.CreateDirectory(folder);
            if (!LocalDirectory(folder)) return report;
            string path = Path.Combine(folder,$"Minecraft-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Pid}.txt");
            using var stream = new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            using var writer = new StreamWriter(stream,new UTF8Encoding(true));
            writer.Write(report.Text);
            return report with { FilePath = path };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return report; }
    }
}

internal sealed record CrashReport(CrashFinding Finding,string Text,string Context,string? FilePath = null)
{
    internal static CrashReport Create(CrashFinding finding,int exitCode,bool startup,string game,string loader,
        IReadOnlyCollection<string> sources,string language)
    {
        string T(string zh,string en,string tw) => language switch { "en-US" => en, "zh-TW" => tw, _ => zh };
        string version = Regex.IsMatch(game,@"\A(?:\d{1,2}(?:\.\d{1,3}){1,2}(?:-(?:pre|rc)\d{1,2})?|\d\d[wW]\d\d[a-z])\z")
            ? "Minecraft " + game : "Minecraft";
        if (loader.ToLowerInvariant() is "fabric" or "forge" or "neoforge" or "quilt" or "optifine" or "horizon")
            version += " · " + loader;
        string phase = startup ? T("启动时","Startup","啟動時") : T("运行中","In game","執行中");
        string context = $"{version}  ·  {phase}  ·  {T("退出码","Exit code","結束碼")} {exitCode}";
        string details = string.Join(Environment.NewLine,new[] {
            finding.Title,context,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),"",
            finding.Cause,finding.Advice,"",
            T("判断依据","Evidence","判斷依據") + "   " + (finding.Specific ? finding.Evidence : T("未识别到明确特征","No specific signature found","沒有明確特徵")),
            T("参考日志","Sources","參考日誌") + "   " + (sources.Count > 0 ? string.Join(", ",sources) :
                T("没有可用的本次日志","No log for this session","沒有可用的本次日誌"))
        });
        return new CrashReport(finding,details,context);
    }
}
