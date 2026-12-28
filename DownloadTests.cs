using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Text;
using System.Linq;
using System.Web.Script.Serialization;

class DownloadTests{
    static string folder;
    static byte[] payload=Enumerable.Range(0,65536).Select(x=>(byte)x).ToArray();
    static void Assert(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
    static DesktopApp.DownloadJob Job(int family,int port,int mode){
        return new DesktopApp.DownloadJob{Folder=folder,Url="http://"+(family==1?"127.0.0.1":"[::1]")+":"+port+"/a.bin",Mode=mode};
    }
    static Task Serve(TcpListener listener,string behavior){
        return Task.Run(()=>{
            using(var c=listener.AcceptTcpClient())
            using(var s=c.GetStream()){
                var r=new StreamReader(s);int start=0;string line;bool check=false;
                while(!String.IsNullOrEmpty(line=r.ReadLine())){
                    if(line.StartsWith("Range: bytes="))start=int.Parse(line.Split('=')[1].TrimEnd('-'));
                    if(line=="If-Range: \"v1\"")check=true;
                }
                if(start>0&&!check)throw new Exception("no If-Range");
                if(behavior=="ignore")start=0;
                string status=start==0?"200 OK":"206 Partial Content\r\nContent-Range: bytes "+start+"-65535/65536";
                if(behavior=="redirect")status="302 Found\r\nLocation: http://127.0.0.1:1/file";
                var bytes=Encoding.ASCII.GetBytes("HTTP/1.1 "+status+"\r\nETag: \""+(behavior=="changed"?"v2":"v1")+"\"\r\nContent-Disposition: attachment; filename*=UTF-8''%E6%B5%8B%E8%AF%95.bin\r\nContent-Length: "+(payload.Length-start)+"\r\nConnection: close\r\n\r\n");
                try{s.Write(bytes,0,bytes.Length);s.Write(payload,start,payload.Length-start);}catch(IOException){}
            }
        });
    }
    static void Benchmark(TcpListener a,TcpListener b,int v4,int v6,int cap,int shared){
        var x=Job(1,v4,1);var y=Job(2,v6,2);
        x.Limit=y.Limit=cap;DesktopApp.DownloadJob.Global=shared;
        var one=Serve(a,"ok");var two=Serve(b,"ok");
        var time=Stopwatch.StartNew();
        double tx=0,ty=0;
        Parallel.Invoke(()=>{x.Run(CancellationToken.None);tx=time.Elapsed.TotalSeconds;},()=>{y.Run(CancellationToken.None);ty=time.Elapsed.TotalSeconds;});
        Task.WaitAll(one,two);
        double size=payload.Length/1048576.0;
        Console.WriteLine("cap={0} shared={1} IPv4={2:F2} IPv6={3:F2} total={4:F2} MiB/s",cap,shared,size/tx,size/ty,2*size/Math.Max(tx,ty));
        DesktopApp.DownloadJob.Global=0;
        if(cap>0)Assert(new[]{tx,ty}.All(t=>size/t>8.5&&size/t<10.5),"10 MiB/s per file");
        if(shared>0)Assert(2*size/Math.Max(tx,ty)>8.5&&2*size/Math.Max(tx,ty)<10.5,"10 MiB/s aggregate");
    }
    static void Main(){
        Assert(DesktopApp.RemainingTime(59)=="59 秒"&&DesktopApp.RemainingTime(60)=="1 分"&&
            DesktopApp.RemainingTime(200)=="3 分 20 秒"&&DesktopApp.RemainingTime(3600)=="1 小时"&&
            DesktopApp.RemainingTime(23918)=="6 小时 38 分"&&DesktopApp.RemainingTime(90000)=="1 天 1 小时","ETA units");
        var estimate=new DesktopApp.DownloadJob{Total=120000};
        estimate.Estimate(3,3000);estimate.Estimate(.5,0);
        Assert(estimate.Eta==120,"ETA hold");
        estimate.Estimate(2.5,9000);
        Assert(estimate.Eta>70&&estimate.Eta<120,"ETA smoothing");
        estimate.Estimate(10,0);Assert(estimate.Eta==0,"stall");
        estimate.Estimate(3,6000);Assert(estimate.Eta==60,"recovery");
        folder=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"v6test-"+Guid.NewGuid().ToString("N"))).FullName;
        var a=new TcpListener(IPAddress.Loopback,0);var b=new TcpListener(IPAddress.IPv6Loopback,0);
        a.Start();b.Start();
        try{
            int v4=((IPEndPoint)a.LocalEndpoint).Port,v6=((IPEndPoint)b.LocalEndpoint).Port;
            var small=payload;
            payload=new byte[16*1024*1024];
            Benchmark(a,b,v4,v6,0,0);
            Benchmark(a,b,v4,v6,10240,0);
            Benchmark(a,b,v4,v6,0,10240);
            payload=small;
            var x=Job(1,v4,0);var y=Job(2,v6,2);
            var one=Serve(a,"ok");var two=Serve(b,"ok");
            DesktopApp.DownloadJob.Global=128;var watch=Stopwatch.StartNew();
            Parallel.Invoke(()=>x.Run(CancellationToken.None),()=>y.Run(CancellationToken.None));
            Task.WaitAll(one,two);DesktopApp.DownloadJob.Global=0;
            Assert(watch.ElapsedMilliseconds>=900,"shared speed limit");
            Assert(x.V4==payload.Length&&y.V6==payload.Length&&x.Name!=y.Name&&x.Name.StartsWith("测试")&&File.ReadAllBytes(Path.Combine(folder,x.Name)).SequenceEqual(payload)&&File.ReadAllBytes(Path.Combine(folder,y.Name)).SequenceEqual(payload),"concurrent dual stack, binary, unique names");
            var j=Job(1,v4,1);j.Limit=32;
            var source=new CancellationTokenSource();var task=Serve(a,"ok");
            source.CancelAfter(650);
            try{j.Run(source.Token);}catch(OperationCanceledException){}
            task.Wait();Assert(j.Done>0&&j.Done<payload.Length&&new FileInfo(j.Part).Length==j.Done,"pause and per-file cap");
            var json=new JavaScriptSerializer();
            j=json.Deserialize<DesktopApp.DownloadJob>(json.Serialize(j));
            j.Limit=0;
            foreach(var mode in new[]{"ignore","changed"}){
                task=Serve(a,mode);
                bool rejected=false;try{j.Run(CancellationToken.None);}catch(DesktopApp.DownloadJob.Restart){rejected=true;}
                task.Wait();Assert(rejected&&new FileInfo(j.Part).Length==j.Done,mode);
            }
            task=Serve(a,"ok");j.Run(CancellationToken.None);task.Wait();
            Assert(File.ReadAllBytes(Path.Combine(folder,j.Name)).SequenceEqual(payload),"serialized resume, exact bytes");
            task=Serve(b,"redirect");bool blocked=false;
            try{Job(2,v6,2).Run(CancellationToken.None);}catch(IOException ex){blocked=ex.Message.Contains("版本");}
            task.Wait();Assert(blocked,"v6-only redirect");
        }finally{
            a.Stop();b.Stop();
            foreach(var file in Directory.GetFiles(folder))File.Delete(file);
            Directory.Delete(folder);
        }
    }
}
