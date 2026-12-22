using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows;
using System.Windows.Controls;

// Build real detail-page controls without starting its network loader or opening a window.
static class ResourceDetailRegression
{
    const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    static object Bare(Type t) => FormatterServices.GetUninitializedObject(t);
    static void Put(object obj, string name, object value)
    {
        var property = obj.GetType().GetProperty(name, F);
        if (property != null) property.SetValue(obj, value);
        else obj.GetType().GetField(name, F).SetValue(obj, value);
    }

    public static void Run(Assembly asm, Action<string, object> set, Action<bool, string> check)
    {
        Type T(string name) => asm.GetType("PCL." + name, true);
        var settings = T("Settings").GetMethods().Single(m => m.Name == "Get" && m.IsGenericMethodDefinition &&
            m.GetParameters().Length == 2).MakeGenericMethod(typeof(string));
        var language = settings.Invoke(null, new object[] { "UiPresentationLanguage", null });
        var main = T("ModMain").GetField("FrmMain", F);
        var previous = main.GetValue(null);
        var selected = T("ModMinecraft").GetField("_McInstanceSelected", F);
        var lunar = T("LunarIntegration");
        var horizon = T("HorizonIntegration");
        var fields = new[] { selected, lunar.GetField("SelectionLoaded", F), lunar.GetField("CachedSelection", F),
                             horizon.GetField("_selectionLoaded", F), horizon.GetField("_selected", F) };
        var original = fields.Select(field => field.GetValue(null)).ToArray();
        try {
            set("UiPresentationLanguage", "en-US");
            var form = Bare(T("FormMain"));
            typeof(Window).GetConstructor(Type.EmptyTypes).Invoke(form, new object[0]);
            var current = Activator.CreateInstance(T("FormMain+PageStackData"));
            Put(form, "PageCurrent", current);
            main.SetValue(null, form);

            var project = Bare(T("ResourceProject"));
            var mod = Enum.Parse(project.GetType().GetField("Types").FieldType, "Mod");
            object Loader(string value) => Enum.Parse(project.GetType().GetField("ModLoaders").FieldType, value);
            Put(project, "Types", mod);
            Put(project, "ModLoaders", Loader("Fabric, NeoForge"));
            var files = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(T("ResourceVersion")));
            foreach (var game in new[] { "1.21.11", "1.20.1", "24w10a" }) {
                foreach (var name in new[] { "Fabric", "NeoForge" }) {
                    var file = Activator.CreateInstance(T("ResourceVersion"), true);
                    Put(file, "ResourceType", mod);
                    Put(file, "Id", name + game);
                    Put(file, "Display", name + game);
                    Put(file, "FileName", name + game + ".jar");
                    Put(file, "GameVersions", new List<string> { game });
                    Put(file, "ModLoaders", Loader(name));
                    files.Add(file);
                }
            }

            var detail = T("PageDownloadResourceDetail");
            var page = Bare(detail);
            T("MyPageRight").GetConstructor(Type.EmptyTypes).Invoke(page, new object[0]);
            var task = Bare(detail.GetField("ResourceFileLoader", F).FieldType);
            Put(task, "Output", files);
            Put(page, "ResourceFileLoader", task);
            var filter = new StackPanel();
            var cards = new StackPanel();
            Put(page, "PanFilter", filter);
            Put(page, "PanResults", cards);
            Put(page, "CardFilter", Activator.CreateInstance(T("MyCard")));
            Put(page, "HintAlternative", Activator.CreateInstance(T("MyHint")));
            void Open(string game, string loader) {
                Put(current, "Additional", new object[] { project, new List<string>(), game, Loader(loader), mod, null });
                detail.GetMethod("LoadPageArguments", F).Invoke(page, null);
                detail.GetMethod("Load_OnFinish", F).Invoke(page, null);
            }
            Open(null, "None");
            check((string)T("MyRadioButton").GetProperty("Text").GetValue(filter.Children[0]) == "All" &&
                  cards.Children.Count == 5, "localized All shows all version groups");
            var snapshot = filter.Children.Cast<FrameworkElement>().Single(b => (string)b.Tag == "快照版");
            Put(snapshot, "Checked", true);
            check(cards.Children.Count == 1, "translated snapshot group selects its files");
            Put(filter.Children[0], "Checked", true);
            check(cards.Children.Count == 5, "returning to All restores the list");
            // Match the cached instance, not its user-facing name or the translated filter label.
            var instance = Bare(selected.FieldType);
            Put(instance, "State", Enum.Parse(instance.GetType().GetField("State").FieldType, "Fabric"));
            var version = Activator.CreateInstance(selected.FieldType.GetProperty("Version").PropertyType, "1.21.11", true);
            var loaders = (IDictionary)version.GetType().GetProperty("ModLoaderVersions").GetValue(version);
            loaders.Add(Loader("Fabric"), "0.19");
            Put(instance, "Version", version);
            selected.SetValue(null, instance);
            foreach (var field in fields.Skip(1)) field.SetValue(null, field.FieldType == typeof(bool) ? (object)true : null);
            object[] Resolve(string game, string loader) {
                var args = new object[] { game, Loader(loader), null };
                T("MyResourceItem").GetMethod("CompleteModTarget", F).Invoke(null, args);
                return args;
            }
            var target = Resolve(null, "None");
            check((string)target[0] == "1.21.11" && target[1].Equals(Loader("Fabric")), "auto-detect active instance and loader");
            check(Resolve("1.20.1", "None")[1].Equals(Loader("None")) &&
                  Resolve("1.21.11", "NeoForge")[1].Equals(Loader("NeoForge")), "manual filters take priority");
            Open((string)target[0], target[1].ToString());
            var first = (FrameworkElement)cards.Children[0];
            var stack = (Panel)first.GetType().GetField("SwapControl").GetValue(first);
            check(cards.Children.Count == 2 && !(bool)first.GetType().GetProperty("IsSwapped").GetValue(first) &&
                  stack.Children.Count > 0 && (string)first.Tag == "Fabric 1.21.11（所选版本）",
                  "matching loader expands once alongside the other loader");
            Open("1.21.11", "Forge");
            check(cards.Children.Count == 5, "unsupported loader leaves every file accessible");
        } finally {
            for (int i = 0; i < fields.Length; ++i) fields[i].SetValue(null, original[i]);
            main.SetValue(null, previous);
            set("UiPresentationLanguage", language);
        }
    }
}
