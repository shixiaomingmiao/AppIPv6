using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Win32;
using System.Diagnostics;

partial class DesktopApp{
    const string LoginKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    static string LoginName{get{return Path.GetFileNameWithoutExtension(Application.ExecutablePath);}}
    static string LoginCommand{get{return "\""+Application.ExecutablePath+"\" --login";}}
    static int Option(string key,int max){
        object value=ReadSetting(key);
        return value is int&&(int)value>=0&&(int)value<=max?(int)value:0;
    }
    static bool RequestAdmin(string[] args){
        if(admin||verify||Option("RunAdmin",1)==0)return false;
        try{
            Process.Start(new ProcessStartInfo(Application.ExecutablePath,args.Contains("--login")?"--login":""){
                UseShellExecute=true,Verb="runas",WorkingDirectory=Application.StartupPath
            });
            return true;
        }catch(System.ComponentModel.Win32Exception){return false;}
    }
    void AddChosen(System.Collections.Generic.IEnumerable<string> paths){
        int start=entries.Count;
        foreach(string p in paths)Add(p);
        Entry[] added=entries.Skip(start).ToArray();
        int mode=verify?0:Option("DefaultMode",3);
        if(mode!=0&&added.Length>0){
            if(admin)ApplySet(added,mode);
            else foreach(var x in added)desired[x.path]=mode;
        }
        Save();Refill();
    }
    static Form Popup(string title,int width,int height){
        return new Form{Text=title,Font=normal,BackColor=paper,AutoScaleMode=AutoScaleMode.None,
            ClientSize=new Size(width,height),StartPosition=FormStartPosition.CenterParent,
            FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false};
    }
    bool background,exiting;
    void RestoreWindow(){
        if(!Enabled){foreach(Form f in OwnedForms)if(f.Visible)f.Activate();return;}
        Show();if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        Activate();BringToFront();
    }
    NotifyIcon trayIcon; void InitTray(){
        background=Option("Background",1)==1;
        var menu=new ContextMenuStrip{Font=normal,Renderer=new MenuSkin(),ShowImageMargin=false,ShowCheckMargin=false};
        menu.Items.Add("打开主窗口",null,(s,e)=>RestoreWindow());
        var settings=menu.Items.Add("设置",null,(s,e)=>{RestoreWindow();if(Enabled)Preferences();});
        menu.Items.Add(new ToolStripSeparator());
        var quit=menu.Items.Add("退出程序",null,(s,e)=>{exiting=true;Close();});
        int width=menu.Items.OfType<ToolStripMenuItem>().Max(item=>TextRenderer.MeasureText(item.Text,normal).Width)+Px(38);
        foreach(var item in menu.Items.OfType<ToolStripMenuItem>()){
            item.AutoSize=false;item.Size=new Size(width,Px(33));
        }
        if(verify){
            menu.Show(this,new Point(30,30));
            using(var bmp=new Bitmap(menu.Width,menu.Height)){
                menu.DrawToBitmap(bmp,menu.ClientRectangle);bmp.Save("tray-test.png");
            }
            menu.Close();
        }
        menu.Opening+=(s,e)=>settings.Enabled=quit.Enabled=Enabled;
        var tray=trayIcon=new NotifyIcon{Icon=Icon,Text=Text+(admin?" · 管理员":" · 预览"),ContextMenuStrip=menu,Visible=true};
        tray.MouseClick+=(s,e)=>{if(e.Button==MouseButtons.Left)RestoreWindow();};
        FormClosed+=(s,e)=>{tray.Visible=false;tray.Dispose();menu.Dispose();};
    }
    static Preference.Policy LoadPolicy(){
        var p=new Preference.Policy();
        p.retry=Option("SmartRetry",1)==1;p.force=Option("SmartForce",1)==1;
        for(int i=0;i<p.values.Length;i++){
            p.Load(i,ReadSetting(p.keys[i]));
        }
        return p;
    }
    void Preferences(){PreferencesPage(0,this);}
    void PreferencesPage(int initial,Form owner){
        using(var f=Popup("设置",620,516)){
            var pages=new Panel[3];
            Action<int,int> collect=(index,offset)=>{
                var panel=pages[index]=new Panel{BackColor=paper};
                panel.SetBounds(0,65,620,380);
                foreach(Control c in f.Controls.Cast<Control>().ToArray()){
                    c.Top+=offset;panel.Controls.Add(c);
                }
            };
            Txt(f,"启动",24,13,360,32,heavy,ink);
            var login=new CheckBox{Text="开机自启动",ForeColor=ink};
            login.SetBounds(25,51,410,30);f.Controls.Add(login);
            string original=Registry.GetValue(@"HKEY_CURRENT_USER\"+LoginKey,LoginName,null) as string;
            login.Checked=String.Equals(original,LoginCommand,StringComparison.OrdinalIgnoreCase);
            var elevate=new CheckBox{Text="默认以管理员权限打开",ForeColor=ink,Checked=Option("RunAdmin",1)==1};
            elevate.SetBounds(25,86,410,30);f.Controls.Add(elevate);
            Txt(f,"下次启动时生效。取消 Windows 授权后进入预览模式。",24,118,426,28,small,muted);
            Txt(f,"默认连接方式",24,163,176,36,heavy,ink);
            var combo=new ComboBox{Font=normal,DropDownStyle=ComboBoxStyle.DropDownList};
            combo.Items.AddRange(modes);combo.SelectedIndex=Option("DefaultMode",3);
            combo.SetBounds(260,162,253,38);f.Controls.Add(combo);
            Txt(f,"仅用于新添加的程序。已有程序保留各自的设置。",24,208,424,34,small,muted);
            Txt(f,"关闭窗口时",24,251,195,36,heavy,ink);
            var exit=new RadioButton{Text="退出程序",Appearance=Appearance.Button,TextAlign=ContentAlignment.MiddleCenter,FlatStyle=FlatStyle.Flat};
            var hide=new RadioButton{Text="后台运行",Appearance=Appearance.Button,TextAlign=ContentAlignment.MiddleCenter,FlatStyle=FlatStyle.Flat};
            int x=260;
            foreach(var r in new[]{exit,hide}){
                r.SetBounds(x,250,127,38);x+=126;r.FlatAppearance.BorderColor=green;
                r.FlatAppearance.CheckedBackColor=green;
                r.CheckedChanged+=(s,e)=>{r.ForeColor=r.Checked?Color.White:green;r.BackColor=r.Checked?green:Color.White;};
                r.ForeColor=green;r.BackColor=Color.White;f.Controls.Add(r);
            }
            hide.Checked=background;exit.Checked=!background;
            collect(0,10);
            var p=LoadPolicy();
            var retry=new CheckBox{Text="智能模式 · IPv4 下载期间重试 IPv6",Checked=p.retry,ForeColor=ink};
            var force=new CheckBox{Text="智能模式 · 下载强制使用 IPv6",Checked=p.force,ForeColor=ink};
            retry.SetBounds(25,302,480,30);force.SetBounds(25,384,480,30);
            f.Controls.AddRange(new Control[]{retry,force});
            var fields=new TextBox[5];
            int[] left={65,249,25,174,356};
            for(int i=0;i<5;i++){
                var box=fields[i]=new TextBox{MaxLength=5,Text=p.values[i]==0?"":p.values[i].ToString(),TextAlign=HorizontalAlignment.Center};
                box.SetBounds(left[i],i<2?336:419,i==3?94:76,32);f.Controls.Add(box);
            }
            Txt(f,"每",25,337,38,33,normal,ink);
            Txt(f,"秒  或累计",149,337,100,33,small,ink);
            Txt(f,"MiB 后重试",337,337,170,33,small,ink);
            Txt(f,"秒内均速",107,420,67,33,small,ink);
            Txt(f,"KiB/s 或",274,420,81,33,small,ink);
            Txt(f,"MiB",440,420,70,33,small,ink);
            Action sync=()=>{for(int i=0;i<5;i++)fields[i].Enabled=i<2?retry.Checked:force.Checked;};
            retry.CheckedChanged+=(s,e)=>sync();force.CheckedChanged+=(s,e)=>sync();sync();
            Txt(f,"速度和流量留空表示不限制该项，两个秒数必填。",24,460,495,24,small,muted);
            Txt(f,"强制模式会阻断命中节点的 IPv4，可能中断下载或同节点登录。",24,484,495,24,small,muted);
            collect(1,-278);
            var prepareDownload=DownloadFields(f);
            collect(2,0);
            var tabs=new Button[3];
            Action<int> select=i=>{
                for(int k=0;k<3;k++){
                    pages[k].Visible=k==i;
                    tabs[k].BackColor=k==i?green:Color.White;
                    tabs[k].ForeColor=k==i?Color.White:ink;
                }
            };
            for(int i=0;i<3;i++){
                int k=i;
                f.Controls.Add(pages[i]);
                tabs[i]=Btn(f,new[]{"常规","智能切换","文件下载"}[i],24+i*122,17,118,()=>select(k));
                tabs[i].Tag="settingsTab";
            }
            select(initial);
            f.CancelButton=Btn(f,"取消",350,454,112,()=>f.Close());
            f.AcceptButton=Btn(f,"保存",476,454,120,()=>{
                try{
                    for(int i=0;i<5;i++){
                        int v;
                        if(Preference.Policy.Optional(i)&&String.IsNullOrWhiteSpace(fields[i].Text)){p.values[i]=0;continue;}
                        if(!fields[i].Enabled)continue;
                        if(!int.TryParse(fields[i].Text,out v)||v<p.min[i]||v>p.max[i]){
                            MessageBox.Show(f,"请输入 "+p.min[i]+" 到 "+p.max[i]+" 之间的整数。","参数范围");
                            select(1);fields[i].Focus();fields[i].SelectAll();return;
                        }
                        p.values[i]=v;
                    }
                    Action saveDownload;
                    try{saveDownload=prepareDownload();}catch{select(2);throw;}
                    using(var run=Registry.CurrentUser.CreateSubKey(LoginKey)){
                        string current=run.GetValue(LoginName) as string;
                        if(login.Checked){
                            if(current!=null&&!String.Equals(current,LoginCommand,StringComparison.OrdinalIgnoreCase))
                                throw new IOException("已有同名启动项，未覆盖。");
                            run.SetValue(LoginName,LoginCommand);
                        }else if(String.Equals(current,LoginCommand,StringComparison.OrdinalIgnoreCase))run.DeleteValue(LoginName,false);
                    }
                    Registry.SetValue(Settings,"RunAdmin",elevate.Checked?1:0);
                    Registry.SetValue(Settings,"DefaultMode",combo.SelectedIndex);
                    Registry.SetValue(Settings,"Background",hide.Checked?1:0);
                    Registry.SetValue(Settings,"SmartRetry",retry.Checked?1:0);
                    Registry.SetValue(Settings,"SmartForce",force.Checked?1:0);
                    for(int i=0;i<5;i++)Registry.SetValue(Settings,p.keys[i],p.values[i]);
                    saveDownload();
                    background=hide.Checked;
                    var next=LoadPolicy();
                    if(!Preference.policy.Same(next)){
                        Preference.policy=next;
                        foreach(var item in entries)item.Fresh();
                    }
                    f.Close();
                }catch(Exception ex){MessageBox.Show(f,ex.Message,"保存失败");}
            },true);
            f.Scale(new SizeF(scale,scale));StyleDialog(f);
            foreach(var page in pages)StyleDialog(page);
            if(verify)f.Shown+=(s,e)=>f.BeginInvoke(new Action(()=>{
                for(int i=0;i<3;i++){
                    select(i);f.Refresh();
                    string id=new[]{"settings","smart-settings","download-settings"}[i];
                    using(var bmp=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(bmp,new Rectangle(Point.Empty,f.Size));bmp.Save(id+"-test.png");}
                    foreach(var frame in pages[i].Controls.OfType<FieldFrame>())frame.VerifyChoice(id);
                }
                f.Close();
            }));
            f.ShowDialog(owner);
        }
    }
    void ShowPopup(Form f,string id,Form owner=null){
        f.Scale(new SizeF(scale,scale));StyleDialog(f);
        if(verify)f.Shown+=(s,e)=>f.BeginInvoke(new Action(()=>{
            using(var bmp=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(bmp,new Rectangle(Point.Empty,f.Size));bmp.Save(id+"-test.png");}
            foreach(var frame in f.Controls.OfType<FieldFrame>())frame.VerifyChoice(id);
            f.Close();
        }));
        f.ShowDialog(owner??this);
    }
}
