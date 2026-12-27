using System.IO.Compression;
using System.Text.Json;
using JimmCL.Desktop;

internal static class InstanceEditChecks
{
    const string Old = "Test-1", New = "Renamed 版本";
    const string Api = "fabric-api-0.90.jar", Replacement = "fabric-api-0.92.jar";

    static void Jar(string path, string id, string version)
    {
        using var archive = new ZipArchive(File.Create(path),ZipArchiveMode.Create);
        using var entry = archive.CreateEntry("fabric.mod.json").Open();
        JsonSerializer.Serialize(entry,new { schemaVersion = 1, id, version });
    }

    static Dictionary<string,byte[]> Contents(string root) =>
        Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories)
            .ToDictionary(file => Path.GetRelativePath(root,file),File.ReadAllBytes);

    static bool Matches(string root, Dictionary<string,byte[]> expected)
    {
        var actual = Contents(root);
        return actual.Count == expected.Count && expected.All(pair =>
            actual.TryGetValue(pair.Key,out var data) && data.AsSpan().SequenceEqual(pair.Value));
    }

    internal static void Run(Action<bool,string> require)
    {
        // No launcher profile, user game directory, game binaries or remote services.
        var temp = Directory.CreateTempSubdirectory("jimm-edit-");
        try
        {
            RunCase("rename");
            RunCase("shared");
            RunCase("existing-version");
            RunCase("circular");
            RunCase("metadata-changed");
            RunCase("api-changed");
            RunCase("api-added");
            RunCase("duplicate-api");
            RunCase("nested-too-deep");
            RunCase("mod-conflict");
            RunCase("late-conflict");
            RunCase("cancel");
        }
        finally { temp.Delete(true); }

        void RunCase(string scenario)
        {
            void Check(bool ok, string message) => require(ok, $"Instance edit {scenario}: {message}");
            bool shared = scenario == "shared";
            var root = temp.CreateSubdirectory(scenario).FullName;
            var versions = Directory.CreateDirectory(Path.Combine(root,"versions")).FullName;
            var old = Directory.CreateDirectory(Path.Combine(versions,Old)).FullName;
            string target = Path.Combine(versions,New);
            var mods = Directory.CreateDirectory(Path.Combine(shared ? root : old,"mods")).FullName;
            var backups = Directory.CreateDirectory(Path.Combine(root,".jimmcl-backups")).FullName;
            var earlier = Directory.CreateDirectory(Path.Combine(backups,"earlier")).FullName;
            File.WriteAllText(Path.Combine(earlier,Old+".json"),"previous backup");
            var priorBackup = Contents(earlier);
            var stage = temp.CreateSubdirectory(scenario + "-stage").FullName;
            var pending = Directory.CreateDirectory(Path.Combine(stage,"mods")).FullName;
            string json = Path.Combine(old,Old+".json");
            File.WriteAllText(json,"""
                {
                  // Preserve unknown metadata while updating the instance id.
                  "id":"Test-1", "jar":"Test-1", "inheritsFrom":"1.20.1",
                  "custom":{"name":"档案","values":[1,2,3]},
                }
                """);
            byte[] original = File.ReadAllBytes(json);
            byte[] client = [0, 1, 15, 128, 255];
            File.WriteAllBytes(Path.Combine(old,Old+".jar"),client);
            var saves = Directory.CreateDirectory(Path.Combine(old,"saves","World")).FullName;
            var config = Directory.CreateDirectory(Path.Combine(old,"config")).FullName;
            File.WriteAllBytes(Path.Combine(saves,"level.dat"),[17,0,128,64]);
            File.WriteAllText(Path.Combine(config,"options.txt"),"设置=保留\r\n# comment\r\n");
            var savedWorld = Contents(saves);
            var savedConfig = Contents(config);
            // A matching filename alone must not identify an unrelated mod as Fabric API.
            Jar(Path.Combine(mods,"fabric-api-helper.jar"),"example-helper","2.1");
            Jar(Path.Combine(mods,"unrelated.jar"),"unrelated","1.0");
            Jar(Path.Combine(mods,"fabric-api-old.jar.disabled"),"fabric-api","0.88");
            File.WriteAllBytes(Path.Combine(mods,"fabric-api-corrupt.jar"),[1,2,3,4]);
            var untouchedMods = Contents(mods);
            string apiName = shared ? "custom-name.jar" : Api;
            string previousApi = Path.Combine(mods,apiName);
            Jar(previousApi,"fabric-api","0.90+1.20.1");
            var previousApiBytes = File.ReadAllBytes(previousApi);

            if (scenario == "duplicate-api")
            {
                Jar(Path.Combine(mods,Replacement),"fabric-api","0.92+1.20.1");
                var before = Contents(root);
                bool rejected = false;
                try { _ = new InstanceEdit(root,Old,old); }
                catch (InvalidDataException) { rejected = true; }
                Check(rejected && Matches(root,before), "ambiguous APIs must remain untouched");
                return;
            }
            var edit = new InstanceEdit(root,Old,shared ? root : old);
            Check(edit.FabricApi is { Version:"0.90+1.20.1" } && edit.FabricApi.Name == apiName &&
                edit.FabricApi.Size == previousApiBytes.Length, "the local API version must come from fabric.mod.json");
            var metadata = edit.Metadata();
            string stagedName = shared ? apiName : scenario == "mod-conflict" ? "unrelated.jar" : Replacement;
            string stagedFile = Path.Combine(pending,stagedName);
            Jar(stagedFile,"fabric-api","0.92+1.20.1");
            byte[] replacement = File.ReadAllBytes(stagedFile);
            if (scenario is "rename" or "shared")
            {
                // OptComponents stages the LiteLoader/OptiFine combination under mods/<version>.
                var component = Path.Combine("1.20.1","OptiFine.jar");
                Directory.CreateDirectory(Path.Combine(pending,"1.20.1"));
                File.WriteAllBytes(Path.Combine(pending,component),[7,6,5]);
                if (shared) metadata["jar"] = "1.20.1";
                edit.Commit(New,metadata,stage,true,CancellationToken.None);
                Check(!Directory.Exists(old) && Directory.Exists(target), "rename left duplicate instances");
                Check(File.ReadAllBytes(Path.Combine(target,New+".jar")).SequenceEqual(client) &&
                    !File.Exists(Path.Combine(target,Old+".jar")) && !File.Exists(Path.Combine(target,Old+".json")),
                    "instance JAR or metadata was not renamed");
                var next = new InstanceEdit(root,New,shared ? root : target);
                var updated = next.Metadata();
                Check(updated["id"]?.ToString() == New && updated["jar"]?.ToString() == (shared ? "1.20.1" : New) &&
                    updated["inheritsFrom"]?.ToString() == "1.20.1" && updated["custom"]?["name"]?.ToString() == "档案" &&
                    updated["custom"]?["values"]?.ToJsonString() == "[1,2,3]", "metadata or external JAR reference lost");
                Check(next.FabricApi?.Version == "0.92+1.20.1" && next.FabricApi.Name == stagedName,
                    "replacement API version not visible after reopen");
                var expectedMods = new Dictionary<string,byte[]>(untouchedMods)
                    { [stagedName] = replacement, [component] = [7,6,5] };
                Check(Matches(next.Mods,expectedMods) && !Directory.Exists(Path.Combine(shared ? target : root,"mods")),
                    "wrong isolation directory or unrelated mod modified");
                var backup = Directory.GetDirectories(backups).Single(dir => dir != earlier);
                Check(Matches(backup,new() { [apiName] = previousApiBytes, [Old + ".json"] = original }),
                    "backup must preserve original metadata and API byte for byte");
                var firstBackup = Contents(backup);
                next.Commit(New,updated,stage,false,CancellationToken.None);
                Check(Matches(next.Mods,expectedMods), "metadata-only edit must keep existing mods");
                next = new InstanceEdit(root,New,shared ? root : target);
                next.Commit(New,updated,stage,true,CancellationToken.None);
                expectedMods.Remove(stagedName);
                Check(new InstanceEdit(root,New,shared ? root : target).FabricApi == null && Matches(next.Mods,expectedMods),
                    "in-place API removal affected unrelated mods");
                Check(Matches(earlier,priorBackup) && Matches(backup,firstBackup), "previous backup overwritten");
                Check(Matches(Path.Combine(target,"saves","World"),savedWorld) &&
                    Matches(Path.Combine(target,"config"),savedConfig), "save or configuration contents changed");
                return;
            }

            switch (scenario)
            {
                case "existing-version":
                    Directory.CreateDirectory(target);
                    File.WriteAllText(Path.Combine(target,"keep.txt"),"occupied");
                    break;
                case "circular": metadata["inheritsFrom"] = New.ToUpperInvariant(); break;
                case "metadata-changed": File.AppendAllText(json,"\n"); break;
                case "api-added": Jar(Path.Combine(mods,"added.jar"),"fabric-api","0.93"); break;
                case "api-changed": Jar(previousApi,"fabric-api","0.91+1.20.1"); break;
                case "nested-too-deep":
                    Directory.CreateDirectory(Path.Combine(pending,"version","extra"));
                    break;
                case "late-conflict":
                    // The target metadata file is already occupied *inside the old folder*.
                    // This fails after the API, JAR and old metadata have been moved.
                    File.WriteAllText(Path.Combine(old,New+".json"),"preserve this file");
                    break;
            }
            var snapshot = Contents(root);
            bool refused = false;
            try { edit.Commit(New,metadata,stage,true,new CancellationToken(scenario == "cancel")); }
            catch (OperationCanceledException) when (scenario == "cancel") { refused = true; }
            catch (InvalidDataException) when (scenario is "circular" or "nested-too-deep") { refused = true; }
            catch (IOException) when (scenario is not ("cancel" or "circular" or "nested-too-deep")) { refused = true; }
            Check(refused, "edit must reject this request");
            Check(Matches(root,snapshot), "rollback lost or overwrote files");
            Check(File.ReadAllBytes(stagedFile).SequenceEqual(replacement), "rollback did not restore the staged API");
            if (scenario == "cancel")
                Check(!File.Exists(Path.Combine(stage,New+".json")) && Directory.GetDirectories(backups).Length == 1,
                    "pre-cancelled edit performed writes");
        }
    }
}
