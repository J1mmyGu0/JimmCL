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
            RunCase("duplicate-remove");
            RunCase("duplicate-replace");
            RunCase("duplicate-shared");
            RunCase("duplicate-changed");
            RunCase("duplicate-rollback");
            RunCase("nested-too-deep");
            RunCase("mod-conflict");
            RunCase("late-conflict");
            RunCase("cancel");
        }
        finally { temp.Delete(true); }

        void RunCase(string scenario)
        {
            void Check(bool ok, string message) => require(ok, $"Instance edit {scenario}: {message}");
            bool shared = scenario is "shared" or "duplicate-shared";
            bool multiple = scenario.StartsWith("duplicate-", StringComparison.Ordinal);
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
            Jar(Path.Combine(mods,"fabric-api-old.jar.disabled"),"fabric-api","9.99");
            Jar(Path.Combine(mods,"fabric-api.jar.old"),"fabric-api","9.98");
            File.WriteAllBytes(Path.Combine(mods,"fabric-api-corrupt.jar"),[1,2,3,4]);
            var untouchedMods = Contents(mods);
            string apiName = shared ? "custom-name.jar" : Api;
            string previousApi = Path.Combine(mods,apiName);
            Jar(previousApi,"fabric-api","0.90+1.20.1");
            var previousApiBytes = File.ReadAllBytes(previousApi);

            const string latest = "custom-current.jar";
            if (multiple)
            {
                Jar(Path.Combine(mods,"fabric-api-999.jar"),"fabric-api","0.99.9+1.21.5");
                Jar(Path.Combine(mods,"a-preview.jar"),"fabric-api","0.100.0-rc.2+1.20.1");
                Jar(Path.Combine(mods,"b-preview.jar"),"fabric-api","0.100.0-rc.10+1.20.1");
                if (scenario == "duplicate-api")
                    Check(new InstanceEdit(root,Old,old).FabricApi?.Name == "b-preview.jar",
                        "numeric version segments and preview numbers take precedence over filenames and older releases");
                // Equal releases are ordered by filename, not install time or Minecraft build metadata.
                Jar(Path.Combine(mods,"z-copy.jar"),"fabric-api","0.100.0+1.21.5");
                Jar(Path.Combine(mods,latest),"fabric-api","0.100.0+1.20.1");
                Jar(Path.Combine(mods,"same-release.jar"),"fabric-api","0.100.0+1.20.1");
                File.SetLastWriteTimeUtc(Path.Combine(mods,latest),DateTime.UnixEpoch.AddDays(5000));
            }
            var before = Contents(root);
            var installed = Contents(mods);
            var expectedBackup = installed.Where(pair => !untouchedMods.ContainsKey(pair.Key))
                .ToDictionary(pair => pair.Key, pair => pair.Value);
            expectedBackup[Old + ".json"] = original;
            var edit = new InstanceEdit(root,Old,shared ? root : old);
            string chosen = multiple ? latest : apiName;
            Check(edit.FabricApi is { } selected && selected.Version == (multiple ? "0.100.0+1.20.1" : "0.90+1.20.1") &&
                selected.Name == chosen && selected.Size == installed[chosen].Length,
                "the newest local API comes from fabric.mod.json, with stable releases first on numeric ties");
            Check(Matches(root,before), "scanning changed the instance");
            var metadata = edit.Metadata();
            if (scenario == "duplicate-api")
            {
                edit.Commit(Old,metadata,stage,false,CancellationToken.None);
                Check(Matches(root,before) && Contents(stage).Count == 0 && Directory.GetDirectories(backups).Length == 1,
                    "an unchanged edit must not rewrite metadata, stage files or create a backup");
                metadata["note"] = "updated";
                edit.Commit(Old,metadata,stage,false,CancellationToken.None);
                Check(Matches(mods,installed), "metadata-only changes must leave all API copies alone");
                var reopen = new InstanceEdit(root,Old,old);
                Check(reopen.FabricApi?.Name == latest && reopen.Metadata()["note"]?.ToString() == "updated",
                    "reopening after a metadata edit selects the same API");
                reopen.Commit(New,reopen.Metadata(),stage,false,CancellationToken.None);
                Check(Matches(Path.Combine(target,"mods"),installed) &&
                    !Directory.EnumerateFiles(backups,"*.jar",SearchOption.AllDirectories).Any(),
                    "renaming must not move any API into the backup");
                return;
            }
            if (scenario == "duplicate-remove")
            {
                edit.Commit(Old,metadata,stage,true,CancellationToken.None);
                var archive = Directory.GetDirectories(backups).Single(dir => dir != earlier);
                Check(Matches(mods,untouchedMods) && Matches(archive,expectedBackup) && Matches(earlier,priorBackup),
                    "explicit removal backs up every active API and preserves unrelated and disabled files");
                return;
            }
            string stagedName = shared ? apiName : multiple ? latest : scenario == "mod-conflict" ? "unrelated.jar" : Replacement;
            string stagedFile = Path.Combine(pending,stagedName);
            string nextVersion = multiple ? "0.102.0+1.20.1" : "0.92+1.20.1";
            Jar(stagedFile,"fabric-api",nextVersion);
            byte[] replacement = File.ReadAllBytes(stagedFile);
            if (scenario is "rename" or "shared" or "duplicate-replace" or "duplicate-shared")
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
                Check(next.FabricApi is { } replacementApi && replacementApi.Version == nextVersion && replacementApi.Name == stagedName,
                    "replacement API version not visible after reopen");
                var expectedMods = new Dictionary<string,byte[]>(untouchedMods)
                    { [stagedName] = replacement, [component] = [7,6,5] };
                Check(Matches(next.Mods,expectedMods) && !Directory.Exists(Path.Combine(shared ? target : root,"mods")),
                    "wrong isolation directory or unrelated mod modified");
                var backup = Directory.GetDirectories(backups).Single(dir => dir != earlier);
                Check(Matches(backup,expectedBackup),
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
                case "duplicate-changed":
                    // Alter a non-selected jar while keeping both inventory stamps identical.
                    var stamp = File.GetLastWriteTimeUtc(previousApi);
                    previousApiBytes[10] ^= 1;
                    File.WriteAllBytes(previousApi,previousApiBytes);
                    File.SetLastWriteTimeUtc(previousApi,stamp);
                    Check(File.GetLastWriteTimeUtc(previousApi) == stamp,"test requires matching timestamps");
                    break;
                case "nested-too-deep":
                    Directory.CreateDirectory(Path.Combine(pending,"version","extra"));
                    break;
                case "late-conflict":
                case "duplicate-rollback":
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
            if (scenario is "cancel" or "duplicate-changed")
                Check(!File.Exists(Path.Combine(stage,New+".json")) && Directory.GetDirectories(backups).Length == 1,
                    "a preflight failure performed writes");
            if (scenario == "duplicate-rollback")
                Check(File.Exists(Path.Combine(stage,New+".json")) && Directory.GetDirectories(backups).Length == 2,
                    "the conflict must exercise the move transaction instead of failing preflight");
        }
    }
}
