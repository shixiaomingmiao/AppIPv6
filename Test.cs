using System;
using System.Net;
using System.Net.Sockets;
using System.IO;
using System.Diagnostics;
class Test{
 static string Probe(){
  using(var c=new TcpClient(AddressFamily.InterNetwork)){
   try{return c.ConnectAsync(IPAddress.Parse("1.1.1.1"),443).Wait(4000)?"connected":"timeout";}catch(Exception ex){return ex.GetBaseException().Message;}
  }
 }
 static void Main(){
  var path=Process.GetCurrentProcess().MainModule.FileName;
  string log=Path.ChangeExtension(path,"result");
  try{
   File.WriteAllText(log,"before "+Probe()+"\n");
   foreach(var ip in new IPAddress[]{IPAddress.Parse("1.1.1.1"),null}){
    using(var g=new Gate(new[]{path},new[]{ip})){File.AppendAllText(log,"during "+Probe()+"\n");}
    File.AppendAllText(log,"after "+Probe()+"\n");
   }
  }catch(Exception e){File.AppendAllText(log,e.ToString());}
 }
}
