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

partial class DesktopApp{
    sealed class DownloadJob{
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
        public volatile int percent=-1;
        public volatile string protocol="连接中";
        public string temp;
        public long Length(){try{return new FileInfo(temp).Length;}catch{return 0;}}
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
        public string Run(string link,string path,int version,CancellationToken token){
            Uri url;if(!Uri.TryCreate(link,UriKind.Absolute,out url))throw new IOException("下载链接格式不正确。");
            if(File.Exists(path))throw new IOException("文件已存在，请换一个文件名。");
            temp=Path.Combine(Path.GetDirectoryName(path),".appipv6-"+Guid.NewGuid().ToString("N")+".part");
            using(File.Open(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
            try{
                for(int hop=0;hop<=8;hop++){
                    token.ThrowIfCancellationRequested();CheckHost(url,version);
                    percent=-1;
                    string args="--disable --globoff --noproxy \"*\" --proto =http,https --connect-timeout 12 --speed-limit 1 --speed-time 45 --progress-bar --fail "+
                        (version==1?"-4 ":version==2?"-6 ":"")+"--output \""+temp+"\" --write-out \"%{http_code}\\n%{remote_ip}\\n%{redirect_url}\" --config -";
                    var psi=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"curl.exe"),args){
                        UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                        StandardOutputEncoding=Encoding.UTF8,WorkingDirectory=Environment.SystemDirectory};
                    using(var p=new Process{StartInfo=psi}){
                        p.ErrorDataReceived+=(s,e)=>{
                            if(e.Data==null)return;
                            var m=Regex.Match(e.Data,@"(\d{1,3})(?:\.\d+)?%\s*$");
                            if(m.Success)percent=Math.Min(99,int.Parse(m.Groups[1].Value));
                        };
                        p.Start();p.BeginErrorReadLine();
                        using(token.Register(()=>{try{if(!p.HasExited)p.Kill();}catch{}})){
                            try{
                                string encoded=url.GetComponents(UriComponents.HttpRequestUrl,UriFormat.UriEscaped);
                                byte[] cfg=Encoding.UTF8.GetBytes("url = \""+encoded.Replace("\\","\\\\").Replace("\"","\\\"")+"\"\n");
                                p.StandardInput.BaseStream.Write(cfg,0,cfg.Length);p.StandardInput.Close();
                                var output=p.StandardOutput.ReadToEnd().Replace("\r","").Split(new[]{'\n'},3);
                                p.WaitForExit();token.ThrowIfCancellationRequested();
                                int code;
                                if(!int.TryParse(output[0],out code))code=0;
                                if(p.ExitCode!=0||code<200||code>=400){
                                    string reason=code>=400?"服务器返回 HTTP "+code:p.ExitCode==6?"域名解析失败":p.ExitCode==28?"连接或传输超时":p.ExitCode==60?"证书校验失败":"无法通过所选网络下载";
                                    throw new IOException(reason+"（curl "+p.ExitCode+"）");
                                }
                                IPAddress ip;
                                if(output.Length<2||!IPAddress.TryParse(output[1],out ip))throw new IOException("无法确认连接地址。");
                                protocol=CheckIP(ip,version);
                                if(code>=300){
                                    Uri next;
                                    if(output.Length!=3||!Uri.TryCreate(output[2],UriKind.Absolute,out next)||url.Scheme=="https"&&next.Scheme!="https")
                                        throw new IOException("重定向无效或降级到非加密连接。");
                                    url=next;using(File.Create(temp)){}continue;
                                }
                                if(code==204||code==206)throw new IOException("服务器未返回完整文件。");
                                token.ThrowIfCancellationRequested();
                                MarkDownload(temp);
                                long size=Length();File.Move(temp,path);temp=null;percent=100;
                                return "已完成    "+protocol+"    ·    "+SizeText(size);
                            }finally{if(!p.HasExited){p.Kill();p.WaitForExit();}}
                        }
                    }
                }
                throw new IOException("重定向次数过多。");
            }finally{if(temp!=null&&File.Exists(temp))File.Delete(temp);}
        }
    }
    void Download(){
        using(var f=Popup("文件下载",602,390))
        using(var timer=new System.Windows.Forms.Timer{Interval=350}){
            Txt(f,"下载链接",24,14,420,32,heavy,ink);
            var url=new TextBox{Font=normal};url.Tag="粘贴 HTTP 或 HTTPS 下载链接";url.SetBounds(24,47,553,34);f.Controls.Add(url);
            Txt(f,"保存到",24,89,390,32,heavy,ink);
            var path=new TextBox{Font=normal,ReadOnly=true,BackColor=Color.White};path.Tag="选择文件保存位置";path.SetBounds(24,123,438,32);f.Controls.Add(path);
            var browse=Btn(f,"浏览…",473,123,104,()=>{
                using(var d=new SaveFileDialog{Filter="所有文件|*.*",OverwritePrompt=false,RestoreDirectory=true}){
                    Uri link;
                    if(Uri.TryCreate(url.Text.Trim(),UriKind.Absolute,out link)&&!link.IsFile){
                        string name=Uri.UnescapeDataString(link.AbsolutePath.Split('/')[link.AbsolutePath.Split('/').Length-1]);
                        if(name.Length>0&&name.Length<180&&name.IndexOfAny(Path.GetInvalidFileNameChars())<0)d.FileName=name;
                    }
                    if(d.ShowDialog(f)==DialogResult.OK){
                        if(File.Exists(d.FileName)){MessageBox.Show(f,"文件已存在，请选择其他名称。");return;}
                        path.Text=d.FileName;
                    }
                }
            });
            Txt(f,"IP 版本",24,180,92,35,heavy,ink);
            var family=new ComboBox{Font=normal,DropDownStyle=ComboBoxStyle.DropDownList};
            family.Items.AddRange(new[]{modes[0],modes[1],modes[2]});family.SelectedIndex=0;
            family.SetBounds(124,179,174,34);f.Controls.Add(family);
            Txt(f,"仅对本次下载生效，不使用系统代理。",312,179,265,38,small,muted);
            var bar=new ProgressBar{Minimum=0,Maximum=100};bar.SetBounds(24,241,553,10);f.Controls.Add(bar);
            var info=Txt(f,"支持 HTTP / HTTPS 直链",24,262,553,38,small,muted);
            CancellationTokenSource cancel=null;DownloadJob job=null;
            var watch=new Stopwatch();long lastBytes=0,lastMs=0;
            timer.Tick+=(s,e)=>{
                long bytes=job.Length(),ms=watch.ElapsedMilliseconds;
                long speed=Math.Max(0,bytes-lastBytes)*1000/Math.Max(1,ms-lastMs);
                lastBytes=bytes;lastMs=ms;
                int pct=job.percent;
                if(pct>=0){bar.Style=ProgressBarStyle.Continuous;bar.Value=pct;}
                info.Text=(pct<0?"":pct+"%    ·    ")+SizeText(bytes)+"    ·    "+SizeText(speed)+"/s    ·    "+(family.SelectedIndex==0?"自动":family.Text);
            };
            var close=Btn(f,"关闭",318,323,111,()=>{if(cancel!=null)cancel.Cancel();else f.Close();});
            Button start=null;
            start=Btn(f,"开始下载",441,323,136,async ()=>{
                if(cancel!=null)return;
                if(url.Text.Trim()==""||path.Text==""){info.Text="请填写下载链接并选择保存位置。";return;}
                string source=url.Text.Trim(),target=path.Text;int mode=family.SelectedIndex;
                cancel=new CancellationTokenSource();job=new DownloadJob();
                close.Text="取消下载";start.Enabled=url.Enabled=browse.Enabled=family.Enabled=false;
                bar.Value=0;bar.Style=ProgressBarStyle.Marquee;info.Text="正在连接…";lastBytes=lastMs=0;watch.Restart();timer.Start();
                try{info.Text=await Task.Run(()=>job.Run(source,target,mode,cancel.Token));bar.Value=100;}
                catch(Exception ex){bar.Value=0;info.Text=cancel.IsCancellationRequested?"已取消下载":ex.Message;}
                finally{
                    timer.Stop();bar.Style=ProgressBarStyle.Continuous;cancel.Dispose();cancel=null;
                    close.Text="关闭";start.Enabled=url.Enabled=browse.Enabled=family.Enabled=true;
                }
            },true);
            f.FormClosing+=(s,e)=>{if(cancel!=null){e.Cancel=true;cancel.Cancel();}};
            f.CancelButton=close;ShowPopup(f,"download");
        }
    }
}
