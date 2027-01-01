using System.Text;
using System.Xml;
using System.Xml.Linq;
using Avalonia.Controls;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    sealed class CommunityPageView : StackPanel
    {
        public required Action Refresh { get; init; }
    }

    // Use the source document strictly as data for the selected built-in template.
    // In particular, no markup extension, style trigger or downloaded action can run.
    internal Control RenderCommunityPage(string kind,XElement root)
    {
        var content = kind switch
        {
            "daily-pack" or "skin-picks" or "mod-picks" => CommunityGallery(kind,root),
            _ => CommunityReading(kind,root)
        };
        return content ?? throw new InvalidDataException();
    }

    Control CommunityPage(CommunityCard source)
    {
        var body = new Border();
        var notice = new Border();
        var cache = Path.Combine(ctx.Data,"community-" + source.Kind + ".xml");
        CancellationTokenSource? pending = null;
        DateTime lastSuccess = DateTime.MinValue;
        var view = new CommunityPageView { Refresh = Refresh, Children = { notice,body } };
        void Refresh() => _ = Load(true);

        async Task Load(bool manual)
        {
            if (disposed || pending != null || !S.HomeCards.Any(c => c.Kind == source.Kind && !c.Hidden)) return;
            using var current = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
            pending = current;
            var ct = current.Token;
            notice.Child = D.Caption(manual ? T("刷新中…","Refreshing…","重新整理中…")
                : T("正在加载…","Loading…","正在載入…"),12,true);
            try
            {
                await WaitForWindowEntranceAsync(body,ct);
                if (!manual && body.Child == null)
                {
                    try
                    {
                        var info = new FileInfo(cache);
                        if (info.Exists && info.Length is > 0 and <= MaxHomeBytes &&
                            (info.Attributes & FileAttributes.ReparsePoint) == 0)
                        {
                            var saved = await Task.Run(async () =>
                            {
                                await using var input = File.OpenRead(cache);
                                var buffer = new byte[MaxHomeBytes+1];
                                int size = await input.ReadAtLeastAsync(buffer,buffer.Length,false,ct);
                                if (size > MaxHomeBytes) throw new InvalidDataException();
                                return HomeDocument(new UTF8Encoding(false,true).GetString(buffer,0,size),ct);
                            },ct);
                            ct.ThrowIfCancellationRequested();
                            body.Child = RenderCommunityPage(source.Kind,saved);
                            lastSuccess = info.LastWriteTimeUtc;
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                        or XmlException or ArgumentException or InvalidOperationException) { }
                }
                if (body.Child != null)
                {
                    notice.Child = null;
                    var age = DateTime.UtcNow - lastSuccess;
                    if (!manual && age >= TimeSpan.Zero && age < TimeSpan.FromMinutes(10)) return;
                }

                var (markup,root) = await Task.Run(async () =>
                {
                    var text = await FetchCommunityText(source.Url,ct);
                    return (text,HomeDocument(text,ct));
                },ct);
                ct.ThrowIfCancellationRequested();
                var next = RenderCommunityPage(source.Kind,root);
                body.Child = next;
                notice.Child = null;
                lastSuccess = DateTime.UtcNow;
                // Never replace a good offline copy with a server error or an unknown template.
                try { await Task.Run(() => LocalState.Write(cache,Encoding.UTF8.GetBytes(markup)),ct); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            catch (Exception error)
            {
                if (pending != current || closing.IsCancellationRequested) return;
                if (body.Child == null) notice.Child = UnavailableHomeSource(error,Refresh);
                else
                {
                    var retry = Click(T("重试","Retry","重試"),Refresh);
                    retry.Classes.Add("link");
                    retry.Name = "RetryHomeSource";
                    notice.Child = D.Line("*,Auto",D.Caption(T("正在显示上次内容","Showing saved content","正在顯示上次內容"),12,true),retry);
                }
            }
            finally { if (pending == current) pending = null; }
        }
        view.AttachedToVisualTree += (_,_) => _ = Load(false);
        view.DetachedFromVisualTree += (_,_) =>
        {
            var old = pending;
            pending = null;
            old?.Cancel();
        };
        return view;
    }
}
