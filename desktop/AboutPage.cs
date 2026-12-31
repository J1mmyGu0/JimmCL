using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Branding = JimmCL.Desktop.Multiplayer.Engine.JimmBranding;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // PageOtherAbout.xaml and JimmBranding.vb define the order, wording and artwork.
    // The desktop build keeps the original launcher credits separate from port dependencies.
    const string AboutPcl = "https://github.com/Meloong-Git/PCL";
    const string AboutCommunity = "https://github.com/PCL-Community/PCL-CE";
    const string AboutApache = "https://www.apache.org/licenses/LICENSE-2.0";

    Button AboutLink(string label, string url, bool inline = false)
    {
        var button = Click(label, () => ctx.Open(url));
        ToolTip.SetTip(button,url);
        if (inline) button.Classes.Add("link");
        else
        {
            button.Height = 35;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        return button;
    }

    Control AboutArt(string relative, bool logo = false)
    {
        if (relative == "Terracotta")
        {
            return new PathIcon
            {
                Data = Geometry.Parse("M1 3 H11 V11 H1Z M13 3 H23 V11 H13Z M1 13 H6 V21 H1Z M8 13 H16 V21 H8Z M18 13 H23 V21 H18Z"),
                Foreground = Blue, Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
        }
        var file = Path.Combine(AppContext.BaseDirectory,"Images",relative);
        if (!icons.TryGetValue(file,out var bitmap))
        {
            try
            {
                using var source = File.OpenRead(file);
                icons[file] = bitmap = new Bitmap(source);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return new Border { Width = logo ? 50 : 34 };
            }
        }
        var image = new Image
        {
            Source = bitmap, Width = logo ? 50 : 34, Height = logo ? 50 : 34,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            Stretch = logo ? Stretch.Uniform : Stretch.UniformToFill
        };
        if (!logo) image.Clip = new EllipseGeometry { Center = new Point(17,17), RadiusX = 17, RadiusY = 17 };
        if (relative == "Branding/Developer.jpg") image.Name = "ImageAboutJimmAuthor";
        RenderOptions.SetBitmapInterpolationMode(image,BitmapInterpolationMode.HighQuality);
        return image;
    }

    void AboutPerson(Grid list,int row,string art,string name,string description,Button? link = null)
    {
        Cell(list,AboutArt(art),row);
        var title = Text(name,14);
        var subtitle = Text(description,12);
        subtitle.Opacity = .67;
        var labels = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, Spacing = 2,
            Margin = new Thickness(5,3,12,3), Children = { title,subtitle }
        };
        if (name == Branding.Developer) labels.Name = "ItemAboutJimmAuthor";
        if (link == null) Grid.SetColumnSpan(labels,2);
        Cell(list,labels,row,1);
        if (link != null)
        {
            link.VerticalAlignment = VerticalAlignment.Center;
            Cell(list,link,row,2);
        }
    }

    Control AboutPage()
    {
        var authors = new Grid { ColumnDefinitions = new("40,*,150"), RowDefinitions = new("50,45"), Margin = new Thickness(6,2,6,0) };
        AboutPerson(authors,0,"Heads/LTCat.jpg",Branding.OriginalAuthor,
            T("PCL 原作者","Original author of PCL","PCL 原作者"),AboutLink(T("PCL 仓库","PCL repository","PCL 儲存庫"),AboutPcl));
        AboutPerson(authors,1,"Branding/Developer.jpg",Branding.Developer,
            T("JimmCL 的开发者","Developer of JimmCL","JimmCL 的開發者"),
            AboutLink(T("GitHub 仓库","GitHub repository","GitHub 儲存庫"),Branding.RepositoryUrl));
        var about = Card(Text(T("关于","About","關於"),17),authors);

        var logo = new Grid { ColumnDefinitions = new("50,15,*") };
        logo.Children.Add(AboutArt("Branding/JimmCL.png",true));
        var product = new TextBlock { Text = Branding.ProductName, FontSize = 22, FontWeight = FontWeight.SemiBold };
        var version = Text(updates.DisplayVersion);
        version.Name = "LabAboutVersion";
        version.Opacity = .72;
        Cell(logo,new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { product,version } },0,2);
        var summary = Text(T("把自己想用的小功能塞进 PCL，慢慢改成顺手的样子喵",
            "A few things I wanted in PCL, one small change at a time.",
            "把自己想用的小功能塞進 PCL，慢慢改成順手的樣子喵"));
        var identity = Text(T("JimmCL 是叶满径基于 PCL 公开源码独立修改、维护和发布的第三方改版。PCL 原作者龙腾猫跃未参与或背书本改版。JimmCL 的问题请仅向本项目反馈。",
            "叶满径 independently develops, maintains and publishes JimmCL, a derivative of the public PCL source. PCL’s original author 龙腾猫跃 has no role in or endorsement of this edition. Please report JimmCL issues to this project only.",
            "JimmCL 是叶满径基於 PCL 公開原始碼獨立修改、維護和發佈的第三方改版。PCL 原作者龙腾猫跃未參與或背書本改版。JimmCL 的問題請僅向本專案回報。"));
        identity.Foreground = Blue;
        var notice = new Border
        {
            Background = Ink("#132A7DDD"), BorderBrush = Blue, BorderThickness = new Thickness(2,0,0,0),
            Padding = new Thickness(12,8), CornerRadius = new CornerRadius(3), Child = identity
        };
        var update = ActionButton(T("软件更新","Software updates","軟體更新"),() => Navigate("updates"));
        update.Name = "BtnAboutUpdate";
        update.Width = 130;
        update.Height = 34;
        update.HorizontalAlignment = HorizontalAlignment.Left;
        var introduction = Card(new StackPanel
        {
            Margin = new Thickness(6,9,6,4), Spacing = 14,
            Children = { logo,summary,notice,update }
        });

        var terms = AboutLink(T("查看 JimmCL 条款","JimmCL terms","檢視 JimmCL 條款"),Branding.RepositoryUrl + "/blob/main/JIMMCL-TERMS.md");
        var issues = AboutLink(T("反馈 JimmCL 问题","Report an issue","回報 JimmCL 問題"),Branding.RepositoryUrl + "/issues");
        terms.Width = issues.Width = 160;
        var actions = new WrapPanel { ItemSpacing = 15, LineSpacing = 8, Children = { terms,issues } };
        var links = new WrapPanel
        {
            ItemSpacing = 18, LineSpacing = 8,
            Children =
            {
                AboutLink("GitHub",Branding.RepositoryUrl,true),
                AboutLink("GitCode","https://gitcode.com/J1mmyGu0/JimmCL",true),
                AboutLink(T("赞助原作者","Support the PCL author","贊助原作者"),"https://meloong.com/afd/a/LTCat",true)
            }
        };
        const string groupNumber = "1135741043";
        var website = AboutLink("https://jimmcl.yjlt.top/", "https://jimmcl.yjlt.top/", true);
        website.Name = "BtnAboutWebsite";
        var copyGroup = Click(T("复制群号","Copy group number","複製群號"), () => { });
        copyGroup.Name = "BtnAboutCopyGroup";
        copyGroup.Click += async (_,_) =>
        {
            try
            {
                if (Clipboard is not { } clipboard) throw new InvalidOperationException();
                await clipboard.SetTextAsync(groupNumber);
                Report(T("已复制 QQ 群号。","QQ group number copied.","已複製 QQ 群號。"));
            }
            catch (Exception)
            {
                Report(T("无法复制，请手动选择群号。","Could not copy. Select the number manually.","無法複製，請手動選取群號。"), HintKind.Red);
            }
        };
        var community = new WrapPanel
        {
            ItemSpacing = 12, LineSpacing = 6,
            Children =
            {
                new SelectableTextBlock { Text = T("QQ 交流群 ","QQ community group ","QQ 交流群 ") + groupNumber,
                    VerticalAlignment = VerticalAlignment.Center },
                copyGroup, website
            }
        };
        var support = Card(Text(T("使用条款与支持","Terms and support","使用條款與支援"),17),
            new StackPanel { Margin = new Thickness(10,2,10,4), Spacing = 12, Children = { actions,community,links } });
        var acknowledgements = Card(Text(T("特别鸣谢","Special thanks","特別鳴謝"),17),AboutAcknowledgements());
        var licenses = new StackPanel { Margin = new Thickness(24,2,24,18), Spacing = 18 };
        var copyright = MyCard.Collapsible(T("许可与版权声明","Licenses and copyright","授權與著作權聲明"),licenses,
            populate: () => FillAboutCredits(licenses));
        return Scroll(about,introduction,support,acknowledgements,AboutPort(),copyright);
    }

    Control AboutAcknowledgements()
    {
        var list = new Grid { ColumnDefinitions = new("40,*,150"), Margin = new Thickness(6,2,6,0) };
        for (int i = 0; i < 10; i++) list.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = 45 });
        AboutPerson(list,0,"Heads/bangbang93.png","bangbang93",
            T("提供 BMCLAPI 镜像源和 Forge 安装工具，详见 bmclapi.bangbang93.com",
                "Provides the BMCLAPI mirror and Forge installer at bmclapi.bangbang93.com.",
                "提供 BMCLAPI 鏡像來源與 Forge 安裝工具，詳見 bmclapi.bangbang93.com"),
            AboutLink(T("赞助镜像源","Support the mirror","贊助鏡像來源"),"https://meloong.com/afd/a/bangbang93"));
        AboutPerson(list,1,"Heads/wiki.png",T("MC 百科","MC百科","MC 百科"),
            T("提供了 Mod 名称的中文翻译和更多相关信息！","Chinese translations of mod names and additional details.","提供了 Mod 名稱的中文翻譯與更多相關資訊！"),
            AboutLink(T("打开百科","Open the wiki","開啟百科"),"https://www.mcmod.cn"));
        AboutPerson(list,2,"Heads/z0z0r4.png","z0z0r4",
            T("提供了 MCIM 社区资源镜像源和帮助库图床！","The MCIM community resource mirror and image hosting for Help.","提供了 MCIM 社群資源鏡像來源與說明庫圖片託管！"),
            AboutLink(T("MCIM 主页","MCIM home","MCIM 首頁"),"https://github.com/mcmod-info-mirror"));
        AboutPerson(list,3,"Terracotta","Terracotta · Burning_TNT",
            T("使用陶瓦联机分享游戏世界","World sharing with Terracotta multiplayer.","使用陶瓦連線分享遊戲世界"),
            AboutLink(T("GitHub 页面","GitHub page","GitHub 頁面"),"https://github.com/burningtnt/Terracotta"));
        AboutPerson(list,4,"Heads/ChongQing.png",T("重庆大学开源软件镜像站","Chongqing University Open Source Mirror","重慶大學開源軟體鏡像站"),
            T("提供了 PCL 启动器及 Minecraft 部分开源项目的镜像分发！","Mirrors PCL and selected open-source Minecraft projects.","提供 PCL 啟動器與部分 Minecraft 開源專案的鏡像分發！"),
            AboutLink(T("打开镜像站","Visit mirror","開啟鏡像站"),"https://mirrors.cqu.edu.cn/"));
        AboutPerson(list,5,"Heads/00ll00.png","00ll00",
            T("提供了 Java Launch Wrapper 和一些重要服务支持！","Java Launch Wrapper and support for key services.","提供了 Java Launch Wrapper 與一些重要服務支援！"));
        AboutPerson(list,6,"Heads/Patrick.png","Patrick",
            T("设计并制作了 PCL 图标，让我从做图标的水深火热中得到了解脱……","Designed and created the PCL icon.","設計並製作了 PCL 圖示，讓我從做圖示的水深火熱中得到了解脫……"));
        AboutPerson(list,7,"Heads/Hao_Tian.jpg","Hao_Tian",
            T("在内测中找出了一大堆没人想得到的诡异 Bug，有非同寻常的 Bug 体质","Found an extraordinary number of unexpected bugs in private testing.","在內測中找出了一大堆沒人想得到的詭異 Bug，有非同尋常的 Bug 體質"));
        AboutPerson(list,8,"Heads/MCBBS.png",T("Minecraft 中文论坛","Minecraft Chinese Forum","Minecraft 中文論壇"),
            T("虽然已经关站了，但感谢此前提供了 MCBBS 镜像源……","For providing the former MCBBS mirror.","雖然已經關站了，但感謝此前提供了 MCBBS 鏡像來源……"));
        AboutPerson(list,9,"Heads/PCL2.png",T("PCL 内群的各位","PCL’s private testing group","PCL 內群的各位"),
            T("感谢内群的沙雕网友们这么久以来对我和 PCL 的支持与鼓励！","For years of support and encouragement for PCL and its author.","感謝內群的沙雕網友們這麼久以來對我和 PCL 的支持與鼓勵！"));
        return list;
    }

    Control AboutPort()
    {
        var edition = updates.DisplayVersion;
        var runtime = new SelectableTextBlock
        {
            Text = "Jimm Craft Launcher · " + edition + "\n" + RuntimeInformation.OSDescription + " · " +
                RuntimeInformation.ProcessArchitecture + " · " + RuntimeInformation.FrameworkDescription,
            TextWrapping = TextWrapping.Wrap
        };
        var community = Text(T("导航控件、部分动画及平台规则改编自 PCL 社区版，遵循 Apache 2.0 许可。",
            "Navigation, some animations and platform rules are adapted from PCL Community Edition under the Apache License 2.0.",
            "導覽控制項、部分動畫及平台規則改編自 PCL 社群版，遵循 Apache 2.0 授權。"));
        return Card(Text(T("跨平台版本","Desktop edition","跨平台版本"),17),runtime,community,
            Row(AboutLink("PCL CE",AboutCommunity,true),
                AboutLink(T("来源代码","Source code","來源程式碼"),AboutCommunity + "/tree/9599975887603c4d7984b3c909320fd0e60f95d9",true),
                AboutLink("Apache 2.0",AboutApache,true)));
    }

    void FillAboutCredits(StackPanel host)
    {
        var source = T("查看来源网站","View source","檢視來源網站");
        var license = T("查看许可文档","View license","檢視授權文件");
        void Add(AboutCredit entry)
        {
            var name = Text(entry.Name);
            name.FontWeight = FontWeight.SemiBold;
            name.VerticalAlignment = VerticalAlignment.Top;
            var links = new WrapPanel { ItemSpacing = 16, LineSpacing = 5 };
            links.Children.Add(AboutLink(source,entry.Source,true));
            if (entry.License != null) links.Children.Add(AboutLink(license,entry.License,true));
            var line = new Grid { ColumnDefinitions = new("160,*"), Children = { name } };
            Cell(line,Column(Text(entry.Notice),links),0,1);
            host.Children.Add(line);
        }
        Add(new("Plain Craft Launcher",T("原作者龙腾猫跃。适用《PCL 分发有限许可》。",
            "Original author 龙腾猫跃. PCL Limited Distribution License.","原作者龙腾猫跃。適用《PCL 分發有限許可》。"),
            AboutPcl,"https://shimo.im/docs/rGrd8pY8xWkt6ryW"));
        Add(new("PCL Community Edition","Copyright © PCL Community Edition contributors\nApache License, Version 2.0.",AboutCommunity,AboutApache));
        host.Children.Add(Text(T("原版 PCL 的第三方声明","Third-party notices from the original PCL","原版 PCL 的第三方聲明"),17));
        foreach (var entry in OriginalAboutCredits) Add(entry);
    }

    sealed record AboutCredit(string Name,string Notice,string Source,string? License);
    // Third-party attribution and original link pairs in PageOtherAbout.xaml.
    static readonly AboutCredit[] OriginalAboutCredits =
    [
        new("Java Launch Wrapper","Copyright © 2022 00ll00\nLicensed under the MIT License.",
            "https://github.com/00ll00/java_launch_wrapper","https://github.com/00ll00/java_launch_wrapper?tab=MIT-1-ov-file#readme"),
        new("LWJGL Unsafe Agent","Copyright © 2026 Glavo\nLicensed under the Apache License, Version 2.0.",
            "https://github.com/HMCL-dev/lwjgl-unsafe-agent","https://www.apache.org/licenses/LICENSE-2.0"),
        new("Newtonsoft.Json","Copyright © 2007 James Newton-King\nLicensed under the MIT License.",
            "https://www.newtonsoft.com/json","https://opensource.org/licenses/MIT"),
        new("NAudio","Copyright © 2015 Mark Heath (mark.heath@gmail.com)\nLicensed under the Microsoft Public License (Ms-PL).",
            "https://github.com/naudio/NAudio","https://github.com/naudio/NAudio/blob/f98664ba3d5966a736dd5cf45329e542be5fece8/license.txt"),
        new("Ookii.Dialogs","Copyright © 2009 Sven Groot (Ookii.org)\nLicensed under the BSD 3-Clause License.",
            "https://www.ookii.org/Software/Dialogs/","https://github.com/caioproiete/ookii-dialogs-wpf/blob/master/LICENSE"),
        new("Iconmonstr","Copyright © 2019 iconmonstr (Alexander Kahlkopf)",
            "https://iconmonstr.com/","https://iconmonstr.com/license/"),
        new("libwebp wrapper for .NET","Copyright © 2012 Imazen\nLicensed under the MIT License.",
            "https://github.com/imazen/libwebp-net","https://github.com/imazen/libwebp-net/blob/master/LICENSE.txt"),
        new("Iconfont","Copyright © ALIMAMA MUX, powered by alimama THX.",
            "https://www.iconfont.cn/",null),
        new("ThrottleDebounce","Copyright © 2026 Ben Hutchison\nLicensed under the Apache License, Version 2.0.",
            "https://github.com/Aldaviva/ThrottleDebounce","https://licenses.nuget.org/Apache-2.0"),
        new("CacheCow","Copyright © Ali Kheyrollahi\nLicensed under the MIT License.",
            "https://github.com/aliostad/CacheCow","https://licenses.nuget.org/MIT"),
        new("Transformer Discovery Service","Copyright © 2020 huangyuhui <huanghongxun2008@126.com> and contributors\nLicensed under the GNU General Public License, Version 3 or later, with additional terms.\n本组件作为独立组件分发，可依 GPL 复制、修改及再分发。",
            "https://github.com/HMCL-dev/HMCL/tree/main/minecraft/libraries/HMCLTransformerDiscoveryService","https://github.com/HMCL-dev/HMCL/blob/main/LICENSE")
    ];
}
