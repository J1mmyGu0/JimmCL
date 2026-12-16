using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MeloongCore;
using PCL;
using MyColor = PCL.ModBase.MyColor;

namespace ThemePort
{
    public static class Themes
    {
        private static readonly Type Secret = typeof(FormMain).Assembly.GetType("PCL.ModSecret", true);
        private const BindingFlags Flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static int[] deltas = {0,0,0};
        private static T Get<T>(string name) => (T)Secret.GetField(name, Flags).GetValue(null);
        private static void Set(string name, object value) => Secret.GetField(name, Flags).SetValue(null, value);
        public static bool IsValid(int id) => id == 0 || id == 42;

        public static void Refresh(int id)
        {
            if (!System.Windows.Application.Current.Dispatcher.CheckAccess())
            {
                System.Windows.Application.Current.Dispatcher.Invoke(new Action(() => Refresh(id)));
                return;
            }
            int now = Get<int>("ThemeNow");
            if (id >= 0 && !IsValid(id)) { Settings.Set("UiLauncherTheme",42); id=42; }
            if (!IsValid(now)) now=42;
            if (id >= 0) now=id;
            int h=210,s=85,l=0;
            deltas = new[] {0,0,0};
            if(now==42){h=225;s=60;l=-15;}
            Set("ThemeDontClick",0);
            Set("ThemeNow",now);Set("ColorHue",h);Set("ColorSat",s);Set("ColorLightAdjust",l);
            Set("ColorHueTopbarDelta", (OneOf<int,int[]>)0);
            var colors=new[] {Hsl(h,s*.2,25+l*.3),Hsl(h,s,45+l),Hsl(h,s,55+l),Hsl(h,s,65+l),Hsl(h,s,80+l*.4),Hsl(h,s,91+l*.1),Hsl(h,s,95),Hsl(h,s,97)};
            for(int i=0;i<colors.Length;i++) {Set("Color"+(i+1),colors[i]);Resource((i+1).ToString(),colors[i]);}
            var bg0=colors[3]*.4+colors[4]*.4+Get<MyColor>("ColorGray4")*.2;
            var bg1=new MyColor(190,colors[6]);
            Set("ColorBg0",bg0);Set("ColorBg1",bg1);Set("ColorSemiTransparent",new MyColor(1,colors[7]));
            Resource("Bg0",bg0);Resource("Bg1",bg1);
            RefreshMain();
        }
        private static int Clamp(int n,int min,int max)=>Math.Max(min,Math.Min(max,n));
        private static MyColor Hsl(double h,double s,double l)=>new MyColor().FromHSL2(h,s,l);
        private static void Resource(string suffix,MyColor value)
        {
            System.Windows.Application.Current.Resources["ColorBrush"+suffix]=new SolidColorBrush(value);
            System.Windows.Application.Current.Resources["ColorObject"+suffix]=(Color)value;
        }
        private static void Stop(LinearGradientBrush brush,double offset,MyColor color)=>brush.GradientStops.Add(new GradientStop(color,offset));
        public static void RefreshMain()
        {
            var main=ModMain.FrmMain;
            if(main==null || !main.IsLoaded)return;
            if(!main.Dispatcher.CheckAccess()){main.Dispatcher.Invoke(new Action(RefreshMain));return;}
            main.Title="Jimm Craft Launcher (JimmCL) 1.0.10 (PCL 2.99.1.1)";
            int now=Get<int>("ThemeNow"),h=Get<int>("ColorHue"),s=Get<int>("ColorSat"),l=Get<int>("ColorLightAdjust");
            var brush=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,0)};
            {Stop(brush,0,Hsl(h+deltas[0],s,48+l));Stop(brush,.5,Hsl(h+deltas[1],s,54+l));Stop(brush,1,Hsl(h+deltas[2],s,48+l));}
            brush.Freeze();((Panel)main.FindName("PanTitle")).Background=brush;
            var image=(MyImage)main.FindName("ImgTitle");
            image.Source=now==42?ModBase.PathImage+"Themes/"+now+".png":null;
            image.Opacity=.5;
            Brush background=new SolidColorBrush(Color.FromRgb(245,245,245));
            if(Settings.Get<bool>("UiBackgroundColorful")){
                var colored=new LinearGradientBrush{StartPoint=new Point(.9,0),EndPoint=new Point(.1,1)};
                Stop(colored,-.1,Hsl(h-15,s*.8,91));Stop(colored,.4,Hsl(h,s*.8,91));Stop(colored,1.1,Hsl(h+15,s*.8,91));background=colored;
            }
            background.Freeze();((Panel)main.FindName("PanForm")).Background=background;
        }
        public static void ApplyUi(FrameworkElement page)
        {
            if(page==null)return;
            var grid=page.FindName("PanLauncherTheme") as Grid;
            if(grid!=null && page.FindName("RadioLauncherTheme42")==null){
                var star=new MyRadioBox{Name="RadioLauncherTheme42",Text="星空蓝"};
                SettingService.SetKey(star,"UiLauncherTheme");
                SettingService.SetValue(star,"42");
                while(grid.RowDefinitions.Count<4)grid.RowDefinitions.Add(new RowDefinition());
                grid.Height=120;
                Grid.SetRow(star,3);Grid.SetColumn(star,1);
                page.RegisterName(star.Name,star);
                grid.Children.Add(star);
            }
            for(int i=0;i<=14;i++){
                var radio=page.FindName("RadioLauncherTheme"+i) as FrameworkElement;
                if(radio!=null){radio.IsEnabled=i==0;radio.Visibility=i==0?Visibility.Visible:Visibility.Collapsed;radio.Opacity=1;radio.ToolTip=null;}
            }
            if(grid!=null){
                grid.Height=34;grid.RowDefinitions.Clear();grid.RowDefinitions.Add(new RowDefinition());
                grid.ColumnDefinitions.Clear();grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition());
                foreach(var child in grid.Children){if(child is TextBlock label && Grid.GetRow(label)>0)label.Visibility=Visibility.Collapsed;}
                var original=(MyRadioBox)page.FindName("RadioLauncherTheme0");original.Text="原版蓝";Grid.SetColumn(original,1);Grid.SetRow(original,0);
                var star=(MyRadioBox)page.FindName("RadioLauncherTheme42");Grid.SetColumn(star,2);Grid.SetRow(star,0);star.Visibility=Visibility.Visible;star.IsEnabled=true;
            }
            foreach(string name in new[]{"RadioLauncherTheme5Gray","LabLauncherTheme5Unlock","LabLauncherTheme8Copy","LabLauncherTheme9Copy","LabLauncherTheme11Click","PanLauncherHide"}){
                var overlay=page.FindName(name) as UIElement;if(overlay!=null)overlay.Visibility=Visibility.Collapsed;
            }
        }
        public static void CheckAll(bool effect)
        {
            if(!IsValid(Settings.Get<int>("UiLauncherTheme")))Settings.Set("UiLauncherTheme",42);
            if(effect)ApplyUi(ModMain.FrmSetupUI);
        }
    }
}


