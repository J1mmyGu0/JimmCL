using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

// Drive the real launcher clock with deterministic frame times and no native window.
static class AnimationRegression
{
    const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
    public static void Run(Assembly asm, Action<bool,string> check)
    {
        var anim = asm.GetType("PCL.ModAnimation", true);
        var groups = anim.GetField("AniGroups", F);
        var tick = anim.GetField("AniLastTick", F);
        var saved = groups.GetValue(null);
        var time = tick.GetValue(null);
        var queue = (IDictionary)Activator.CreateInstance(groups.FieldType);
        var start = anim.GetMethod("AniStart", F, null, new[]{typeof(IList), typeof(string), typeof(bool)}, null);
        var stop = anim.GetMethod("AniStop", F);
        var code = anim.GetMethod("AaCode", F);
        var frame = (Action<double>)Delegate.CreateDelegate(typeof(Action<double>), anim.GetMethod("AniTimer", F));
        object Callback(ThreadStart cb, int delay=0, bool after=false) => code.Invoke(null, new object[]{cb, delay, after});
        void Start(string id, params object[] actions) => start.Invoke(null, new object[]{actions, id, false});
        void Step() { tick.SetValue(null, long.MaxValue); frame(16); }
        try
        {
            groups.SetValue(null, queue);
            string calls = "";
            Start("first", Callback(() => {
                calls += "A";
                stop.Invoke(null, new object[]{"cancel"});
                Start("first", Callback(() => calls += "B"));
            }));
            Start("cancel", Callback(() => calls += "X"));
            Step();
            check(calls == "A" && queue.Count == 1, "cancellation and replacement during a frame");
            Step();
            check(calls == "AB" && queue.Count == 0, "same-name replacement executes once on the next frame");

            calls = "";
            Start("stages", Callback(() => calls += "A"), Callback(() => calls += "B", 20),
                Callback(() => calls += "C"), Callback(() => calls += "D", after:true),
                Callback(() => calls += "E"), Callback(() => calls += "F", after:true));
            Step(); Step();
            check(calls == "ACB", "delayed callback survives removal of both neighbors");
            Step();
            check(calls == "ACBDE", "parallel actions stop at the next After boundary");
            Step();
            check(calls == "ACBDEF" && queue.Count == 0, "final stage runs and the queue drains");

            var type = asm.GetType("PCL.MyPageRight", true);
            var page = (AdornerDecorator)Activator.CreateInstance(type);
            var panel = new StackPanel();
            for(int i=0; i<16; i++) panel.Children.Add(new TextBlock { Text="Row " + i });
            page.Child = panel;
            void Page(string method) => type.GetMethod(method).Invoke(page, null);
            for (int i=0; i<12; i++) {
                Page("PageOnEnter"); Step(); Page("PageOnExit"); Step(); Page("PageOnForceExit");
            }
            Page("PageOnEnter");
            for(int i=0; i<60; i++) Step();
            check(type.GetProperty("PageState").GetValue(page).ToString()=="ContentStay" &&
                  panel.Children.Cast<TextBlock>().All(t => t.Opacity > .999 && t.IsHitTestVisible &&
                  Math.Abs(((TranslateTransform)t.RenderTransform).Y) < .001),
                  "rapid page transitions restore all rows and hit testing");
            Page("PageOnExit");
            for(int i=0; i<30; i++) Step();
            check(panel.Visibility==Visibility.Collapsed && queue.Count==0 &&
                  type.GetProperty("PageState").GetValue(page).ToString()=="Empty",
                  "exit callback runs and leaves no active page animations");
        }
        finally
        {
            groups.SetValue(null, saved);
            tick.SetValue(null, time);
        }
    }
}
