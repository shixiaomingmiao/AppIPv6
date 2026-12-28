using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

[assembly:System.Reflection.AssemblyTitle("IPv6 工具")]
[assembly:System.Reflection.AssemblyProduct("IPv6 Tool")]
[assembly:System.Reflection.AssemblyVersion("2.0.0.0")]
public partial class DesktopApp{
    public sealed class DownloadJob{
        [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]
        static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string name,uint access,uint share,IntPtr security,uint creation,uint flags,IntPtr template);
        static void MarkDownload(string path){
            using(var h=CreateFileW(path+":Zone.Identifier",0x40000000,0,IntPtr.Zero,2,0,IntPtr.Zero)){
                if(h.IsInvalid)throw new IOException("无法写入下载安全标记，请选择本地 NTFS 文件夹。");
                using(var stream=new FileStream(h,FileAccess.Write)){
                    byte[] data=Encoding.ASCII.GetBytes("[ZoneTransfer]\r\nZoneId=3\r\n");
                    stream.Write(data,0,data.Length);
                }
            }
        }
        static void CheckHost(Uri url,int version){
            if(!url.IsAbsoluteUri||(url.Scheme!="http"&&url.Scheme!="https")||url.UserInfo.Length!=0||url.IsUnc)
                throw new IOException("请输入不含账号密码的 HTTP 或 HTTPS 链接。");
            IPAddress ip;
            if(IPAddress.TryParse(url.DnsSafeHost,out ip))CheckIP(ip,version);
        }
        static string CheckIP(IPAddress ip,int version){
            int family=ip.GetAddressBytes().Length==4||ip.IsIPv4MappedToIPv6?1:2;
            if(version!=0&&version!=family)throw new IOException("目标地址与所选 IP 版本不符。");
            return family==1?"IPv4":"IPv6";
        }

