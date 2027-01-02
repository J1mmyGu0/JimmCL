using System.IO.Compression;
using System.Security.Cryptography;
using Avalonia.Threading;
using static JimmCL.Desktop.ResourcesUi.ResourceFiles;

namespace JimmCL.Desktop.ResourcesUi;

internal static partial class DroppedFiles
{
    // The picker supplies the final directory, including any explicit custom
    // location. ZIP entry names are never resolved as paths on the host.
    internal static Task<bool> InstallResourceAsync(DroppedFile item, string folder, DesktopContext context,
        Func<string,Task<bool>> replace, CancellationToken ct, Game.TaskTransfer? transfer = null)
    {
        bool fromUi = context.Window != null && Dispatcher.UIThread.CheckAccess();
        return Task.Run(async () =>
        {
            Kind kind = item.Kind switch
            {
                DroppedFileKind.ResourcePack => Kind.Resourcepack,
                DroppedFileKind.ShaderPack => Kind.Shader,
                _ => throw new InvalidDataException("Expected a resource or shader pack.")
            };
            string name = Leaf(Path.GetFileName(item.Path));
            string root = Path.GetFullPath(folder);
            string target = Resolve(root,name);
            if (Path.GetFullPath(item.Path).Equals(target,OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) return false;
            ct.ThrowIfCancellationRequested();
            Directory.CreateDirectory(root);
            string temp = TempIn(root);
            StagePack(item,temp,ct,transfer);
            try
            {
                // StagePack already checked type, layout, lengths and CRCs. A local
                // texture pack can lack the metadata required for catalogue downloads.
                if (kind == Kind.Shader) VerifyInstallPack(temp,kind,context);
                ct.ThrowIfCancellationRequested();
                if (!File.Exists(Resolve(root,name)))
                {
                    File.Move(temp,target);
                    return true;
                }

                var previous = await Digest(target);
                var candidate = await Digest(temp);
                if (previous.SequenceEqual(candidate)) return false;
                ct.ThrowIfCancellationRequested();
                bool confirmed = fromUi ? await Dispatcher.UIThread.InvokeAsync(() => replace(target))
                    : await replace(target).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if (!confirmed) return false;

                // Either file can change while the dialog is open. Keep the
                // old copy on the same volume and never overwrite a new arrival.
                var stagedHash = await Digest(Resolve(root, Path.GetFileName(temp)));
                var currentHash = await Digest(Resolve(root, name));
                if (!candidate.SequenceEqual(stagedHash) || !previous.SequenceEqual(currentHash))
                    throw new IOException(context.T("文件已变更，请重试。","The file changed. Try again.","檔案已變更，請重試。"));
                ct.ThrowIfCancellationRequested();
                var backup = DirectoryFor(root,".jimmcl-backups/"+Guid.NewGuid().ToString("N"));
                string original = Resolve(backup,name);
                File.Move(Resolve(root,name),original);
                try { File.Move(temp,target); }
                catch
                {
                    if (!File.Exists(target)) File.Move(original,Resolve(root,name));
                    throw;
                }
                return true;
            }
            finally { File.Delete(Resolve(root,Path.GetFileName(temp))); }

            async Task<byte[]> Digest(string path)
            {
                await using var file = File.OpenRead(path);
                return await SHA256.HashDataAsync(file,ct).ConfigureAwait(false);
            }
        },ct);
    }

    // Also used by the save's data pack store, which owns its world lock,
    // destination validation and replacement transaction.
    internal static Task StagePackAsync(DroppedFile item, string temp, CancellationToken ct) =>
        Task.Run(() => StagePack(item,temp,ct),ct);

    static void StagePack(DroppedFile item, string temp, CancellationToken ct, Game.TaskTransfer? transfer = null)
    {
        ct.ThrowIfCancellationRequested();
        if (item.Kind is not (DroppedFileKind.ResourcePack or DroppedFileKind.ShaderPack or
            DroppedFileKind.DataPack or DroppedFileKind.MixedPack) || !item.Path.EndsWith(".zip",IgnoreCase) ||
            (File.GetAttributes(item.Path) & FileAttributes.ReparsePoint) != 0)
            throw ArchiveFailure(DroppedArchiveError.Unsafe);
        using var source = File.OpenRead(item.Path);
        long length = source.Length;
        if (length <= 0) throw ArchiveFailure(DroppedArchiveError.Invalid);
        if (length > 4L * 1024 * 1024 * 1024) throw ArchiveFailure(DroppedArchiveError.TooLarge);
        bool wrapped = item.Prefix.Length != 0;
        var buffer = new byte[81920];
        transfer?.FileProgress(0,1);
        var output = new FileStream(temp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None);
        try
        {
            using (output)
            {
                // For native ZIPs validate the exact bytes about to be moved.
                // For wrapped ZIPs read and rebuild directly, without extraction.
                if (!wrapped)
                {
                    long left = length;
                    while (left > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        int n = source.Read(buffer,0,(int)Math.Min(left,buffer.Length));
                        if (n == 0) throw new EndOfStreamException();
                        output.Write(buffer,0,n);
                        left -= n;
                        transfer?.FileProgress(length-left,2*length);
                    }
                    output.Position = 0;
                }
                using var archive = new ZipArchive(wrapped ? source : output,ZipArchiveMode.Read,leaveOpen:true);
                var detected = InspectArchive(item.Path,archive,ct);
                if (detected.Prefix != item.Prefix || detected.Kind != item.Kind &&
                    !(detected.Kind == DroppedFileKind.MixedPack && item.Kind is DroppedFileKind.ResourcePack or DroppedFileKind.DataPack))
                    throw ArchiveFailure(DroppedArchiveError.Invalid);
                using var rebuilt = wrapped ? new ZipArchive(output,ZipArchiveMode.Create,leaveOpen:true) : null;
                bool Included(ZipArchiveEntry entry) => !entry.FullName.EndsWith('/') &&
                    (!wrapped || entry.FullName.StartsWith(item.Prefix,StringComparison.Ordinal) && !IgnoreArchiveEntry(entry.FullName));
                // A native ZIP has already completed its copy (the first half).
                // Repacking writes and verifies in a single pass.
                long unpacked = transfer == null ? 0 : archive.Entries.Where(Included).Sum(e => e.Length);
                long done = wrapped ? 0 : unpacked, total = done + unpacked;
                foreach (var entry in archive.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!Included(entry)) continue;
                    if (rebuilt == null) CopyPackEntry(entry,Stream.Null);
                    else
                    {
                        string relative = entry.FullName[item.Prefix.Length..];
                        var next = rebuilt.CreateEntry(relative,CompressionLevel.Fastest);
                        next.LastWriteTime = entry.LastWriteTime;
                        using var destination = next.Open();
                        CopyPackEntry(entry,destination);
                    }
                }

                // InspectArchive bounds the declared total. Also enforce each
                // length and CRC as we stream the data, even for native ZIPs.
                void CopyPackEntry(ZipArchiveEntry entry,Stream destination)
                {
                    using var input = entry.Open();
                    long remaining = entry.Length;
                    uint crc = uint.MaxValue;
                    int read;
                    while ((read = input.Read(buffer)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        if ((remaining -= read) < 0) throw ArchiveFailure(DroppedArchiveError.Invalid);
                        foreach (byte b in buffer.AsSpan(0,read)) crc = PackCrcTable[(crc ^ b) & 255] ^ (crc >> 8);
                        destination.Write(buffer,0,read);
                        done += read;
                        transfer?.FileProgress(done,total);
                    }
                    if (remaining != 0 || ~crc != entry.Crc32) throw ArchiveFailure(DroppedArchiveError.Invalid);
                }
            }
            ct.ThrowIfCancellationRequested();
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    static readonly uint[] PackCrcTable = Enumerable.Range(0,256).Select(n =>
    {
        uint value = (uint)n;
        for (int i = 0; i < 8; i++) value = (value >> 1) ^ ((value & 1) == 0 ? 0u : 0xedb88320u);
        return value;
    }).ToArray();

}
