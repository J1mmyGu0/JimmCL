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

    // Serves a byte range and can truncate the first response to simulate a dropped connection.
    sealed class ResumeResponse(byte[] data, int cutAfter) : HttpMessageHandler
    {
        public int Requests;
        public string? Range;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            int index = Interlocked.Increment(ref Requests);
            Range = request.Headers.Range?.ToString();
            int existing = 0;
            if (request.Headers.Range?.Ranges.FirstOrDefault()?.From is { } from)
                existing = (int)from;
            if (index == 1)
            {
                // Drop the connection after sending part of the body.
                var partial = new HttpResponseMessage(HttpStatusCode.OK) { Content = new CutContent(data, cutAfter) };
                partial.Content.Headers.ContentLength = data.Length;
                return Task.FromResult(partial);
            }
            var remaining = data[existing..];
            var response = new HttpResponseMessage(existing > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(remaining)
            };
            if (existing > 0)
                response.Content.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(existing, data.Length - 1, data.Length);
            return Task.FromResult(response);
        }
    }

    sealed class CutContent(byte[] data, int cutAfter) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context)
        {
            await stream.WriteAsync(data.AsMemory(0, cutAfter));
            await stream.FlushAsync();
            throw new IOException("connection dropped");
        }
        protected override bool TryComputeLength(out long length) { length = data.Length; return true; }
        protected override Task<Stream> CreateContentReadStreamAsync() =>
            Task.FromResult<Stream>(new CutStream(data, cutAfter));
    }

    sealed class CutStream(byte[] data, int cutAfter) : MemoryStream(data, 0, cutAfter, false, false)
    {
        bool thrown;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int value = base.ReadAsync(buffer, cancellationToken).AsTask().GetAwaiter().GetResult();
            if (value == 0 && !thrown) { thrown = true; throw new IOException("connection dropped"); }
            return ValueTask.FromResult(value);
        }
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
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

            // Interrupted transfer resumes with an HTTP Range request instead of starting over.
            var resumable = file with { Name = "resume.zip" };
            var resumeHandler = new ResumeResponse(data, 100000);
            using var resumeClient = new HttpClient(resumeHandler);
            var resumeRoot = Directory.CreateTempSubdirectory("jimmcl-resume-");
            try
            {
                var resumedPath = await ResourceFiles.Download(resumeClient, resumable, resumeRoot.FullName, Kind.Resourcepack, default, transfer);
                require(File.ReadAllBytes(resumedPath).SequenceEqual(data) && !File.Exists(resumedPath + ".jimmcl-part") &&
                    resumeHandler.Requests == 2 && resumeHandler.Range == "bytes=100000-",
                    "resumed download contents, cleanup and Range request");
            }
            finally { resumeRoot.Delete(true); }
        }
        finally { root.Delete(true); }
    }).GetAwaiter().GetResult();
}
