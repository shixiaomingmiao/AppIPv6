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
        object value=Registry.GetValue(Settings,key,0);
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
    void Preferences(){
        using(var f=Popup("设置",470,330)){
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
            combo.SetBounds(219,162,226,38);f.Controls.Add(combo);
            Txt(f,"仅用于新添加的程序。已有程序保留各自的设置。",24,208,424,34,small,muted);
            f.CancelButton=Btn(f,"取消",201,266,112,()=>f.Close());
            f.AcceptButton=Btn(f,"保存",325,266,120,()=>{
                try{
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
                    f.Close();
                }catch(Exception ex){MessageBox.Show(f,ex.Message,"保存失败");}
            },true);
            ShowPopup(f,"settings");
        }
    }
    void ShowPopup(Form f,string id){
        f.Scale(new SizeF(scale,scale));StyleDialog(f);
        if(verify)f.Shown+=(s,e)=>f.BeginInvoke(new Action(()=>{
            using(var bmp=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(bmp,new Rectangle(Point.Empty,f.Size));bmp.Save(id+"-test.png");}
            foreach(var frame in f.Controls.OfType<FieldFrame>())frame.VerifyChoice(id);
            f.Close();
        }));
        f.ShowDialog(this);
    }
}
