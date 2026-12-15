using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

static class TitleBarLayout
{
    public static void Run(Assembly asm,Action<string,object> set,Action<bool,string> check,bool preview)
    {
        XNamespace ui="http://schemas.microsoft.com/winfx/2006/xaml/presentation",x="http://schemas.microsoft.com/winfx/2006/xaml";
        var source=XDocument.Load("upstream/Plain Craft Launcher 2/FormMain.xaml");
        var title=new XElement(source.Descendants(ui+"Grid").Single(e=>(string)e.Attribute(x+"Name")=="PanTitle"));
        foreach(var element in title.DescendantsAndSelf().Where(e=>e.Name.NamespaceName=="clr-namespace:PCL"))element.Name=XName.Get(element.Name.LocalName,"clr-namespace:PCL;assembly=Plain Craft Launcher 2");
        title.SetAttributeValue(XNamespace.Xmlns+"local","clr-namespace:PCL;assembly=Plain Craft Launcher 2");
        title.SetAttributeValue(XNamespace.Xmlns+"x",x.NamespaceName);
        var presentation=asm.GetType("PCL.LauncherPresentation");
        var previewPanel=new StackPanel{Width=900,Background=Brushes.White};
        foreach(var language in new[]{"en-US","zh-CN"})foreach(var width in new[]{790d,830d,980d}){
            set("UiPresentationLanguage",language);set("UiGlobalFont","");
            var bar=(Grid)XamlReader.Parse(title.ToString());bar.Width=width;
            presentation.GetMethod("ApplyTree").Invoke(null,new object[]{bar});
            bar.Measure(new Size(width,48));bar.Arrange(new Rect(0,0,width,48));bar.UpdateLayout();
            // Use the actual native header markup and controls, without creating
            // FormMain, opening a window or loading the user's game folders.
            var logo=(FrameworkElement)bar.FindName("ShapeTitleLogo");
            var first=(FrameworkElement)bar.FindName("BtnTitleSelect0");
            var last=(FrameworkElement)bar.FindName("BtnTitleSelect3");
            var minimize=(FrameworkElement)bar.FindName("BtnTitleMin");
            Rect Bounds(FrameworkElement element)=>element.TransformToAncestor(bar).TransformBounds(new Rect(element.RenderSize));
            check(Bounds(first).Left-Bounds(logo).Right>=6,"wordmark clears first tab: "+language+" at "+width);
            check(Bounds(last).Right<=Bounds(minimize).Left-4,"navigation clears window controls: "+language+" at "+width);
            if(preview&&width==790){bar.Width=790;bar.HorizontalAlignment=HorizontalAlignment.Left;bar.Margin=new Thickness(0,8,0,8);previewPanel.Children.Add(bar);}
        }
        if(preview){
            previewPanel.Measure(new Size(900,140));previewPanel.Arrange(new Rect(0,0,900,140));previewPanel.UpdateLayout();
            var bitmap=new RenderTargetBitmap(900,140,96,96,PixelFormats.Pbgra32);bitmap.Render(previewPanel);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var file=File.Create("evidence/jimmcl-104-title-preview.png"))encoder.Save(file);
        }
    }
}
