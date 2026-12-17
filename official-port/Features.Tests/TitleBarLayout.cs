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
            var logo=(FrameworkElement)window.FindName("ShapeTitleLogo");
            var first=(FrameworkElement)window.FindName("BtnTitleSelect0");var last=(FrameworkElement)window.FindName("BtnTitleSelect3");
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
            var previewPanel=new StackPanel{Width=1000,Background=Brushes.White};
            foreach(var language in new[]{"en-US","zh-CN"})foreach(var width in new[]{810d,850d,1000d}){
                set("UiPresentationLanguage",language);set("UiGlobalFont","");set("UiLogoType",1);set("UiLogoLeft",false);
                // The real settings refresh overwrote the v1.0.4 markup columns.
                for(int cycle=0;cycle<3;cycle++)refresh.Invoke(window,null);
                presentation.GetMethod("ApplyTree").Invoke(null,new object[]{root});Layout(width);
                check(Math.Abs(bar.ActualWidth-(width-36))<1,"live header matches the real window content width: "+width);
                check(Bounds(first).Left-Bounds(logo).Right>=6,"live refreshed wordmark clears first tab: "+language+" at "+width);
                check(Bounds(last).Right<=Bounds(minimize).Left-4,"live refreshed navigation clears window controls: "+language+" at "+width);
                double navStart=Bounds(main).Left+main.ColumnDefinitions[0].ActualWidth;
                double navEnd=navStart+main.ColumnDefinitions[1].ActualWidth;
                check(Bounds(first).Left>=navStart-0.1&&Bounds(last).Right<=navEnd+0.1,"all navigation buttons fit actual center column: "+language+" at "+width);
                if(preview&&width==810){
                    var bitmap=new RenderTargetBitmap((int)Math.Ceiling(bar.ActualWidth),48,96,96,PixelFormats.Pbgra32);bitmap.Render(bar);
                    previewPanel.Children.Add(new Image{Source=bitmap,Width=bitmap.PixelWidth,Height=48,Stretch=Stretch.None,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,8,0,8)});
                }
            }
            foreach(var mode in new[]{0,1,2})foreach(var alignLeft in new[]{false,true}){
                set("UiLogoType",mode);set("UiLogoLeft",alignLeft);set("UiLogoText","Custom JimmCL");set("UiPresentationLanguage","en-US");
                refresh.Invoke(window,null);presentation.GetMethod("ApplyTree").Invoke(null,new object[]{root});Layout(810);
                check(Bounds(last).Right<=Bounds(minimize).Left-4,"live logo mode preserves navigation space: "+mode+" / "+alignLeft);
            }
            foreach(var font in new[]{"Arial","Consolas"}){
                set("UiLogoType",1);set("UiGlobalFont",font);refresh.Invoke(window,null);
                presentation.GetMethod("ApplyTree").Invoke(null,new object[]{root});Layout(810);
                check(Bounds(first).Left-Bounds(logo).Right>=6&&Bounds(last).Right<=Bounds(minimize).Left-4,"custom font stays inside reserved navigation area: "+font);
            }
            set("UiGlobalFont","");
            // Use the same margin/opacity animation primitives as page return.
            var animation=asm.GetType("PCL.ModAnimation");
            var aaX=animation.GetMethod("AaX",F);var aaOpacity=animation.GetMethod("AaOpacity",F);
            var start=animation.GetMethods(F).Single(m=>m.Name=="AniStart"&&m.GetParameters().Length==3&&m.GetParameters()[0].ParameterType==typeof(System.Collections.IList));
            main.Margin=new Thickness(12,0,0,0);main.Opacity=0;set("UiLogoType",1);
            var moveArgs=aaX.GetParameters().Select(p=>p.HasDefaultValue?p.DefaultValue:null).ToArray();moveArgs[0]=main;moveArgs[1]=-12d;moveArgs[2]=350;moveArgs[3]=0;
            var fadeArgs=aaOpacity.GetParameters().Select(p=>p.HasDefaultValue?p.DefaultValue:null).ToArray();fadeArgs[0]=main;fadeArgs[1]=1d;fadeArgs[2]=150;fadeArgs[3]=0;
            start.Invoke(null,new object[]{new System.Collections.ArrayList{aaX.Invoke(null,moveArgs),aaOpacity.Invoke(null,fadeArgs)},"Title layout validation",false});
            animation.GetField("AniLastTick",F).SetValue(null,long.MaxValue);
            for(int frame=0;frame<40;frame++)animation.GetMethod("AniTimer",F).Invoke(null,new object[]{16d});
            refresh.Invoke(window,null);Layout(810);
            check(Math.Abs(main.Margin.Left)<0.1&&Math.Abs(main.Opacity-1)<0.01&&Bounds(last).Right<=Bounds(minimize).Left-4,"return animation and subsequent refresh retain complete header");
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
