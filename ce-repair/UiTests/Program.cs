using System.Reflection;
using System.Runtime.Loader;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Collections;

var thread=new Thread(()=>{try{Run();Environment.Exit(0);}catch(Exception ex){Console.Error.WriteLine(ex);Environment.Exit(1);}});
thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
void Run(){
 string folder=Path.GetFullPath(args[0]);bool repaired=args.Contains("--repaired");
 const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
 AssemblyLoadContext.Default.Resolving+=(_,n)=>{var p=Path.Combine(folder,n.Name+".dll");return File.Exists(p)?AssemblyLoadContext.Default.LoadFromAssemblyPath(p):null;};
 var asm=Assembly.LoadFrom(Path.Combine(folder,"Plain Craft Launcher 2.dll"));var core=Assembly.Load("PCL.Core");
 typeof(System.Windows.Application).GetField("_resourceAssembly",BindingFlags.NonPublic|BindingFlags.Static)!.SetValue(null,asm);
 object? Get(object o,string n)=>o.GetType().GetField(n,F)?.GetValue(o)??o.GetType().GetProperty(n,F)?.GetValue(o);
 object? Invoke(object o,string n,params object?[] a)=>o.GetType().GetMethod(n,F)!.Invoke(o,a);
 void Assert(bool c,string t){if(!c)throw new Exception(t);Console.WriteLine("PASS "+t);}
 var work=Path.Combine(folder,"ui-test-isolation",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(work);
 var paths=core.GetType("PCL.Core.App.Paths")!;
 foreach(var prop in new[]{"Data","SharedData","SharedLocalData","OldSharedData","Temp"})paths.GetProperty(prop)!.SetValue(null,work);
 File.WriteAllText(Path.Combine(work,"config.v1.json"),"{}");File.WriteAllText(Path.Combine(work,"config.v1.yml"),"{}");
 var cfg=core.GetType("PCL.Core.App.Configuration.ConfigService")!;
 cfg.GetMethod("_InitializeConfigItems",F)!.Invoke(null,null);cfg.GetField("_isConfigItemsInitialized",F)!.SetValue(null,true);
 cfg.GetMethod("_InitializeProviders",F)!.Invoke(null,null);cfg.GetField("_isProvidersInitialized",F)!.SetValue(null,true);
 var app=(System.Windows.Application)Activator.CreateInstance(asm.GetType("PCL.Application")!)!;
 Invoke(app,"InitializeComponent");
 var errors=new List<Exception>();app.DispatcherUnhandledException+=(_,e)=>{errors.Add(e.Exception);e.Handled=true;};
 void Drain(int ms=150){var frame=new DispatcherFrame();var timer=new DispatcherTimer(DispatcherPriority.ApplicationIdle){Interval=TimeSpan.FromMilliseconds(ms)};timer.Tick+=(_,_)=>{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);if(errors.Count>0)throw new AggregateException(errors);}
 var page=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageInstanceCompResource")!)!;
 var dict=(IDictionary)Get(page,"modItems")!;var local=asm.GetType("PCL.ModLocalComp+LocalCompFile")!;
 var total=Stopwatch.StartNew();
 foreach(var path in Directory.GetFiles(args[1]).Where(p=>p.EndsWith(".jar")||p.EndsWith(".disabled"))){var model=Activator.CreateInstance(local,path)!;Invoke(model,"Load",false);var item=Invoke(page,"BuildLocalCompItem",model)!;dict[Get(model,"RawPath")!]=item;}
 Console.WriteLine($"Metadata and row construction: {dict.Count} mods, {total.Elapsed.TotalMilliseconds:F1} ms");
 var panel=(StackPanel)Get(page,"PanList")!;
 var watch=Stopwatch.StartNew();Invoke(page,"RefreshUI");Drain();page.Measure(new Size(1100,700));page.Arrange(new Rect(0,0,1100,700));Drain();
 Console.WriteLine($"First list and measured layout: {watch.Elapsed.TotalMilliseconds:F1} ms; rendered rows={panel.Children.Count}");
 Assert(panel.Children.Count==(repaired?Math.Min(30,dict.Count):dict.Count),"expected rendered row count");
 var metadata=asm.GetType("PCL.ModLocalComp")!;
 var loader=metadata.GetField("compResourceListLoader",F)!.GetValue(null)!;
 var listType=typeof(List<>).MakeGenericType(local);var models=(IList)Activator.CreateInstance(listType)!;
 foreach(var item in dict.Values)models.Add(Get(item!,"Entry"));loader.GetType().GetField("output",F)!.SetValue(loader,models);
 if(repaired){
   var helper=Assembly.Load("PCL.CeRepair.Runtime").GetType("CeRepair.Repair")!;
   var ani=asm.GetType("PCL.ModAnimation")!.GetProperty("AniControlEnabled",F)!;
   ani.SetValue(null,1);
   File.WriteAllText(Path.Combine(work,"Setup.ini"),"UiLauncherTheme:42\n");
   var setup=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageSetupUI")!)!;
   var names=(string[])Get(setup,"ThemeColors")!;Assert(names.Contains("星空蓝")&&names.Contains("铁杆粉")&&names.Contains("自定义"),"restored theme list including star blue and custom");
   helper.GetMethod("ApplySetup")!.Invoke(null,[setup]);Drain();
   ani.SetValue(null,0);
   Assert(((UIElement)Get(setup,"PanLauncherHide")!).Visibility==Visibility.Collapsed,"removed blue-only advertisement");
   cfg.GetMethod("TrySetValue",F)!.Invoke(null,["UiLightColor",18,null]);
   var tuple=(ValueTuple<int,double,double>)helper.GetMethod("ThemeArgs")!.Invoke(null,null)!;
   Assert(tuple.Item1==265,"star blue palette activates through persisted config");
   Assert(File.Exists(Path.Combine(work,"ce-theme-imported.txt")),"legacy Setup.ini theme 42 imported once");
   cfg.GetMethod("TrySetValue",F)!.Invoke(null,["UiLightColor",17,null]);
   cfg.GetMethod("TrySetValue",F)!.Invoke(null,["UiLauncherHue",125,null]);
   tuple=(ValueTuple<int,double,double>)helper.GetMethod("ThemeArgs")!.Invoke(null,null)!;
   Assert(tuple.Item1==125,"custom hue changes actual palette");
   helper.GetMethod("ApplySetup")!.Invoke(null,[setup]);
   Assert(((ValueTuple<int,double,double>)helper.GetMethod("ThemeArgs")!.Invoke(null,null)!).Item1==125,"reopening settings preserves selected theme after migration");
   var sourceEnum=core.GetType("PCL.Core.App.Configuration.ConfigSource")!;
   foreach(var name in new[]{"Shared","Local"}){var provider=cfg.GetMethod("GetProvider",F)!.Invoke(null,[Enum.Parse(sourceEnum,name)])!;provider.GetType().GetMethod("Stop",F)!.Invoke(provider,null);}
   Assert(File.ReadAllText(Path.Combine(work,"config.v1.json")).Contains("17")&&File.ReadAllText(Path.Combine(work,"config.v1.yml")).Contains("125"),"theme choice and custom hue written to isolated config files");
   var main=(StackPanel)Get(page,"PanMain")!;var nav=main.Children.OfType<StackPanel>().First(x=>x.Tag as string=="CeRepair.Navigation");
   ((Button)nav.Children[2]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Drain();Assert(panel.Children.Count==30,"second page renders 30 rows");
   Invoke(page,"ChangeAllSelected",true);Drain();Assert(((ICollection<string>)Get(page,"selectedMods")!).Count==30,"select all selects current page");
   nav=main.Children.OfType<StackPanel>().First(x=>x.Tag as string=="CeRepair.Navigation");((Button)nav.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Drain();Assert(((ICollection<string>)Get(page,"selectedMods")!).Count==0,"page change clears hidden selection");
   Assert(panel.Children.OfType<FrameworkElement>().All(x=>x.GetType().Name=="MyLocalCompItem"),"navigation cannot break swipe selection casts");
   Invoke(page,"DoSort");Drain();Assert(panel.Children.Count==30,"sorting keeps page limit and navigation");
 }
 Console.WriteLine("UI checks passed without showing a window; instance files were read only.");
}
