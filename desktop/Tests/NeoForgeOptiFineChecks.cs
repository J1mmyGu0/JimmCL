using System.Reflection;
using System.Text.Json.Nodes;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.ResourcesUi;

internal static class NeoForgeOptiFineChecks
{
    internal static void Run(MainWindow window,Control view,string descriptor,Action<string,Func<bool>> switchPage,
        bool motion,Action<int> pump,Action<string> capture,Action<bool,string> require)
    {
        // Real BMCLAPI label formats plus deliberately incompatible and malformed rows.
        const string mc = "26.3", neo = "NeoForge", opt = "OptiFine";
        const string old = "26.3.0.118", current = "26.3.0.119", next = "26.3.0.120";
        var rows = OptComponents.ParseOptList(mc,JsonNode.Parse("""
            [
              {"mcversion":"26.3","type":"HD_U","patch":"K3","filename":"OptiFine_26.3_HD_U_K3.jar","forge":"NeoForge #119"},
              {"mcversion":"26.3","type":"HD_U_K3","patch":"pre4","filename":"preview_OptiFine_26.3_HD_U_K3_pre4.jar","forge":"NeoForge #118"},
              {"mcversion":"26.3","type":"HD_U_K3","patch":"pre1","filename":"preview_OptiFine_26.3_HD_U_K3_pre1.jar","forge":"Forge N/A"},
              {"mcversion":"26.3","type":"HD_U","patch":"F1","filename":"OptiFine_26.3_HD_U_F1.jar","forge":"Forge #119"},
              {"mcversion":"26.3","type":"HD_U","patch":"F2","filename":"OptiFine_26.3_HD_U_F2.jar","forge":"NeoForge #"},
              {"mcversion":"26.2","type":"HD_U","patch":"K2","filename":"OptiFine_26.2_HD_U_K2.jar","forge":"NeoForge #119"}
            ]
            """));
        var release = rows.Single(x => x.Label == "HD_U_K3");
        require(rows.Count == 4 && release.Allows(neo,current) && !release.Allows(neo,next) &&
            !release.Allows(neo,"26.2.0.119") && !release.Allows(neo,"26.3.1.119") && !release.Allows(neo,"26.3.0.1119") &&
            !release.Allows("Forge",current) && !release.Allows(null,null) &&
            rows.Single(x => x.Label == "HD_U_F1").Allows("Forge","55.0.119") &&
            rows.Count(x => x.Allows(neo,current)) == 1 && rows.Count(x => x.Allows(neo,old)) == 1,
            "NeoForge compatibility uses the declared loader, game and exact build");

        var previous = window.ComponentListsFixture;
        window.ComponentListsFixture = new(
            (game,kind,_) => game == mc && kind == neo ? Task.FromResult<IReadOnlyList<string>>([next,current,old])
                : throw new InvalidOperationException("Unexpected loader request"),
            (game,_) => game == mc ? Task.FromResult(rows) : throw new InvalidOperationException("Unexpected OptiFine request"));
        try
        {
            var profile = JsonNode.Parse(File.ReadAllText(descriptor))!.AsObject();
            profile["inheritsFrom"] = mc;
            profile["libraries"] = new JsonArray(new JsonObject { ["name"] = "net.neoforged:neoforge:" + current });
            string original = profile.ToJsonString();
            File.WriteAllText(descriptor,original);
            switchPage("修改",() => Visible<TextBlock>().Any(t => t.Text == current));
            var apply = Button("开始修改");
            require(!apply.IsEnabled,"an existing NeoForge profile starts unchanged");
            Choose(opt,"HD_U_K3");
            require(apply.IsEnabled && Card(neo).CanExpand,"add compatible OptiFine to existing NeoForge");
            capture("modify-neoforge-optifine");
            Press(Card(neo).ClearButton!);
            require(!apply.IsEnabled,"a pending NeoForge-only OptiFine build cannot be submitted alone");
            Choose(neo,current);
            Press(Card(opt).ClearButton!);
            require(!apply.IsEnabled,"clearing the add-on restores the original version");
            Choose(neo,next,current,old);
            require(!Card(opt).CanExpand && File.ReadAllText(descriptor) == original,
                "a different NeoForge build disables the incompatible add-on without writing the profile");

            var factory = typeof(MainWindow).GetMethod("InstallOptions",BindingFlags.Instance | BindingFlags.NonPublic)!;
            view = (Control)factory.Invoke(window,[new GameVersion(mc,"release"),(Action)(() => {}),null,null,null,null])!;
            window.ReplaceDetail("安装游戏 - " + mc,view);
            pump(motion ? 750 : 35);
            require(window.IsCurrentDetail(view,out bool switching) && !switching,"mount the new install form");
            var install = Button("开始下载");
            Choose(opt,"HD_U_K3_pre4","HD_U_K3");
            require(!install.IsEnabled && !Card("Forge").CanExpand && !Card("Fabric").CanExpand,
                "an OptiFine-first choice waits for its compatible NeoForge build");
            Choose(neo,old);
            var name = Visible<TextBox>().Single(t => t.MaxLength == 70);
            require(install.IsEnabled && name.Text == "26.3-NeoForge_26.3.0.118-OptiFine_HD_U_K3_pre4",
                $"matching NeoForge preview combination: enabled={install.IsEnabled}, name={name.Text}");
            capture("install-neoforge-optifine");
            name.Text = "云杉的测试版";
            Press(Card(opt).ClearButton!);
            require(name.Text == "云杉的测试版" && install.IsEnabled,
                "changing the selection keeps a manually edited instance name");
        }
        finally { window.ComponentListsFixture = previous; }

        IEnumerable<T> Visible<T>() where T : Control => view.GetVisualDescendants().OfType<T>().Where(x => x.IsEffectivelyVisible);
        Button Button(string label) => Visible<Button>().Single(b => (AutomationProperties.GetName(b) ?? b.Content as string) == label);
        MyCard Card(string label) => Button(label).GetVisualAncestors().OfType<MyCard>().First();
        void Press(Button button)
        {
            require(button.IsEffectivelyEnabled && button.IsEffectivelyVisible,"component action is available");
            button.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            pump(motion ? 440 : 24);
        }
        void Choose(string label,string selected,params string[] others)
        {
            var card = Card(label);
            require(card.CanExpand,label + " allows expansion");
            card.Expand(true);
            pump(motion ? 440 : 24);
            var choices = card.GetVisualDescendants().OfType<Button>()
                .Where(b => b.IsEffectivelyVisible && b.Classes.Contains("surface") && b.Name != "BtnComponentRestore")
                .ToDictionary(b => ((string)ToolTip.GetTip(b)!).Split('\n')[0]);
            require(choices.Count == others.Length + 1 && choices.ContainsKey(selected) && others.All(choices.ContainsKey),
                $"{label} compatible builds: {string.Join(", ",choices.Keys)}");
            Press(choices[selected]);
        }
    }
}
