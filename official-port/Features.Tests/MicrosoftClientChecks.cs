using System;
using System.Reflection;
static class MicrosoftClientChecks
{
 public static void Run(Assembly asm,Action<bool,string> check){
  const BindingFlags f=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static;
  var secret=asm.GetType("PCL.ModSecret");string id=(string)secret.GetField("OAuthClientId",f).GetValue(null);
  check(id=="6c7a72a2-eb07-4179-b567-bff878c9a4cb","final standalone EXE uses owned JimmCL Client ID after service composition");
  var launch=asm.GetType("PCL.ModLaunch");var match=launch.GetMethod("IsMicrosoftClientMatch",f);
  check(!(bool)match.Invoke(null,new object[]{null,id}),"unbound legacy credentials require owned-app authorization");
  check(!(bool)match.Invoke(null,new object[]{"another-app",id}),"foreign-app credentials cannot satisfy owned-app cache check");
  check((bool)match.Invoke(null,new object[]{id,id}),"same-client account binding permits cached login");
  var error=launch.GetMethod("MicrosoftRegistrationError",f);string message=(string)error.Invoke(null,new object[]{403,"{\"errorMessage\":\"Invalid app registration\"}"});
  check(message!=null&&message.Contains("Minecraft"),"Minecraft application denial is identified separately from IP errors");
  check(error.Invoke(null,new object[]{403,"network denied"})==null&&error.Invoke(null,new object[]{429,"Invalid app registration"})==null,"unrelated HTTP errors keep their existing handling");
  string english=(string)asm.GetType("PCL.LauncherPresentation").GetMethod("Translate").Invoke(null,new object[]{message,"en-US"});
  check(english.StartsWith("JimmCL's own Microsoft application"),"owned-app approval failure has a clear English explanation");
 }
}
