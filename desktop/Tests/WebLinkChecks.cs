using System.Net;
using System.Security.Cryptography;
using JimmCL.Desktop;
using JimmCL.Desktop.Clients;
using JimmCL.Desktop.Maintenance;
using JimmCL.Desktop.Utility;

internal static class WebLinkChecks
{
    sealed class Transport(byte[] data) : HttpMessageHandler
    {
        internal readonly List<Uri> Requests = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!);
            if (request.RequestUri!.AbsolutePath == "/redirect")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.TemporaryRedirect)
                    { Headers = { Location = new Uri("http://example.invalid/blocked") } });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) });
        }
    }

    internal static void Run(Action<bool,string> require)
    {
        string[] rejected = ["http://example.invalid/file", "http://127.0.0.1:8080/file",
            "https://user@example.invalid/file", "file:///local/file", "relative/file", "https://"];
        const string url = "https://example.invalid/file?version=2";
        var help = HelpCatalog.ForHome("en-US");
        foreach (var link in rejected)
            require(!UiKit.IsSafeHttpLink(link) && HelpRenderer.ResolveWebLink(help,link) == null,
                "client and help links reject invalid or non-HTTPS targets");
        require(UiKit.IsSafeHttpLink(url) && HelpRenderer.ResolveWebLink(help,url+"#details")?.AbsoluteUri == url+"#details",
            "HTTPS help links preserve queries and fragments");
        require(!MainWindow.IsCommunityPictureUrl("http://cdn.modrinth.com/image.png") &&
            MainWindow.IsCommunityPictureUrl("https://cdn.modrinth.com/image.png"),"community thumbnails require HTTPS");

        var root = Directory.CreateTempSubdirectory("jimmcl-web-links-");
        try
        {
            byte[] data = "fixture"u8.ToArray();
            string hash = Convert.ToHexString(SHA256.HashData(data));
            var transport = new Transport(data);
            using var context = new DesktopContext(null!,root.FullName,new DesktopSettings { Root = root.FullName },transport);
            var utility = new UtilityPages(context);
            var horizon = new HorizonStore(context);
            foreach (var link in rejected)
                require(utility.ValidateDownloadInputs(link,"file",root.FullName,out var parsed,out var target)?.Contains("HTTPS") == true &&
                    parsed == null && target.Length == 0,"manual download form rejects insecure links");
            require(utility.ValidateDownloadInputs(url,"file",root.FullName,out var address,out var path) == null &&
                address?.AbsoluteUri == url,"manual download form accepts HTTPS");

            Task.Run(async () =>
            {
                string blocked = Path.Combine(root.FullName,"blocked");
                foreach (var link in rejected.Where(s => Uri.TryCreate(s,UriKind.RelativeOrAbsolute,out _)))
                {
                    try
                    {
                        await utility.DownloadFileAsync(new Uri(link,UriKind.RelativeOrAbsolute),Path.Combine(blocked,"file"),null,null,default);
                        throw new InvalidOperationException("manual download bypassed form validation");
                    }
                    catch (ArgumentException ex) when (ex.ParamName == "uri") { }
                    try
                    {
                        await horizon.DownloadVerifiedAsync(link,Path.Combine(blocked,"package"),data.Length,hash,"SHA256",null,default);
                        throw new InvalidOperationException("Horizon accepted a non-HTTPS download");
                    }
                    catch (InvalidDataException ex) when (ex.Message.Contains("HTTPS")) { }
                }
                require(transport.Requests.Count == 0 && !Directory.Exists(blocked),
                    "rejected addresses never reach the transport or create output folders");
                foreach (string targetUrl in new[] { "http://example.invalid/file", "https://user@example.invalid/",
                    "https://example.invalid/redirect" })
                {
                    try
                    {
                        using var response = await context.Http.GetAsync(targetUrl);
                        throw new InvalidOperationException("transport accepted insecure request or redirect");
                    }
                    catch (HttpRequestException) { }
                }
                require(transport.Requests.Count == 1 && transport.Requests[0].AbsolutePath == "/redirect",
                    "the shared HTTP client only sent the initial HTTPS request");
                transport.Requests.Clear();
                var file = await utility.DownloadFileAsync(address!,path,hash,null,default);
                var size = await horizon.DownloadVerifiedAsync(url,path+".package",data.Length,hash,"SHA256",null,default);
                require(file.BytesWritten == data.Length && size == data.Length && transport.Requests.Count == 2 &&
                    transport.Requests.All(u => u.AbsoluteUri == url),"manual and Horizon downloads preserve verified HTTPS URLs");
            }).GetAwaiter().GetResult();
        }
        finally { root.Delete(true); }
    }
}
