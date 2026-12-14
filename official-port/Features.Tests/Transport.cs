using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

static class Transport
{
    static readonly System.Collections.Concurrent.ConcurrentDictionary<int,StringBuilder> Logs=new System.Collections.Concurrent.ConcurrentDictionary<int,StringBuilder>();
    static int FreePort(){var l=new TcpListener(IPAddress.Loopback,0);l.Start();int p=((IPEndPoint)l.LocalEndpoint).Port;l.Stop();return p;}
    static Process Start(string file,string args,string directory){var info=new ProcessStartInfo(file,args){WorkingDirectory=directory,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};var p=Process.Start(info);var buffer=new StringBuilder();Logs[p.Id]=buffer;p.OutputDataReceived+=(_,e)=>{lock(buffer)buffer.AppendLine(e.Data);};p.ErrorDataReceived+=(_,e)=>{lock(buffer)buffer.AppendLine(e.Data);};p.BeginOutputReadLine();p.BeginErrorReadLine();return p;}
    static string Cli(string file,int port,string directory){var info=new ProcessStartInfo(file,"-o json -p 127.0.0.1:"+port+" peer"){WorkingDirectory=directory,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};using(var p=Process.Start(info)){var output=p.StandardOutput.ReadToEndAsync();var error=p.StandardError.ReadToEndAsync();if(!p.WaitForExit(4000)){p.Kill();throw new TimeoutException("Test CLI timeout");}return output.GetAwaiter().GetResult();}}
    public static void Run(Assembly asm,string directory,Action<bool,string> check)
    {
        directory=Path.GetFullPath(directory);string core=Path.Combine(directory,"easytier-core.exe"),cli=Path.Combine(directory,"easytier-cli.exe");
        var echo=new TcpListener(IPAddress.Loopback,0);echo.Start();int game=((IPEndPoint)echo.LocalEndpoint).Port;
        int hostPeer=FreePort(),guestPeer=FreePort(),hostRpc=FreePort(),guestRpc=FreePort(),forward=FreePort();
        var adapter=asm.GetType("PCL.LinkCompatibility");var room=adapter.GetMethod("CreateLegacyCE").Invoke(null,new object[]{game});
        string code=(string)room.GetType().GetField("Code").GetValue(room);var parsed=adapter.GetMethod("ParseLegacyCE").Invoke(null,new object[]{code});
        string network=(string)parsed.GetType().GetField("NetworkName").GetValue(parsed),secret=(string)parsed.GetType().GetField("NetworkSecret").GetValue(parsed);
        string common="--no-tun --multi-thread --bind-device false --private-mode true --network-name="+network+" --network-secret="+secret;
        Process host=null,guest=null;
        try{
            host=Start(core,common+" --listeners tcp://127.0.0.1:"+hostPeer+" --rpc-portal 127.0.0.1:"+hostRpc+" -i 10.114.51.41 --hostname H|PCL-Test --tcp-whitelist="+game+" --udp-whitelist=0",directory);
            guest=Start(core,common+" --listeners tcp://127.0.0.1:"+guestPeer+" --rpc-portal 127.0.0.1:"+guestRpc+" -i 10.114.51.42 --hostname J|PCL-Test --tcp-whitelist=0 --udp-whitelist=0 --peers tcp://127.0.0.1:"+hostPeer+" --port-forward tcp://127.0.0.1:"+forward+"/10.114.51.41:"+game,directory);
            JArray peers=null;string lastCli="",lastError="";var timer=Stopwatch.StartNew();
            while(timer.Elapsed<TimeSpan.FromSeconds(20)){
                if(host.HasExited||guest.HasExited)throw new Exception("Test EasyTier exited");
                try{lastCli=Cli(cli,guestRpc,directory);peers=JArray.Parse(lastCli);if(peers.Any(p=>((string)p["ipv4"]??"").StartsWith("10.114.51.41")))break;}catch(Exception ex){lastError=ex.Message;}
                Thread.Sleep(250);
            }
            if(peers==null||!peers.Any(p=>((string)p["ipv4"]??"").StartsWith("10.114.51.41")))Console.WriteLine("Test CLI diagnostic: "+lastError+" | "+lastCli.Substring(0,Math.Min(1000,lastCli.Length)));
            check(peers!=null&&peers.Any(p=>((string)p["ipv4"]??"").StartsWith("10.114.51.41")),"actual EasyTier peers connect using adapted CE room credentials");
            var row=peers.First(p=>((string)p["ipv4"]??"").StartsWith("10.114.51.41"));
            var peerType=asm.GetType("PCL.PageLinkMain+Peer");var peer=Activator.CreateInstance(peerType,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new object[]{row},null);
            check(peerType.GetField("Type").GetValue(peer).ToString()=="Server","original PCL parser recognizes CE host from real CLI JSON");
            var answer=Task.Run(()=>{using(var remote=echo.AcceptTcpClient()){remote.ReceiveTimeout=5000;var s=remote.GetStream();var data=new byte[64];int read=s.Read(data,0,data.Length);s.Write(data,0,read);}});
            using(var client=new TcpClient()){client.ReceiveTimeout=8000;client.Connect(IPAddress.Loopback,forward);var bytes=Encoding.ASCII.GetBytes("PCL-source-transport-test");var stream=client.GetStream();stream.Write(bytes,0,bytes.Length);var output=new byte[bytes.Length];int at=0;while(at<output.Length){int n=stream.Read(output,at,output.Length-at);if(n==0)break;at+=n;}check(at==bytes.Length&&output.SequenceEqual(bytes),"real TCP payload crosses two EasyTier processes and port forwarding");}
            answer.GetAwaiter().GetResult();
        }finally{echo.Stop();foreach(var process in new[]{guest,host})if(process!=null){try{if(!process.HasExited)process.Kill();process.WaitForExit(3000);StringBuilder log;if(Logs.TryGetValue(process.Id,out log))File.WriteAllText(Path.Combine(directory,"transport-test-"+process.Id+".log"),log.ToString());}finally{process.Dispose();}}}
    }
}
