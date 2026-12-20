using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using Expression=System.Linq.Expressions.Expression;

sealed class IsolatedMainHost:IDisposable
{
    const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    readonly FieldInfo loader;readonly object oldLoader;readonly FieldInfo[] fields;readonly object[] oldValues;readonly Window window;
    readonly Type settingsType;readonly object oldUpdateMode;
    public IsolatedMainHost(Assembly asm){
        loader=asm.GetType("PCL.ModMinecraft").GetField("McFolderListLoader",F);oldLoader=loader.GetValue(null);
        var ctor=loader.FieldType.GetConstructors().Single(c=>c.GetParameters().Length==4);var action=ctor.GetParameters()[1].ParameterType;
        var noop=Expression.Lambda(action,Expression.Empty(),Expression.Parameter(loader.FieldType,"task")).Compile();
        loader.SetValue(null,ctor.Invoke(new object[]{"Isolated export lifecycle",noop,null,System.Threading.ThreadPriority.Normal}));
        fields=new[]{"FrmMain","FrmLaunchLeft","FrmLaunchRight"}.Select(n=>asm.GetType("PCL.ModMain").GetField(n,F)).ToArray();oldValues=fields.Select(f=>f.GetValue(null)).ToArray();
        settingsType=asm.GetType("PCL.Settings");
        settingsType.GetMethod("Set",F).Invoke(null,new object[]{"SystemLastVersionReg",asm.GetType("PCL.ModBase").GetField("VersionCode",F).GetRawConstantValue(),null});
        // FormMain's constructor attaches the real AutoUpdater, which would check for a newer release
        // after a delay and stage an installer that replaces this test host executable on exit.
        // Keep automatic update checks off while the isolated main window is alive.
        oldUpdateMode=settingsType.GetMethods(F).First(m=>m.Name=="Get"&&m.IsGenericMethodDefinition).MakeGenericMethod(typeof(int)).Invoke(null,new object[]{"SystemJimmUpdateMode",null});
        settingsType.GetMethod("Set",F).Invoke(null,new object[]{"SystemJimmUpdateMode",2,null});
        window=(Window)Activator.CreateInstance(asm.GetType("PCL.FormMain"));
        window.Loaded-=(RoutedEventHandler)Delegate.CreateDelegate(typeof(RoutedEventHandler),window,window.GetType().GetMethod("FormMain_Loaded",F));
        window.Closing-=(System.ComponentModel.CancelEventHandler)Delegate.CreateDelegate(typeof(System.ComponentModel.CancelEventHandler),window,window.GetType().GetMethod("FormMain_Closing",F));
    }
    public void Dispose(){window.Content=null;window.Close();settingsType.GetMethod("Set",F).Invoke(null,new object[]{"SystemJimmUpdateMode",oldUpdateMode,null});for(int i=0;i<fields.Length;i++)fields[i].SetValue(null,oldValues[i]);loader.SetValue(null,oldLoader);}
}
