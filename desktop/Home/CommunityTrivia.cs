using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // awaEric233's public MKSS.Next JSON routes. Only these local keys can form a URL.
    // https://github.com/awaEric233/MKSS.Next/blob/main/app.py
    static readonly string[] TriviaKeys = ["a_trivia","b_issues","c_wayback","d_official"];
    sealed record Fact(string Title,string Author,string Content);
    sealed record TriviaSection(string Name,Fact[] Facts);
    sealed record TriviaCache<T>(T Value)
    {
        readonly long created = Stopwatch.GetTimestamp();
        public bool Fresh => Stopwatch.GetElapsedTime(created) < TimeSpan.FromMinutes(15);
    }
    TriviaCache<string[]>? triviaIndex;
    readonly Dictionary<string,TriviaCache<TriviaSection>> triviaSections = new();

    static string[] ParseTriviaIndex(string json)
    {
        if (json.Length is 0 or > 4096) throw new InvalidDataException();
        using var doc = JsonDocument.Parse(json,new() { MaxDepth = 4 });
        if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new InvalidDataException();
        var listed = doc.RootElement.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String)
            .Select(x => x.GetString()).ToHashSet(StringComparer.Ordinal);
        var keys = TriviaKeys.Where(listed.Contains).ToArray();
        return keys.Length != 0 ? keys : throw new InvalidDataException();
    }

    static TriviaSection ParseTriviaSection(string json)
    {
        if (json.Length is 0 or > 65536) throw new InvalidDataException();
        using var doc = JsonDocument.Parse(json,new() { MaxDepth = 8 });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("sources",out var rows) ||
            rows.ValueKind != JsonValueKind.Array) throw new InvalidDataException();
        static string Field(JsonElement item,string key,int max)
        {
            if (!item.TryGetProperty(key,out var value) || value.ValueKind != JsonValueKind.String) return "";
            var text = value.GetString()!.Trim().ReplaceLineEndings(key == "content" ? "\n" : " ");
            return text.Length <= max && !text.Any(c => c != '\n' && char.IsControl(c)) ? text : "";
        }
        var facts = new List<Fact>();
        foreach (var item in rows.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            string title = Field(item,"title",120), author = Field(item,"author",80), content = Field(item,"content",1500);
            // MKSS includes anonymous contributions with an empty author.
            if (title.Length == 0 || content.Length == 0) continue;
            facts.Add(new(title,author,content));
            if (facts.Count == 64) break;
        }
        string name = Field(root,"name",100);
        return name.Length > 0 && facts.Count > 0 ? new(name,facts.ToArray()) : throw new InvalidDataException();
    }

    internal Control CommunityTrivia()
    {
        string endpoint = CommunityCard.Find("mc-facts")!.Url;
        var tabs = new WrapPanel { ItemSpacing = 3, LineSpacing = 4, IsVisible = false };
        var body = new Border { IsVisible = false };
        var status = new Border();
        var credit = D.Caption("awaEric233 · MKSS.Next",11.5,true);
        var controls = new Border();
        var root = new StackPanel { Name = "CommunityTrivia", Spacing = 7,
            Children = { tabs,body,status,D.Line("*,Auto",credit,controls) } };
        Visual[] ancestors = [];
        CancellationTokenSource? pending = null;
        string selected = "";

        bool Visible() => !disposed && ancestors.Length > 0 && ancestors.All(v => v.IsVisible) &&
            S.HomeCards.Any(c => c.Kind == "mc-facts" && !c.Hidden);

        void Show(TriviaSection section)
        {
            int index = 0;
            var caption = D.Caption(section.Name,12,true);
            var heading = Text("",14);
            heading.FontWeight = Avalonia.Media.FontWeight.SemiBold;
            var author = D.Caption("",12,true);
            var description = Text("",13.5);
            description.LineHeight = 21;
            var position = D.Caption("",12,true);
            void Display()
            {
                var fact = section.Facts[index];
                heading.Text = fact.Title;
                author.Text = fact.Author.Length > 0 ? fact.Author : T("匿名投稿","Anonymous","匿名投稿");
                description.Text = fact.Content;
                position.Text = $"{index + 1} / {section.Facts.Length}";
            }
            var next = Click(T("换一条","Next fact","換一則"),() =>
            {
                index = (index + 1) % section.Facts.Length;
                Display();
            });
            next.Name = "NextTrivia";
            next.Classes.Add("link");
            controls.Child = section.Facts.Length > 1 ? next : null;
            string icon = selected switch { "b_issues" => "GrassPath","c_wayback" => "CobbleStone",
                "d_official" => "GoldBlock",_ => "Grass" };
            Display();
            body.Child = new StackPanel { Spacing = 6, Children =
            {
                D.Line("*,8,Auto",caption,new Border(),position),
                D.Line("28,10,*",D.Icon("Blocks/" + icon,26),new Border(),Words(heading,author)),
                description
            } };
            body.IsVisible = true;
        }

        void Cancel()
        {
            var old = pending;
            pending = null;
            old?.Cancel();
        }
        async Task Load(string key)
        {
            if (!Visible()) return;
            Cancel();
            using var current = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
            pending = current;
            current.CancelAfter(TimeSpan.FromSeconds(12));
            var ct = current.Token;
            body.IsVisible = false;
            controls.Child = null;
            status.IsVisible = true;
            status.Child = D.Caption(T("正在加载…","Loading…","正在載入…"),12,true);
            try
            {
                await WaitForWindowEntranceAsync(root,ct);
                if (triviaIndex is not { Fresh:true })
                {
                    var json = await Task.Run(() => FetchCommunityText(endpoint,ct),ct);
                    ct.ThrowIfCancellationRequested();
                    if (pending != current || !Visible()) return;
                    triviaIndex = new(ParseTriviaIndex(json));
                }
                var keys = triviaIndex.Value;
                selected = keys.Contains(key) ? key : keys[0];
                tabs.IsVisible = true;
                foreach (var button in tabs.Children.OfType<Button>())
                {
                    button.IsVisible = keys.Contains((string)button.Tag!);
                    button.Classes.Set("current",Equals(button.Tag,selected));
                }
                if (!triviaSections.TryGetValue(selected,out var section) || !section.Fresh)
                {
                    string url = endpoint + "/" + selected;
                    var json = await Task.Run(() => FetchCommunityText(url,ct),ct);
                    ct.ThrowIfCancellationRequested();
                    if (pending != current || !Visible()) return;
                    triviaSections[selected] = section = new(ParseTriviaSection(json));
                }
                Show(section.Value);
                status.IsVisible = false;
            }
            catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or
                JsonException or InvalidOperationException or OperationCanceledException or ArgumentException)
            {
                if (pending != current || !Visible() || closing.IsCancellationRequested) return;
                if (triviaSections.TryGetValue(selected,out var cached)) Show(cached.Value);
                var retry = Click(T("重试","Retry","重試"),() => _ = Load(selected));
                retry.Name = "RetryTrivia";
                retry.Classes.Add("link");
                var message = body.IsVisible ? T("正在显示上次内容","Showing saved trivia","正在顯示上次內容") :
                    T("暂时无法获取内容","Trivia unavailable","暫時無法取得內容");
                status.Child = D.Line("*,Auto",D.Caption(message,12,true),retry);
            }
            finally { if (pending == current) pending = null; }
        }
        foreach (string key in TriviaKeys)
        {
            var label = key switch
            {
                "a_trivia" => T("冷知识","Trivia","冷知識"),
                "b_issues" => T("特性","Quirks","特性"),
                "c_wayback" => T("旧版本","History","舊版本"),
                _ => T("官方","Mojang","官方")
            };
            var tab = Click(label,() => { if (key != selected) _ = Load(key); });
            tab.Name = "Trivia_" + key;
            tab.Tag = key;
            tab.Classes.Add("pill");
            tab.Padding = new Thickness(9,0);
            tabs.Children.Add(tab);
        }
        void Update()
        {
            if (!Visible()) Cancel();
            else if (pending == null) _ = Load(selected);
        }
        void VisibilityChanged(object? sender,AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == IsVisibleProperty) Update();
        }
        root.AttachedToVisualTree += (_,_) =>
        {
            ancestors = root.GetSelfAndVisualAncestors().ToArray();
            foreach (var visual in ancestors) visual.PropertyChanged += VisibilityChanged;
            Update();
        };
        root.DetachedFromVisualTree += (_,_) =>
        {
            foreach (var visual in ancestors) visual.PropertyChanged -= VisibilityChanged;
            ancestors = [];
            Cancel();
        };
        return root;
    }
}
