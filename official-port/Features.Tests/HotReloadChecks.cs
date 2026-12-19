using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

static class HotReloadChecks
{
    const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    static IEnumerable<DependencyObject> Nodes(DependencyObject root){yield return root;foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())foreach(var node in Nodes(child))yield return node;}
    static void ReplaceIniLine(string file,string key,string value){
        var lines=File.Exists(file)?File.ReadAllLines(file).ToList():new List<string>();
        for(var i=0;i<lines.Count;i++){
            var p=lines[i].IndexOf(':');
            if(p<1||lines[i].Substring(0,p).Trim()!=key)continue;
            lines[i]=key+":"+value;
            File.WriteAllLines(file,lines,new System.Text.UTF8Encoding(false));
            return;
        }
        lines.Add(key+":"+value);
        File.WriteAllLines(file,lines,new System.Text.UTF8Encoding(false));
    }
    static void RemoveIniLine(string file,string key){
        if(!File.Exists(file))return;
        var lines=File.ReadAllLines(file).ToList();
        lines.RemoveAll(l=>{var p=l.IndexOf(':');return p>0&&l.Substring(0,p).Trim()==key;});
        File.WriteAllLines(file,lines,new System.Text.UTF8Encoding(false));
    }
    static void ClickAndWait(FrameworkElement button,FrameworkElement busy){
        var previous=SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        try{
            ((Delegate)button.GetType().GetField("ClickEvent",F).GetValue(button)).DynamicInvoke(button,null);
            var frame=new System.Windows.Threading.DispatcherFrame();var watch=System.Diagnostics.Stopwatch.StartNew();
            var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(10)};
            timer.Tick+=(sender,args)=>{if(busy.IsEnabled||watch.Elapsed>TimeSpan.FromSeconds(10))frame.Continue=false;};
            timer.Start();try{System.Windows.Threading.Dispatcher.PushFrame(frame);}finally{timer.Stop();}
            if(!busy.IsEnabled)throw new Exception("Migration button timed out");
        }finally{SynchronizationContext.SetSynchronizationContext(previous);}
    }
    public static void Run(Assembly asm,Action<string,object> set,Action<bool,string> check)
    {
        var settings=asm.GetType("PCL.Settings");
        var getMethod=settings.GetMethods(F).Single(m=>m.Name=="Get"&&!m.IsGenericMethodDefinition&&m.GetParameters().Length==2);
        var reloadAll=settings.GetMethod("ReloadAll",F);
        var resetMethod=settings.GetMethod("Reset",F);
        Func<string,object> get=key=>getMethod.Invoke(null,new object[]{key,null});
        Action<string> reset=key=>resetMethod.Invoke(null,new object[]{key,null});
        var presentation=asm.GetType("PCL.LauncherPresentation");
        Action applyAll=()=>presentation.GetMethod("ApplyAll").Invoke(null,null);
        var secret=asm.GetType("PCL.ModSecret");
        var dataDirectory=(string)asm.GetType("PCL.LauncherData").GetProperty("DataDirectory").GetValue(null);
        var setupIni=Path.Combine(dataDirectory,"Setup.ini");
        var originalLanguage=(string)get("UiPresentationLanguage");
        var originalRegion=(string)get("UiPresentationRegion");
        var originalFont=(string)get("UiGlobalFont");
        var originalLogoText=(string)get("UiLogoText");
        var originalTheme=Convert.ToInt32(get("UiLauncherTheme"));
        var originalBackgroundSuit=File.Exists(setupIni)?File.ReadAllLines(setupIni).FirstOrDefault(l=>l.StartsWith("UiBackgroundSuit:",StringComparison.Ordinal)):null;
        var source=Path.Combine(Path.GetTempPath(),"jimmcl-hot-"+Guid.NewGuid().ToString("N"));
        try{
            // 1. Settings.ReloadAll re-reads storage and fires changed handlers.
            set("UiGlobalFont","Arial");
            set("UiLauncherTheme",42);
            ReplaceIniLine(setupIni,"UiGlobalFont","Consolas");
            ReplaceIniLine(setupIni,"UiLauncherTheme","0");
            var changed=((IEnumerable<string>)reloadAll.Invoke(null,null)).ToArray();
            check(changed.Contains("UiGlobalFont")&&changed.Contains("UiLauncherTheme"),"settings reload reports values changed outside the cache");
            check((string)get("UiGlobalFont")=="Consolas"&&Convert.ToInt32(get("UiLauncherTheme"))==0,"settings reload reads the new storage values");
            check(Convert.ToInt32(secret.GetField("ThemeNow",F).GetValue(null))==0&&Convert.ToInt32(secret.GetField("ColorHue",F).GetValue(null))==210,"settings reload runs the changed theme handler");

            // 2. LauncherRefresh.ApplyImportedChanges applies the same without a window.
            set("UiPresentationLanguage","zh-CN");
            set("UiPresentationRegion","zh-CN");
            set("UiGlobalFont","Arial");
            set("UiLauncherTheme",42);
            set("UiLogoText","Before");
            ReplaceIniLine(setupIni,"UiPresentationLanguage","en-US");
            ReplaceIniLine(setupIni,"UiPresentationRegion","en-US");
            ReplaceIniLine(setupIni,"UiGlobalFont","Consolas");
            ReplaceIniLine(setupIni,"UiLauncherTheme","0");
            ReplaceIniLine(setupIni,"UiLogoText","After");
            var launcherRefresh=asm.GetType("PCL.LauncherRefresh");
            launcherRefresh.GetMethod("ApplyImportedChanges",F).Invoke(null,null);
            check((string)get("UiGlobalFont")=="Consolas"&&(string)get("UiPresentationLanguage")=="en-US"&&(string)get("UiLogoText")=="After","imported settings are re-read into the running launcher");
            check(Convert.ToInt32(secret.GetField("ThemeNow",F).GetValue(null))==0&&Thread.CurrentThread.CurrentUICulture.Name=="en-US"&&Thread.CurrentThread.CurrentCulture.Name=="en-US","imported theme, language and region apply immediately");

            // 3. The migration page itself applies imported settings on an actual import only.
            set("UiPresentationLanguage","en-US");
            set("UiPresentationRegion","en-US");
            applyAll();
            Directory.CreateDirectory(source);
            File.WriteAllText(Path.Combine(source,"Setup.ini"),"UiBackgroundSuit:2\r\n");
            // Warm the cache with the default while the target file has no such key.
            RemoveIniLine(setupIni,"UiBackgroundSuit");
            reloadAll.Invoke(null,null);
            check(Convert.ToInt32(get("UiBackgroundSuit"))==0&&!File.ReadAllText(setupIni).Contains("UiBackgroundSuit:"),"background fit default is cached before import");
            // A migration build can also rewrite the live JimmCL LaunchFolders
            // registry value; snapshot and restore it around the UI import. The
            // PCL side is only read.
            using(var folderRegistry=Registry.CurrentUser.CreateSubKey("Software\\JimmCL")){
                var savedFolders=folderRegistry.GetValue("LaunchFolders");
                try{
                    var page=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageDataMigration"));
                    presentation.GetMethod("ApplyTree").Invoke(null,new object[]{page});
                    var input=Nodes(page).OfType<TextBox>().Single();
                    input.Text=source;
                    var previewButton=Nodes(page).OfType<FrameworkElement>().Single(e=>e.GetType().Name=="MyButton"&&(string)e.GetType().GetProperty("Text").GetValue(e)=="Preview import");
                    var importButton=Nodes(page).OfType<FrameworkElement>().Single(e=>e.GetType().Name=="MyButton"&&(string)e.GetType().GetProperty("Text").GetValue(e)=="Import");
                    var status=((StackPanel)input.Parent).Children.OfType<TextBlock>().Last();
                    ClickAndWait(previewButton,importButton);
                    check(status.Text.StartsWith("Preview:")&&Convert.ToInt32(get("UiBackgroundSuit"))==0&&!File.ReadAllText(setupIni).Contains("UiBackgroundSuit:"),"migration preview does not hot-apply imported settings");
                    ClickAndWait(importButton,importButton);
                    check(Convert.ToInt32(get("UiBackgroundSuit"))==2,"imported settings take effect without restarting");
                    check(status.Text.StartsWith("Imported:")&&!status.Text.Contains("Restart")&&status.Text.IndexOf("immediately",StringComparison.OrdinalIgnoreCase)>=0,"migration reports that changes apply without a restart");
                }finally{
                    if(savedFolders==null)folderRegistry.DeleteValue("LaunchFolders",false);else folderRegistry.SetValue("LaunchFolders",savedFolders);
                }
            }
        }
        finally{
            set("UiGlobalFont",originalFont);
            set("UiPresentationLanguage",originalLanguage);
            set("UiPresentationRegion",originalRegion);
            set("UiLogoText",originalLogoText);
            set("UiLauncherTheme",originalTheme);
            reset("UiBackgroundSuit");
            if(originalBackgroundSuit!=null){
                ReplaceIniLine(setupIni,"UiBackgroundSuit",originalBackgroundSuit.Substring("UiBackgroundSuit:".Length));
                reloadAll.Invoke(null,null);
            }
            applyAll();
            try{if(Directory.Exists(source))Directory.Delete(source,true);}catch{}
        }
    }
}
