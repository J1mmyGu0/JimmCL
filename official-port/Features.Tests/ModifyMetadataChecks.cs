using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using Expression=System.Linq.Expressions.Expression;

static class ModifyMetadataChecks
{
    const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    public static void Run(Assembly asm,Action<bool,string> check){
        var page=asm.GetType("PCL.PageDownloadModify");var requiredMethod=page.GetMethod("RequiredMetadata",F);var wait=page.GetMethod("WaitForMetadata",F);
        var componentsType=requiredMethod.GetParameters()[0].ParameterType;var ctor=componentsType.GetConstructors().Single(c=>c.GetParameters().Length==8);
        object Components(string fabric,string api=null,string lite=null)=>ctor.Invoke(new object[]{"26.3",null,null,null,fabric,api,null,lite});
        var required=(HashSet<string>)requiredMethod.Invoke(null,new[]{Components("0.20.1")});
        check(required.SetEquals(new[]{"Minecraft","Fabric"}),"Fabric modify does not require unrelated LiteLoader, Forge or OptiFine services");
        check(((HashSet<string>)requiredMethod.Invoke(null,new[]{Components("0.20.1","0.166.2")})).Contains("Fabric API"),"explicitly installed Fabric API remains required");
        check(((HashSet<string>)requiredMethod.Invoke(null,new[]{Components(null,null,"1.12.2")})).Contains("LiteLoader"),"installed LiteLoader remains required for legacy instances");
        var taskType=page.GetField("InitLoader",F).FieldType;var taskCtor=taskType.GetConstructors().Single(c=>c.GetParameters().Length==4);var actionType=taskCtor.GetParameters()[1].ParameterType;
        var state=taskType.GetProperty("State");var error=taskType.GetProperty("Error");
        object Make(string name,Action<object> action=null){
            var parameter=Expression.Parameter(taskType,"task");
            var body=action==null?(Expression)Expression.Empty():Expression.Invoke(Expression.Constant(action),Expression.Convert(parameter,typeof(object)));
            return taskCtor.Invoke(new object[]{name,Expression.Lambda(actionType,body,parameter).Compile(),null,ThreadPriority.Normal});
        }
        void State(object task,string value)=>state.SetValue(task,Enum.Parse(state.PropertyType,value));
        var dictionary=(IDictionary)Activator.CreateInstance(wait.GetParameters()[1].ParameterType);
        var minecraft=Make("Minecraft fixture");State(minecraft,"Finished");dictionary.Add("Minecraft",minecraft);
        var fabric=Make("Fabric fixture");State(fabric,"Finished");dictionary.Add("Fabric",fabric);
        var lite=Make("LiteLoader fixture");error.SetValue(lite,new Exception("Simulated HTTP 500"));State(lite,"Failed");dictionary.Add("LiteLoader",lite);
        var slow=Make("Slow optional fixture");State(slow,"Loading");dictionary.Add("OptiFine",slow);
        object Driver()=>Make("Modify metadata fixture",task=>{try{wait.Invoke(null,new object[]{task,dictionary,required,40});}catch(TargetInvocationException ex){throw ex.InnerException;}});
        void Start(object task)=>taskType.GetMethod("Start").Invoke(task,new object[]{null,false});
        void Finish(object task){var timer=Stopwatch.StartNew();while((string)state.GetValue(task).ToString()=="Loading"&&timer.ElapsedMilliseconds<2500)Thread.Sleep(10);}
        var driver=Driver();var elapsed=Stopwatch.StartNew();Start(driver);Finish(driver);
        check(state.GetValue(driver).ToString()=="Finished"&&elapsed.ElapsedMilliseconds<1500,"optional failure and slow optional list do not block usable Modify page");
        check(state.GetValue(slow).ToString()=="Loading","Modify wait does not cancel shared optional loaders");
        error.SetValue(fabric,new Exception("Required Fabric service failed"));State(fabric,"Failed");driver=Driver();Start(driver);Finish(driver);
        check(state.GetValue(driver).ToString()=="Failed"&&((Exception)error.GetValue(driver)).ToString().Contains("Fabric"),"required installed-loader failure remains actionable instead of silently discarding it");
        State(fabric,"Canceled");driver=Driver();Start(driver);Finish(driver);check(state.GetValue(driver).ToString()=="Failed","required canceled metadata reports a retryable failure");
        State(fabric,"Loading");driver=Driver();Start(driver);Thread.Sleep(25);taskType.GetMethod("Cancel").Invoke(driver,null);Thread.Sleep(30);
        check(state.GetValue(driver).ToString()=="Canceled"&&state.GetValue(fabric).ToString()=="Loading","canceling page initialization leaves shared service requests intact");
    }
}
