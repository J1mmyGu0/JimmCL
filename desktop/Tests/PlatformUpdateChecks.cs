using System.Text.Json;
using JimmCL.Desktop.Updates;

internal static class PlatformUpdateChecks
{
    internal static void Run(Action<bool, string> check)
    {
        const string tag = "v2.0.005";
        const string package = "JimmCL-" + tag;
        const string exe = package + ".exe";
        const string sums = "SHA256SUMS.txt";
        const string arm = package + "-osx-arm64.zip";
        const string intel = package + "-osx-x64.zip";
        const string linux = package + "-linux-x64.zip";
        const string linuxArm = package + "-linux-arm64.zip";
        string[] installers = [
            package + "-linux-x64.deb", package + "-linux-x64.rpm", package + "-linux-x64.AppImage",
            package + "-linux-arm64.deb", package + "-linux-arm64.rpm", package + "-linux-arm64.AppImage",
            "jimmcl-2.0.005-1-x86_64.pkg.tar.zst", "jimmcl-2.0.005-1-aarch64.pkg.tar.zst"
        ];
        string hash = new('a', 64);

        void Reject(Action action, string message)
        {
            try { action(); }
            catch (InvalidDataException) { check(true, message); return; }
            check(false, message);
        }

        foreach (bool gitCode in new[] { false, true })
        {
            string site = gitCode ? UpdateReleaseParser.GitCodeReleasesUrl : UpdateReleaseParser.DefaultReleasesUrl;
            string[] names = [exe, sums, arm, arm + ".sha256", intel, intel + ".sha256",
                linux, linux + ".sha256", linuxArm, linuxArm + ".sha256",
                .. installers.SelectMany(name => new[] { name, name + ".sha256" }),
                package + "-win-x64.zip", package + "r.exe", tag + ".zip"];
            var json = JsonSerializer.Serialize(new
            {
                tag_name = tag,
                html_url = gitCode ? null : $"{site}/tag/{tag}",
                assets = names.Select(name => new
                {
                    name, size = 100, digest = "sha256:" + hash,
                    browser_download_url = $"{site}/download/{tag}/{name}"
                })
            });
            UpdateReleaseInfo? Parse(string current) => gitCode
                ? UpdateReleaseParser.ParseGitCodeLatest(json, current)
                : UpdateReleaseParser.ParseLatest(json, current);
            var release = Parse("2.0.004") ?? throw new Exception("Update not detected");
            check(Parse("2.0.005") == null, "same version was offered again");
            UpdateCandidate? Match(string rid, params UpdateAsset[] assets) =>
                UpdateReleaseParser.MatchCandidate(assets.Length == 0 ? release : release with { Assets = assets },
                    UpdatePlatform.ForId(rid)!);
            var windows = Match("win-x64");
            check(windows is { IsWindowsExe: true, Archive.Name: exe, Checksum.Name: sums } &&
                  windows.Sha256 == hash, "Windows needs the original EXE and its checksum");
            foreach (var (rid, file) in new[] { ("osx-arm64", arm), ("osx-x64", intel), ("linux-x64", linux), ("linux-arm64", linuxArm) })
            {
                var unix = Match(rid);
                check(unix is { IsWindowsExe: false } && unix.Archive.Name == file &&
                    unix.Checksum.Name == file + ".sha256" && unix.Sha256 == hash,
                    $"wrong ZIP or checksum selected for {rid}");
                check(Match(rid, release.Assets.Where(a => a.Name != file).ToArray()) == null,
                    $"a different platform was substituted for {rid}");
                Reject(() => Match(rid, release.Assets.Where(a => a.Name != file + ".sha256").ToArray()),
                    $"missing {rid} checksum accepted");
                Reject(() => Match(rid, release.Assets.Append(unix!.Archive).ToArray()),
                    $"ambiguous {rid} ZIP accepted");
                Reject(() => Match(rid, release.Assets.Append(unix!.Checksum).ToArray()),
                    $"ambiguous {rid} checksum accepted");
                check(UpdateReleaseParser.ParseChecksum(hash + "  " + file + "\n", file) == hash,
                    $"invalid {rid} checksum parsing");
            }
            foreach (string rid in new[] { "linux-arm", "win-x86", "win-arm64" })
                check(Match(rid) == null, "offered an incompatible package on " + rid);
            var binary = release.Assets[0];
            var checksum = release.Assets[1];
            check(Match("win-x64", release.Assets.Skip(1).ToArray()) == null, "ZIP used for Windows");
            Reject(() => Match("win-x64", binary), "missing checksum accepted");
            Reject(() => Match("win-x64", binary, binary, checksum), "ambiguous EXE accepted");
            Reject(() => Match("win-x64", binary, checksum, checksum), "ambiguous checksum accepted");
            Reject(() => Match("win-x64", binary with { Size = 0 }, checksum), "empty EXE accepted");
            Reject(() => Match("win-x64", binary with { Digest = null }, checksum), "missing digest accepted");
            Reject(() => Match("win-x64", binary with { Url = binary.Url + "?redirect" }, checksum),
                "wrong asset URL accepted");
            Reject(() => Match("win-x64", binary, checksum with { Url = binary.Url }),
                "mismatched checksum URL accepted");
        }
        check(UpdateReleaseParser.ParseChecksum(hash + "  " + exe + "\n", exe) == hash, "EXE checksum");
        Reject(() => UpdateReleaseParser.ParseChecksum(hash, exe), "unnamed EXE checksum accepted");
        Reject(() => UpdateReleaseParser.ParseChecksum(hash + "  " + arm, exe), "wrong checksum name");
        Reject(() => UpdateReleaseParser.ParseChecksum(hash + "  " + intel, linux), "Mac checksum used on Linux");
        Reject(() => UpdateInstaller.ValidateWindowsExecutable(typeof(PlatformUpdateChecks).Assembly.Location,
            "win-x64"), "managed library accepted as native launcher");
        const string localized = "English summary.\n\n" +
            "简体：\n简体更新内容\n共两行\n\n" +
            "繁體：\n繁體更新內容\n共兩行\n\nRemoved Herobrine.";
        check(UpdateReleaseParser.SelectReleaseNotes(localized, "en-US") == "English summary.",
            "English release notes exclude the Chinese sections");
        check(UpdateReleaseParser.SelectReleaseNotes(localized, "zh-CN") == "简体更新内容\n共两行",
            "Simplified release notes select the colon-headed section");
        check(UpdateReleaseParser.SelectReleaseNotes(localized, "zh-TW") == "繁體更新內容\n共兩行",
            "Traditional release notes select the colon-headed section");
        const string asciiColon = "English.\n\n简体:\n简体内容\n\n繁體:\n繁體內容";
        check(UpdateReleaseParser.SelectReleaseNotes(asciiColon, "zh-CN") == "简体内容" &&
              UpdateReleaseParser.SelectReleaseNotes(asciiColon, "zh-TW") == "繁體內容",
            "ASCII-colon release note headers also localize");
    }
}
