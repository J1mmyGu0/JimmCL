using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

static class Transport
{
    static int FreePort(){var l=new TcpListener(IPAddress.Loopback,0);l.Start();int p=((IPEndPoint)l.LocalEndpoint).Port;l.Stop();return p;}
    static Task Invoke(object target,string name,params object[] args){return (Task)target.GetType().GetMethod(name).Invoke(target,args);}
    public static void Run(Assembly asm,string directory,Action<bool,string> check)
    {
        var adapter=asm.GetType("PCL.IndependentLink");var type=asm.GetType("PCL.IndependentLinkSession");
        var room=adapter.GetMethod("CreateRoom").Invoke(null,null);
        string code=(string)room.GetType().GetField("Code").GetValue(room);
        var parsed=adapter.GetMethod("ParseRoom").Invoke(null,new object[]{code});
        object host=Activator.CreateInstance(type,Path.GetFullPath(directory)),guest=Activator.CreateInstance(type,Path.GetFullPath(directory));
        var echo=new TcpListener(IPAddress.Loopback,0);echo.Start();int game=((IPEndPoint)echo.LocalEndpoint).Port;
        var cts=new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try{
            type.GetProperty("ListenerPort").SetValue(host,FreePort());
            var start=Invoke(host,"StartHostAsync",room,game,new string[0],cts.Token,false);
            start.GetAwaiter().GetResult();
            var port=(int)type.GetProperty("ListenerPort").GetValue(host);
            Invoke(guest,"StartGuestAsync",parsed,new[]{"tcp://127.0.0.1:"+port},cts.Token).GetAwaiter().GetResult();
            int forwarded=(int)type.GetProperty("LocalPort").GetValue(guest);
            check(forwarded>0,"production U/ guest discovers game port through Scaffolding over two EasyTier processes");
            var answer=Task.Run(()=>{using(var remote=echo.AcceptTcpClient()){remote.ReceiveTimeout=5000;var s=remote.GetStream();var data=new byte[64];int read=s.Read(data,0,data.Length);s.Write(data,0,read);}});
            using(var client=new TcpClient()){client.ReceiveTimeout=8000;client.Connect(IPAddress.Loopback,forwarded);var bytes=Encoding.ASCII.GetBytes("PCL-source-modern-transport-test");var stream=client.GetStream();stream.Write(bytes,0,bytes.Length);var output=new byte[bytes.Length];int at=0;while(at<output.Length){int n=stream.Read(output,at,output.Length-at);if(n==0)break;at+=n;}check(at==bytes.Length&&output.SequenceEqual(bytes),"production game forwarding transfers real TCP payload");}
            answer.GetAwaiter().GetResult();
        }catch{foreach(var owner in new[]{host,guest}){var q=(System.Collections.IEnumerable)type.GetField("Diagnostic",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(owner);foreach(var line in q)Console.WriteLine("Engine diagnostic: "+line);}throw;}finally{cts.Cancel();((IDisposable)guest).Dispose();((IDisposable)host).Dispose();echo.Stop();cts.Dispose();}
        // A cancelled join must unwind promptly and permit a fresh session.
        var cancelled=Activator.CreateInstance(type,Path.GetFullPath(directory));var cancel=new CancellationTokenSource(1200);
        try{
            bool caught=false;try{Invoke(cancelled,"StartGuestAsync",room,new[]{"tcp://127.0.0.1:"+FreePort()},cancel.Token).GetAwaiter().GetResult();}catch(OperationCanceledException){caught=true;}
            check(caught,"production join cancels without freezing the UI thread");
        }finally{((IDisposable)cancelled).Dispose();cancel.Dispose();}
        var process=(System.Diagnostics.Process)type.GetField("Core",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(cancelled);
        check(process==null||process.WaitForExit(5000),"cancel cleans up only its owned engine");
    }
    public static void RunPublic(Assembly asm,string directory,Action<bool,string> check)
    {
        var adapter=asm.GetType("PCL.IndependentLink");var type=asm.GetType("PCL.IndependentLinkSession");
        var room=adapter.GetMethod("CreateRoom").Invoke(null,null);
        var nodes=(string[])adapter.GetMethod("ParseNodes").Invoke(null,new object[]{""});
        object host=Activator.CreateInstance(type,Path.GetFullPath(directory)),guest=Activator.CreateInstance(type,Path.GetFullPath(directory));
        var echo=new TcpListener(IPAddress.Loopback,0);echo.Start();int game=((IPEndPoint)echo.LocalEndpoint).Port;
        using(var cts=new CancellationTokenSource(TimeSpan.FromSeconds(65))){try{
            Invoke(host,"StartHostAsync",room,game,nodes,cts.Token,true).GetAwaiter().GetResult();
            Invoke(guest,"StartGuestAsync",room,nodes,cts.Token).GetAwaiter().GetResult();
            int forwarded=(int)type.GetProperty("LocalPort").GetValue(guest);
            var response=Task.Run(()=>{using(var remote=echo.AcceptTcpClient()){remote.ReceiveTimeout=8000;var s=remote.GetStream();int b=s.ReadByte();s.WriteByte((byte)(b+1));}});
            using(var client=new TcpClient()){client.ReceiveTimeout=10000;client.Connect(IPAddress.Loopback,forwarded);var s=client.GetStream();s.WriteByte(41);check(s.ReadByte()==42,"two production sessions discover each other via live public EasyTier nodes and forward game traffic");}
            response.GetAwaiter().GetResult();
        }catch{foreach(var owner in new[]{host,guest}){var q=(System.Collections.IEnumerable)type.GetField("Diagnostic",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(owner);foreach(var line in q)Console.WriteLine("Engine diagnostic: "+line);}throw;}finally{cts.Cancel();((IDisposable)guest).Dispose();((IDisposable)host).Dispose();echo.Stop();}}
    }
}

