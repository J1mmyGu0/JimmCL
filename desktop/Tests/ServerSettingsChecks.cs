using System.Text.Json;
using JimmCL.Desktop.Multiplayer.Engine;
using Profile = JimmCL.Desktop.Multiplayer.Engine.JimmServerStore.Profile;

internal static class ServerSettingsChecks
{
    internal static void Run(Action<bool,string> require)
    {
        // Validation messages normally use the launcher language callback.
        // Supply it here so this suite needs neither a window nor a server.
        var language = typeof(JimmServerStore).Assembly.GetType("JimmCL.Desktop.Multiplayer.Engine.DesktopAdapter",true)!
            .GetProperty("Language")!;
        var prior = language.GetValue(null);
        var root = Directory.CreateTempSubdirectory("jimmcl-server-settings-");
        try
        {
            language.SetValue(null,(Func<string>)(() => "zh-CN"));
            Check("1.21.1",false);
            Check("1.12.2",true);
        }
        finally
        {
            language.SetValue(null,prior);
            root.Delete(true);
        }

        void Check(string version,bool legacy)
        {
            string home = root.CreateSubdirectory(version).FullName;
            var store = new JimmServerStore(home);
            string id = Guid.NewGuid().ToString("N");
            string folder = Directory.CreateDirectory(Path.Combine(home,id)).FullName;
            string json = Path.Combine(folder,"jimmcl-server.json");
            string file = Path.Combine(folder,"server.properties");
            File.WriteAllText(json,$$"""
                {"Id":"{{id}}","Name":"旧服务器","Core":"Vanilla","Version":"{{version}}","MemoryMb":1536,
                 "Motd":"old","MaxPlayers":8,"GameMode":"survival","Difficulty":"easy","Pvp":true,"Whitelist":false}
                """);
            Profile Read() => new JimmServerStore(home).ListServers().Single();
            var initial = Read();
            require(initial is { LevelName:"world", OnlineMode:true, ResourcePack:"", ResourcePackSha1:"",
                RequireResourcePack:false, ViewDistance:10, SimulationDistance:10, SpawnProtection:16, AllowFlight:false }
                && !File.Exists(file),version + " legacy profiles get safe defaults without creating settings");
            if (legacy)
            {
                File.WriteAllText(file,"gamemode: 2\ndifficulty=3\n");
                var old = Read();
                require(old.GameMode == "adventure" && old.Difficulty == "hard","read pre-1.13 numeric modes");
                old.GameMode = "creative";
                old.Difficulty = "peaceful";
                store.Save(old);
                var lines = File.ReadAllLines(file);
                require(lines.Contains("gamemode=1") && lines.Contains("difficulty=0") &&
                    Read() is { GameMode:"creative", Difficulty:"peaceful" },"preserve pre-1.13 numeric settings on disk");
                return;
            }

            string World(string name) => Path.Combine(Directory.CreateDirectory(Path.Combine(folder,name)).FullName,"level.dat");
            string first = World("旧世界"), second = World("新岛");
            File.WriteAllBytes(first,[1,2,3]);
            File.WriteAllBytes(second,[4,5,6]);
            File.WriteAllBytes(World("空文件"),[]);
            Directory.CreateDirectory(Path.Combine(folder,"无存档"));
            const string pack = "https://assets.example.invalid/blocks.zip?rev=2";
            const string sha1 = "0123456789abcdef0123456789abcdef01234567";
            File.WriteAllText(file,$$"""
                # online-mode=true
                ! difficulty=peaceful
                level-seed=9876
                custom-key : keep\=this
                plugin-setting=first\
                  max-players=1024
                level-name : \u65e7\u4e16\u754c
                motd=\u6b22\u8fce\u0020\
                  A\:B\=C\\D
                online-mode=true
                online-mode : false
                resource-pack=https\://assets.example.invalid/blocks.zip?rev\=2
                resource-pack-sha1={{sha1}}
                require-resource-pack=true
                max-players: 32
                gamemode=creative
                difficulty : hard
                pvp=false
                white-list=true
                view-distance=12
                simulation-distance=8
                spawn-protection=0
                allow-flight=true
                """);
            var oldJson = File.ReadAllBytes(json);
            var oldProperties = File.ReadAllBytes(file);
            var profile = Read();
            require(profile is { LevelName:"旧世界", Motd:@"欢迎 A:B=C\D", OnlineMode:false,
                ResourcePack:pack, ResourcePackSha1:sha1, RequireResourcePack:true, MaxPlayers:32,
                GameMode:"creative", Difficulty:"hard", Pvp:false, Whitelist:true,
                ViewDistance:12, SimulationDistance:8, SpawnProtection:0, AllowFlight:true },
                "read Java escapes, comments and colon separators from the live server settings before stale JSON");
            require(oldJson.SequenceEqual(File.ReadAllBytes(json)) && oldProperties.SequenceEqual(File.ReadAllBytes(file)),
                "listing existing servers leaves both files untouched");

            void Reject(Action<Profile> change,string reason)
            {
                var invalid = Read();
                invalid.Name = "不能部分保存";
                change(invalid);
                bool rejected = false;
                try { store.Save(invalid); }
                catch (Exception ex) when (ex is ArgumentException or IOException or InvalidDataException or InvalidOperationException)
                { rejected = true; }
                require(rejected && oldJson.SequenceEqual(File.ReadAllBytes(json)) &&
                    oldProperties.SequenceEqual(File.ReadAllBytes(file)),reason + " must leave both original files intact");
            }
            Reject(p => p.LevelName = "未创建","missing world");
            Reject(p => p.LevelName = "无存档","missing level.dat");
            Reject(p => p.LevelName = "空文件","empty level.dat");
            Reject(p => p.LevelName = "../旧世界","parent traversal");
            Reject(p => p.ViewDistance = -1,"negative view distance");
            Reject(p => p.SimulationDistance = 33,"excessive simulation distance");
            Reject(p => p.SpawnProtection = -1,"negative spawn protection");
            Reject(p => p.ResourcePack = "http://assets.example.invalid/insecure.zip","non-HTTPS resource pack");
            Reject(p => p.ResourcePack = "https://example@assets.example.invalid/pack.zip","user information in a resource URL");
            Reject(p => p.ResourcePack = p.ResourcePackSha1 = "","required pack without a URL");
            Reject(p => p.ResourcePackSha1 = new string('x',40),"non-hex pack hash");
            Reject(p => p.ResourcePackSha1 = sha1[..39],"truncated pack hash");
            require(!Directory.Exists(Path.Combine(folder,"未创建")),"rejected selection must not generate a new world");

            profile.Name = "测试服二号";
            Reject(p => p.LevelName = "新岛","settings cannot switch to a different valid world");
            profile.OnlineMode = true;
            profile.Motd = @"海岛 A:B=C\D";
            profile.ViewDistance = 16;
            profile.SimulationDistance = 9;
            profile.SpawnProtection = 5;
            profile.AllowFlight = false;
            store.Save(profile);
            var saved = Read();
            var persisted = JsonSerializer.Deserialize<Profile>(File.ReadAllText(json))!;
            require(saved.Id == id && persisted.Id == id && saved.Name == "测试服二号" && persisted.Name == saved.Name &&
                store.Folder(saved) == folder && saved.LevelName == "旧世界" && saved.OnlineMode && saved.Motd == profile.Motd &&
                persisted.LevelName == saved.LevelName && saved.ResourcePack == pack && saved.ResourcePackSha1 == sha1 &&
                saved.RequireResourcePack && saved.MaxPlayers == 32,
                "Unicode rename preserves the active world and retains the profile ID, server folder and resource pack");
            var savedLines = File.ReadAllLines(file);
            require(new[] { "# online-mode=true","! difficulty=peaceful","level-seed=9876",@"custom-key : keep\=this",
                @"plugin-setting=first\","  max-players=1024",
                "online-mode=true","server-ip=127.0.0.1","view-distance=16","simulation-distance=9",
                "spawn-protection=5","allow-flight=false","require-resource-pack=true" }.All(savedLines.Contains) &&
                savedLines.Count(line => line.StartsWith("online-mode",StringComparison.Ordinal)) == 1,
                "keep comments and unknown continued values while replacing duplicate managed settings");

            saved.OnlineMode = false;
            saved.ResourcePack = saved.ResourcePackSha1 = "";
            saved.RequireResourcePack = false;
            store.Save(saved);
            var cleared = Read();
            var clearedLines = File.ReadAllLines(file);
            require(cleared is { LevelName:"旧世界", OnlineMode:false, ResourcePack:"", ResourcePackSha1:"",
                RequireResourcePack:false, ViewDistance:16, SimulationDistance:9, SpawnProtection:5, AllowFlight:false } &&
                clearedLines.Contains("online-mode=false") && clearedLines.Contains("require-resource-pack=false") &&
                clearedLines.Contains("resource-pack=") && clearedLines.Contains("resource-pack-sha1=") &&
                !clearedLines.Any(line => line.Contains("blocks.zip") || line.Contains(sha1)),
                "switch back to offline mode and clear all pack requirements");
            File.AppendAllText(file,"\nonline-mode : true\nview-distance 7\n");
            require(Read() is { OnlineMode:true, ViewDistance:7 },
                "a subsequent manual server.properties edit overrides even a newly saved JSON profile");
            require(File.ReadAllBytes(first).SequenceEqual(new byte[] { 1,2,3 }) &&
                File.ReadAllBytes(second).SequenceEqual(new byte[] { 4,5,6 }) && !File.Exists(Path.Combine(folder,"eula.txt")),
                "selecting another save never modifies level.dat or accepts the EULA");
        }
    }
}
