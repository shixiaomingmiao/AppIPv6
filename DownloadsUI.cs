using System;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Diagnostics;
using System.Windows.Forms;
using Microsoft.Win32;

partial class DesktopApp{
    Form manager;
    Panel queue;
    Label totals,flows,blank;
    sealed class TaskRow:Panel{
        public DownloadJob job;
        public Button toggle,cancel,edit,open;
        public TaskRow(){DoubleBuffered=true;BackColor=Color.White;}
    }
    TaskRow MakeRow(DownloadJob j){
        var row=new TaskRow{job=j,Height=Px(121),Width=queue.ClientSize.Width};
        row.Paint+=(s,e)=>DrawJob(j,e.Graphics,row.ClientRectangle);
        Func<string,int,int,Action,Button> button=(label,right,width,click)=>{
            var b=Btn(row,label,0,0,width,click);
            b.SetBounds(row.Width-Px(right),Px(79),Px(width),Px(32));
            b.Anchor=AnchorStyles.Top|AnchorStyles.Right;b.Font=small;
            b.FlatAppearance.MouseOverBackColor=Color.FromArgb(229,241,243);
            b.FlatAppearance.MouseDownBackColor=Color.FromArgb(217,234,237);
            return b;
        };
        row.open=button("打开目录",392,88,()=>{
            if(Directory.Exists(j.Folder))Process.Start("explorer.exe","\""+j.Folder+"\"");
            else MessageBox.Show(manager,"保存目录已不存在。");
        });
        row.edit=button("模式与限速",300,98,()=>EditDownload(j));
        row.cancel=button("取消下载",198,88,()=>RemoveJob(j));row.cancel.ForeColor=Color.Firebrick;
        row.toggle=button("暂停",104,86,()=>ToggleJob(j));
        row.toggle.BackColor=green;row.toggle.ForeColor=Color.White;
        row.toggle.FlatAppearance.MouseOverBackColor=Color.FromArgb(0,92,85);
        row.toggle.FlatAppearance.MouseDownBackColor=Color.FromArgb(0,76,70);
        return row;
    }
    void FitRows(){
        foreach(TaskRow r in queue.Controls)r.Width=queue.ClientSize.Width;
    }
    int filter;
    static string Amount(long size){return size<0?"未知":SizeText(size);}
    static string Speed(long n){return SizeText(n)+"/s";}
    static string FolderText(string path){return path.TrimEnd('\\','/')+"\\";}
    public static string RemainingTime(long seconds){
        if(seconds<60)return seconds+" 秒";
        if(seconds<3600)return seconds/60+" 分"+(seconds%60==0?"":" "+seconds%60+" 秒");
        if(seconds<86400)return seconds/3600+" 小时"+(seconds/60%60==0?"":" "+seconds/60%60+" 分");
        return seconds/86400+" 天"+(seconds/3600%24==0?"":" "+seconds/3600%24+" 小时");
    }
    static string ProgressText(long done,long size){
        return Amount(done)+" / "+Amount(size)+(size<=0?"":"   "+Math.Min(100,100.0*done/size).ToString("0.0")+"%");
    }
    void RefreshDownloads(){
        if(manager==null||!manager.Visible)return;
        var list=jobs.Where(j=>filter==0||(filter==1?!j.Ended:j.Ended)).ToArray();
        if(!list.SequenceEqual(queue.Controls.Cast<TaskRow>().Select(r=>r.job))){
            int scroll=-queue.AutoScrollPosition.Y;
            queue.SuspendLayout();queue.AutoScrollPosition=Point.Empty;
            var rows=queue.Controls.Cast<TaskRow>().ToDictionary(r=>r.job);
            foreach(var r in rows.Values.Where(r=>!list.Contains(r.job)))r.Dispose();
            int top=0;
            foreach(var job in list){
                TaskRow row;
                if(!rows.TryGetValue(job,out row)){row=MakeRow(job);queue.Controls.Add(row);}
                row.Location=new Point(0,top);top+=row.Height+Px(2);
            }
            queue.ResumeLayout(true);FitRows();queue.AutoScrollPosition=new Point(0,scroll);
        }
        foreach(TaskRow row in queue.Controls){
            var j=row.job;
            bool busy=j.Work!=null&&j.Stop.IsCancellationRequested;
            row.toggle.Visible=row.edit.Visible=!j.Ended;
            row.toggle.Enabled=row.cancel.Enabled=row.edit.Enabled=!busy;
            row.toggle.Text=busy?"暂停中":j.Active?"暂停":j.State=="需重下"?"重新下载":j.State=="失败"?"重试":"继续";
            row.cancel.Text=j.Ended?"移除记录":"取消下载";
            row.cancel.Left=row.Width-Px(j.Ended?106:198);
            row.open.Left=row.Width-Px(j.Ended?198:392);
            row.Invalidate();
        }
        blank.Visible=list.Length==0;
        blank.Text=filter==0?"还没有下载任务，点击「新建下载」添加链接。":"没有符合条件的任务";
        totals.Text=list.Length+" 个任务    "+ProgressText(list.Sum(j=>j.Done),list.Any(j=>j.Total<0)?-1:list.Sum(j=>j.Total));
        flows.Text="IPv4   "+Speed(list.Sum(j=>j.Rate4))+"  ·  "+SizeText(list.Sum(j=>j.V4))+"      IPv6   "+Speed(list.Sum(j=>j.Rate6))+"  ·  "+SizeText(list.Sum(j=>j.V6));
        queue.Invalidate();
    }
    void DrawJob(DownloadJob j,Graphics g,Rectangle r){
        int w=(int)(r.Width/scale);
        Action<string,int,int,int,Font,Color> draw=(str,x,y,width,font,color)=>TextRenderer.DrawText(g,str,font,
            new Rectangle(r.Left+Px(x),r.Top+Px(y),Px(width),Px(24)),color,TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter);
        g.DrawIcon(SystemIcons.Application,new Rectangle(r.Left+Px(18),r.Top+Px(12),Px(16),Px(16)));
        draw(j.Name,40,8,w-520,heavy,ink);
        draw(modes[j.Mode]+(j.Limit>0?" · "+Speed(j.Limit*1024L):""),w-297,8,191,small,muted);
        draw(j.State,w-100,8,96,heavy,j.State=="失败"||j.State=="需重下"?Color.Firebrick:green);
        draw(ProgressText(j.Done,j.Total),16,35,w-472,small,ink);
        draw("IPv4   "+Speed(j.Rate4)+"  ·  "+SizeText(j.V4),w-460,35,218,small,muted);
        draw("IPv6   "+Speed(j.Rate6)+"  ·  "+SizeText(j.V6),w-235,35,222,small,green);
        var bar=new Rectangle(r.Left+Px(18),r.Top+Px(65),r.Width-Px(36),Px(4));
        g.FillRectangle(Brushes.Gainsboro,bar);
        bar.Width=(int)(bar.Width*(j.Ended?1:j.Total<=0?0:Math.Min(1,(double)j.Done/j.Total)));
        using(var b=new SolidBrush(green))g.FillRectangle(b,bar);
        draw(j.Note==""?FolderText(j.Folder):j.Note,16,83,w-415,small,j.Note==""?muted:Color.Firebrick);
        if(j.Idle>=10)draw("等待数据…",w-474,8,172,small,muted);
        else if(j.Eta>0&&j.Total>j.Done)draw("剩余约 "+RemainingTime(j.Eta),w-474,8,172,small,muted);
        g.DrawLine(Pens.WhiteSmoke,r.Left,r.Bottom-1,r.Right,r.Bottom-1);
    }
    void ToggleJob(DownloadJob j){
        if(j==null||j.Ended)return;
        if(j.Active){
            if(j.Work!=null)j.Stop.Cancel();else j.State="已暂停";
        }else{
            if(j.State=="需重下"||j.Done>0&&String.IsNullOrEmpty(j.Tag)){
                if(MessageBox.Show(manager,"服务器未提供可靠的续传信息，或文件已变化。\n要丢弃已有片段，从头下载吗？","无法安全续传",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                if(!Discard(j))return;
                j.Done=0;j.Total=-1;j.Tag=j.FinalUrl=null;
            }
            j.Note="";j.State="排队中";
        }
        SaveQueue();RefreshDownloads();
    }
    bool Discard(DownloadJob j){
        try{File.Delete(j.Part);return true;}
        catch{MessageBox.Show(manager,"无法清理临时文件。请检查文件占用和目录权限。");return false;}
    }
    async void RemoveJob(DownloadJob j){
        if(j==null)return;
        if(!j.Ended){
            if(MessageBox.Show(manager,"取消下载并删除已下载的临时片段？","取消下载",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
            if(j.Work!=null){var work=j.Work;j.Stop.Cancel();await work;if(j.Work!=null)Pump();}
            if(j.Active||!j.Ended&&!Discard(j))return;
        }
        jobs.Remove(j);SaveQueue();RefreshDownloads();
    }
    void Download(){
        if(manager!=null){
            manager.Show();if(manager.WindowState==FormWindowState.Minimized)manager.WindowState=FormWindowState.Normal;
            manager.Activate();RefreshDownloads();return;
        }
        var f=manager=new Form{Text="文件下载 · IPv6 工具",Icon=Icon,Font=normal,BackColor=paper,AutoScaleMode=AutoScaleMode.None,
            StartPosition=FormStartPosition.CenterScreen,ClientSize=new Size(910,575)};
        f.SuspendLayout();
        var tabs=new Button[3];
        Action<int> choose=i=>{
            filter=i;
            for(int k=0;k<3;k++){tabs[k].BackColor=k==i?green:Color.White;tabs[k].ForeColor=k==i?Color.White:ink;}
            RefreshDownloads();
        };
        for(int i=0;i<3;i++){int k=i;tabs[i]=Btn(f,new[]{"全部","未完成","已完成"}[i],20+i*89,18,86,()=>choose(k));}
        Btn(f,"设置",634,18,116,DownloadSettings).Anchor=AnchorStyles.Top|AnchorStyles.Right;
        Btn(f,"＋ 新建下载",762,18,128,()=>{EditDownload(null);choose(0);},true).Anchor=AnchorStyles.Top|AnchorStyles.Right;
        totals=Txt(f,"",18,67,358,32,normal,ink);
        flows=Txt(f,"",380,67,512,32,small,green);flows.TextAlign=ContentAlignment.MiddleRight;flows.Anchor=AnchorStyles.Top|AnchorStyles.Right;
        queue=new Panel{AutoScroll=true,BackColor=paper};
        queue.SetBounds(20,108,870,447);queue.Anchor=AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right;
        f.Controls.Add(queue);queue.ClientSizeChanged+=(s,e)=>FitRows();
        blank=Txt(f,"",40,180,812,60,normal,muted);blank.BackColor=Color.White;blank.TextAlign=ContentAlignment.MiddleCenter;blank.BringToFront();
        blank.BackColor=paper;blank.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top;
        f.ResumeLayout(false);f.Scale(new SizeF(scale,scale));
        f.MinimumSize=f.Size;
        f.FormClosing+=(s,e)=>{
            if(e.CloseReason!=CloseReason.UserClosing)return;
            e.Cancel=true;
            if(jobs.Any(j=>j.Active)){
                var a=MessageBox.Show(f,"是否暂停所有下载？\n选择“否”将在后台继续下载。","关闭下载窗口",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2);
                if(a==DialogResult.Cancel)return;
                if(a==DialogResult.Yes){PauseAll();SaveQueue();}
            }
            f.Hide();
        };
        if(verify)jobs.Add(new DownloadJob{Name="Example.zip",Folder=directory,Mode=2,State="下载中",Total=100000000,Done=36000000,V6=36000000,Rate6=2676,Eta=23918});
        if(verify){
            jobs.Add(new DownloadJob{Name="游戏更新包_2026_高清资源与语音文件_很长的文件名_12345678901234567890.zip",Folder=directory,State="已暂停",Total=900000000,Done=20000000,V4=20000000});
            jobs.Add(new DownloadJob{Name="Documents.pdf",Folder=directory,State="已完成",Total=640000,Done=640000,V6=640000,Finished=DateTime.UtcNow});
        }
        f.Show();choose(0);
        if(verify){
            using(var bmp=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(bmp,new Rectangle(Point.Empty,f.Size));bmp.Save("queue-test.png");}
            f.Width+=Px(150);choose(2);choose(0);
            if(queue.Controls.Count!=3||queue.Controls.Cast<TaskRow>().Any(row=>row.cancel.Right>row.Width))throw new Exception("download row layout");
            ShowSpeed(true,12400000);
            using(var bmp=new Bitmap(downloadButton.Width,downloadButton.Height)){downloadButton.DrawToBitmap(bmp,downloadButton.ClientRectangle);bmp.Save("speed-test.png");}
            ShowSpeed(false,0);
            EditDownload(null);DownloadSettings();jobs.Clear();f.Dispose();manager=null;
        }
    }
    ComboBox Choice(Form f,int x,int y,int width,string[] names,int index){
        var c=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
        c.Items.AddRange(names);c.SelectedIndex=index;c.SetBounds(x,y,width,39);f.Controls.Add(c);return c;
    }
    TextBox Destination(Form f,int y){
        var t=new TextBox{Text=FolderText(directory)};
        t.SetBounds(24,y,466,39);f.Controls.Add(t);
        Btn(f,"浏览…",500,y,96,()=>{
            using(var b=new FolderBrowserDialog{SelectedPath=t.Text,Description="选择保存目录"}){
                if(b.ShowDialog(f)==DialogResult.OK)t.Text=FolderText(b.SelectedPath);
            }
        });return t;
    }
    static string LocalFolder(string input){
        string path=input.Trim();
        if(!System.Text.RegularExpressions.Regex.IsMatch(path,@"^[A-Za-z]:[\\/]"))throw new IOException("请选择本地文件夹。");
        path=Path.GetFullPath(path);
        if(new DriveInfo(Path.GetPathRoot(path)).DriveType==DriveType.Network)throw new IOException("请选择本地磁盘。");
        return FolderText(Directory.CreateDirectory(path).FullName);
    }
    Func<int> LimitField(Form f,int y,int value){
        bool mb=value>0&&value%1024==0;
        var t=new TextBox{Text=value==0?"":(mb?value/1024:value).ToString(),Tag="不限速"};
        t.SetBounds(338,y,141,39);f.Controls.Add(t);
        var unit=Choice(f,489,y,107,new[]{"KB/s","MB/s"},mb?1:0);
        return ()=>{
            if(String.IsNullOrWhiteSpace(t.Text))return 0;
            double n;
            if(!double.TryParse(t.Text,out n)||!(n>=0))throw new IOException("请输入有效限速值。");
            n*=unit.SelectedIndex==1?1024:1;
            if(n>1048576||n>0&&n<1)throw new IOException("限速范围为 1 KB/s 至 1024 MB/s。");
            return (int)Math.Round(n);
        };
    }
    void EditDownload(DownloadJob j){
        bool add=j==null;
        using(var f=Popup(add?"新建下载":"任务设置",620,add?450:194)){
            TextBox links=null,folder=null;
            if(add){
                Txt(f,"下载链接",22,12,124,34,heavy,ink);
                Txt(f,"每行一条 HTTP 或 HTTPS 直链",148,12,410,34,small,muted);
                var panel=new Panel{BackColor=Color.White,Padding=new Padding(10)};
                panel.SetBounds(24,50,572,108);f.Controls.Add(panel);
                links=new TextBox{Multiline=true,Dock=DockStyle.Fill,BorderStyle=BorderStyle.None,AcceptsReturn=true,ScrollBars=ScrollBars.Vertical,Font=normal};
                panel.Controls.Add(links);
                Txt(f,"保存到",22,171,200,32,heavy,ink);folder=Destination(f,207);
            }else Txt(f,j.Name,22,6,572,31,heavy,ink);
            int y=add?294:68;
            Txt(f,"下载模式",22,y-36,250,32,normal,ink);
            Txt(f,"每个文件限速",337,y-36,260,32,normal,ink);
            var mode=Choice(f,24,y,288,modes.Take(3).ToArray(),add?defaultMode:j.Mode);
            if(!add&&j.Work!=null)mode.Enabled=false;
            var limit=LimitField(f,y,add?0:j.Limit);
            if(add)Txt(f,"文件名自动获取，重名时添加序号。仅 IPv6 失败时不会切换到 IPv4。",22,340,580,34,small,muted);
            int bottom=add?388:132;
            f.CancelButton=Btn(f,"取消",350,bottom,104,()=>f.Close());
            Btn(f,add?"开始下载":"保存",466,bottom,130,()=>{
                try{
                    int cap=limit(),m=mode.SelectedIndex;
                    if(add){
                        var pending=links.Lines.Select(x=>x.Trim()).Where(x=>x.Length!=0).Distinct().Select(url=>
                            new DownloadJob{Url=url,Name=DownloadJob.FileTitle(DownloadJob.Validate(url,m),null),Mode=m,Limit=cap}).ToList();
                        if(pending.Count==0)throw new IOException("请填写下载链接。");
                        string path=LocalFolder(folder.Text);
                        foreach(var item in pending)item.Folder=path;
                        jobs.AddRange(pending);
                    }else{
                        if(!j.Ended&&jobs.Contains(j)){
                            if(j.Work==null){DownloadJob.Validate(j.Url,m);j.Mode=m;}
                            j.Limit=cap;
                        }
                    }
                    SaveQueue();f.Close();
                }catch(Exception ex){MessageBox.Show(f,ex.Message,"请检查下载信息");}
            },true);
            ShowPopup(f,"download",manager);
        }
    }
    void DownloadSettings(){PreferencesPage(2,manager);}
    Func<Action> DownloadFields(Form f){
            Txt(f,"默认保存目录",22,12,500,32,heavy,ink);
            var dir=Destination(f,49);
            Txt(f,"默认下载模式",22,101,240,32,normal,ink);Txt(f,"总限速",337,101,210,32,normal,ink);
            var mode=Choice(f,24,137,288,modes.Take(3).ToArray(),defaultMode);
            var cap=LimitField(f,137,DownloadJob.Global);
            Txt(f,"同时下载",22,196,166,30,normal,ink);Txt(f,"失败重试",221,196,170,30,normal,ink);Txt(f,"完成记录保留",418,196,180,30,normal,ink);
            var count=Choice(f,24,231,174,Enumerable.Range(1,8).Select(i=>i+" 个").ToArray(),parallel-1);
            var retry=Choice(f,222,231,174,Enumerable.Range(0,6).Select(i=>i+" 次").ToArray(),retries);
            int[] times={1,7,30,90};
            var history=Choice(f,420,231,176,times.Select(i=>i+" 天").ToArray(),Array.IndexOf(times,days));
            var alert=new CheckBox{Text="下载完成后通知",Checked=notify,ForeColor=ink};
            var auto=new CheckBox{Text="启动时继续上次意外中断的任务（手动暂停的任务保持暂停）",Checked=resumeLogin,ForeColor=ink};
            alert.SetBounds(25,288,520,34);auto.SetBounds(25,328,569,34);f.Controls.AddRange(new Control[]{alert,auto});
            return ()=>{
                int speed=cap();
                string path=dir.Text==FolderText(directory)?directory:LocalFolder(dir.Text);
                return ()=>{
                    directory=path;DownloadJob.Global=speed;
                    parallel=count.SelectedIndex+1;retries=retry.SelectedIndex;days=times[history.SelectedIndex];
                    defaultMode=mode.SelectedIndex;notify=alert.Checked;resumeLogin=auto.Checked;
                    Registry.SetValue(Settings,"Folder",directory);Registry.SetValue(Settings,"Speed",speed);
                    Registry.SetValue(Settings,"Parallel",parallel);Registry.SetValue(Settings,"Retries",retries);
                    Registry.SetValue(Settings,"Days",days);Registry.SetValue(Settings,"DownloadMode",defaultMode);
                    Registry.SetValue(Settings,"Silent",notify?0:1);Registry.SetValue(Settings,"Resume",resumeLogin?1:0);
                };
            };
    }
}
