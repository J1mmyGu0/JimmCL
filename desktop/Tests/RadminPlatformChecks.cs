using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Social;

internal static class RadminPlatformChecks
{
    public static void Run(Action<bool,string> require)
    {
        require(!RadminNetwork.IsUplinkAddress(IPAddress.Parse("169.254.22.1")) &&
            !RadminNetwork.IsUplinkAddress(IPAddress.Parse("fe80::1")) &&
            !RadminNetwork.IsUplinkAddress(IPAddress.Loopback) &&
            RadminNetwork.IsUplinkAddress(IPAddress.Parse("192.168.1.4")) &&
            RadminNetwork.IsUplinkAddress(IPAddress.Parse("2001:db8::1")),
            "Radmin requires a usable address on the routed network");
        const string installer = "https://download.radmin-lan.cn/download/files/Radmin_LAN_2.1.4952.2.exe";
        require(RadminPlatform.Current.Cpu == RuntimeInformation.OSArchitecture &&
            RuntimeInformation.IsOSPlatform(RadminPlatform.Current.OS),"Radmin uses the host OS and architecture");

        var home = Directory.CreateTempSubdirectory("jimmcl-radmin-platform-");
        var settings = LocalState.Load(home.FullName);
        settings.UpdateMode = 2;
        settings.Animations = false;
        var window = new MainWindow(home.FullName,settings);
        // Inspect the unmounted controls. No startup tasks, adapter watcher or installer run.
        Control View(string name) => (Control)typeof(MainWindow)
            .GetMethod(name,BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window,null)!;
        var previous = RadminPlatform.TestPlatform;
        try
        {
            foreach (var (cpu,label) in new[] { (Architecture.X86,"x86"),(Architecture.X64,"x64"),(Architecture.Arm64,"ARM64") })
            {
                var platform = new RadminPlatform(OSPlatform.Windows,cpu);
                RadminPlatform.TestPlatform = platform;
                require(RadminClient.InstallerFor(platform) == installer,"pinned Windows package " + label);
                var controls = View("FriendSettings").GetLogicalDescendants().ToArray();
                require(controls.OfType<TextBlock>().Any(t => t.Text?.Contains("Windows " + label) == true) &&
                    controls.OfType<Button>().Any(b => b.Name == "RadminInstall"),"Windows setup identifies " + label);
            }

            foreach (var (os,cpu,label,language,warning) in new[]
            {
                (OSPlatform.Linux,Architecture.X64,"Linux x64","zh-CN","不支持"),
                (OSPlatform.Linux,Architecture.Arm64,"Linux ARM64","en-US","unavailable"),
                (OSPlatform.OSX,Architecture.Arm64,"macOS ARM64","zh-TW","不支援"),
                (OSPlatform.OSX,Architecture.X64,"macOS x64","en-US","unavailable"),
                (OSPlatform.Windows,Architecture.Arm,"Windows ARM","zh-CN","不支持"),
                (OSPlatform.FreeBSD,Architecture.X64,"FreeBSD x64","en-US","unavailable")
            })
            {
                var platform = new RadminPlatform(os,cpu);
                RadminPlatform.TestPlatform = platform;
                settings.Language = language;
                require(RadminClient.InstallerFor(platform) == null && !RadminClient.IsInstalled && RadminNetwork.Current() == null,
                    "no installer, client or adapter for " + label);
                foreach (var name in new[] { "ChooseGuide","FriendSettings" })
                {
                    var controls = View(name).GetLogicalDescendants().ToArray();
                    string message = controls.OfType<TextBlock>().Single(t => t.Name == "RadminStatus").Text ?? "";
                    require(message.Contains(label) && message.Contains(warning) && message.Contains("Windows") &&
                        !controls.OfType<Button>().Any(b => b.Name?.StartsWith("Radmin") == true),
                        $"{name} explains {label} without offering Windows downloads or setup");
                }
            }
            require(!window.Friends.Configured && !SocialStorage.Exists(home.FullName),"platform checks leave networking off");
        }
        finally
        {
            RadminPlatform.TestPlatform = previous;
            window.Close();
            home.Delete(true);
        }
    }
}
