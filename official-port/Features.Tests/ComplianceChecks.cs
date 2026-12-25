using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

static class ComplianceChecks
{
    const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    static IEnumerable<object> Items(object list) => ((IEnumerable)list).Cast<object>();
    static string Field(object value, string name) => (string)value.GetType().GetField(name, F).GetValue(value);

    public static void Run(Assembly asm, Action<string, object> set, Action<bool, string> check)
    {
        var compliance = asm.GetType("PCL.JimmCompliance", true);
        string message = (string)compliance.GetField("OfflineLaunchBlockedMessage", F).GetRawConstantValue();
        string title = (string)compliance.GetField("OfflineLaunchBlockedTitle", F).GetRawConstantValue();
        check(message == "由于相关因素，不允许再使用离线启动", "compliance notice uses the required offline-launch message");
        check(title == "离线启动已禁用", "compliance notice has a dedicated title");

        var settings = asm.GetType("PCL.Settings", true);
        var entries = (IDictionary)settings.GetField("Entries", F).GetValue(null);
        var loginEntry = entries["LoginType"];
        object defaultLogin = loginEntry.GetType().GetField("DefaultValue", F).GetValue(loginEntry);
        check(Convert.ToInt32(defaultLogin) == 5,
            "fresh installations default to Microsoft login instead of disabled offline login");
        var rawGet = settings.GetMethods(F).First(m => m.Name == "Get" && !m.IsGenericMethod && m.GetParameters().Length == 2);
        var rawSet = settings.GetMethods(F).First(m => m.Name == "Set" && !m.IsGenericMethod && m.GetParameters().Length == 3);
        Func<string, object> DirectGet = key => rawGet.Invoke(null, new object[] { key, null });
        Action<string, object> DirectSet = (key, value) => rawSet.Invoke(null, new object[] { key, value, null });

        var modMain = asm.GetType("PCL.ModMain", true);
        var queue = modMain.GetField("WaitingMyMsgBox", F).GetValue(null);
        var modLaunch = asm.GetType("PCL.ModLaunch", true);
        var optionsField = modLaunch.GetField("CurrentLaunchOptions", F);
        object oldOptions = optionsField.GetValue(null);
        var loginLoader = modLaunch.GetField("McLoginLoader", F).GetValue(null);
        var loginState = loginLoader.GetType().GetProperty("State", F);
        var loginAble = modLaunch.GetMethods(F).Single(m => m.Name == "McLoginAble" && m.GetParameters().Length == 0);
        var loginAbleForData = modLaunch.GetMethods(F).Single(m => m.Name == "McLoginAble" && m.GetParameters().Length == 1);
        var launchStart = modLaunch.GetMethods(F).Single(m => m.Name == "McLaunchStart" &&
            m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.Name == "McLaunchOptions");
        var keys = new[] { "LoginType", "LoginPageType", "CacheMsV2Access", "UiPresentationLanguage" };
        var oldValues = keys.ToDictionary(key => key, key => DirectGet(key));

        try
        {
            DirectSet("UiPresentationLanguage", "zh-CN");
            DirectSet("LoginType", 0);
            DirectSet("LoginPageType", 0);
            check((string)loginAble.Invoke(null, null) == message,
                "login readiness rejects a persisted offline login and returns the compliance message");
            var legacyLogin = Activator.CreateInstance(asm.GetTypes().Single(t => t.Name == "McLoginLegacy"));
            check((string)loginAbleForData.Invoke(null, new object[] { legacyLogin }) == message,
                "the login data validation layer also rejects offline credentials");

            int before = Items(queue).Count();
            object stateBefore = loginState.GetValue(loginLoader, null);
            bool launched = (bool)launchStart.Invoke(null, new object[] { null });
            var launchedNotices = Items(queue).Skip(before).ToList();
            check(!launched && Equals(loginState.GetValue(loginLoader, null), stateBefore),
                "McLaunchStart fails closed for offline login without starting either loader");
            check(launchedNotices.Count == 1 && Field(launchedNotices[0], "Text") == message && Field(launchedNotices[0], "Title") == title,
                "blocked direct launch shows the required compliance popup");

            var exportOptions = Activator.CreateInstance(launchStart.GetParameters()[0].ParameterType);
            string exportPath = Path.Combine(Environment.CurrentDirectory, "evidence", "compliance-export-" + Guid.NewGuid().ToString("N") + ".bat");
            launchStart.GetParameters()[0].ParameterType.GetField("SaveBatch", F).SetValue(exportOptions, exportPath);
            before = Items(queue).Count();
            bool exported = (bool)launchStart.Invoke(null, new object[] { exportOptions });
            var exportNotices = Items(queue).Skip(before).ToList();
            check(!exported && !File.Exists(exportPath) && exportNotices.Count == 1 && Field(exportNotices[0], "Text") == message,
                "requesting a launch-script export with offline login is also blocked before any file is written");

            DirectSet("LoginType", 5);
            DirectSet("LoginPageType", 0);
            DirectSet("CacheMsV2Access", "");
            var page = (System.Windows.FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageLaunchLeft", true));
            var offline = (System.Windows.FrameworkElement)page.FindName("RadioLoginType0");
            var official = (System.Windows.FrameworkElement)page.FindName("RadioLoginType5");
            Action<System.Windows.FrameworkElement, bool, bool> choose = (radio, value, mouse) =>
                radio.GetType().GetMethod("SetChecked").Invoke(radio, new object[] { value, mouse, false });
            Func<System.Windows.FrameworkElement, bool> isChecked = radio => (bool)radio.GetType().GetProperty("Checked").GetValue(radio, null);
            choose(official, true, false);
            before = Items(queue).Count();
            choose(offline, true, true);
            var uiNotices = Items(queue).Skip(before).ToList();
            check(!isChecked(offline) && isChecked(official) && Convert.ToInt32(DirectGet("LoginType")) == 5,
                "choosing the offline radio immediately reverts to Microsoft login");
            check(uiNotices.Count == 1 && Field(uiNotices[0], "Text") == message && Field(uiNotices[0], "Title") == title,
                "choosing the offline radio shows the required compliance popup");

            DirectSet("LoginType", 0);
            DirectSet("LoginPageType", 0);
            var legacyPage = (System.Windows.FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageLaunchLeft", true));
            var legacyOffline = (System.Windows.FrameworkElement)legacyPage.FindName("RadioLoginType0");
            var legacyOfficial = (System.Windows.FrameworkElement)legacyPage.FindName("RadioLoginType5");
            legacyPage.GetType().GetMethod("RefreshPage", F).Invoke(legacyPage, new object[] { false, false });
            check(Convert.ToInt32(DirectGet("LoginType")) == 0 && isChecked(legacyOffline) && !isChecked(legacyOfficial),
                "a persisted offline selection stays blocked instead of silently switching to Microsoft login");
            before = Items(queue).Count();
            choose(legacyOfficial, true, true);
            var switchNotices = Items(queue).Skip(before).ToList();
            check(Convert.ToInt32(DirectGet("LoginType")) == 5 && isChecked(legacyOfficial) && !isChecked(legacyOffline) && switchNotices.Count == 0,
                "choosing Microsoft on a legacy offline page switches to the supported login mode without a compliance block");

            DirectSet("LoginType", 0);
            DirectSet("LoginPageType", 2);
            var offlineOnlyPage = (System.Windows.FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageLaunchLeft", true));
            var offlineOnlyPanel = (System.Windows.FrameworkElement)offlineOnlyPage.FindName("PanType");
            var offlineOnlyCaption = (System.Windows.FrameworkElement)offlineOnlyPage.FindName("PanTypeOne");
            offlineOnlyPage.GetType().GetMethod("RefreshPage", F).Invoke(offlineOnlyPage, new object[] { false, false });
            check(Convert.ToInt32(DirectGet("LoginType")) == 0 && Convert.ToInt32(DirectGet("LoginPageType")) == 2 &&
                  offlineOnlyPanel.Visibility == System.Windows.Visibility.Collapsed && offlineOnlyCaption.Visibility == System.Windows.Visibility.Visible,
                "a persisted offline-only version mode stays visibly blocked rather than silently switching to Microsoft login");

            var instanceLeft = asm.GetType("PCL.PageInstanceLeft", true);
            var instanceField = instanceLeft.GetField("Instance", F);
            object oldInstance = instanceField.GetValue(null);
            var animation = asm.GetType("PCL.ModAnimation", true);
            var animationControls = animation.GetProperty("AniControlEnabled", F);
            object oldAnimationControls = animationControls.GetValue(null, null);
            string fixture = Path.Combine(Environment.CurrentDirectory, "evidence", "compliance-instance-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(fixture);
            try
            {
                // A previous page switch in this UI harness leaves a pending animation callback;
                // a real user selects this setting after the page has settled.
                animationControls.SetValue(null, 0, null);
                var instance = Activator.CreateInstance(asm.GetType("PCL.ModMinecraft+McInstance", true), new object[] { fixture });
                instanceField.SetValue(null, instance);
                var setup = (System.Windows.FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageInstanceSetup", true));
                var loginMode = (System.Windows.Controls.ComboBox)setup.FindName("ComboServerLogin");
                loginMode.SelectedIndex = 0;
                before = Items(queue).Count();
                loginMode.SelectedIndex = 2;
                var instanceNotices = Items(queue).Skip(before).ToList();
                check(loginMode.SelectedIndex == 0 && instanceNotices.Count == 1 &&
                      Field(instanceNotices[0], "Text") == message && Field(instanceNotices[0], "Title") == title,
                      "choosing offline-only for an instance reverts the mode and shows the compliance popup");
            }
            finally
            {
                try { animationControls.SetValue(null, oldAnimationControls, null); } catch { }
                try { instanceField.SetValue(null, oldInstance); } catch { }
                try { Directory.Delete(fixture, true); } catch { }
            }

            DirectSet("UiPresentationLanguage", "en-US");
            before = Items(queue).Count();
            bool blocked = (bool)compliance.GetMethod("BlockOfflineLaunch", F).Invoke(null, null);
            var englishNotices = Items(queue).Skip(before).ToList();
            check(blocked && englishNotices.Count == 1 &&
                  Field(englishNotices[0], "Text") == message && Field(englishNotices[0], "Title") == title,
                "the required compliance wording is shown verbatim even in English UI");
            DirectSet("UiPresentationLanguage", "zh-TW");
            before = Items(queue).Count();
            blocked = (bool)compliance.GetMethod("BlockOfflineLaunch", F).Invoke(null, null);
            var traditionalNotices = Items(queue).Skip(before).ToList();
            check(blocked && traditionalNotices.Count == 1 &&
                  Field(traditionalNotices[0], "Text") == message && Field(traditionalNotices[0], "Title") == title,
                "the required compliance wording is shown verbatim even in Traditional Chinese UI");
        }
        finally
        {
            foreach (var pair in oldValues)
                try { DirectSet(pair.Key, pair.Value); } catch { }
            try { optionsField.SetValue(null, oldOptions); } catch { }
        }
    }
}
