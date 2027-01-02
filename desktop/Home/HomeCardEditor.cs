using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    sealed partial class HomeBoard
    {
        void Editor(HomeCardSpec? previous)
        {
            if (pageHost == null) return;
            editing = true;
            editedItem = previous;
            heading!.Text = owner.CardName("custom");
            var name = Field(previous?.Title ?? "",T("卡片标题","Card title","卡片標題"));
            name.Name = "HomeCardTitle";
            name.MaxLength = 40;
            var code = Field(previous?.Markup ??
                "<TextBlock Text=\"" + T("欢迎回来，冒险家！","Welcome back, adventurer!","歡迎回來，冒險家！") + "\" />");
            code.Name = "HomeCardCode";
            code.AcceptsReturn = true;
            code.TextWrapping = TextWrapping.Wrap;
            code.Height = 112;
            code.MaxLength = HomeCardSpec.MaxMarkup;
            code.VerticalContentAlignment = VerticalAlignment.Top;
            var choices = new Grid { ColumnDefinitions = new(string.Join(",",HomeCardSpec.Kinds.Select(_ => "*"))) };
            var chosen = HomeCardSpec.Kinds.Contains(previous?.Icon) ? previous!.Icon : "custom";
            var preview = new Border { Name = "HomeCardPreview", MinHeight = 68 };
            var save = DialogButton(T("保存","Save","儲存"),true);
            save.Name = "SaveHomeCard";
            var cancel = DialogButton(T("取消","Cancel","取消"));
            var actions = Line(0,cancel,save);
            actions.HorizontalAlignment = HorizontalAlignment.Right;
            var form = new StackPanel { Spacing = 9, Margin = new Thickness(18,14,18,16) };
            HomeCardSpec? draft = null;
            var debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            void Refresh()
            {
                debounce.Stop();
                draft = null;
                var caption = name.Text?.Trim() ?? "";
                var body = owner.InlineCard(code.Text ?? "");
                if (body == null)
                    preview.Child = D.Hint(D.HintText(owner.BadCardText));
                else
                {
                    var title = CardHeading(caption == "" ? owner.CardName("custom") : caption);
                    var content = new StackPanel { Spacing = 9, Children =
                        { D.Line("18,9,*",owner.CardSymbol(chosen,16),new Border(),title),body } };
                    preview.Child = D.Card(content);
                    if (caption.Length > 0)
                        draft = new("custom",caption,code.Text!,chosen,editedItem?.Hidden ?? false);
                }
                save.IsEnabled = draft != null;
            }
            void Select(string key)
            {
                chosen = key;
                foreach (var b in choices.Children.OfType<Button>())
                {
                    bool selected = b.Tag as string == key;
                    b.Background = selected ? (IBrush)Application.Current!.Resources["ColorBrush8"]! : Brushes.Transparent;
                    b.BorderBrush = selected ? owner.Blue : Brushes.Transparent;
                }
                Refresh();
            }
            foreach (var key in HomeCardSpec.Kinds)
            {
                var option = D.Surface(owner.CardSymbol(key,17),() => Select(key));
                option.Name = "HomeIcon_" + key;
                option.Tag = key;
                option.Height = 34;
                option.HorizontalContentAlignment = HorizontalAlignment.Center;
                option.BorderThickness = new Thickness(1);
                option.CornerRadius = new(4);
                HomeTip(option,owner.CardName(key));
                Grid.SetColumn(option,choices.Children.Count);
                choices.Children.Add(option);
            }
            void Changed()
            {
                save.IsEnabled = false;
                debounce.Stop();
                debounce.Start();
            }
            debounce.Tick += (_,_) => Refresh();
            form.DetachedFromVisualTree += (_,_) => debounce.Stop();
            name.TextChanged += (_,_) => Changed();
            code.TextChanged += (_,_) => Changed();
            save.Click += (_,_) =>
            {
                Refresh();
                if (draft == null) return;
                Put(draft,editedItem);
                ShowList();
            };
            cancel.Click += (_,_) => ShowList();
            form.Children.Add(Text(T("标题","Title","標題")));
            form.Children.Add(name);
            form.Children.Add(Text(T("图标","Icon","圖示")));
            form.Children.Add(choices);
            form.Children.Add(Text(T("卡片内容 · XAML","Card content · XAML","卡片內容 · XAML")));
            form.Children.Add(code);
            var helper = Text(T("支持 TextBlock、MyHint 和 HTTPS 网页按钮。","Use TextBlock, MyHint and HTTPS link buttons.",
                "支援 TextBlock、MyHint 和 HTTPS 網頁按鈕。"),12);
            helper.Foreground = D.Grey;
            form.Children.Add(helper);
            form.Children.Add(Text(T("预览","Preview","預覽")));
            form.Children.Add(preview);
            var footer = new Grid { Margin = new Thickness(16,8,16,14), ColumnDefinitions = new("*,Auto") };
            Cell(footer,actions,0,1);
            if (previous != null)
            {
                bool armed = false;
                var delete = DialogButton(T("删除","Delete","刪除"),warning:true);
                delete.Margin = default;
                delete.HorizontalAlignment = HorizontalAlignment.Left;
                delete.Click += (_,_) =>
                {
                    if (!armed)
                    {
                        armed = true;
                        delete.Content = T("确认删除","Confirm","確認刪除");
                        return;
                    }
                    if (editedItem == null) return;
                    int index = Index(editedItem);
                    if (index < 0) return;
                    var existing = cards.Children.FirstOrDefault(x => ReferenceEquals(x.Tag,editedItem));
                    if (existing != null) cards.Children.Remove(existing);
                    Items.RemoveAt(index);
                    Commit(null);
                    ShowList();
                };
                Cell(footer,delete,0);
            }
            var body = new Grid { RowDefinitions = new("*,Auto") };
            Cell(body,new ScrollViewer { Content = form },0);
            Cell(body,footer,1);
            pageHost.Child = body;
            Select(chosen);
            Dispatcher.UIThread.Post(() => name.Focus(),DispatcherPriority.Loaded);
        }
    }
}
