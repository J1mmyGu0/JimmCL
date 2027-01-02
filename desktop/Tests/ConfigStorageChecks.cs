using System.Text.Json;
using System.Text.Json.Nodes;
using JimmCL.Desktop;

internal static class ConfigStorageChecks
{
    public static void Run(Action<bool, string> require)
    {
        var root = Directory.CreateTempSubdirectory("jimmcl-config-");
        try
        {
            string user = Path.Combine(root.FullName, "user");
            string apps = Path.Combine(root.FullName, "apps");
            string machine = Path.Combine(root.FullName, "machine");
            string bootstrap = Path.Combine(root.FullName, "bootstrap");
            var userLayout = ConfigStorage.Layout(ConfigStorageMode.User,
                userDataDirectory: user, executableDirectory: apps, machineDirectory: machine, bootstrapDirectory: bootstrap);
            var portableLayout = ConfigStorage.Layout(ConfigStorageMode.Portable,
                userDataDirectory: user, executableDirectory: apps, machineDirectory: machine, bootstrapDirectory: bootstrap);
            var machineLayout = ConfigStorage.Layout(ConfigStorageMode.Machine,
                userDataDirectory: user, executableDirectory: apps, machineDirectory: machine, bootstrapDirectory: bootstrap);
            require(userLayout.DataDirectory == user && userLayout.SharedDirectory == user,
                "user mode must use the per-user directory for all settings");
            require(portableLayout.DataDirectory == Path.Combine(apps, "JimmCL", "Desktop") &&
                portableLayout.SharedDirectory == portableLayout.DataDirectory,
                "portable mode must resolve beside the executable at JimmCL/Desktop");
            require(machineLayout.DataDirectory == user && machineLayout.SharedDirectory == machine &&
                machineLayout.SharedSettingsPath == Path.Combine(machine, "desktop.json"),
                "machine mode must keep private data per-user and share only the machine settings document");
            string bootstrapPath = Path.Combine(bootstrap, "storage-mode.json");
            require(ConfigStorage.ReadBootstrapMode(bootstrapPath) == ConfigStorageMode.User,
                "a missing bootstrap record must default to the existing per-user mode");
            ConfigStorage.WriteBootstrapMode(ConfigStorageMode.Machine, bootstrapPath);
            require(ConfigStorage.ReadBootstrapMode(bootstrapPath) == ConfigStorageMode.Machine,
                "the bootstrap record must round-trip the chosen machine mode");
            ConfigStorage.WriteBootstrapMode(ConfigStorageMode.Portable, bootstrapPath);
            require(ConfigStorage.ReadBootstrapMode(bootstrapPath) == ConfigStorageMode.Portable,
                "the bootstrap record must round-trip portable mode");

            string mergeDir = Path.Combine(root.FullName, "merge");
            Directory.CreateDirectory(mergeDir);
            string mergeFile = Path.Combine(mergeDir, "desktop.json");
            File.WriteAllText(mergeFile, """{"Theme":42,"MemoryMb":4096,"OfflineName":"Base"}""");
            var first = LocalState.Load(mergeDir);
            var second = LocalState.Load(mergeDir);
            first.Theme = 0;
            second.OfflineName = "Other";
            second.MemoryMb = 6144;
            var firstSave = LocalState.Save(mergeDir, first);
            var secondSave = LocalState.Save(mergeDir, second);
            require(firstSave.Saved && firstSave.Conflicts.Count == 0 &&
                secondSave.Saved && secondSave.Conflicts.Count == 0,
                "different fields changed from the same baseline must merge without conflicts");
            var merged = LocalState.Load(mergeDir);
            require(merged.Theme == 0 && merged.OfflineName == "Other" && merged.MemoryMb == 6144,
                "independent edits from two loaded settings objects must both survive a whole-file save");

            File.WriteAllText(mergeFile, """{"Theme":42,"MemoryMb":4096,"OfflineName":"Base"}""");
            var left = LocalState.Load(mergeDir);
            var right = LocalState.Load(mergeDir);
            left.OfflineName = "Left";
            LocalState.Save(mergeDir, left);
            right.OfflineName = "Right";
            var conflict = LocalState.Save(mergeDir, right);
            require(conflict.Saved && conflict.Conflicts.Contains("OfflineName") && conflict.ConflictBackups.Count == 1,
                "the same field edited differently must be reported as a conflict with a backup");
            require(File.ReadAllText(conflict.ConflictBackups[0]).Contains("\"Left\"") &&
                LocalState.Load(mergeDir).OfflineName == "Right",
                "the conflict backup must preserve the displaced document while the saving process keeps its value");

            string compatibilityDir = Path.Combine(root.FullName, "compatibility");
            Directory.CreateDirectory(compatibilityDir);
            string compatibilityFile = Path.Combine(compatibilityDir, "desktop.json");
            const string futureSchema = """{"SchemaVersion":999,"Theme":42,"FutureField":{"value":1}}""";
            File.WriteAllText(compatibilityFile, futureSchema);
            var newer = LocalState.Load(compatibilityDir);
            require(newer.UnreadableProfile, "a higher schema version must load as read-only");
            bool refused = false;
            try { LocalState.Save(compatibilityDir, newer); }
            catch (IOException) { refused = true; }
            require(refused && File.ReadAllText(compatibilityFile) == futureSchema,
                "a newer schema document must never be overwritten by an older build");

            File.WriteAllText(compatibilityFile, """{"Theme":42,"FutureField":{"value":1}}""");
            var unknown = LocalState.Load(compatibilityDir);
            unknown.Theme = 0;
            LocalState.Save(compatibilityDir, unknown);
            using (var doc = JsonDocument.Parse(File.ReadAllBytes(compatibilityFile)))
            {
                require(doc.RootElement.GetProperty("FutureField").GetProperty("value").GetInt32() == 1 &&
                    doc.RootElement.GetProperty("SchemaVersion").GetInt32() == DesktopSettings.CurrentSchemaVersion,
                    "unknown fields must survive a normal save and the current schema must be stamped");
            }
            var oldWriterDoc = JsonNode.Parse(File.ReadAllText(compatibilityFile))!.AsObject();
            oldWriterDoc.Remove("FutureField");
            oldWriterDoc.Remove("SchemaVersion");
            File.WriteAllText(compatibilityFile, oldWriterDoc.ToJsonString());
            unknown.MemoryMb = 6144;
            LocalState.Save(compatibilityDir, unknown);
            using (var doc = JsonDocument.Parse(File.ReadAllBytes(compatibilityFile)))
            {
                require(doc.RootElement.TryGetProperty("FutureField", out _) &&
                    doc.RootElement.GetProperty("SchemaVersion").GetInt32() == DesktopSettings.CurrentSchemaVersion &&
                    doc.RootElement.GetProperty("MemoryMb").GetInt32() == 6144,
                    "an older writer omitting unknown/new fields must not erase them from the surviving document");
            }

            var locked = LocalState.Load(mergeDir);
            using (var hold = new FileStream(mergeFile + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                bool blocked = false;
                try { LocalState.Save(mergeDir, locked); }
                catch (IOException) { blocked = true; }
                require(blocked, "a held settings lock must prevent another writer from saving at the same time");
            }
            require(LocalState.Save(mergeDir, locked).Saved, "saving must work again once the lock is released");

            string legacyDir = Path.Combine(root.FullName, "legacy-home");
            Directory.CreateDirectory(legacyDir);
            File.WriteAllText(Path.Combine(legacyDir, "desktop.json"),
                """{"HomeMode":3,"HomePreset":2,"HomeCards":[{"Kind":"version"}]}""");
            var legacy = LocalState.Load(legacyDir);
            require(legacy.HomeMode == 0 && legacy.HomeCards.Count == 2,
                "loading an old home preset must migrate it into an ordinary card");
            legacy.HomeCards[1] = legacy.HomeCards[1] with { Hidden = true };
            LocalState.Save(legacyDir, legacy);
            var legacyAgain = LocalState.Load(legacyDir);
            require(legacyAgain.HomeMode == 0 && legacyAgain.HomePreset == 0 &&
                legacyAgain.HomeCards.Count == 2 && legacyAgain.HomeCards[1].Hidden,
                "saving after migration must not resurrect legacy fields or unhide the migrated preset");

            string userA = Path.Combine(root.FullName, "user-a");
            string userB = Path.Combine(root.FullName, "user-b");
            Directory.CreateDirectory(userA);
            var a = LocalState.Load(userA);
            a.Theme = 0;
            a.MemoryMb = 6144;
            a.OfflineName = "AliceA";
            a.OfflineNames = ["AliceA", "Alias"];
            a.OfflineSkinPath = "C:\\private\\alice.png";
            a.Microsoft = true;
            a.PreferMicrosoft = true;
            a.ProfileName = "AliceMC";
            a.ProfileUuid = "11111111111111111111111111111111";
            a.ProfileCredential = "11111111111111111111111111111111";
            a.ProfileIssuer = "test-client";
            a.ProfileSkin = "https://example.invalid/alice.png";
            a.LinkPlayerName = "AliceLink";
            a.MicrosoftProfiles = [new("test-client", a.ProfileCredential, "AliceMC")];
            a.AdditionalData = new(StringComparer.Ordinal)
            {
                ["FutureMachineField"] = JsonSerializer.SerializeToElement(1),
            };
            LocalState.Save(userA, a);
            var aMachine = LocalState.Load(userA, ConfigStorageMode.Machine, machine);
            require(aMachine.OfflineName == "AliceA" && aMachine.Theme == 0,
                "machine mode must overlay shared preferences onto the current user's private settings");
            var machineSave = LocalState.Save(userA, aMachine, ConfigStorageMode.Machine, machine);
            require(machineSave.Saved, "machine mode must save private and shared documents together");
            string sharedPath = Path.Combine(machine, "desktop.json");
            using (var shared = JsonDocument.Parse(File.ReadAllBytes(sharedPath)))
            {
                var rootElement = shared.RootElement;
                require(rootElement.GetProperty("Theme").GetInt32() == 0, "shared preferences must be in the machine document");
                foreach (string privateField in new[]
                         {
                             "OfflineName", "OfflineNames", "OfflineSkinPath", "PreferMicrosoft", "ProfileSkin",
                             "LinkPlayerName", "Microsoft", "ProfileIssuer", "ProfileName", "ProfileUuid",
                             "ProfileCredential", "MicrosoftProfiles"
                         })
                    require(!rootElement.TryGetProperty(privateField, out _),
                        "the machine-wide document must not contain per-user field " + privateField);
                require(!rootElement.TryGetProperty("FutureMachineField", out _),
                    "unknown fields must not leak into the machine-wide shared document");
            }
            using (var privateA = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(userA, "desktop.json"))))
                require(privateA.RootElement.GetProperty("OfflineName").GetString() == "AliceA" &&
                    privateA.RootElement.GetProperty("ProfileName").GetString() == "AliceMC",
                    "the per-user document must still contain that user's nickname and account index");
            string overlayA = Path.Combine(userA, "desktop.user.json");
            require(File.Exists(overlayA) && File.ReadAllText(overlayA).Contains("FutureMachineField") &&
                !File.ReadAllText(sharedPath).Contains("FutureMachineField"),
                "unknown fields in machine mode must be preserved only in the per-user overlay");
            require(LocalState.Load(userA, ConfigStorageMode.Machine, machine).AdditionalData?
                    .ContainsKey("FutureMachineField") == true,
                "unknown fields must round-trip through the per-user overlay");

            Directory.CreateDirectory(userB);
            var b = LocalState.Load(userB);
            b.Theme = 42;
            b.MemoryMb = 1024;
            b.OfflineName = "Bob";
            b.Microsoft = true;
            b.ProfileName = "BobMC";
            LocalState.Save(userB, b);
            var bMachine = LocalState.Load(userB, ConfigStorageMode.Machine, machine);
            require(bMachine.OfflineName == "Bob" && bMachine.ProfileName == "BobMC" &&
                bMachine.Theme == 0 && bMachine.MemoryMb == 6144,
                "another operating-system user must inherit non-sensitive preferences but keep their own identity");
            bMachine.MemoryMb = 8192;
            bMachine.OfflineName = "Bob2";
            LocalState.Save(userB, bMachine, ConfigStorageMode.Machine, machine);
            require(!File.ReadAllText(sharedPath).Contains("Bob") && !File.ReadAllText(sharedPath).Contains("AliceA"),
                "saving machine-wide preferences must never leak either user's nickname into the shared file");
            var aAgain = LocalState.Load(userA, ConfigStorageMode.Machine, machine);
            require(aAgain.OfflineName == "AliceA" && aAgain.ProfileName == "AliceMC" &&
                aAgain.MemoryMb == 8192, "machine-wide changes must reach other users without replacing their account");
            var bAgain = LocalState.Load(userB, ConfigStorageMode.Machine, machine);
            require(bAgain.OfflineName == "Bob2" && bAgain.ProfileName == "BobMC" && bAgain.Theme == 0,
                "each user's private account and nickname must survive shared preference merges");

            string switchSource = Path.Combine(root.FullName, "switch-source");
            Directory.CreateDirectory(switchSource);
            var source = LocalState.Load(switchSource);
            source.Theme = 0;
            source.MemoryMb = 6144;
            source.OfflineName = "PortableUser";
            source.Microsoft = true;
            source.ProfileName = "PortableMC";
            LocalState.Save(switchSource, source);
            File.WriteAllBytes(Path.Combine(switchSource, "vault-msa-test.bin"), [1, 2, 3]);
            string switchBootstrap = Path.Combine(root.FullName, "switch-bootstrap");
            string switchMachine = Path.Combine(root.FullName, "switch-machine");
            var switchPortable = ConfigStorage.Layout(ConfigStorageMode.Portable,
                userDataDirectory: user, executableDirectory: Path.Combine(root.FullName, "switch-exe"),
                machineDirectory: switchMachine, bootstrapDirectory: switchBootstrap);
            var change = ConfigStorage.SwitchMode(ConfigStorageMode.Portable, switchSource, source, switchPortable);
            require(change.Copied && File.Exists(Path.Combine(switchPortable.DataDirectory, "desktop.json")) &&
                File.Exists(Path.Combine(switchPortable.DataDirectory, "vault-msa-test.bin")) &&
                ConfigStorage.ReadBootstrapMode(switchPortable.BootstrapPath) == ConfigStorageMode.Portable,
                "switching to portable must copy settings and credentials before recording the new bootstrap mode");
            var switchMachineLayout = ConfigStorage.Layout(ConfigStorageMode.Machine,
                userDataDirectory: user, executableDirectory: Path.Combine(root.FullName, "switch-exe"),
                machineDirectory: switchMachine, bootstrapDirectory: switchBootstrap);
            var machineChange = ConfigStorage.SwitchMode(ConfigStorageMode.Machine,
                switchPortable.DataDirectory, source, switchMachineLayout);
            string switchOverlay = Path.Combine(switchMachineLayout.DataDirectory, "desktop.user.json");
            require(machineChange.Copied && File.Exists(Path.Combine(switchMachine, "desktop.json")) &&
                !File.ReadAllText(Path.Combine(switchMachine, "desktop.json")).Contains("PortableUser") &&
                File.Exists(switchOverlay) && File.ReadAllText(switchOverlay).Contains("PortableUser") &&
                File.Exists(Path.Combine(switchMachineLayout.DataDirectory, "vault-msa-test.bin")) &&
                ConfigStorage.ReadBootstrapMode(switchMachineLayout.BootstrapPath) == ConfigStorageMode.Machine,
                "switching to machine mode must keep identity/vault per-user and shared preferences in the machine document");
            ConfigStorageUiChecks.Run(require);
        }
        finally
        {
            try { root.Delete(true); }
            catch (IOException) { }
        }
    }
}
