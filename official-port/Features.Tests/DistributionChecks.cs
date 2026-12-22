using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Expression=System.Linq.Expressions.Expression;

static class DistributionChecks
{
    const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    static string Hash(string file){using(var algorithm=SHA256.Create())return BitConverter.ToString(algorithm.ComputeHash(File.ReadAllBytes(file)));}
    public static void Run(Assembly asm,string exe,Action<string,object> set,Action<bool,string> check,bool preview)
    {
        var settings=asm.GetType("PCL.Settings");var get=settings.GetMethods(F).Single(m=>m.Name=="Get"&&m.IsGenericMethodDefinition&&m.GetParameters().Length==2).MakeGenericMethod(typeof(int));
        int Get(string key)=>(int)get.Invoke(null,new object[]{key,null});
        var distribution=asm.GetType("PCL.JimmDistribution");var terms=asm.GetType("PCL.JimmTerms");
        var presentation=asm.GetType("PCL.LauncherPresentation");var resolve=presentation.GetMethod("ResolveLanguage");
        foreach(var pair in new[]{Tuple.Create("zh-CN","zh-CN"),Tuple.Create("zh-SG","zh-CN"),Tuple.Create("zh-TW","zh-TW"),Tuple.Create("zh-HK","zh-TW"),Tuple.Create("zh-Hant","zh-TW"),Tuple.Create("en-GB","en-US"),Tuple.Create("ja-JP","en-US")})
            check((string)resolve.Invoke(null,new object[]{"system",System.Globalization.CultureInfo.GetCultureInfo(pair.Item1)})==pair.Item2,"system display language resolves safely: "+pair.Item1);
        check((string)resolve.Invoke(null,new object[]{"en-US",System.Globalization.CultureInfo.GetCultureInfo("zh-CN")})=="en-US","manual language overrides the system display language");
        check((string)settings.GetMethod("GetDefault").Invoke(null,new object[]{"UiPresentationLanguage"})=="system","new configurations default to following system display language");
        set("UiPresentationLanguage","system");presentation.GetMethod("ApplyAll").Invoke(null,null);var systemLanguage=(string)presentation.GetMethod("CurrentLanguage").Invoke(null,null);
        set("UiPresentationLanguage","en-US");presentation.GetMethod("ApplyAll").Invoke(null,null);set("UiPresentationLanguage","system");presentation.GetMethod("ApplyAll").Invoke(null,null);
        check((string)presentation.GetMethod("CurrentLanguage").Invoke(null,null)==systemLanguage,"switching back to system uses original OS language instead of last manual choice");set("UiPresentationLanguage","en-US");
        var fixture=Path.GetFullPath("evidence/distribution-106/"+Guid.NewGuid().ToString("N"));var package=Path.Combine(fixture,"package");Directory.CreateDirectory(package);
        distribution.GetMethod("CopyLauncherForExport").Invoke(null,new object[]{Path.GetFullPath(exe),package});
        check(File.Exists(Path.Combine(package,"JimmCL.exe"))&&!Directory.GetFiles(package,"*.exe").Any(p=>Path.GetFileName(p)!="JimmCL.exe"),"export bundle contains JimmCL.exe with no original launcher filename");
        check(Hash(exe)==Hash(Path.Combine(package,"JimmCL.exe")),"exported launcher is byte-for-byte the current standalone JimmCL");
        check(File.ReadAllText(Path.Combine(package,"JimmCL-TERMS.txt")).Contains("not an official PCL release")&&File.ReadAllText(Path.Combine(package,"THIRD-PARTY-NOTICES.txt")).Contains("PCL 分发有限许可"),"export includes JimmCL terms and preserves original license");
        check(!Directory.GetFiles(package,"*",SearchOption.AllDirectories).Any(p=>Path.GetFileName(p)=="Setup.ini"),"bundle helper does not copy local acceptance or account settings");
        var core=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="MeloongCore");
        var zip=Path.Combine(fixture,"export.zip");core.GetType("MeloongCore.FileUtils").GetMethod("CreateZipFromDirectory").Invoke(null,new object[]{zip,package});
        using(var archive=ZipFile.OpenRead(zip)){
            var entry=archive.GetEntry("JimmCL.exe");check(entry!=null&&archive.Entries.All(e=>!e.FullName.Contains("Plain Craft Launcher.exe")),"production ZIP writer preserves the JimmCL executable name");
            entry.ExtractToFile(Path.Combine(fixture,"unpacked.exe"));check(Hash(exe)==Hash(Path.Combine(fixture,"unpacked.exe")),"executable extracted from produced ZIP matches the tested build");
        }
        var page=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.PageInstanceExport"));
        foreach(var name in new[]{"CheckOptionsPcl","CheckOptionsPclCustom"}){
            var option=((FrameworkElement)page.FindName(name)).Tag;
            check(((string)option.GetType().GetProperty("Title").GetValue(option)).StartsWith("JimmCL"),"export option is branded JimmCL: "+name);
        }
        var exportMethods=asm.GetTypes().Where(t=>t.FullName.StartsWith("PCL.PageInstanceExport")).SelectMany(t=>t.GetMethods(F)).ToArray();
        check(exportMethods.Any(m=>Calls(m,"PCL.JimmDistribution","CopyLauncherForExport")),"actual export pipeline calls the branded bundle helper");
        check(!exportMethods.Any(m=>Calls(m,"PCL.ModSecret","DownloadLatestPCL")),"export pipeline has no fallback that downloads original PCL");
        var guard=distribution.GetMethod("RedirectFeedbackUrl");var own="https://github.com/J1mmyGu0/JimmCL/issues";
        foreach(var old in new[]{"https://github.com/Meloong-Git/PCL/issues/","https://github.com/Meloong-Git/PCL/issues/new?body=private","https://github.com/meloong-git/pcl/pulls","https://github.com/Meloong-Git/PCL/compare/main...fork","https://github.com/%4Deloong-Git/PCL/issues/new"})
            check((string)guard.Invoke(null,new object[]{old})==own,"legacy upstream report URL redirects only to JimmCL");
        foreach(var allowed in new[]{"https://github.com/Meloong-Git/PCL","https://shimo.im/docs/rGrd8pY8xWkt6ryW","https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode"})
            check((string)guard.Invoke(null,new object[]{allowed})==allowed,"source, license and authentication links remain available");
        check(Calls(asm.GetType("PCL.ModBase").GetMethod("OpenWebsite",F),"PCL.JimmDistribution","RedirectFeedbackUrl"),"real browser-opening path applies feedback redirection");
        var promptMethod=terms.GetMethod("EnsureAccepted");var delegateType=promptMethod.GetParameters()[0].ParameterType;
        Delegate Decide(int result)=>Expression.Lambda(delegateType,Expression.Constant(result),Expression.Parameter(delegateType.GenericTypeArguments[0],"request")).Compile();
        set("SystemEulaVersion",2);set("SystemJimmTermsVersion",0);
        check(!(bool)promptMethod.Invoke(null,new object[]{Decide(2)})&&Get("SystemJimmTermsVersion")==0,"rejecting JimmCL terms blocks startup despite old PCL acceptance");
        check(!(bool)promptMethod.Invoke(null,new object[]{Decide(0)})&&Get("SystemJimmTermsVersion")==0,"closing consent does not accept or continue startup");
        check((bool)promptMethod.Invoke(null,new object[]{Decide(1)})&&Get("SystemJimmTermsVersion")==1,"explicit acceptance is saved in the independent JimmCL setting");
        check((bool)promptMethod.Invoke(null,new object[]{Decide(2)}),"accepted terms do not prompt again on the next run");
        check((bool)terms.GetMethod("NeedsAcceptance").Invoke(null,new object[]{0})&&!(bool)terms.GetMethod("NeedsAcceptance").Invoke(null,new object[]{1}),"terms revision controls renewed confirmation");
        var startupMethods=asm.GetTypes().Where(t=>t.FullName.StartsWith("PCL.FormMain")).SelectMany(t=>t.GetMethods(F));
        check(startupMethods.Any(m=>Calls(m,"PCL.JimmTerms","EnsureAccepted")),"compiled startup calls JimmCL consent gate");
        foreach(var language in new[]{"zh-CN","en-US"}){
            var request=terms.GetMethod("CreatePrompt").Invoke(null,new object[]{language});var type=request.GetType();
            var text=(string)type.GetField("Text").GetValue(request);
            check(text.Contains(own)&&text.Contains("https://shimo.im/")&&text.Contains("叶满径")&&text.Contains("龙腾猫跃"),"consent includes own support, upstream terms and independent attribution: "+language);
            if(preview){
                var converter=Activator.CreateInstance(asm.GetType("PCL.ModMain+MyMsgBoxConverter"));
                foreach(var pair in new[]{Tuple.Create("Title","Title"),Tuple.Create("Text","Text"),Tuple.Create("AcceptLabel","Button1"),Tuple.Create("RejectLabel","Button2"),Tuple.Create("OriginalTermsLabel","Button3")})converter.GetType().GetField(pair.Item2).SetValue(converter,type.GetField(pair.Item1).GetValue(request));
                var dialog=(FrameworkElement)Activator.CreateInstance(asm.GetType("PCL.MyMsgText"),converter);dialog.RenderTransform=Transform.Identity;
                ((ScrollViewer)dialog.FindName("PanCaption")).MaxHeight=230;
                var surface=new Border{Background=Brushes.White,Child=dialog};surface.Measure(new Size(800,430));surface.Arrange(new Rect(0,0,800,430));surface.UpdateLayout();
                var scrolling=(ScrollViewer)dialog.FindName("PanCaption");check(scrolling.ScrollableHeight>0,"long terms remain readable in the native scrollable dialog: "+language);
                scrolling.ScrollToEnd();surface.UpdateLayout();check(scrolling.VerticalOffset>0,"terms can scroll to the remaining sections: "+language);scrolling.ScrollToHome();surface.UpdateLayout();
                var bmp=new RenderTargetBitmap(800,430,96,96,PixelFormats.Pbgra32);bmp.Render(surface);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));using(var file=File.Create("evidence/jimmcl-106-terms-"+language+".png"))encoder.Save(file);
            }
        }
        check((string)settings.GetMethod("GetDefault").Invoke(null,new object[]{"UiLauncherTheme"})=="42","new configurations default to Christmas Eve theme 42");
        var oldTheme=Get("UiLauncherTheme");try{
            set("UiLauncherTheme",0);promptMethod.Invoke(null,new object[]{Decide(2)});check(Get("UiLauncherTheme")==0,"consent does not overwrite an existing allowed theme");
        }finally{set("UiLauncherTheme",oldTheme);}
    }
    static readonly Dictionary<short,OpCode> Codes=typeof(OpCodes).GetFields(BindingFlags.Public|BindingFlags.Static).Where(f=>f.FieldType==typeof(OpCode)).Select(f=>(OpCode)f.GetValue(null)).ToDictionary(c=>c.Value);
    static bool Calls(MethodBase method,string owner,string name){
        var body=method.GetMethodBody();if(body==null)return false;var bytes=body.GetILAsByteArray();int at=0;
        while(at<bytes.Length){short value=bytes[at++];if(value==0xfe)value=unchecked((short)(0xfe00|bytes[at++]));var code=Codes[value];
            if(code.OperandType==OperandType.InlineMethod){try{var target=method.Module.ResolveMethod(BitConverter.ToInt32(bytes,at));if(target.DeclaringType?.FullName==owner&&target.Name==name)return true;}catch(ArgumentException){}}
            int size;switch(code.OperandType){case OperandType.InlineNone:size=0;break;case OperandType.ShortInlineBrTarget:case OperandType.ShortInlineI:case OperandType.ShortInlineVar:size=1;break;case OperandType.InlineVar:size=2;break;case OperandType.InlineI8:case OperandType.InlineR:size=8;break;case OperandType.InlineSwitch:size=4+4*BitConverter.ToInt32(bytes,at);break;default:size=4;break;}at+=size;
        }return false;
    }
}