        public string Url,Folder,Name,Tag,FinalUrl,Id=Guid.NewGuid().ToString("N");
        public volatile string State="排队中",Note="";
        public long Total=-1,Done,V4,V6;
        public int Mode;
        public volatile int Limit;
        public DateTime Finished;
        [ScriptIgnore] public CancellationTokenSource Stop;
        [ScriptIgnore] public Task Work;
        [ScriptIgnore] public long Rate4,Rate6,Last4,Last6;
        [ScriptIgnore] public string Part{get{return Path.Combine(Folder,".ipv6tool-"+Id+".part");}}
        [ScriptIgnore] public bool Active{get{return State=="排队中"||State=="下载中"||Work!=null;}}
        [ScriptIgnore] public bool Ended{get{return Finished!=default(DateTime);}}
        public static Uri Validate(string link,int mode){
            Uri u;
            if(!Uri.TryCreate(link,UriKind.Absolute,out u)||link.Any(char.IsControl))throw new IOException("下载链接格式不正确。");
            CheckHost(u,mode);return u;
        }
        public static string FileTitle(Uri url,string header){
            string name=Uri.UnescapeDataString(url.AbsolutePath.Split('/').Last());
            Match ext=Regex.Match(header??"",@"(?i)(?:^|;)\s*filename\*=UTF-8'[^']*'([^;]+)");
            Match raw=Regex.Match(header??"","(?i)(?:^|;)\\s*filename\\s*=\\s*(?:\"([^\"]+)\"|([^;]+))");
            if(ext.Success)name=Uri.UnescapeDataString(ext.Groups[1].Value.Trim());
            else if(raw.Success)name=raw.Groups[1].Value+raw.Groups[2].Value;
            name=name.Split('/','\\').Last().Trim().TrimEnd('.');
            foreach(char c in Path.GetInvalidFileNameChars())name=name.Replace(c,'_');
            name=Regex.Replace(name,@"[\u202a-\u202e\u2066-\u2069]","_");
            if(name.Length==0)name="download.bin";
            if(Regex.IsMatch(name,@"(?i)^(con|prn|aux|nul|com\d|lpt\d)(\.|$)"))name="_"+name;
            if(name.Length>120)name=name.Substring(0,96)+name.Substring(name.Length-24);
            return name;
        }
        static Dictionary<string,string> Header(Stream input,out int code){
            var h=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            int budget=65536;
            do{
                h.Clear();code=0;
                for(int i=0;;i++){
                    var line=new StringBuilder();
                    while(true){
                        int c=input.ReadByte();
                        if(c<0)throw new IOException("未收到完整响应");
                        if(--budget<0)throw new IOException("响应头过长");
                        if(c==10)break;if(c!=13)line.Append((char)c);
                    }
                    string s=line.ToString();
                    if(i==0){
                        var m=Regex.Match(s,@"^HTTP/\S+ (\d{3})");
                        if(!m.Success)throw new IOException("响应无效");
                        code=int.Parse(m.Groups[1].Value);continue;
                    }
                    if(s=="")break;
                    int k=s.IndexOf(':');if(k>0)h[s.Substring(0,k)]=s.Substring(k+1).Trim();
                }
            }while(code>=100&&code<200);
            return h;
        }
        public class Restart:Exception{}
        static readonly Stopwatch watch=Stopwatch.StartNew();
        static readonly object gate=new object();
        static double globalNext;
        public static volatile int Global;
        static int previousGlobal;
        int previousLimit;
        double next;
        // Reserve only bytes actually returned by the pipe. Carry scheduling
        // overshoot forward, but never accumulate more than 40 ms of credit.
        static double Reserve(ref double clock,ref int previous,int cap,int bytes,double now){
            if(cap!=previous||clock==0)clock=now;
            previous=cap;
            if(cap<=0){clock=0;return now;}
            clock=Math.Max(clock,now-40)+bytes*1000.0/(1024.0*cap);
            return clock;
        }
        [ScriptIgnore] public double Idle,Average;
        [ScriptIgnore] public long Eta;
        double interval,received;
        public void ResetEstimate(){
            Idle=Average=interval=received=0;Eta=0;
        }
        public void Estimate(double elapsed,long bytes){
            Idle=bytes>0?0:Idle+elapsed;
            if(Idle>=10){Average=interval=received=0;Eta=0;return;}
            interval+=elapsed;received+=bytes;
            if(interval<3)return;
            double rate=received/interval;
            if(rate>0)Average=Average==0?rate:Average+(rate-Average)*(1-Math.Exp(-interval/12));
            if(Average>0&&Total>Done)Eta=(long)Math.Ceiling((Total-Done)/Average);
            interval=received=0;
        }
        public void LogEvent(string what){
            TraceLocal.Write("[download] "+Id.Substring(0,8)+" mode="+Mode+" bytes="+Done+" "+what);
        }
        int ReadSize(){
            int all=Global,own=Limit;
            int cap=all<=0?own:own<=0?all:Math.Min(all,own);
            return cap<=0?32768:Math.Min(32768,cap*32);
        }
        void Pace(int bytes,CancellationToken token){
            double deadline;
            lock(gate){
                double now=watch.Elapsed.TotalMilliseconds;
                deadline=Math.Max(Reserve(ref globalNext,ref previousGlobal,Global,bytes,now),
                                  Reserve(ref next,ref previousLimit,Limit,bytes,now));
            }
            double delay=deadline-watch.Elapsed.TotalMilliseconds;
            if(delay>0)token.WaitHandle.WaitOne((int)Math.Ceiling(delay));
            token.ThrowIfCancellationRequested();
        }
        public void Run(CancellationToken token){
            Uri url=Validate(Url,Mode);
            long offset=Done;
            if(offset>0&&(!File.Exists(Part)||new FileInfo(Part).Length!=offset||
                !Regex.IsMatch(Tag??"","^\"[!#-~]*\"$")))throw new Restart();
            for(int hop=0;hop<=8;hop++){
                token.ThrowIfCancellationRequested();CheckHost(url,Mode);
                string args="--disable --globoff --noproxy \"*\" --proto =http,https --connect-timeout 12 --speed-limit 1 --speed-time 25 --silent --verbose --include --no-buffer "+
                    (Mode==1?"-4 ":Mode==2?"-6 ":"")+"--write-out \"%{stderr}\\nREMOTE=%{remote_ip}\\n\" --config -";
                var psi=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"curl.exe"),args){
                    UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                    WorkingDirectory=Environment.SystemDirectory};
                using(var p=new Process{StartInfo=psi}){
                    int family=Mode;
                    p.ErrorDataReceived+=(s,e)=>{
                        string line=e.Data??"";
                        if(line.StartsWith("* Connected to ")||line.StartsWith("REMOTE=")){
                            IPAddress ip;
                            string addr=line.StartsWith("REMOTE=")?line.Substring(7):Regex.Match(line,@"\(([\da-fA-F.:]+)\)").Groups[1].Value;
                            if(IPAddress.TryParse(addr,out ip))Interlocked.Exchange(ref family,CheckIP(ip,0)=="IPv6"?2:1);
                        }
                    };
                    p.Start();p.BeginErrorReadLine();
                    Action kill=()=>{try{if(!p.HasExited)p.Kill();}catch{}};
                    using(token.Register(kill)){
                        try{
                            string encoded=url.GetComponents(UriComponents.HttpRequestUrl,UriFormat.UriEscaped);
                            string config="url = \""+encoded.Replace("\\","\\\\").Replace("\"","\\\"")+"\"\n";
                            if(offset>0&&FinalUrl==encoded)config+="range = \""+offset+"-\"\nheader = \"If-Range: "+Tag.Replace("\\","\\\\").Replace("\"","\\\"")+"\"\n";
                            byte[] bytes=Encoding.UTF8.GetBytes(config);
                            p.StandardInput.BaseStream.Write(bytes,0,bytes.Length);p.StandardInput.Close();
                            var input=new BufferedStream(p.StandardOutput.BaseStream,32768);
                            int code;var h=Header(input,out code);
                            string loc,tag,range,len,disposition;
                            if(code>=300&&code<400&&h.TryGetValue("Location",out loc)){
                                var dest=new Uri(url,loc);
                                if(url.Scheme=="https"&&dest.Scheme!="https")throw new IOException("拒绝降级跳转");
                                url=dest;continue;
                            }
                            if(code==416&&offset>0)throw new Restart();
                            if(code!=200&&code!=206)throw new IOException("HTTP "+code);
                            h.TryGetValue("ETag",out tag);h.TryGetValue("Content-Range",out range);
                            h.TryGetValue("Content-Disposition",out disposition);
                            long size=-1;
                            if(h.TryGetValue("Content-Length",out len)&&(!long.TryParse(len,out size)||size<0))throw new IOException("长度无效");
                            if(offset>0){
                                var m=Regex.Match(range??"",@"^bytes (\d+)-(\d+)/(\d+)$");
                                long end;
                                if(code!=206||tag!=Tag||encoded!=FinalUrl||!m.Success||long.Parse(m.Groups[1].Value)!=offset||
                                    !long.TryParse(m.Groups[3].Value,out end)||end<=offset||long.Parse(m.Groups[2].Value)!=end-1||
                                    (Total>=0&&end!=Total)||(size>=0&&size!=end-offset))throw new Restart();
                                Total=end;
                            }else{
                                if(code!=200)throw new IOException("意外的部分响应");
                                Name=FileTitle(url,disposition);Total=size;Tag=tag;FinalUrl=encoded;
                            }
                            long before4=V4,before6=V6;
                            using(var file=new FileStream(Part,offset==0?FileMode.CreateNew:FileMode.Open,FileAccess.Write,FileShare.Read)){
                                if(file.Length!=offset)throw new Restart();
                                file.Position=offset;
                                byte[] data=new byte[32768];
                                while(true){
                                    token.ThrowIfCancellationRequested();
                                    int n=input.Read(data,0,ReadSize());if(n==0)break;
                                    Pace(n,token);
                                    file.Write(data,0,n);Done+=n;
                                    if(family==2)V6+=n;else if(family==1)V4+=n;
                                }
                            }
                            p.WaitForExit();token.ThrowIfCancellationRequested();
                            if(p.ExitCode!=0)LogEvent("curl="+p.ExitCode);
                            if(p.ExitCode!=0||Total>=0&&Done!=Total)throw new IOException("传输中断");
                            if(family==0||Mode!=0&&family!=Mode)throw new IOException("地址类型异常");
                            V4=before4+(family==1?Done-offset:0);V6=before6+(family==2?Done-offset:0);
                            Total=Done;MarkDownload(Part);
                            for(int i=0;;i++){
                                string name=i==0?Name:Path.GetFileNameWithoutExtension(Name)+" ("+i+")"+Path.GetExtension(Name);
                                string path=Path.Combine(Folder,name);
                                try{File.Move(Part,path);Name=name;return;}
                                catch(IOException){if(i>=9999||!File.Exists(path)&&!Directory.Exists(path))throw;}
                            }
                        }finally{kill();p.WaitForExit();}
                    }
                }
            }
            throw new IOException("跳转次数过多");
        }
    }

    readonly List<DownloadJob> jobs=new List<DownloadJob>();
    readonly System.Windows.Forms.Timer downloadTimer=new System.Windows.Forms.Timer{Interval=500};
    readonly string historyPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"IPv6Tool","queue.dat");
    int ticks;
    int parallel=3,retries=3,days=30,defaultMode;
    bool notify=true,resumeLogin,storeError;
    string directory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");
    Button downloadButton;
    void ShowSpeed(bool active,long speed){
        downloadButton.Text=active?"↓ "+Speed(speed):"文件下载";
        downloadButton.AccessibleName=active?"文件下载，总速度 "+Speed(speed):"文件下载";
        downloadButton.Font=active?small:normal;
        downloadButton.ForeColor=active?Color.White:ink;
        downloadButton.BackColor=active?green:Color.White;
    }
    NotifyIcon notifications;
    DateTime sample=DateTime.UtcNow;
    void SaveQueue(){
        if(verify||storeError)return;
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(historyPath));
            byte[] bytes=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(jobs));
            File.WriteAllBytes(historyPath+".new",ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser));
            if(File.Exists(historyPath))File.Replace(historyPath+".new",historyPath,null);
            else File.Move(historyPath+".new",historyPath);
        }catch{storeError=true;MessageBox.Show("无法保存下载记录。请检查本地目录权限及磁盘空间。");}
    }
    void InitDownloads(){
        notifications=trayIcon;
        directory=ReadSetting("Folder") as string??directory;
        defaultMode=Option("DownloadMode",2);
        parallel=Math.Max(1,(int)(ReadSetting("Parallel")??3));
        retries=(int)(ReadSetting("Retries")??3);days=(int)(ReadSetting("Days")??30);
        DownloadJob.Global=Option("Speed",1048576);
        notify=Option("Silent",1)==0;resumeLogin=Option("Resume",1)==1;
        try{
            if(File.Exists(historyPath)){
                var bytes=ProtectedData.Unprotect(File.ReadAllBytes(historyPath),null,DataProtectionScope.CurrentUser);
                foreach(var j in new JavaScriptSerializer().Deserialize<List<DownloadJob>>(Encoding.UTF8.GetString(bytes))){
                    if(j.Ended&&j.Finished<DateTime.UtcNow.AddDays(-days))continue;
                    if(!j.Ended){
                        if(File.Exists(j.Part))j.Done=new FileInfo(j.Part).Length;
                        if(j.State=="下载中"||j.State=="排队中")j.State=resumeLogin?"排队中":"已暂停";
                    }
                    j.Last4=j.V4;j.Last6=j.V6;jobs.Add(j);
                }
            }
        }catch{storeError=true;MessageBox.Show("下载记录读取失败。原记录已保留，本次新任务无法持久保存。");}
        downloadTimer.Tick+=(s,e)=>Pump();downloadTimer.Start();
    }
    void StartJob(DownloadJob j){
        j.Stop=new CancellationTokenSource();var token=j.Stop.Token;
        j.State="下载中";j.Note="";j.ResetEstimate();j.LogEvent("start");
        j.Work=Task.Run(()=>{
            for(int attempt=0;;attempt++){
                try{
                    token.ThrowIfCancellationRequested();
                    if(j.Done==0&&File.Exists(j.Part)&&new FileInfo(j.Part).Length==0)File.Delete(j.Part);
                    j.Run(token);j.State="已完成";j.Finished=DateTime.UtcNow;j.Url=j.FinalUrl=j.Tag=null;return;
                }catch(DownloadJob.Restart){j.State="需重下";return;}
                catch(Exception ex){
                    if(token.IsCancellationRequested){j.State="已暂停";return;}
                    string reason=ex is IOException?ex.Message:"请检查链接或目录权限";
                    if(attempt>=retries||!(reason=="传输中断"||reason=="未收到完整响应"||reason=="HTTP 503"||reason=="HTTP 502")){
                        j.Note=reason;j.State="失败";return;
                    }
                    j.Note="重试 "+(attempt+1);j.LogEvent(j.Note+" "+reason);
                    if(token.WaitHandle.WaitOne(1500*(attempt+1))){j.State="已暂停";return;}
                    j.Note="";
                }
            }
        });
    }
    void Pump(){
        var now=DateTime.UtcNow;double sec=Math.Max(.1,(now-sample).TotalSeconds);sample=now;
        bool changed=false;
        foreach(var j in jobs){
            if(j.Work!=null&&j.Work.IsCompleted){
                j.LogEvent(j.State);j.ResetEstimate();j.Work=null;j.Stop.Dispose();j.Stop=null;changed=true;
                if(j.State=="需重下")j.Note="无法确认文件一致性，请选择是否重新下载";
                if(j.Ended&&notify&&notifications!=null)notifications.ShowBalloonTip(2500,"下载完成",j.Name,ToolTipIcon.Info);
            }
            j.Rate4=Math.Max(0,(long)((j.V4-j.Last4)/sec));j.Rate6=Math.Max(0,(long)((j.V6-j.Last6)/sec));
            if(j.Work!=null){
                double idle=j.Idle;
                j.Estimate(sec,Math.Max(0,j.V4-j.Last4+j.V6-j.Last6));
                if(idle<10&&j.Idle>=10)j.LogEvent("10s no progress");
                if(idle>=10&&j.Idle==0)j.LogEvent("progress restored");
            }
            j.Last4=j.V4;j.Last6=j.V6;
        }
        int free=parallel-jobs.Count(j=>j.Work!=null);
        foreach(var j in jobs.Where(x=>x.State=="排队中").Take(free)){StartJob(j);changed=true;}
        int count=jobs.Count(j=>j.Active);
        ShowSpeed(count>0,jobs.Sum(j=>j.Rate4+j.Rate6));
        if(++ticks%120==0&&jobs.RemoveAll(j=>j.Ended&&j.Finished<DateTime.UtcNow.AddDays(-days))>0)changed=true;
        if(changed||count>0&&ticks%10==0)SaveQueue();
        RefreshDownloads();
    }
    void PauseAll(){
        foreach(var j in jobs.Where(x=>x.Active)){
            if(j.Work!=null)j.Stop.Cancel();else j.State="已暂停";
        }
    }
    bool ExitDownloads(CloseReason reason){
        if(jobs.Any(j=>j.Active)&&reason==CloseReason.UserClosing){
            var answer=MessageBox.Show(this,"仍有任务正在下载。是否暂停并退出？\n选择“否”将继续在后台下载。","IPv6 工具",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2);
            if(answer!=DialogResult.Yes){if(answer==DialogResult.No){Hide();if(manager!=null)manager.Hide();}return false;}
        }
        downloadTimer.Stop();PauseAll();
        if(!Task.WaitAll(jobs.Where(x=>x.Work!=null).Select(x=>x.Work).ToArray(),4000)&&reason==CloseReason.UserClosing){downloadTimer.Start();MessageBox.Show("正在停止下载，请稍后再退出。");return false;}
        SaveQueue();if(manager!=null)manager.Dispose();return true;
    }
}
