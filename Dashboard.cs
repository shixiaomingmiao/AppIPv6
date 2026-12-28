using System;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Drawing;
using System.Windows.Forms;
using System.Threading.Tasks;
using Microsoft.Win32;
using System.Net;
using System.Net.NetworkInformation;
using System.Security.Principal;
using System.Text.RegularExpressions;

static class TraceLocal {
    public static bool enabled;
    public static readonly string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"IPv6Tool","Logs");
    public static void Write(string msg){
        if(!enabled)return;
        try{
            Directory.CreateDirectory(dir);
            var now=DateTime.Now;
            string file=Path.Combine(dir,"network-"+now.ToString("yyyyMMdd")+".log");
            if(!File.Exists(file)){
                foreach(var old in Directory.GetFiles(dir,"network-????????.log"))
                    if(Regex.IsMatch(Path.GetFileName(old),@"^network-\d{8}\.log$")&&File.GetLastWriteTime(old).Date<now.Date.AddDays(-6))File.Delete(old);
            }else if(new FileInfo(file).Length>=8388608)return;
            File.AppendAllText(file,now.ToString("HH:mm:ss.fff")+" [smart-v2] "+msg+Environment.NewLine,System.Text.Encoding.UTF8);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
class Entry {
    readonly Queue<long[]> window=new Queue<long[]>();
    public long four,six,nextLog;
    public string rules {get{return "TCP规则="+lastIps.Length+" UDP规则="+lastUdp.Length+" 下载限制="+(hardTcp.Length+hardUdp.Length);}}
    public static string State(long v4,long v6){
        if(v4+v6==0)return "等待流量";
        if(v4==0)return "仅 IPv6";
        if(v6==0)return "仅 IPv4";
        return v6==v4?"双栈均衡":v6>v4?"IPv6 优先":"IPv4 优先";
    }
    static int sequence;
    readonly int number=++sequence;
    public void Log(string msg){
        string name=Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        string category=new[]{"msedge","chrome","firefox","brave","steam","steamwebhelper","steamservice"}.Contains(name)?name:"app";
        TraceLocal.Write(category+"#"+number+" "+msg);
    }
    long addedTcp,addedUdp;
    bool activeLast;
    long after4,after6;
    void Report(){
        string text;lock(c)text=c.pref==null?"":c.pref.Drain();
        if(text.Length!=0||addedTcp+addedUdp+after4+after6>0)
            Log("区间统计 新TCP="+addedTcp+" 新UDP="+addedUdp+" 规则期间IPv4_B="+after4+" 规则期间IPv6_B="+after6+" "+text);
        addedTcp=addedUdp=after4=after6=0;
    }
    void ClearWindow(){Report();activeLast=false;window.Clear();four=six=nextLog=0;lock(c){a=c.v4;b=c.v6;}}
    public void Sample(long now,long u,long v){
        if(activeLast){after4+=u;after6+=v;}activeLast=rule!=null&&mode==3;
        window.Enqueue(new[]{now,u,v});four+=u;six+=v;
        while(window.Count>0&&now-window.Peek()[0]>=15000){var z=window.Dequeue();four-=z[1];six-=z[2];}
        if(now>=nextLog){
            if(mode==3)Report();
            if(four+six==0){nextLog=now+1000;return;}
            nextLog=now+15000;string detail="";
            lock(c)if(c.pref!=null)detail=rules+" "+c.pref.Summary(now);
            Log("近15秒 "+State(four,six)+" IPv4_B="+four+" IPv6_B="+six+" IPv6="+(100.0*six/(four+six)).ToString("F1")+"% "+detail);
        }
    }
    IPEndPoint[] lastUdp=new IPEndPoint[0];
    public string path,title;
    public Meter.Counter c=new Meter.Counter();
    public long a,b;
    public int mode;
    public Gate rule;
    IPEndPoint[] lastIps=new IPEndPoint[0];
    Gate downloadGate;
    IPEndPoint[] hardTcp=new IPEndPoint[0],hardUdp=new IPEndPoint[0];
    void DownloadRules(IPEndPoint[] tcp,IPEndPoint[] udp){
        if(tcp.SequenceEqual(hardTcp)&&udp.SequenceEqual(hardUdp)&&
            (downloadGate==null||downloadGate.Renew()))return;
        var targets=tcp.Union(udp).ToArray();
        Gate next=targets.Length==0?null:new Gate(new[]{path},targets.Select(x=>x.Address).ToArray(),false,true,targets,udp,tcp,true);
        if(next!=null)next.Renew();
        if(downloadGate!=null)downloadGate.Dispose();
        downloadGate=next;hardTcp=tcp;hardUdp=udp;
        Log("下载限制 TCP="+tcp.Length+" UDP="+udp.Length);
    }
    public void Fresh(){
        if(mode!=3)return;
        if(rule!=null){rule.Dispose();rule=null;}
        DownloadRules(new IPEndPoint[0],new IPEndPoint[0]);
        ClearWindow();lastUdp=new IPEndPoint[0];lock(c)c.pref=new Preference(path);
        lastIps=new IPEndPoint[0];
    }
    public void Update(long now){
        if(mode!=3)return;
        IPEndPoint[] ips,udp,strongTcp,strongUdp;
        lock(c){ips=c.pref.Candidates(now);udp=c.pref.Udp;strongTcp=c.pref.HardTcp;strongUdp=c.pref.HardUdp;}
        DownloadRules(strongTcp,strongUdp);
        if(udp.SequenceEqual(lastUdp)&&ips.SequenceEqual(lastIps)&&(rule==null||rule.Renew()))return;
        if(rule!=null){rule.Dispose();rule=null;}
        var targets=ips.Union(udp).ToArray();
        if(targets.Length!=0){
            rule=new Gate(new[]{path},targets.Select(x=>x.Address).ToArray(),false,true,targets,udp,ips);rule.Renew();
        }
        addedTcp+=ips.Except(lastIps).Count();addedUdp+=udp.Except(lastUdp).Count();
        lastIps=ips;lastUdp=udp;string summary;
        lock(c)summary=c.pref.Summary(now);
        Log(rules+" "+summary);
    }
    public Entry(string p,string name){path=p;title=name;}
    public void Set(int m){
        if(mode==m)return;
        Gate next=m==0||m==3?null:new Gate(new[]{path},new IPAddress[]{null},m==1);
        try{if(rule!=null)rule.Dispose();}catch{if(next!=null)next.Dispose();throw;}
        DownloadRules(new IPEndPoint[0],new IPEndPoint[0]);
        ClearWindow();lastUdp=new IPEndPoint[0];Log("模式="+new[]{"不限制","仅IPv4","仅IPv6","智能切换"}[m]);mode=m;rule=next;lastIps=new IPEndPoint[0];lock(c)c.pref=m==3?new Preference(path):null;
    }
}
partial class DesktopApp:Form{
    const string Settings=@"HKEY_CURRENT_USER\Software\IPv6Tool";
    static object ReadSetting(string name){
        return Registry.GetValue(Settings,name,null);
    }
    static void Migrate(){
        using(var dst=Registry.CurrentUser.CreateSubKey(@"Software\IPv6Tool")){
            if(dst.GetValue("Migrated")!=null)return;
            foreach(string id in new[]{"AppIPv6","GameIPv6"}){
                using(var src=Registry.CurrentUser.OpenSubKey(@"Software\"+id)){
                    if(src==null||src.GetValue("Selected")==null)continue;
                    foreach(string key in src.GetValueNames())if(dst.GetValue(key)==null)
                        dst.SetValue(key,src.GetValue(key),src.GetValueKind(key));
                    break;
                }
            }
            dst.SetValue("Migrated",1);
        }
    }
    static string[] modes={"不限制","仅 IPv4","仅 IPv6","智能切换"};
    static Color ink=Color.FromArgb(15,30,45),green=Color.FromArgb(0,112,104),paper=Color.FromArgb(246,248,250),muted=Color.FromArgb(54,70,88);
    static Font small=new Font("Microsoft YaHei UI",9),normal=new Font("Microsoft YaHei UI",10),heavy=new Font("Microsoft YaHei UI",10,FontStyle.Bold);
    static bool admin=new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
    static bool verify;
    static bool Valid(string p){
        try{return !String.IsNullOrWhiteSpace(p)&&Regex.IsMatch(p,@"^[a-zA-Z]:\\")&&p.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)&&!p.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows)+@"\",StringComparison.OrdinalIgnoreCase)&&new DriveInfo(p.Substring(0,3)).DriveType==DriveType.Fixed&&File.Exists(p)&&!String.Equals(p,Application.ExecutablePath,StringComparison.OrdinalIgnoreCase);}catch{return false;}
    }
    static string TitleFor(string path){
        string name=Path.GetFileNameWithoutExtension(path);
        if(name=="HYP")return "米哈游启动器";
        if(name=="msedge")return "Microsoft Edge";
        try{string t=FileVersionInfo.GetVersionInfo(path).FileDescription;if(!String.IsNullOrWhiteSpace(t))return t.Trim();}catch{}
        return name;
    }
    static IEnumerable<string> LauncherRoots(){
        foreach(var drive in DriveInfo.GetDrives().Where(d=>d.DriveType==DriveType.Fixed && d.IsReady))
            yield return Path.Combine(drive.RootDirectory.FullName,@"Program Files\miHoYo Launcher");
    }
    static Dictionary<string,string> Inventory(){
        var d=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        Action<string,string> add=(p,n)=>{try{
            if(String.IsNullOrWhiteSpace(p))return;p=Environment.ExpandEnvironmentVariables(p.Trim().Trim('"')).Replace('/','\\');
            if(!Valid(p))return;p=Path.GetFullPath(p);
            if(!d.ContainsKey(p))d[p]=string.IsNullOrWhiteSpace(n)?TitleFor(p):n;
        }catch{}};
        foreach(var dir in new[]{Environment.SpecialFolder.Programs,Environment.SpecialFolder.CommonPrograms,Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.CommonDesktopDirectory}){
            try{
                var type=Type.GetTypeFromProgID("WScript.Shell");dynamic shell=Activator.CreateInstance(type);
                var basePath=Environment.GetFolderPath(dir);
                foreach(string link in Directory.GetFiles(basePath,"*.lnk",dir==Environment.SpecialFolder.Programs||dir==Environment.SpecialFolder.CommonPrograms?SearchOption.AllDirectories:SearchOption.TopDirectoryOnly)){
                    try{string name=Path.GetFileNameWithoutExtension(link);if(Regex.IsMatch(name,"卸载|uninstall",RegexOptions.IgnoreCase))continue;
                        dynamic item=shell.CreateShortcut(link);string path=item.TargetPath;Marshal.ReleaseComObject(item);add(path,name);
                    }catch{}
                }
                Marshal.ReleaseComObject(shell);
            }catch{}
        }
        foreach(var hive in new[]{Registry.CurrentUser,Registry.LocalMachine})
            foreach(var sub in new[]{@"Software\Microsoft\Windows\CurrentVersion\App Paths",@"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths",@"Software\Microsoft\Windows\CurrentVersion\Uninstall",@"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"})
                try{using(var root=hive.OpenSubKey(sub))if(root!=null)foreach(var id in root.GetSubKeyNames())try{
                    using(var key=root.OpenSubKey(id)){
                        bool u=sub.EndsWith("Uninstall");var path=Convert.ToString(key.GetValue(u?"DisplayIcon":""));
                        if(!Regex.IsMatch(path,@"(unins|uninstall)",RegexOptions.IgnoreCase))add(Regex.Replace(path,@",\s*-?\d+$",""),null);
                    }
                }catch{}}catch{}
        foreach(var p in Process.GetProcesses())using(p)try{add(p.MainModule.FileName,null);}catch{}
        foreach(string home in LauncherRoots())
        if(Directory.Exists(home))foreach(var dir in Directory.GetDirectories(home))foreach(var exe in new[]{"HYP.exe","HYPHelper.exe","HYPWorker.exe","HYUpdater.exe"})add(Path.Combine(dir,exe),null);
        add(Convert.ToString(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamExe","")), "Steam");
        foreach(string path in d.Keys.ToArray())if(Path.GetFileName(path).Equals("steam.exe",StringComparison.OrdinalIgnoreCase)){
            foreach(string sub in new[]{@"bin\cef\cef.win7x64\steamwebhelper.exe",@"bin\cef\cef.win7\steamwebhelper.exe"})add(Path.Combine(Path.GetDirectoryName(path),sub),null);
        }
        return d;
    }
    static Button Btn(Control f,string text,int x,int y,int w,Action a,bool primary=false){
        var b=new Button{Text=text,FlatStyle=FlatStyle.Flat,BackColor=primary?green:Color.White,ForeColor=primary?Color.White:ink,Font=normal};
        b.FlatAppearance.BorderSize=0;b.SetBounds(x,y,w,39);b.Click+=(s,e)=>a();f.Controls.Add(b);return b;
    }
    static Label Txt(Control f,string text,int x,int y,int w,int h,Font font,Color fg){
        var l=new Label{Text=text,Font=font,ForeColor=fg,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};l.SetBounds(x,y,w,h);f.Controls.Add(l);return l;
    }
    static string SizeText(long n){double b=n;int i=0;while(b>=1024&&i<4){b/=1024;i++;}return b.ToString(i==0?"0":b>=100?"0":"0.0")+" "+new[]{"B","KB","MB","GB","TB"}[i];}
    List<Entry> entries=new List<Entry>();
    DataGridView grid=new DataGridView();
    Label status,summary,empty;
    Meter meter;
    System.Windows.Forms.Timer clock=new System.Windows.Forms.Timer{Interval=1000};
    long last;bool closed,refreshing,changing;
    Dictionary<string,Icon> icons=new Dictionary<string,Icon>();
    string network;
    static string Net(){
        const string key=@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Internet Settings";
        var proxy=String.Join(";",new[]{"ProxyEnable","ProxyServer","AutoConfigURL"}.Select(n=>Convert.ToString(Registry.GetValue(key,n,""))));
        return proxy+"|"+String.Join("|",NetworkInterface.GetAllNetworkInterfaces().Where(i=>i.OperationalStatus==OperationalStatus.Up&&i.NetworkInterfaceType!=NetworkInterfaceType.Loopback).SelectMany(i=>i.GetIPProperties().UnicastAddresses.Select(u=>i.Id+u.Address)).OrderBy(x=>x));
    }
    static float scale;
    static int Px(int x){return (int)Math.Round(x*scale);}
    public DesktopApp(){
        scale=GetDpiForSystem()/96f;
        SuspendLayout();
        Font=normal;BackColor=paper;Text="IPv6 工具";StartPosition=FormStartPosition.CenterScreen;
        AutoScaleMode=AutoScaleMode.None;ClientSize=new Size(1050,625);
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Txt(this,"应用网络",24,14,142,46,new Font("Microsoft YaHei UI",18,FontStyle.Bold),ink);
        InitLights();status=Txt(this,"",345,20,admin?290:159,36,small,muted);

        var add=Btn(this,"＋ 添加应用",890,19,135,Choose,true);
        add.Anchor=AnchorStyles.Top|AnchorStyles.Right;
        if(!admin)Btn(this,"管理员模式",613,19,128,()=>Elevate()).Anchor=add.Anchor;
        grid.SetBounds(24,128,1001,435);grid.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top|AnchorStyles.Bottom;
        grid.BackgroundColor=Color.White;grid.BorderStyle=BorderStyle.None;grid.RowHeadersVisible=false;grid.EnableHeadersVisualStyles=false;
        grid.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;grid.ColumnHeadersHeight=43;
        grid.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle{BackColor=Color.FromArgb(227,235,241),ForeColor=muted,Font=small,Alignment=DataGridViewContentAlignment.MiddleCenter,SelectionBackColor=Color.FromArgb(227,235,241),SelectionForeColor=muted};
        grid.DefaultCellStyle=new DataGridViewCellStyle{Font=normal,ForeColor=ink,SelectionBackColor=Color.FromArgb(228,245,242),SelectionForeColor=ink,Alignment=DataGridViewContentAlignment.MiddleCenter,WrapMode=DataGridViewTriState.False};
        grid.GridColor=paper;grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;grid.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;
        grid.AllowUserToAddRows=grid.AllowUserToDeleteRows=grid.AllowUserToResizeRows=grid.AllowUserToResizeColumns=false;
        grid.DefaultCellStyle.SelectionBackColor=Color.White;grid.DefaultCellStyle.SelectionForeColor=ink;grid.SelectionMode=DataGridViewSelectionMode.FullRowSelect;grid.MultiSelect=false;grid.RowTemplate.Height=55;grid.ReadOnly=true;
        foreach(string label in new[]{"应用","连接模式","IPv4 网速","IPv6 网速","IPv4 流量","IPv6 流量","节点",""}){
            var col=new DataGridViewTextBoxColumn{HeaderText=label,SortMode=DataGridViewColumnSortMode.NotSortable};
            grid.Columns.Add(col);
        }
        int[] weights={24,14,12,12,12,12,8,5};
        for(int i=0;i<8;i++){var c=grid.Columns[i];c.AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;c.FillWeight=weights[i];}
        grid.Columns[0].DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleLeft;grid.Columns[0].DefaultCellStyle.Padding=new Padding(44,0,0,0);
        grid.Columns[0].HeaderCell.Style.Alignment=DataGridViewContentAlignment.MiddleLeft;grid.Columns[0].HeaderCell.Style.Padding=new Padding(15,0,0,0);
        grid.Columns[6].ToolTipText="最近 30 秒收发数据的远端 IP 数";
        grid.CellPainting+=PaintCell;
        SetupBar();
        Controls.Add(grid);empty=Txt(this,"点击「添加应用」选择程序",70,206,890,60,normal,muted);empty.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top;empty.TextAlign=ContentAlignment.MiddleCenter;empty.BackColor=Color.White;empty.BringToFront();
        summary=Txt(this,"",25,573,890,38,small,muted);summary.Anchor=AnchorStyles.Left|AnchorStyles.Bottom|AnchorStyles.Right;
        Btn(this,"本地日志",921,573,104,()=>{
            try{Directory.CreateDirectory(TraceLocal.dir);Process.Start("explorer.exe",TraceLocal.dir);}catch{MessageBox.Show("无法打开日志目录");}
        }).Anchor=AnchorStyles.Bottom|AnchorStyles.Right;
        summary.Width=649;
        Btn(this,"设置",691,573,104,Preferences).Anchor=AnchorStyles.Bottom|AnchorStyles.Right;
        downloadButton=Btn(this,"文件下载",806,573,104,Download);downloadButton.Anchor=AnchorStyles.Bottom|AnchorStyles.Right;
        ResumeLayout(false);Scale(new SizeF(scale,scale));
        MinimumSize=SizeFromClientSize(new Size(Px(965),Px(420)));grid.RowTemplate.Height=Px(55);grid.ColumnHeadersHeight=Px(43);grid.Columns[8].Width=Px(42);
        grid.Columns[0].DefaultCellStyle.Padding=new Padding(Px(44),0,0,0);
        PerformLayout();
        Shown+=(s,e)=>Begin();clock.Tick+=(s,e)=>Tick();
        if(!verify){Preference.policy=LoadPolicy();InitTray();InitDownloads();}
        FormClosing+=(s,e)=>{
            if(!exiting&&background&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();return;}
            if(!verify&&!ExitDownloads(e.CloseReason)){e.Cancel=true;exiting=false;return;}closed=true;clock.Stop();ResetAll();if(meter!=null)meter.Dispose();foreach(var i in icons.Values)if(i!=null)i.Dispose();foreach(var folder in folders.Values.Concat(labels.Values))if(folder.image!=null)folder.image.Dispose();};
    }
    void PaintCell(object sender,DataGridViewCellPaintingEventArgs e){
        if(e.RowIndex<0||e.ColumnIndex!=0)return;
        e.Paint(e.ClipBounds,DataGridViewPaintParts.All);
        var line=grid.Rows[e.RowIndex].Tag as Line;if(line!=null&&line.parent)PaintFolder(e.Graphics,e.CellBounds,line);if(line==null||line.parent){e.Handled=true;return;}var item=line.set[0];Icon i;
        Folder custom;
        if(item!=null&&labels.TryGetValue(item.path,out custom)&&custom.image!=null){
            int size=Px(23);e.Graphics.DrawImage(custom.image,new Rectangle(e.CellBounds.X+Px(line.child?22:12),e.CellBounds.Y+(e.CellBounds.Height-size)/2,size,size));
        }else if(item!=null&&icons.TryGetValue(item.path,out i)&&i!=null){
            int side=(int)(23*e.Graphics.DpiX/96f);e.Graphics.DrawIcon(i,new Rectangle(e.CellBounds.X+Px(line.child?22:12),e.CellBounds.Y+(e.CellBounds.Height-side)/2,side,side));
        }e.Handled=true;
    }
    void Save(){Persist();if(!verify)Registry.SetValue(Settings,"Selected",entries.Select(x=>x.path).ToArray(),RegistryValueKind.MultiString);}
    void Add(string p){
        if(!Valid(p)||entries.Any(x=>x.path.Equals(p,StringComparison.OrdinalIgnoreCase)))return;
        var item=new Entry(p,TitleFor(p));entries.Add(item);
        if(!icons.ContainsKey(p))try{icons[p]=Icon.ExtractAssociatedIcon(p);}catch{}
    }
    void Elevate(int requested=0){try{
        if(jobs.Any(j=>j.Active)){MessageBox.Show(this,"请先暂停下载，再切换管理员模式。");return;}
        string extra=requested==0?"":"--selection="+requested+","+String.Join(",",entries.Select((x,i)=>picked.Contains(x)?i:-1).Where(i=>i>=0));
        Process.Start(new ProcessStartInfo(Application.ExecutablePath,extra){Verb="runas",UseShellExecute=true});exiting=true;Close();}catch{status.Text="未获得管理员权限";}}
    void ResetAll(){foreach(var x in entries)x.Set(0);DrawModes();}
    async void Begin(){
        if(admin&&!verify)try{meter=new Meter();}catch(Exception ex){status.Text=ex.Message;}
        if(verify){
            Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),@"Microsoft\Edge\Application\msedge.exe"));
            foreach(var home in LauncherRoots())Add(Path.Combine(home,"launcher.exe"));
            Add(Convert.ToString(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamExe","")).Replace('/',Path.DirectorySeparatorChar));
        }else foreach(string path in (ReadSetting("Selected") as string[])??new string[0])Add(path);
        if(!verify)RestoreLayout();last=Meter.Clock.ElapsedMilliseconds;Refill();Tick();clock.Start();
        if(admin&&!verify&&meter!=null&&meter.listening&&Environment.GetCommandLineArgs().Contains("--steam-smart")){
            var steamApps=entries.Where(x=>String.Equals(Path.GetFileName(x.path),"steam.exe",StringComparison.OrdinalIgnoreCase)||String.Equals(Path.GetFileName(x.path),"steamwebhelper.exe",StringComparison.OrdinalIgnoreCase)).ToArray();
            if(steamApps.Length>0){
                ApplySet(steamApps,3);
                string temp=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"IPv6Tool");
                try{Directory.CreateDirectory(temp);File.WriteAllText(Path.Combine(temp,"startup.txt"),Process.GetCurrentProcess().Id+" steam smart: "+steamApps.Count(x=>x.mode==3));}catch{}
            }
        }
        if(admin&&!verify){
            var request=Environment.GetCommandLineArgs().FirstOrDefault(s=>s.StartsWith("--selection="));
            if(request!=null){
                var parts=request.Substring(12).Split(',');int m;
                if(parts.Length>=2&&Int32.TryParse(parts[0],out m)&&m>=1&&m<=3){
                    foreach(var n in parts.Skip(1)){int i;if(Int32.TryParse(n,out i)&&i>=0&&i<entries.Count)picked.Add(entries[i]);}
                    Selection();
                    if(picked.Count>0)status.Text="已保留选择，请再点一次「"+modes[m]+"」";
                }
            }
        }
        if(verify){
            try{await CheckUI();}catch(Exception error){File.WriteAllText("group-test.txt",error.ToString());Environment.Exit(8);}
        }
    }
    async void Map(){
        if(refreshing||meter==null||closed)return;
        refreshing=true;var apps=entries.ToArray();
        try{
            var d=await Task.Run(()=>{
                var found=new Dictionary<int,Meter.Counter>();
                foreach(var g in apps.GroupBy(x=>Path.GetFileNameWithoutExtension(x.path),StringComparer.OrdinalIgnoreCase))
                    foreach(var proc in Process.GetProcessesByName(g.Key))using(proc)try{
                        string path=proc.MainModule.FileName;
                        var match=g.FirstOrDefault(x=>x.path.Equals(path,StringComparison.OrdinalIgnoreCase));
                        if(match!=null)found[proc.Id]=match.c;
                    }catch{}
                return found;
            });
            if(!closed&&entries.SequenceEqual(apps))meter.targets=d;
        }catch{}finally{refreshing=false;}
    }
    void SwitchNetwork(string current){
        if(network==current)return;
        network=current;TraceLocal.Write("网络环境变化，重置节点");
        foreach(var x in entries)x.Fresh();
    }
    void Tick(){
        if(closed)return;
        CheckLights();bool active=entries.Any(x=>x.mode!=0);

        bool ok=meter!=null&&meter.listening;
        if(ok)status.Text=active?"●  监测中     ·     已设置 "+entries.Count(x=>x.mode!=0)+" 个程序":"●  监测中";
        else if(!admin)status.Text="预览模式";
        else if(meter!=null)status.Text="监测中断";
        long now=Meter.Clock.ElapsedMilliseconds;double sec=Math.Max(.2,(now-last)/1000.0);last=now;
        if(entries.Any(x=>x.mode==3)){
            try{
                if(!ok)throw new Exception("流量监测不可用");
                SwitchNetwork(Net());
                VideoCache(now);foreach(var item in entries)item.Update(now);
            }catch(Exception ex){TraceLocal.Write("回退 "+ex.GetType().Name);foreach(var item in entries)item.Fresh();status.Text="已允许 IPv4 回退 · "+ex.Message;}
        }
        Stats(sec,ok);
        Map();
    }
    [DllImport("user32.dll")]static extern uint GetDpiForSystem();
    [DllImport("user32.dll")]static extern bool SetProcessDPIAware();
    [STAThread]static void Main(string[] args){
        SetProcessDPIAware();verify=args.Contains("--verify");Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        if(!verify){
            foreach(string id in new[]{"GameIPv6","AppIPv6"}){
                if(Process.GetProcessesByName(id).Any(p=>p.SessionId==Process.GetCurrentProcess().SessionId)){
                    MessageBox.Show("请先在托盘退出旧版 IPv6 助手，再打开 IPv6 工具。");return;
                }
            }
            Migrate();
        }
        if(RequestAdmin(args))return;
        using(var mutex=new Mutex(false,"Local\\IPv6Tool"+(verify?"Test":""))){
            try{if(!mutex.WaitOne(admin?3000:0)){MessageBox.Show("IPv6 工具已在运行，请查看任务栏。");return;}}catch(AbandonedMutexException){}
            try{TraceLocal.enabled=!verify&&admin;TraceLocal.Write("启动");Application.Run(new DesktopApp());TraceLocal.Write("退出");}finally{mutex.ReleaseMutex();}
        }
    }
}
