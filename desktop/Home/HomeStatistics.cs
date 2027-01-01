using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // Detached/cached cards must not leave subscriptions or timers running.
    Control StatisticsView(Control view,Action<PlaySnapshot> draw,bool calendar = false)
    {
        var midnight = calendar ? new DispatcherTimer() : null;
        bool attached = false;
        void Refresh()
        {
            if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(Refresh); return; }
            if (!attached || disposed) return;
            draw(ctx.Statistics.Snapshot());
            if (midnight == null) return;
            var now = DateTimeOffset.Now;
            var tomorrow = new DateTimeOffset(now.LocalDateTime.Date.AddDays(1));
            midnight.Interval = tomorrow - now + TimeSpan.FromSeconds(1);
            midnight.Start();
        }
        if (midnight != null) midnight.Tick += (_,_) => Refresh();
        view.AttachedToVisualTree += (_,_) =>
        {
            attached = true;
            ctx.Statistics.Changed += Refresh;
            Refresh();
        };
        view.DetachedFromVisualTree += (_,_) =>
        {
            attached = false;
            ctx.Statistics.Changed -= Refresh;
            midnight?.Stop();
        };
        return view;
    }

    string PlayDuration(TimeSpan time)
    {
        int h = (int)time.TotalHours, m = time.Minutes;
        if (time > TimeSpan.Zero && h == 0 && m == 0) return T("不足 1 分钟","< 1 min","不到 1 分鐘");
        if (h == 0) return T($"{m} 分钟",$"{m} min",$"{m} 分鐘");
        if (m == 0) return T($"{h} 小时",$"{h} h",$"{h} 小時");
        return T($"{h} 小时 {m} 分钟",$"{h} h {m} min",$"{h} 小時 {m} 分鐘");
    }

    Control WeeklyPlaytimeCard()
    {
        var chart = WeeklyPlaytimeChart(false,out var refresh);
        return StatisticsView(chart,refresh,calendar:true);
    }

    Control WeeklyPlaytimeChart(bool profile,out Action<PlaySnapshot> refresh)
    {
        var total = D.Caption("",16);
        var prefix = profile ? "Profile" : "";
        total.Name = prefix + "WeeklyPlaytimeTotal";
        total.FontWeight = FontWeight.SemiBold;
        var range = D.Caption("",12,true);
        range.Classes.Add("versionHeading");
        var summary = profile
            ? D.Line("*,Auto",Line(12,ProfileHeading(CardSymbol("playtime",16),T("本周游玩时长","This week","本週遊玩時長")),range),total)
            : D.Line("*,Auto",total,range);
        var chart = new Grid { ColumnDefinitions = new("*,*,*,*,*,*,*"), Height = 94 };
        var hint = D.Caption(T("启动 Minecraft 后开始计时","Launch Minecraft to start tracking","啟動 Minecraft 後開始計時"),12,true);
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.Margin = new Thickness(0,0,0,18);
        var bars = new Border[7];
        var days = new TextBlock[7];
        var values = new TextBlock[7];
        var labels = T("周一 周二 周三 周四 周五 周六 周日","Mon Tue Wed Thu Fri Sat Sun","週一 週二 週三 週四 週五 週六 週日").Split(' ');
        for (int i = 0; i < 7; i++)
        {
            days[i] = D.Caption(labels[i],12);
            days[i].HorizontalAlignment = HorizontalAlignment.Center;
            values[i] = D.Caption("",11,true);
            values[i].Classes.Add("versionHeading");
            values[i].HorizontalAlignment = HorizontalAlignment.Center;
            bars[i] = new Border { Name = prefix + "PlaytimeBar" + i, CornerRadius = new(4,4,2,2),
                Margin = new Thickness(4,3,4,0), MaxWidth = profile ? 44 : 32, Background = Blue };
            var column = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Spacing = 3,
                Children = { values[i],bars[i],days[i] } };
            Cell(chart,new Border { Background = Brushes.Transparent, Child = column },0,i);
        }
        var root = new StackPanel { Spacing = 7, Margin = new Thickness(0,profile ? 0 : 4,0,0),
            Children = { summary,new Grid { Children = { chart,hint } } } };
        refresh = snapshot =>
        {
            var start = snapshot.Monday;
            range.Text = $"{start:M/d} – {start.AddDays(6):M/d}";
            total.Text = PlayDuration(TimeSpan.FromTicks(snapshot.Days.Sum(d => d.Ticks)));
            var max = snapshot.Days.Max();
            hint.IsVisible = max == TimeSpan.Zero;
            var today = DateOnly.FromDateTime(DateTime.Today);
            for (int i = 0; i < 7; i++)
            {
                var duration = snapshot.Days[i];
                var day = start.AddDays(i);
                bool currentDay = day == today;
                days[i].Foreground = currentDay ? Blue : D.Grey;
                days[i].FontWeight = currentDay ? FontWeight.SemiBold : FontWeight.Normal;
                bars[i].Opacity = duration == TimeSpan.Zero ? .14 : currentDay ? 1 : .64;
                bars[i].Height = duration == TimeSpan.Zero ? 2 : Math.Max(5,52 * (duration / max));
                values[i].Text = duration == TimeSpan.Zero ? "" : duration.TotalMinutes < 1 ? "<1m" :
                    $"{(int)duration.TotalHours}:{duration.Minutes:00}";
                string detail = $"{labels[i]}  {day:M/d}  ·  {PlayDuration(duration)}";
                ToolTip.SetTip(chart.Children[i],detail);
                AutomationProperties.SetName(chart.Children[i],detail);
            }
        };
        return root;
    }

    Control LaunchCountsCard()
    {
        Control Metric(string label,string art,string name,out TextBlock value)
        {
            var icon = D.Icon(art,30);
            value = D.Caption("",26);
            value.Name = name;
            value.FontWeight = FontWeight.SemiBold;
            value.Classes.Add("versionHeading");
            value.HorizontalAlignment = HorizontalAlignment.Center;
            var caption = D.Caption(label,13,true);
            caption.HorizontalAlignment = HorizontalAlignment.Center;
            return new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center,
                Children = { icon,value,caption } };
        }
        var divider = new Border { Background = Ink("#E5E9F2"), Height = 76, VerticalAlignment = VerticalAlignment.Center };
        var root = D.Line("*,1,*",Metric("JimmCL","Branding/JimmCL","JimmCLStarts",out var launcher),divider,
            Metric("Minecraft","Blocks/Grass","MinecraftStarts",out var minecraft));
        root.MinHeight = 127;
        return StatisticsView(root,snapshot =>
        {
            launcher.Text = snapshot.LauncherStarts.ToString();
            minecraft.Text = snapshot.GameStarts.ToString();
        });
    }
}
