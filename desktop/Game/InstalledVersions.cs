namespace JimmCL.Desktop.Game;

public sealed partial class GameEngine
{
    internal sealed record InstalledVersion(string Id, string Minecraft, string Loader, string Type,
        bool HasMainClass, string? Error, string? RepairKey = null)
    {
        internal bool Invalid => Error != null || !HasMainClass;
    }

    // PageSelectRight calls LoaderFolderRun(RunOnUpdated, MaxDepth:=1).
    // Retain only the last folder's display metadata, never a JSON tree or a
    // launch plan. Launch, repair and modification always read the actual files.
    internal sealed class InstalledVersions
    {
        private sealed record Entry(long Length, DateTime Written, LocalProfile Profile);
        private readonly object gate = new();
        private readonly VersionRepairRegistry repairs;
        private Dictionary<string,Entry> previous = new();
        private IReadOnlyList<InstalledVersion> snapshot = [];
        private string? root;

        internal InstalledVersions(VersionRepairRegistry? repairs = null) =>
            this.repairs = repairs ?? VersionRepairRegistry.Default;

        internal IReadOnlyList<InstalledVersion> Scan(string folder, bool force, CancellationToken ct)
        {
            lock (gate)
            {
                ct.ThrowIfCancellationRequested();
                var engine = new GameEngine(folder);
                bool reuse = !force && engine.home == root;
                bool unchanged = reuse;
                var files = new Dictionary<string,Entry>(StringComparer.Ordinal);
                foreach (var (directory, file) in engine.InstalledFiles(ct))
                {
                    ct.ThrowIfCancellationRequested();
                    string id = directory.Name;
                    if (reuse && previous.TryGetValue(id, out var cached) && cached.Profile.Error == null &&
                        cached.Length == file.Length && cached.Written == file.LastWriteTimeUtc)
                        files.Add(id, cached);
                    else
                    {
                        files.Add(id, new(file.Length, file.LastWriteTimeUtc, ReadLocalProfile(id,file.FullName)));
                        unchanged = false;
                    }
                }
                if (unchanged && files.Count == snapshot.Count && files.Keys.SequenceEqual(snapshot.Select(x => x.Id)))
                    return snapshot;

                // A single parent change can affect many children. Resolve all
                // chains in memory so no inherited identity becomes stale.
                LocalProfile? Lookup(string id) => files.GetValueOrDefault(id)?.Profile;
                var rows = new List<InstalledVersion>(files.Count);
                foreach (var (id, entry) in files)
                {
                    ct.ThrowIfCancellationRequested();
                    var (minecraft, loader) = Describe(id, Lookup, out bool hasMainClass);
                    var row = new InstalledVersion(id, minecraft, loader, entry.Profile.Type, hasMainClass,
                        entry.Profile.Error);
                    rows.Add(row with { RepairKey = repairs.Identify(folder, row) });
                }
                ct.ThrowIfCancellationRequested();
                previous = files;
                root = engine.home;
                return snapshot = rows;
            }
        }
    }
}
