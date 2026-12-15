using System;
using System.IO;
using System.Reflection;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Linq;
using Expression=System.Linq.Expressions.Expression;

static class ExportLifecycle
{
    const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    public static void Run(Assembly asm,Action<bool,string> check,string sourceLayout=null){
        string stage="fixture";
        using(var timeout=new Timer(_=>{Console.Error.WriteLine("EXPORT LIFECYCLE TIMEOUT: "+stage);Environment.Exit(3);},null,15000,Timeout.Infinite)){
            var directory=Path.GetFullPath("evidence/export-lifecycle/"+Guid.NewGuid().ToString("N")+"/versions/下载");Directory.CreateDirectory(directory);
            foreach(var folder in new[]{"mods","resourcepacks","shaderpacks","saves/下载"})Directory.CreateDirectory(Path.Combine(directory,folder));
            for(int i=0;i<300;i++)File.WriteAllText(Path.Combine(directory,"mods","fixture-"+i+".jar"),"");
            File.WriteAllText(Path.Combine(directory,"resourcepacks","下载.zip"),"");File.WriteAllText(Path.Combine(directory,"saves/下载/level.dat"),"fixture");File.WriteAllText(Path.Combine(directory,"options.txt"),"lang:en_us");
            if(sourceLayout!=null){
                foreach(var original in new DirectoryInfo(sourceLayout).EnumerateFileSystemInfos()){
                    if((original.Attributes&FileAttributes.ReparsePoint)!=0)continue;
                    var target=Path.Combine(directory,original.Name);
                    if(original is DirectoryInfo folder){Directory.CreateDirectory(target);foreach(var child in folder.EnumerateFileSystemInfos()){
                        if((child.Attributes&FileAttributes.ReparsePoint)!=0)continue;
                        var childTarget=Path.Combine(target,child.Name);
                        if(child is DirectoryInfo){Directory.CreateDirectory(childTarget);File.WriteAllText(Path.Combine(childTarget,"fixture-only.txt"),"");}
                        else File.WriteAllText(childTarget,"");
                    }}else File.WriteAllText(target,"");
                }
                setFixtureNote(directory);
            }
            var instance=Activator.CreateInstance(asm.GetType("PCL.ModMinecraft+McInstance"),directory);
            var set=asm.GetType("PCL.Settings").GetMethod("Set",F);set.Invoke(null,new object[]{"VersionArgumentIndieV2",1,instance});
            var versionType=instance.GetType().GetProperty("Version").PropertyType;instance.GetType().GetProperty("Version").SetValue(instance,Activator.CreateInstance(versionType,new object[]{"26.3",true}));
            var version=instance.GetType().GetProperty("Version").GetValue(instance);var versions=versionType.GetProperty("ModLoaderVersions").GetValue(version);var loaderEnum=versions.GetType().GetGenericArguments()[0];
            versions.GetType().GetMethod("Add").Invoke(versions,new object[]{Enum.Parse(loaderEnum,"Fabric"),"0.20.1"});
            instance.GetType().GetField("IsLoaded").SetValue(instance,true);instance.GetType().GetField("State").SetValue(instance,Enum.Parse(instance.GetType().GetField("State").FieldType,"Original"));
            check(Path.GetFullPath((string)instance.GetType().GetProperty("PathIndie").GetValue(instance)).TrimEnd('\\')==directory.TrimEnd('\\'),"export fixture is isolated from user game directories");
            var owner=asm.GetType("PCL.PageInstanceLeft").GetField("Instance");var old=owner.GetValue(null);owner.SetValue(null,instance);
            var workerField=asm.GetType("PCL.PageInstanceLeft").GetField("CurrentJavaWorker");var oldWorker=workerField.GetValue(null);
            var javaType=workerField.FieldType.GetGenericArguments()[0];var java=Activator.CreateInstance(javaType,new object[]{Path.Combine(directory,"java25/bin"),new Version(25,0,5,1)});
            var workerCtor=workerField.FieldType.GetConstructors().Single(c=>c.GetParameters()[0].ParameterType.GetGenericArguments().Length==3);var workType=workerCtor.GetParameters()[0].ParameterType;
            var parameters=workType.GetMethod("Invoke").GetParameters().Select(p=>Expression.Parameter(p.ParameterType,p.Name)).ToArray();
            var workload=Expression.Lambda(workType,Expression.Constant(java,javaType),parameters).Compile();var worker=workerCtor.Invoke(new object[]{workload,"Isolated export Java"});
            workerField.SetValue(null,worker);worker.GetType().GetMethod("Start").Invoke(worker,new object[]{CancellationToken.None,null});worker.GetType().GetMethod("WaitIfRunning").Invoke(worker,new object[]{3000,CancellationToken.None});
            set.Invoke(null,new object[]{"VersionArgumentJavaV2",2,instance});
            try{
                using(var main=new IsolatedMainHost(asm)){
                var page=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageInstanceExport"));
                stage="RefreshAll before Loaded";Console.WriteLine(stage);var elapsed=Stopwatch.StartNew();page.GetType().GetMethod("RefreshAll").Invoke(page,null);Console.WriteLine("Initial RefreshAll: "+elapsed.ElapsedMilliseconds+"ms");
                page=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageInstanceExport"));
                stage="native Loaded";Console.WriteLine(stage);
                using(var host=new HwndSource(new HwndSourceParameters("JimmCL export lifecycle"){ParentWindow=new IntPtr(-3),WindowStyle=0,Width=1000,Height=650})){
                    host.RootVisual=page;stage="layout after native Loaded";Console.WriteLine(stage);page.Measure(new Size(1000,650));page.Arrange(new Rect(0,0,1000,650));page.UpdateLayout();Drain();
                    Console.WriteLine("Loaded instance initialized: "+!string.IsNullOrEmpty((string)page.GetType().GetField("CurrentInstance",F).GetValue(page)));
                    stage="production Loaded handler";Console.WriteLine(stage);page.GetType().GetMethod("PageInstanceExport_Loaded",F).Invoke(page,null);
                    stage="RefreshAll after Loaded";Console.WriteLine(stage);
                    page.GetType().GetMethod("RefreshAll").Invoke(page,null);page.UpdateLayout();Drain();
                    stage="PageOnEnter after Loaded";Console.WriteLine(stage);page.GetType().GetMethod("PageOnEnter").Invoke(page,null);Drain();
                    check(page.IsLoaded&&page.FindName("BtnExport")!=null,"real export Loaded and refresh finish without UI hang");
                    var card=page.FindName("CardOptions");var heading=(TextBlock)card.GetType().GetProperty("MainTextBlock").GetValue(card);
                    check(new System.Windows.Documents.TextRange(heading.ContentStart,heading.ContentEnd).Text.Contains("Export file list"),"rich export heading remains visible and localized after refresh");
                    host.RootVisual=null;Drain();
                }
                }
            }finally{workerField.SetValue(null,oldWorker);owner.SetValue(null,old);}
        }
    }
    static void setFixtureNote(string directory){Console.WriteLine("Source layout mirrored as empty fixture files; no original files changed");}
    static void Drain(){var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>frame.Continue=false));Dispatcher.PushFrame(frame);}
}
