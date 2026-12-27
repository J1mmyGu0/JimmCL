using System.Diagnostics;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;

internal static class LaunchSettingChecks
{
    public static void Run(Action<bool,string> require)
    {
        using var fixture = new TempLaunchProfile();
        var data = fixture.Directory.FullName;
        var path = Path.Combine(data,"desktop.json");
        require(LocalState.Load(data).AutoMemory, "new installations use auto RAM");
        File.WriteAllText(path, """{"MemoryMb":4096}""");
        var settings = LocalState.Load(data);
        require(!settings.AutoMemory && settings.MemoryMb == 4096, "existing manual default retained");
        File.WriteAllText(path, """{"MemoryMb":6144,"GameTitle":"Test {name}","GameInfo":"JimmCL","GamePriority":2,"OptimizeMemory":true}""");
        settings = LocalState.Load(data);
        var instance = new InstanceSettings();
        GameOptions Options() => MainWindow.LaunchOptions(settings,instance,null,true,default,1);
        require(Options() is { AutoMemory:false, MemoryMb:6144, GameTitle:"Test {name}", GameInfo:"JimmCL",
            GamePriority:2, OptimizeMemory:true }, "launch settings propagated");
        settings.AutoMemory = true;
        require(Options() is { AutoMemory:true, MemoryMb:6144 }, "auto keeps manual value");
        instance.MemoryMb = 2048;
        require(Options() is { AutoMemory:false, MemoryMb:2048 }, "instance memory wins");
        require(GameEngine.Priority(0) == ProcessPriorityClass.AboveNormal &&
            GameEngine.Priority(1) == ProcessPriorityClass.Normal && GameEngine.Priority(2) == ProcessPriorityClass.BelowNormal,
            "game process priority mapping");
        require(GameEngine.LaunchText("{name} {version} {user} {time}", "local","1.20","Test",new DateTime(2000,1,1,7,8,9))
            == "local 1.20 Test 07:08:09","window substitution");
        var mods = Directory.CreateDirectory(Path.Combine(data,"mods")).FullName;
        foreach (string mod in new[] { "one.JAR", "two.zip", "three.litemod", "ignored.jar.disabled", "notes.txt" })
            File.WriteAllText(Path.Combine(mods,mod),"");
        require(LaunchMemory.ModCount(data) == 3,"RAM counts enabled mods only");
        require(LaunchMemory.AutomaticMb(0,"",0) == 512 &&
            LaunchMemory.AutomaticMb(2.5,"",0) == (int)Math.Round(2.2*1024) &&
            LaunchMemory.AutomaticMb(64,"",0) == 8192 &&
            LaunchMemory.AutomaticMb(64,"OptiFine",0) == 10240 &&
            LaunchMemory.AutomaticMb(64,"Fabric",50) == 13312, "WPF four-stage auto RAM");
    }

    sealed class TempLaunchProfile : IDisposable
    {
        public DirectoryInfo Directory { get; } = System.IO.Directory.CreateTempSubdirectory("jimmcl-pref-");
        public void Dispose() => Directory.Delete(true);
    }
}
