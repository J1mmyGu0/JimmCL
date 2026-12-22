using System;
using System.IO;
using System.Linq;
using Expression=System.Linq.Expressions.Expression;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static class TitleBarLayout
{
    const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    public static void Run(Assembly asm,Action<string,object> set,Action<bool,string> check,bool preview)
    {
        // Exercise the actual compiled window, replacing only its game-folder
        // scanner. No user installations are scanned and no window is shown.
        var minecraft=asm.GetType("PCL.ModMinecraft");var loaderField=minecraft.GetField("McFolderListLoader",F);
        var oldLoader=loaderField.GetValue(null);var loaderType=loaderField.FieldType;
        var ctor=loaderType.GetConstructors().Single(c=>c.GetParameters().Length==4);
        var actionType=ctor.GetParameters()[1].ParameterType;
        var noop=Expression.Lambda(actionType,Expression.Empty(),Expression.Parameter(loaderType,"loader")).Compile();
        var isolatedLoader=ctor.Invoke(new object[]{"Isolated title layout",noop,null,System.Threading.ThreadPriority.Normal});
        var mainModule=asm.GetType("PCL.ModMain");
        var fields=new[]{"FrmMain","FrmLaunchLeft","FrmLaunchRight"}.Select(n=>mainModule.GetField(n,F)).ToArray();
        var oldValues=fields.Select(f=>f.GetValue(null)).ToArray();Window window=null;
        try{
            loaderField.SetValue(null,isolatedLoader);
            set("SystemLastVersionReg",(int)asm.GetType("PCL.ModBase").GetField("VersionCode",F).GetRawConstantValue());
            window=(Window)Activator.CreateInstance(asm.GetType("PCL.FormMain"));
            window.Loaded-=(RoutedEventHandler)Delegate.CreateDelegate(typeof(RoutedEventHandler),window,window.GetType().GetMethod("FormMain_Loaded",F));
            window.Closing-=(System.ComponentModel.CancelEventHandler)Delegate.CreateDelegate(typeof(System.ComponentModel.CancelEventHandler),window,window.GetType().GetMethod("FormMain_Closing",F));
            var root=(FrameworkElement)window.Content;
            var hintHost=(FrameworkElement)window.FindName("PanHint");
            check(hintHost.HorizontalAlignment==HorizontalAlignment.Right && hintHost.VerticalAlignment==VerticalAlignment.Bottom,
                  "native launcher notifications share the bottom-right host");
            var hintType=mainModule.GetNestedType("HintType",F);
            var previousWindow=fields[0].GetValue(null);
            try {
                fields[0].SetValue(null,window);
                set("UiPresentationLanguage","en-US");
                mainModule.GetMethod("Hint",F).Invoke(null,new[]{(object)"皮肤已添加到衣柜",Enum.Parse(hintType,"Green"),false});
                var hint = mainModule.GetMethod("Hint",F);
                hint.Invoke(null,new[]{(object)"正在添加皮肤到衣柜……",Enum.Parse(hintType,"Blue"),false});
                mainModule.GetMethod("HintTick",F).Invoke(null,null);
                var items=((Panel)hintHost).Children.OfType<Border>().Where(item=>item.Child is TextBlock content &&
                    (content.Text=="Skin added to wardrobe" || content.Text=="Adding skin to wardrobe…")).ToArray();
                check(items.Length==2,"native wardrobe progress and completion toasts are localized");
                foreach(var item in items) {
                    ((TranslateTransform)item.RenderTransform).X=0;
                    item.Height=26;
                }
                root.Measure(new Size(810,500));root.Arrange(new Rect(0,0,810,500));root.UpdateLayout();
                var hostEdge=hintHost.TransformToAncestor(root).Transform(new Point(hintHost.ActualWidth,0)).X;
                var container=(FrameworkElement)hintHost.Parent;
                var containerEdge=container.TransformToAncestor(root).Transform(new Point(container.ActualWidth,0)).X;
                check(Math.Abs(hostEdge-containerEdge)<1 && items.All(item=>item.ActualWidth>0 &&
                      Math.Abs(item.TransformToAncestor(root).Transform(new Point(item.ActualWidth,0)).X-hostEdge)<1),
                      "different-width toasts settle flush against the same launcher edge");
            } finally { fields[0].SetValue(null,previousWindow); }
            var bar=(Grid)window.FindName("PanTitle");var main=(Grid)window.FindName("PanTitleMain");
            var snow=(Grid)window.FindName("PanTitleSnow");
            check(bar.Children[0]==snow && snow.ClipToBounds && !snow.IsHitTestVisible &&
                  snow.Visibility==Visibility.Collapsed, "title snow starts hidden behind controls and cannot intercept input");
            // Host just the background offscreen. Check the actual rendered transforms,
            // since a running storyboard alone doesn't prove that its target is moving.
            using(var host=new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("Title snow",810,48){
                WindowStyle=unchecked((int)0x80000000)
            })){
                var layerHost=(Grid)Activator.CreateInstance(snow.GetType());
                host.RootVisual=layerHost;
                layerHost.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(()=>{}));
                var layers=layerHost.Children.Cast<FrameworkElement>().Select(e=>(TranslateTransform)e.RenderTransform).ToArray();
                check(layers.Length>1,"snow has multiple depth layers");
                var speed=(double)asm.GetType("PCL.ModAnimation").GetProperty("AniSpeed",F).GetValue(null);
                if(SystemParameters.ClientAreaAnimation && speed<=10){
                    var motion=(System.Windows.Media.Animation.Storyboard)snow.GetType().GetField("Motion",F).GetValue(layerHost);
                    motion.SeekAlignedToLastTick(layerHost,TimeSpan.FromSeconds(1),System.Windows.Media.Animation.TimeSeekOrigin.BeginTime);
                    check(layers.All(t=>t.Y>0) && layers.Select(t=>t.Y).Distinct().Count()>1,"snow falls at different speeds");
                }else{
                    check(layers.All(t=>!t.HasAnimatedProperties),"disabled animation keeps the snow still");
                }
                layerHost.Visibility=Visibility.Collapsed;
                layerHost.Visibility=Visibility.Visible;
                check(layerHost.Children.Count==layers.Length,"showing the title again reuses its snow layers");
                host.RootVisual=null;
            }
            var logo=(FrameworkElement)window.FindName("ShapeTitleLogo");
            var brand=(FrameworkElement)window.FindName("PanTitleBrand");
            var prefix=(FrameworkElement)window.FindName("ShapeTitlePrefix");
            var strip=(Panel)window.FindName("PanTitleSelect");
            var tabs=Enumerable.Range(0,5).Select(i=>(FrameworkElement)window.FindName("BtnTitleSelect"+i)).ToArray();
            var first=tabs.First();var last=tabs.Last();
            check(strip.Children.Count==tabs.Length && tabs.Select((tab,i)=>ReferenceEquals(strip.Children[i],tab) &&
                  tab.GetType().Name=="MyRadioButton" && tab.Tag.ToString()==i.ToString()).All(valid=>valid),
                  "all five title actions retain the native page order and radio group");
            var labels=tabs.Select(tab=>(TextBlock)tab.FindName("LabText")).ToArray();
            var icons=tabs.Select(tab=>(FrameworkElement)tab.FindName("ShapeLogo")).ToArray();
            var minimize=(FrameworkElement)window.FindName("BtnTitleMin");
            foreach(var name in new[]{"BtnTitleMin","BtnTitleClose"}){
                var button=window.FindName(name);button.GetType().GetMethod("RefreshAnim",F).Invoke(button,null);
            }
            var presentation=asm.GetType("PCL.LauncherPresentation");
            var refresh=window.GetType().GetMethods(F).Single(m=>m.Name=="UpdateBackgroundAndTitleBar"&&m.GetParameters().Length==0);
            var resize=window.GetType().GetMethod("FormMain_SizeChanged",F);
            Rect Bounds(FrameworkElement element)=>element.TransformToAncestor(bar).TransformBounds(new Rect(element.RenderSize));
            void Layout(double width){
                window.Width=width;window.Height=500;
                root.Measure(new Size(width,500));root.Arrange(new Rect(0,0,width,500));root.UpdateLayout();
                resize.Invoke(window,null);root.Measure(new Size(width,500));root.Arrange(new Rect(0,0,width,500));root.UpdateLayout();
            }
            // IsVisible is false for a detached test window. Check local visibility and
            // opacity up to the title bar instead, including any collapsed parent.
            bool Shown(FrameworkElement element){
                for(DependencyObject node=element;node!=bar;node=VisualTreeHelper.GetParent(node)){
                    if(node==null)return false;
                    // Viewbox can insert non-UIElement visuals between the strip and its parent.
                    if(node is UIElement ui && (ui.Visibility!=Visibility.Visible || ui.Opacity<0.01))return false;
                }
                return true;
            }
            bool Centered(FrameworkElement[] visible){
                var left=Bounds(visible.First()).Left;var right=Bounds(visible.Last()).Right;
                return Math.Abs((left+right-bar.ActualWidth)/2)<1 && visible.All(tab=>Bounds(tab).Width>0);
            }
            // Match HiddenRefresh without changing any of the user's hidden-page settings.
            // Bits 0..3 correspond to resources, multiplayer, settings and more.
            void HideTabs(int mask,double width){
                strip.Visibility=Visibility.Visible;
                for(int i=1;i<tabs.Length;i++)tabs[i].Visibility=(mask & (1<<(i-1)))!=0 ? Visibility.Collapsed : Visibility.Visible;
                Layout(width);
            }
            var previewPanel=new StackPanel{Width=1000,Background=Brushes.White};
            foreach(var language in new[]{"en-US","zh-CN"})foreach(var width in new[]{810d,850d,1000d}){
                set("UiPresentationLanguage",language);set("UiGlobalFont","");set("UiLogoType",1);set("UiLogoLeft",false);
                // The real settings refresh overwrote the v1.0.4 markup columns.
                for(int cycle=0;cycle<3;cycle++)refresh.Invoke(window,null);
                presentation.GetMethod("ApplyTree").Invoke(null,new object[]{root});Layout(width);
                check(Math.Abs(bar.ActualWidth-(width-36))<1,"live header matches the real window content width: "+width);
                var captions=language=="en-US" ? new[]{"Launch","Resources","Multiplayer","Settings","More"} : new[]{"启动","资源","联机","设置","更多"};
                check(labels.Select(label=>label.Text).SequenceEqual(captions) && labels.All(label=>!Shown(label)) &&
                      icons.All(icon=>Shown(icon) && Bounds(icon).Width>0),"all five localized actions show only their icons at rest: "+language+" at "+width);
                check(Shown(brand) && Shown(logo) && !Shown(prefix) && Bounds(logo).Left>=0 && Bounds(logo).Left<30,
                      "default JimmCL wordmark rests at the left without its hover prefix");
                check(Bounds(first).Left-Bounds(logo).Right>=6,"live refreshed wordmark clears first tab: "+language+" at "+width);
                check(Bounds(last).Right<=Bounds(minimize).Left-4,"live refreshed navigation clears window controls: "+language+" at "+width);
                double navStart=Bounds(main).Left+main.ColumnDefinitions[0].ActualWidth;
                double navEnd=navStart+main.ColumnDefinitions[1].ActualWidth;
                check(Bounds(first).Left>=navStart-0.1&&Bounds(last).Right<=navEnd+0.1,"all navigation buttons fit actual center column: "+language+" at "+width);
                double gap=Bounds(tabs[1]).Left-Bounds(first).Right;
                for(int mask=0;mask<16;mask++){
                    HideTabs(mask,width);
                    var visible=tabs.Where(Shown).ToArray();
                    check(visible.Length==1+Enumerable.Range(0,4).Count(i=>(mask & (1<<i))==0) && Centered(visible) &&
                          visible.Skip(1).Select((tab,i)=>Math.Abs(Bounds(tab).Left-Bounds(visible[i]).Right-gap)<1.5).All(ok=>ok),
                          $"visible icons stay centered without empty slots: {language} width {width} hidden mask {mask}");
                }
                // Production hides the whole strip when all four optional pages are disabled.
                strip.Visibility=Visibility.Collapsed;Layout(width);
                check(strip.ActualWidth==0 && Shown(logo) && Shown(minimize),"collapsing the entire navigation preserves the wordmark and window controls");
                HideTabs(0,width);
                check(Centered(tabs) && tabs.All(Shown),"restoring hidden pages recenters all five icons");
                if(preview&&width==810){
                    var bitmap=new RenderTargetBitmap((int)Math.Ceiling(bar.ActualWidth),48,96,96,PixelFormats.Pbgra32);bitmap.Render(bar);
                    previewPanel.Children.Add(new Image{Source=bitmap,Width=bitmap.PixelWidth,Height=48,Stretch=Stretch.None,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,8,0,8)});
                }
            }
            foreach(var mode in new[]{0,1,2})foreach(var alignLeft in new[]{false,true}){
                set("UiLogoType",mode);set("UiLogoLeft",alignLeft);set("UiLogoText","Custom JimmCL");set("UiPresentationLanguage","en-US");
                refresh.Invoke(window,null);presentation.GetMethod("ApplyTree").Invoke(null,new object[]{root});Layout(810);
                check(Bounds(last).Right<=Bounds(minimize).Left-4,"live logo mode preserves navigation space: "+mode+" / "+alignLeft);
                check(Shown(logo)==(mode==1) && !Shown(prefix),"only the default logo mode displays the JimmCL wordmark");
                if(mode==0 && alignLeft)
                    check(Bounds(first).Left>=0 && Bounds(first).Left<30,"explicit left alignment with no logo remains available");
                else
                    check(Centered(tabs),"logo mode preserves absolute centering: "+mode+" / "+alignLeft);
            }
            foreach(var font in new[]{"Arial","Consolas"}){
                set("UiLogoType",1);set("UiGlobalFont",font);refresh.Invoke(window,null);
                presentation.GetMethod("ApplyTree").Invoke(null,new object[]{root});Layout(810);
                check(Bounds(first).Left-Bounds(logo).Right>=6&&Bounds(last).Right<=Bounds(minimize).Left-4,"custom font stays inside reserved navigation area: "+font);
            }
            set("UiGlobalFont","");
            var animation=asm.GetType("PCL.ModAnimation");
            void Advance(int frames){
                animation.GetField("AniLastTick",F).SetValue(null,long.MaxValue);
                var tick=animation.GetMethod("AniTimer",F);
                for(int frame=0;frame<frames;frame++)tick.Invoke(null,new object[]{16d});
                Layout(810);
            }
            void Hover(FrameworkElement element,bool enter){
                element.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0){
                    RoutedEvent=enter?UIElement.MouseEnterEvent:UIElement.MouseLeaveEvent});
            }
            // Use real controls and PCL's clock without moving the desktop pointer.
            foreach(var language in new[]{"zh-CN","en-US","zh-TW"}){
                set("UiPresentationLanguage",language);
                presentation.GetMethod("ApplyTree").Invoke(null,new object[]{root});Layout(810);
                for(int i=0;i<tabs.Length;i++){
                    var left=Bounds(icons[i]).Left;
                    Hover(tabs[i],true);Advance(4);
                    var halfway=Bounds(icons[i]).Left;
                    Advance(18);
                    check(halfway<left && Bounds(icons[i]).Left<halfway && Centered(tabs) &&
                          labels[i].Opacity>.99 && labels.Count(Shown)==1 &&
                          Bounds(labels[i]).Right<Bounds(tabs[i]).Right-4 && Bounds(labels[i]).Left>Bounds(icons[i]).Right,
                          $"hover slides and fits just one caption: {language} tab {i}");
                    Hover(tabs[i],false);Advance(24);
                    check(Math.Abs(Bounds(icons[i]).Left-left)<.25 && labels.All(label=>!Shown(label)) && Centered(tabs),
                          $"leaving restores original icon positions: {language} tab {i}");
                }
            }
            for(int i=0;i<tabs.Length;i++){
                Hover(tabs[i],true);Advance(3);Hover(tabs[i],false);
            }
            Advance(24);
            check(Centered(tabs) && tabs.All(tab=>Math.Abs(tab.ActualWidth-first.ActualWidth)<.25) &&
                  labels.All(label=>!Shown(label)),"fast consecutive hovers settle without stray labels or extra space");
            var origin=Bounds(logo).Left;
            Hover(brand,true);Advance(24);
            check(Shown(prefix) && Bounds(prefix).Right<Bounds(logo).Left && Bounds(logo).Left>origin+40 &&
                  Bounds(logo).Right<Bounds(first).Left && Centered(tabs),"hover reveals PCL-JimmCL without moving the navigation");
            Hover(brand,false);Advance(24);
            check(!Shown(prefix) && Math.Abs(Bounds(logo).Left-origin)<.25,"wordmark returns to its original position");
            // Use the same margin/opacity animation primitives as page return.
            var aaX=animation.GetMethod("AaX",F);var aaOpacity=animation.GetMethod("AaOpacity",F);
            var start=animation.GetMethods(F).Single(m=>m.Name=="AniStart"&&m.GetParameters().Length==3&&m.GetParameters()[0].ParameterType==typeof(System.Collections.IList));
            main.Margin=new Thickness(12,0,0,0);main.Opacity=0;set("UiLogoType",1);
            var moveArgs=aaX.GetParameters().Select(p=>p.HasDefaultValue?p.DefaultValue:null).ToArray();moveArgs[0]=main;moveArgs[1]=-12d;moveArgs[2]=350;moveArgs[3]=0;
            var fadeArgs=aaOpacity.GetParameters().Select(p=>p.HasDefaultValue?p.DefaultValue:null).ToArray();fadeArgs[0]=main;fadeArgs[1]=1d;fadeArgs[2]=150;fadeArgs[3]=0;
            start.Invoke(null,new object[]{new System.Collections.ArrayList{aaX.Invoke(null,moveArgs),aaOpacity.Invoke(null,fadeArgs)},"Title layout validation",false});
            Advance(40);
            refresh.Invoke(window,null);Layout(810);
            check(Math.Abs(main.Margin.Left)<0.1&&Math.Abs(main.Opacity-1)<0.01&&Centered(tabs)&&
                  Bounds(last).Right<=Bounds(minimize).Left-4&&labels.All(label=>!Shown(label))&&!Shown(prefix),
                  "subpage return and subsequent refresh restore a centered, compact header");
            HideTabs(5,810);
            check(Centered(new[]{tabs[0],tabs[2],tabs[4]}),"subpage return leaves a centered group when nonadjacent pages are hidden");
            HideTabs(0,810);
            check(!window.IsVisible&&PresentationSource.FromVisual(window)==null,"compiled window validated without a visible or native desktop surface");
            if(preview){
                previewPanel.Measure(new Size(1000,140));previewPanel.Arrange(new Rect(0,0,1000,140));previewPanel.UpdateLayout();
                var bmp=new RenderTargetBitmap(1000,140,96,96,PixelFormats.Pbgra32);bmp.Render(previewPanel);
                var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));using(var file=File.Create("evidence/jimmcl-105-live-title-preview.png"))encoder.Save(file);
            }
        }finally{
            loaderField.SetValue(null,oldLoader);
            if(window!=null)window.Close();
            for(int i=0;i<fields.Length;i++)fields[i].SetValue(null,oldValues[i]);
        }
    }
}
