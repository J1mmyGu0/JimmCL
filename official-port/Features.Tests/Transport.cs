using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

static class Transport
{
    public static void Run(Assembly asm, Action<bool,string> check)
    {
        var api = asm.GetType("PCL.TerracottaIntegration", true);
        var normalize = api.GetMethod("NormalizeCode");
        string Code(string input) => (string)normalize.Invoke(null, new object[]{input});
        check(Code("Invite: U/7000-0000-0000-0000") == "U/7000-0000-0000-0000", "Terracotta invite in a shared message");
        check(Code("U/1000-0000-0000-0000") == null && Code("P63DD-ABCDE-FGH1J-02001") == null,
              "bad checksums and retired invite formats rejected");
        var left = Activator.CreateInstance(asm.GetType("PCL.PageLinkLeft",true));
        var get = left.GetType().GetMethod("PageGet");
        FrameworkElement Page(int n) => (FrameworkElement)get.Invoke(left,new object[]{Enum.ToObject(get.GetParameters()[0].ParameterType,n)});
        var room = Page(0);
        var servers = Page(1);
        check(room.FindName("TextNodes")==null && room.FindName("BtnCreate").GetType().Name=="MyButton" &&
              room.FindName("TextInvite").GetType().Name=="MyTextBox","native room controls replace the legacy peer list");
        check(((ComboBox)servers.FindName("CoreBox")).Items.Count==6 &&
              !(bool)servers.FindName("AcceptEula").GetType().GetProperty("Checked").GetValue(servers.FindName("AcceptEula")),
              "server core choices and explicit EULA opt-in");
        check(Page(-1)==servers && Page(0)==room, "sidebar remembers the active page and room instance");
    }
}
