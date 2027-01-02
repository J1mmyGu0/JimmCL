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
    const string AboutWebsite = "https://jimmcl.yjlt.top/";
    const string AboutGroupNumber = "1135741043";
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

    static Grid AboutPeople() => new() { ColumnDefinitions = new("40,*,150"), Margin = new Thickness(6,2,6,0) };

    void AboutPerson(Grid list,string art,string name,string description,Button link,Control? metadata = null)
    {
        int row = list.RowDefinitions.Count;
        list.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = 52 });
        Cell(list,AboutArt(art),row);
        Control title = Text(name,14);
        if (metadata != null)
            title = new WrapPanel { ItemSpacing = 10, LineSpacing = 2, Children = { title, metadata } };
        var subtitle = Text(description,12);
        subtitle.Opacity = .67;
        var labels = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, Spacing = 2,
            Margin = new Thickness(5,3,12,3), Children = { title,subtitle }
        };
        if (name == Branding.Developer) labels.Name = "ItemAboutJimmAuthor";
        Cell(list,labels,row,1);
        link.VerticalAlignment = VerticalAlignment.Center;
        link.HorizontalAlignment = HorizontalAlignment.Stretch;
        link.Height = 35;
        Cell(list,link,row,2);
    }

    Control AboutPage()
    {
        var authors = AboutPeople();
        AboutPerson(authors,"Branding/Developer.jpg",Branding.Developer,
            T("JimmCL 的开发者","Developer of JimmCL","JimmCL 的開發者"),
            AboutLink(T("GitHub 仓库","GitHub repository","GitHub 儲存庫"),Branding.RepositoryUrl));
        AboutPerson(authors,"Heads/leaf-CatLin.jpg","leaf-CatLin",
            T("JimmCL协力开发者喵","JimmCL co-developer","JimmCL協力開發者喵"),
            AboutLink(T("GitHub 主页","GitHub profile","GitHub 首頁"),"https://github.com/leaf-CatLin"));
        AboutPerson(authors,"Heads/LTCat.jpg",Branding.OriginalAuthor,
            T("PCL 原作者","Original author of PCL","PCL 原作者"),AboutLink(T("PCL 仓库","PCL repository","PCL 儲存庫"),AboutPcl));
        var about = Card(Text(T("关于","About","關於"),17),authors);

        var logo = new Grid { ColumnDefinitions = new("50,15,*,150") };
        logo.Children.Add(AboutArt("Branding/JimmCL.png",true));
        var product = new TextBlock { Text = Branding.ProductName, FontSize = 22, FontWeight = FontWeight.SemiBold };
        var version = Text(updates.DisplayVersion);
        version.Name = "LabAboutVersion";
        version.Opacity = .72;
        var website = AboutLink(T("官方网站","Official website","官方網站"),AboutWebsite,true);
        website.Name = "BtnAboutWebsite";
        website.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
        var details = new WrapPanel { ItemSpacing = 12, LineSpacing = 2, Children = { version,website } };
        Cell(logo,new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { product,details } },0,2);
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
        update.Height = 35;
        update.HorizontalAlignment = HorizontalAlignment.Stretch;
        Cell(logo,update,0,3);
        var introduction = Card(new StackPanel
        {
            Margin = new Thickness(6,9,6,4), Spacing = 14,
            Children = { logo,summary,notice }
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
        var support = Card(Text(T("使用条款与支持","Terms and support","使用條款與支援"),17),
            new StackPanel { Margin = new Thickness(10,2,10,4), Spacing = 12, Children = { actions,links } });
        var acknowledgements = Card(Text(T("特别鸣谢","Special thanks","特別鳴謝"),17),AboutAcknowledgements());
        var licenses = new StackPanel { Margin = new Thickness(24,2,24,18), Spacing = 18 };
        var copyright = MyCard.Collapsible(T("许可与版权声明","Licenses and copyright","授權與著作權聲明"),licenses,
            populate: () => FillAboutCredits(licenses));
        return Scroll(about,introduction,acknowledgements,support,AboutPort(),copyright);
    }

    Control AboutAcknowledgements()
    {
        var list = AboutPeople();
        list.Name = "AboutAcknowledgements";
        var copyGroup = ActionButton(T("复制群号","Copy group number","複製群號"), async () =>
        {
            try
            {
                if (Clipboard is not { } clipboard) throw new InvalidOperationException();
                await clipboard.SetTextAsync(AboutGroupNumber);
                Report(T("已复制 QQ 群号。","QQ group number copied.","已複製 QQ 群號。"));
            }
            catch (Exception)
            {
                Report(T("无法复制，请手动选择群号。","Could not copy. Select the number manually.","無法複製，請手動選取群號。"), HintKind.Red);
            }
        });
        copyGroup.Name = "BtnAboutCopyGroup";
        var number = new SelectableTextBlock
        {
            Text = T("QQ 群 ","QQ group ","QQ 群 ") + AboutGroupNumber,
            FontSize = 12, Opacity = .67, VerticalAlignment = VerticalAlignment.Center
        };
        AboutPerson(list,"Branding/JimmCL.png","JimmCL 0x01",
            T("感谢一群的沙雕网友们一直以来对我们的支持和鼓励！",
                "Thanks to everyone in our first QQ group for cheering us on and making us laugh along the way!",
                "感謝一群的沙雕網友們一直以來對我們的支持和鼓勵！"),copyGroup,number);
        AboutPerson(list,"Heads/bangbang93.png","bangbang93",
            T("提供 BMCLAPI 镜像源和 Forge 安装工具，详见 bmclapi.bangbang93.com",
                "Provides the BMCLAPI mirror and Forge installer at bmclapi.bangbang93.com.",
                "提供 BMCLAPI 鏡像來源與 Forge 安裝工具，詳見 bmclapi.bangbang93.com"),
            AboutLink(T("赞助镜像源","Support the mirror","贊助鏡像來源"),"https://meloong.com/afd/a/bangbang93"));
        AboutPerson(list,"Heads/wiki.png",T("MC 百科","MC百科","MC 百科"),
            T("提供了 Mod 名称的中文翻译和更多相关信息！","Chinese translations of mod names and additional details.","提供了 Mod 名稱的中文翻譯與更多相關資訊！"),
            AboutLink(T("打开百科","Open the wiki","開啟百科"),"https://www.mcmod.cn"));
        AboutPerson(list,"Heads/z0z0r4.png","z0z0r4",
            T("提供了 MCIM 社区资源镜像源和帮助库图床！","The MCIM community resource mirror and image hosting for Help.","提供了 MCIM 社群資源鏡像來源與說明庫圖片託管！"),
            AboutLink(T("MCIM 主页","MCIM home","MCIM 首頁"),"https://github.com/mcmod-info-mirror"));
        AboutPerson(list,"Terracotta","Terracotta · Burning_TNT",
            T("使用陶瓦联机分享游戏世界","World sharing with Terracotta multiplayer.","使用陶瓦連線分享遊戲世界"),
            AboutLink(T("GitHub 页面","GitHub page","GitHub 頁面"),"https://github.com/burningtnt/Terracotta"));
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
        Add(new("JimmCL",T("JimmCL 源码许可 1.0 适用于明确标注的原创内容。",
            "JimmCL Source License 1.0 covers explicitly marked original material.","JimmCL 原始碼授權 1.0 適用於明確標註的原創內容。"),
            "https://github.com/J1mmyGu0/JimmCL","https://github.com/J1mmyGu0/JimmCL/blob/main/LICENSE.md"));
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
