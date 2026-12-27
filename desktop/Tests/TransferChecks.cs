using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.ResourcesUi;

internal static class TransferChecks
{
    // A complete download through the resource pipeline, without a network request.
    sealed class LocalResponse(byte[] data) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) });
        }
    }

    public static void Run(Action<bool,string> require) => Task.Run(async () =>
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            using var entry = archive.CreateEntry("sample", CompressionLevel.NoCompression).Open();
            entry.Write(new byte[160000]);
        }
        var data = stream.ToArray();
        var file = new ResourceFile("fixture","1","test.zip","https://example.invalid/test.zip",data.Length,
            Convert.ToHexString(SHA512.HashData(data)),[],[],"","release",[]);
        var root = Directory.CreateTempSubdirectory("jimmcl-transfer-");
        using var client = new HttpClient(new LocalResponse(data));
        var transfer = new TaskTransfer(_ => { });
        try
        {
            var path = await ResourceFiles.Download(client, file, root.FullName, Kind.Resourcepack, default, transfer);
            require(File.ReadAllBytes(path).SequenceEqual(data), "fixture download contents");
            require(transfer.Snapshot() is { Fraction: 1, Remaining: 0 }, "verified file not counted");
            var corrupt = file with { Name = "wrong-size.zip", Size = file.Size + 1 };
            bool rejected = false;
            try { await ResourceFiles.Download(client, corrupt, root.FullName, Kind.Resourcepack, default, transfer); }
            catch (InvalidDataException) { rejected = true; }
            require(rejected && transfer.Snapshot().Remaining == 1, "invalid download counted as complete");
            require(root.GetFiles().Single().FullName == path, "failed download left staged files");
        }
        finally { root.Delete(true); }
    }).GetAwaiter().GetResult();
}
