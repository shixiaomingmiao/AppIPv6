using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.IO;
class Probe{
 static string TryIP(string x){
    try{var ip=IPAddress.Parse(x);using(var sock=new UdpClient(ip.AddressFamily)){
        sock.Connect(ip,53);var q=new byte[]{0x12,0x34,1,0,0,1,0,0,0,0,0,0,7,101,120,97,109,112,108,101,3,99,111,109,0,0,1,0,1};
        sock.Send(q,q.Length);return "sent";}}
    catch(SocketException e){return e.SocketErrorCode.ToString();}
 }
 static void Main(){
    var p=Process.GetCurrentProcess();string path=p.MainModule.FileName;
    string output=Path.ChangeExtension(path,"result");
    Action<string> log=s=>File.AppendAllText(output,s+"\n");
    try{
        using(var m=new Meter()){
            var c=new Meter.Counter();m.targets.Add(p.Id,c);
            foreach(int n in new[]{0,1,2,0}){
                using(var g=n==0?null:new Gate(new[]{path},new IPAddress[]{null},n==1)){
                    log(n+" : "+TryIP("1.1.1.1")+" / "+TryIP("2606:4700:4700::1111"));
                }
            }
            Thread.Sleep(2800);log("bytes "+c.v4+" "+c.v6+" nodes "+c.Recent()+" listening "+m.listening);
        }log("stopped");
    }catch(Exception ex){log(ex.ToString());}
 }
}
