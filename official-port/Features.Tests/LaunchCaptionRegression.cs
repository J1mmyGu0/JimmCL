using System;
using System.Reflection;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

static class LaunchCaptionRegression
{
    // Use waiting loaders so the actual progress refresh runs without starting a game.
    public static void Run(Assembly asm, Action<string, object> set, Action<bool, string> check)
    {
        var getter = asm.GetType("PCL.Settings").GetMethods()
            .Single(m => m.Name == "Get" && m.IsGenericMethodDefinition && m.GetParameters().Length == 2)
            .MakeGenericMethod(typeof(string));
        var oldLanguage = getter.Invoke(null, new object[] { "UiPresentationLanguage", null });
        var launch = asm.GetType("PCL.ModLaunch", true);
        var loader = launch.GetField("McLaunchLoaderReal");
        var options = launch.GetField("CurrentLaunchOptions");
        var oldLoader = loader.GetValue(null);
        var oldOptions = options.GetValue(null);
        var page = (FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageLaunchLeft", true));
        var title = (TextBlock)page.FindName("LabLaunchingTitle");
        var stage = (TextBlock)page.FindName("LabLaunchingStage");
        var name = (TextBlock)page.FindName("LabLaunchingName");
        var refresh = page.GetType().GetMethod("LaunchingRefresh");
        var apply = asm.GetType("PCL.LauncherPresentation").GetMethod("ApplyTree");
        var children = Array.CreateInstance(loader.FieldType.BaseType, 0);
        var step = Activator.CreateInstance(loader.FieldType, "获取 Java", children);
        var stepName = loader.FieldType.GetField("Name");
        bool Matches(string heading, string current) => title.Text == heading && stage.Text == current;
        bool Stable(string heading, string current)
        {
            for (int i = 0; i < 8; i++) {
                refresh.Invoke(page, null);
                // Check before the deferred translation pass too. A transient source string is visible.
                if (!Matches(heading, current)) return false;
                apply.Invoke(null, new object[] { title });
                apply.Invoke(null, new object[] { stage });
                if (!Matches(heading, current)) return false;
            }
            return true;
        }

        try {
            set("UiPresentationLanguage", "en-US");
            options.SetValue(null, Activator.CreateInstance(options.FieldType));
            var steps = Array.CreateInstance(loader.FieldType.BaseType, 1);
            steps.SetValue(step, 0);
            loader.SetValue(null, Activator.CreateInstance(loader.FieldType, "Minecraft 启动", steps));
            name.Text = "下载";
            apply.Invoke(null, new object[] { page });
            check(name.Text == "下载", "launching preserves the user's instance name");
            check(Stable("Launching game", "Find Java"), "English launch text stays localized between refreshes");
            var script = options.FieldType.GetField("SaveBatch");
            script.SetValue(options.GetValue(null), "example.bat");
            stepName.SetValue(step, "获取启动参数");
            check(Stable("Exporting launch script", "Prepare launch arguments"), "script export uses its own localized status");
            script.SetValue(options.GetValue(null), null);
            stepName.SetValue(step, "等待游戏窗口出现");
            check(Stable("Game launched", "Wait for game window"), "waiting for a game window does not flash source text");
            stepName.SetValue(step, "结束处理");
            check(Stable("Game launched", "Finish launch"), "final launch step is localized immediately");
            set("UiPresentationLanguage", "zh-TW");
            // Windows character mappings vary, in particular for the first character of 游戏.
            var traditional = (string)asm.GetType("PCL.LauncherPresentation").GetMethod("Translate")
                .Invoke(null, new object[] { "已启动游戏", "zh-TW" });
            check(traditional != "已启动游戏" && Stable(traditional, "結束處理"), "Traditional Chinese launch status remains stable");
            set("UiPresentationLanguage", "zh-CN");
            check(Stable("已启动游戏", "结束处理"), "progress refresh respects live language changes");
        }
        finally {
            loader.SetValue(null, oldLoader);
            options.SetValue(null, oldOptions);
            asm.GetType("PCL.ModAnimation").GetMethod("AniStop").Invoke(null, new object[] { "Launching Progress" });
            set("UiPresentationLanguage", oldLanguage);
        }
    }
}
