// PCL-CE LoaderInstallerSaver, adapted to JimmCL's native task, cancellation
// and file validation. Apache-2.0, see ThirdParty/Community/NOTICE.md.
using System.IO.Compression;
using System.Security.Cryptography;
using JimmCL.Desktop.Game;

namespace JimmCL.Desktop.ResourcesUi;

internal sealed partial class InstallerCatalog
{
    internal Task<InstallerGroup[]> LoadAsync(string page, CancellationToken token) =>
        page is "forge" or "neoforge" or "optifine" or "cleanroom" ? ForgeFamilyAsync(page,token) : MetadataAsync(page,token);

    internal async Task SaveAsync(InstallerItem item, string path, TaskTransfer transfer, CancellationToken ct)
    {
        const int min = 64 * 1024, max = 512 * 1024 * 1024;
        string extension = Path.GetExtension(ResourceFiles.Leaf(item.FileName)).ToLowerInvariant();
        if (extension is not (".jar" or ".zip") || !Path.GetExtension(path).Equals(extension,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(context.T("请保留原来的文件扩展名。","Keep the original extension.","請保留原來的副檔名。"));
        string directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        string destination = ResourceFiles.Resolve(directory,Path.GetFileName(path));
        var existing = new FileInfo(destination);
        var modified = existing.Exists ? existing.LastWriteTimeUtc : (DateTime?)null;
        var size = existing.Exists ? existing.Length : -1L;
        var invalid = context.T("安装器文件校验失败。","Installer file verification failed.","安裝程式檔案校驗失敗。");
        if (item.Size is < 0 or > max || item.Urls.Length == 0) throw new InvalidDataException(invalid);
        transfer.BeginBatch(1,waitForCommit:true);
        IOException? lastError = null;
        await foreach (string url in InstallerSources(item,ct))
        {
            ct.ThrowIfCancellationRequested();
            if (!Uri.TryCreate(url,UriKind.Absolute,out var uri) || !WebPolicy.IsHttps(uri) || uri.IsLoopback || !uri.IsDefaultPort) continue;
            string temp = ResourceFiles.TempIn(directory);
            try
            {
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(TimeSpan.FromSeconds(20));
                    using var response = await context.Http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
                    timeout.CancelAfter(TimeSpan.FromMinutes(5));
                    response.EnsureSuccessStatusCode();
                    long length = response.Content.Headers.ContentLength ?? -1;
                    if (length > max) throw new InvalidDataException(invalid);
                    using var hash = item.Hash?.Length switch
                    {
                        null or 0 => null,
                        32 => IncrementalHash.CreateHash(HashAlgorithmName.MD5),
                        40 => IncrementalHash.CreateHash(HashAlgorithmName.SHA1),
                        64 => IncrementalHash.CreateHash(HashAlgorithmName.SHA256),
                        128 => IncrementalHash.CreateHash(HashAlgorithmName.SHA512),
                        _ => throw new InvalidDataException(invalid)
                    };
                    await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
                    long total = 0;
                    await using (var output = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true))
                    {
                        byte[] buffer = new byte[81920];
                        while (await stream.ReadAsync(buffer,timeout.Token) is int n && n > 0)
                        {
                            total += n;
                            if (total > max || item.Size > 0 && total > item.Size) throw new InvalidDataException(invalid);
                            hash?.AppendData(buffer,0,n);
                            transfer.RecordDownload(n);
                            transfer.FileProgress(total,item.Size > 0 ? item.Size : length);
                            await output.WriteAsync(buffer.AsMemory(0,n),timeout.Token);
                        }
                    }
                    if (total < min || item.Size > 0 && total != item.Size || length > 0 && total != length ||
                        hash != null && !Convert.ToHexString(hash.GetHashAndReset()).Equals(item.Hash,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException(invalid);
                    using var zip = ZipFile.OpenRead(temp);
                    if (zip.Entries.Count is 0 or > 100000 || !zip.Entries.Any(e => e.FullName.EndsWith(".class",StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidDataException(invalid);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or IOException or InvalidDataException or OperationCanceledException)
                {
                    lastError = new IOException(uri.Host.EndsWith(".liteloader.com", StringComparison.OrdinalIgnoreCase)
                        ? context.T("LiteLoader 旧站暂时无法提供这个版本的 HTTPS 下载。请稍后重试。",
                            "The legacy LiteLoader host cannot serve this version over HTTPS. Please retry later.",
                            "LiteLoader 舊站暫時無法提供這個版本的 HTTPS 下載。請稍後重試。")
                        : context.T("无法下载有效的安装器，请重试或检查下载源。",
                        "No valid installer was downloaded. Check the source or retry.","無法下載有效的安裝程式，請重試或檢查下載來源。"),ex);
                    continue;
                }
                ct.ThrowIfCancellationRequested();
                ResourceFiles.Resolve(directory,existing.Name);
                existing.Refresh();
                if (existing.Exists != modified.HasValue || existing.Exists && (existing.LastWriteTimeUtc != modified || existing.Length != size))
                    throw new IOException(context.T("目标文件已变更，请重新选择。","The destination changed. Select it again.","目標檔案已變更，請重新選擇。"));
                File.Move(temp,destination,modified.HasValue);
                transfer.CompleteFile();
                return;
            }
            finally { File.Delete(temp); }
        }
        throw lastError ?? new IOException(invalid);
    }
}
