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
        private static readonly Random Random = new Random();
        private static bool colorful;
        private static int hueDelta;
        private static int[] deltas = {0,0,0};
        private static T Get<T>(string name) => (T)Secret.GetField(name, Flags).GetValue(null);
        private static void Set(string name, object value) => Secret.GetField(name, Flags).SetValue(null, value);
        public static bool IsValid(int id) => (id >= 0 && id <= 14) || id == 42;

        public static void Refresh(int id)
        {
            if (!System.Windows.Application.Current.Dispatcher.CheckAccess())
            {
                System.Windows.Application.Current.Dispatcher.Invoke(new Action(() => Refresh(id)));
                return;
            }
            int now = Get<int>("ThemeNow");
            if (id >= 0 && id == now) return;
            if (id >= 0) now = IsValid(id) ? id : 0;
            int h=210,s=85,l=0;
            deltas = new[] {0,0,0};
            switch(now)
            {
                case 1: h=180;s=50;break;
                case 2: h=130;s=40;deltas=new[]{5,-5,5};break;
                case 3: h=75;s=50;break;
                case 4: h=35;s=30;break;
                case 5: h=225;s=10;l=-20;break;
                case 6: h=345;s=70;l=15;break;
                case 7: h=285;s=50;break;
                case 8: h=50;s=65;l=10;break;
                case 9: h=25;s=75;l=5;break;
                case 10: h=5;s=70;l=-5;break;
                case 11: h=230;s=60;l=-5;break;
                case 12:
                    if(!colorful) {colorful=true; Set("ColorHue",Random.Next(360));hueDelta=Random.Next(2)==0?-4:4;}
                    h=((Get<int>("ColorHue")+hueDelta)%360+360)%360;s=45;break;
                case 13: h=290;s=50;deltas=new[]{-30,10,50};break;
                case 14:
                    h=Clamp(Settings.Get<int>("UiLauncherHue"),0,360);
                    s=Clamp(Settings.Get<int>("UiLauncherSat"),0,100);
                    l=Clamp(Settings.Get<int>("UiLauncherLight"),0,40)-20;
                    int d=Clamp(Settings.Get<int>("UiLauncherDelta"),0,180)-90;deltas=new[]{-d,0,d};break;
                case 42: h=225;s=60;l=-15;break;
                default: now=0;break;
            }
            int special=Get<int>("ThemeDontClick");
            if(special==1)l=999;
            if(special==2){h=Random.Next(360);s=Random.Next(40,71);l=Random.Next(-20,21);}
            Set("ThemeNow",now);Set("ColorHue",h);Set("ColorSat",s);Set("ColorLightAdjust",l);
            Set("ColorHueTopbarDelta", now==2||now==13 ? (OneOf<int,int[]>)deltas : (OneOf<int,int[]>)deltas[2]);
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
            main.Title="Jimm Craft Launcher (JimmCL) 1.0.8 (PCL 2.99.1.1)";
            int now=Get<int>("ThemeNow"),h=Get<int>("ColorHue"),s=Get<int>("ColorSat"),l=Get<int>("ColorLightAdjust");
            var brush=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,0)};
            if(now==5){Stop(brush,0,Hsl(h,s,25));Stop(brush,.5,Hsl(h,s,15));Stop(brush,1,Hsl(h,s,25));}
            else if(now==12||Get<int>("ThemeDontClick")==2){Stop(brush,0,Hsl(h-21,s,53+l));Stop(brush,.33,Hsl(h-7,s,47+l));Stop(brush,.67,Hsl(h+7,s,47+l));Stop(brush,1,Hsl(h+21,s,53+l));}
            else {Stop(brush,0,Hsl(h+deltas[0],s,48+l));Stop(brush,.5,Hsl(h+deltas[1],s,54+l));Stop(brush,1,Hsl(h+deltas[2],s,48+l));}
            brush.Freeze();((Panel)main.FindName("PanTitle")).Background=brush;
            var image=(MyImage)main.FindName("ImgTitle");
            image.Source=now>=5&&now!=14?ModBase.PathImage+"Themes/"+now+".png":null;
            image.Opacity=now==13?.25:.5;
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
                if(radio!=null){radio.IsEnabled=true;radio.Opacity=1;radio.ToolTip=null;}
            }
            foreach(string name in new[]{"RadioLauncherTheme5Gray","LabLauncherTheme5Unlock","LabLauncherTheme8Copy","LabLauncherTheme9Copy","LabLauncherTheme11Click","PanLauncherHide"}){
                var overlay=page.FindName(name) as UIElement;if(overlay!=null)overlay.Visibility=Visibility.Collapsed;
            }
        }
        public static void CheckAll(bool effect)
        {
            if(!IsValid(Settings.Get<int>("UiLauncherTheme")))Settings.Set("UiLauncherTheme",0);
            if(effect)ApplyUi(ModMain.FrmSetupUI);
        }
    }
}


