using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using JimmCL.Desktop.Social;
using D = JimmCL.Desktop.ResourcesUi.DownloadStyle;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    async Task CopyNetworkInvite(TextBox? field = null)
    {
        var offer = Friends.Invitation();
        if (offer == null) return;
        if (field != null) field.Text = offer.Code;
        if (await DeviceCodeCopy.WriteAsync(FriendsWindow ?? this,offer.Code))
            FriendHint(T("已复制邀请码，请私发给信任的人","Invite copied. Share it privately.","已複製邀請碼，請私下傳給信任的人"),HintKind.Green);
        else if (field == null) ShowFriends(FriendScreen.Networks);
        else FriendError(T("复制失败，请手动复制。","Select and copy the invite manually.","複製失敗，請手動複製。"));
    }

    string MyGroupsTitle => T("我的群组","My groups","我的群組");
    string GroupNameHelp => T("群名限 1–24 个字，可用汉字、字母、数字、空格和 . - _",
        "Use 1–24 letters, digits, spaces, periods, hyphens or underscores.",
        "群名限 1–24 個字，可用漢字、字母、數字、空格和 . - _");

    TextBox GroupField(string id,string value)
    {
        var field = Field(value,T("例如 星蓝小队","e.g. Sky Builders","例如 星藍小隊"));
        field.Name = id;
        field.MaxLength = 24;
        field.MinWidth = 0;
        AutomationProperties.SetName(field,T("群组名称","Group name","群組名稱"));
        ToolTip.SetTip(field,GroupNameHelp);
        return field;
    }

    static void SubmitWithEnter(TextBox field,Button button)
    {
        field.KeyDown += (_,e) =>
        {
            if (e.Key != Key.Enter || !button.IsEffectivelyEnabled) return;
            e.Handled = true;
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
    }

    Control NewGroupCard()
    {
        var name = GroupField("NetworkName","");
        var create = Click(T("创建群组","Create group","建立群組"),() =>
        {
            if (Friends.Profile!.Others.Length >= SocialProfile.MaxGroups-1)
            {
                FriendError(T("最多可保存 25 个群组。","You can save up to 25 groups.","最多可儲存 25 個群組。"));
                return;
            }
            var value = name.Text?.Trim();
            if (!NetworkInfo.ValidName(value)) { FriendError(GroupNameHelp); return; }
            if (StoreFriendChange(() => Friends.CreateNetwork(value!))) ShowFriends(FriendScreen.Networks);
        });
        SubmitWithEnter(name,create);
        name.Margin = new Thickness(0,0,8,0);
        return SocialCard(T("新建 JimmCL 群组","New JimmCL group","建立 JimmCL 群組"),D.Line("*,Auto",name,create));
    }

    string GroupCreator(NetworkInfo group,Contact[] contacts) => group.Owner == Friends.Pin
        ? T("我创建的","Created by me","我建立的")
        : T("群主 ","Owner ","群主 ") + contacts.Single(c => c.Code.Pin == group.Owner).Code.Name;

    void SelectGroup(Guid id)
    {
        if (Friends.ActiveNetwork?.Id == id || StoreFriendChange(() => Friends.SwitchNetwork(id)))
            ShowFriends(FriendScreen.List);
    }

    Control GroupsPage()
    {
        var rows = new StackPanel { Spacing = 6 };
        Control GroupRow(NetworkInfo group,Contact[] contacts,bool active)
        {
            int count = contacts.Length + 1;
            var initials = D.Caption(group.Name[..1],16);
            initials.FontWeight = FontWeight.SemiBold;
            initials.HorizontalAlignment = HorizontalAlignment.Center;
            initials.Foreground = active ? Brushes.White : Blue;
            var tile = new Border { Width = 38, Height = 38, CornerRadius = new(7), Child = initials,
                Background = active ? Blue : Ink("#E7EDFF"), HorizontalAlignment = HorizontalAlignment.Left };
            var title = D.Caption(group.Name,15);
            title.FontWeight = FontWeight.SemiBold;
            if (active) title.Foreground = Blue;
            var by = GroupCreator(group,contacts);
            var sub = D.Caption(T($"{by} · {count} 位成员",$"{by} · {count} {(count == 1 ? "member" : "members")}",
                $"{by} · {count} 位成員"),12,true);
            var tag = D.Caption(active ? T("当前","Current","目前") : T("切换","Switch","切換"),13);
            tag.Foreground = active ? Blue : D.Grey;
            tag.Margin = new Thickness(8,0,0,0);
            var layout = D.Line("50,*,Auto",tile,Words(title,sub),tag);
            layout.Margin = new Thickness(13,10);
            var row = D.Surface(layout,() => SelectGroup(group.Id));
            AutomationProperties.SetName(row,group.Name);
            ToolTip.SetTip(row,group.Name + " · " + by);
            return new Border { Child = row, Background = SocialGlass ? active ? Ink("#55FFFFFF") : SocialPanelBrush : Ink(active ? "#EEF3FF" : "#F7F9FE"),
                CornerRadius = new(Math.Min(16,SocialRadius)) };
        }
        var current = new Border();
        rows.Children.Add(current);
        foreach (var group in Friends.Profile!.Others.Reverse())
            rows.Children.Add(GroupRow(group.Info,group.Members,false));
        SocialProfile? rendered = null;
        refreshFriends = () =>
        {
            if (rendered == Friends.Profile) return;
            rendered = Friends.Profile!;
            current.Child = GroupRow(rendered.Network!,rendered.Contacts,true);
        };
        var hint = FriendHelp(T("点群名切换。只能与当前群组的在线成员私聊。每个群组的成员和私聊记录分开保存。",
            "Select a group to switch. You can message online members of the active group. Each group keeps its own members and private chat history.",
            "點群名切換。只能與目前群組的線上成員私聊。每個群組的成員和私聊紀錄分開儲存。"));
        var join = Click(T("加入群组","Join group","加入群組"),() =>
        {
            quickJoin = true;
            guideOwner = false;
            GoToStep(GuideStep.Finish);
        });
        var actions = Row(join,Click(ManageGroupsTitle,() => ShowFriends(FriendScreen.Networks)));
        return FriendSurface(FriendBar(MyGroupsTitle),GuideFooter(FriendForm(hint,rows,NewGroupCard()),actions));
    }

    Control NetworksPage()
    {
        var current = Friends.ActiveNetwork!;
        bool owner = current.Owner == Friends.Pin;
        var code = Field("");
        code.Name = "NetworkInvite";
        code.IsReadOnly = true;
        code.MinWidth = 0;
        var copy = ActionButton(T("复制邀请码","Copy invite","複製邀請碼"),() => CopyNetworkInvite(code),true);
        var renew = Click(T("更换邀请码","Renew invite","更新邀請碼"),() =>
        {
            code.Text = Friends.Invitation(true)?.Code ?? "";
            code.CaretIndex = 0;
        });
        var instructions = FriendHelp("");
        var invitation = Column(code,Row(copy,renew));
        var heading = Text("",17);
        var edit = GroupField("EditGroupName",current.Name);
        var confirm = Click(T("确认改名","Rename group","確認改名"),() =>
        {
            var value = edit.Text?.Trim();
            if (!NetworkInfo.ValidName(value)) { FriendError(GroupNameHelp); return; }
            if (!StoreFriendChange(() => Friends.RenameNetwork(value!))) return;
            ShowFriends(FriendScreen.Networks);
            if (value != current.Name) FriendHint(T("群名已更新，请使用新邀请码","Group renamed. Use the new invite.",
                "群名已更新，請使用新邀請碼"),HintKind.Green);
        });
        SubmitWithEnter(edit,confirm);
        var editor = Column(edit,FriendHelp(T("改名后旧邀请码会失效，已加入的成员不受影响。",
            "Renaming invalidates the old invite. Existing members stay in the group.",
            "改名後舊邀請碼會失效，已加入的成員不受影響。")),Row(confirm,Click(T("取消","Cancel","取消"),() => ShowFriends(FriendScreen.Networks))));
        editor.IsVisible = false;
        var modify = GuideLink(T("修改群名","Rename","修改群名"),() =>
        {
            editor.IsVisible = true;
            edit.Focus();
            edit.SelectAll();
        });
        modify.IsVisible = owner;
        var currentCard = new Border { Background = SocialPanelBrush,CornerRadius = new(Math.Min(16,SocialRadius)),Padding = new Thickness(13,10),
            Child = Column(D.Line("*,Auto",heading,modify),editor,instructions,invitation) };
        void Refresh()
        {
            heading.Text = Friends.ActiveNetwork!.Name + "  ·  " + GroupCreator(Friends.ActiveNetwork,Friends.Profile!.Contacts);
            var offer = Friends.Invitation();
            invitation.IsVisible = offer != null;
            if (code.Text != offer?.Code)
            {
                code.Text = offer?.Code ?? "";
                code.CaretIndex = 0;
            }
            instructions.Text = RadminUnavailableSummary ?? (!owner
                ? T("请向创建者索取邀请码。","Ask the creator for an invite.","請向建立者索取邀請碼。")
                : offer == null
                ? T("连接 Radmin LAN 后可邀请其他成员。","Connect to Radmin LAN to invite members.","連線至 Radmin LAN 後可邀請其他成員。")
                : T("邀请码 20 分钟内可供多人使用，请只发给信任的人。","Share this invite privately. Multiple people can use it for 20 minutes.",
                    "邀請碼 20 分鐘內可供多人使用，請只傳給信任的人。"));
        }
        refreshFriends = Refresh;
        Refresh();

        var saved = new StackPanel { Spacing = 6 };
        foreach (var network in Friends.Profile!.Others)
        {
            var by = GroupCreator(network.Info,network.Members);
            var change = Click(T("切换","Switch","切換"),() => SelectGroup(network.Info.Id));
            var label = Words(D.Caption(network.Info.Name,14),D.Caption(by,12,true));
            saved.Children.Add(D.Line("*,Auto",label,change));
        }
        var others = SocialCard(T("切换群组","Switch groups","切換群組"),saved);
        others.IsVisible = saved.Children.Count > 0;
        return FriendSurface(FriendBar(ManageGroupsTitle),
            FriendForm(FriendHelp(T("这里只切换 JimmCL 群组，不会改变你在小蓝盾里加入的网络。",
                "Switching groups here does not change your Radmin LAN networks.","這裡只切換 JimmCL 群組，不會改變你在小藍盾裡加入的網路。")),
                currentCard,NewGroupCard(),others,JoinNetworkForm(false),ExplanationLink()));
    }
}
