using System;
using System.Drawing;
using System.Windows.Forms;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.IO;

partial class DesktopApp {
    Label lamp4,lamp6;
    long checkAt;
    bool checking;
    string lastNetwork;
    static async Task<bool> CanConnect(string address){
        try{
            var ip=IPAddress.Parse(address);
            using(var client=new TcpClient(ip.AddressFamily)){
                var task=client.ConnectAsync(ip,443);
                if(await Task.WhenAny(task,Task.Delay(2500))!=task)return false;
                await task;return client.Connected;
            }
        }catch{return false;}
    }
    static async Task<bool> Reach(bool six){
        return await CanConnect(six?"2400:3200::1":"223.5.5.5")||await CanConnect(six?"2606:4700:4700::1111":"1.1.1.1");
    }
    void Lamp(Label l,bool? ok){
        l.ForeColor=!ok.HasValue?muted:ok.Value?Color.FromArgb(0,128,74):Color.FromArgb(194,47,46);
        l.AccessibleName=l.Text.Substring(3)+(ok==null?" 检测中":ok.Value?" 可达":" 探测失败");
        modeHint.SetToolTip(l,l.AccessibleName+" · TCP 443 · "+DateTime.Now.ToString("HH:mm:ss")+"\n点击重新检测，结果受代理和防火墙影响");
    }
    void InitLights(){
        lamp4=Txt(this,"●  IPv4",178,20,80,36,normal,muted);
        lamp6=Txt(this,"●  IPv6",260,20,80,36,normal,muted);
        foreach(var l in new[]{lamp4,lamp6}){
            Lamp(l,null);
            l.Click+=(s,e)=>{if(!checking){checkAt=0;lastNetwork=null;CheckLights();}};
        }
    }
    async void CheckLights(){
        if(verify||closed||checking)return;
        long now=Meter.Clock.ElapsedMilliseconds;
        string current;try{current=Net();}catch{current=""; }
        if(current==lastNetwork&&now<checkAt)return;
        if(current!=lastNetwork){Lamp(lamp4,null);Lamp(lamp6,null);}
        lastNetwork=current;checking=true;
        try{
            var results=await Task.WhenAll(Reach(false),Reach(true));
            if(closed||IsDisposed)return;
            if(Net()!=current){checkAt=0;lastNetwork=null;return;}
            Lamp(lamp4,results[0]);Lamp(lamp6,results[1]);
            checkAt=Meter.Clock.ElapsedMilliseconds+60000;
        }catch{checkAt=now+15000;}
        finally{checking=false;}
    }
    sealed class Ghost:Form {
        public Ghost(){
            ShowInTaskbar=false;FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;
            AutoScaleMode=AutoScaleMode.None;BackColor=ink;Opacity=.55;
        }
        protected override bool ShowWithoutActivation{get{return true;}}
        protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x08080020;return p;}}
    }
    int marked=-1;
    string DropKey(Line source,Point screen,Button detach,out int row){
        row=-1;
        if(detach.ClientRectangle.Contains(detach.PointToClient(screen)))return source.child?"-":null;
        Point p=grid.PointToClient(screen);
        if(!grid.ClientRectangle.Contains(p)||p.Y<grid.ColumnHeadersHeight)return null;
        var hit=grid.HitTest(p.X,p.Y);
        if(hit.RowIndex<0)return hit.Type==DataGridViewHitTestType.None&&source.child?"-":null;
        var line=(Line)grid.Rows[hit.RowIndex].Tag;
        if(line.key==source.key||(!line.parent&&!line.child))return null;
        row=hit.RowIndex;return line.key;
    }
    Button detachTest;
    void WireDrag(Button detach){
        detachTest=detach;
        grid.RowPostPaint+=(s,e)=>{
            if(e.RowIndex!=marked)return;
            var r=e.RowBounds;r.Width-=2;r.Height-=2;
            using(var brush=new SolidBrush(Color.FromArgb(41,0,177,135)))e.Graphics.FillRectangle(brush,r);
            using(var pen=new Pen(green,Px(2)))e.Graphics.DrawRectangle(pen,r);
        };
        Line active=null;Point start=Point.Empty;
        grid.MouseDown+=(s,e)=>{
            var hit=grid.HitTest(e.X,e.Y);active=null;
            if(e.Button!=MouseButtons.Left||hit.RowIndex<0||hit.ColumnIndex!=0)return;
            var line=(Line)grid.Rows[hit.RowIndex].Tag;
            if(!line.parent){active=line;start=e.Location;}
        };
        Line moving=null;string result=null;
        grid.AllowDrop=detach.AllowDrop=true;
        foreach(Control c in new Control[]{grid,detach}){
            DragEventHandler over=(s,e)=>{
                int row;
                e.Effect=moving!=null&&DropKey(moving,new Point(e.X,e.Y),detach,out row)!=null?DragDropEffects.Move:DragDropEffects.None;
            };
            c.DragEnter+=over;c.DragOver+=over;
            c.DragDrop+=(s,e)=>{
                if(moving==null)return;
                int row;result=DropKey(moving,new Point(e.X,e.Y),detach,out row);
                e.Effect=result==null?DragDropEffects.None:DragDropEffects.Move;
            };
        }
        grid.MouseMove+=(s,e)=>{
            if(active==null||e.Button!=MouseButtons.Left||dragged||Math.Abs(e.X-start.X)+Math.Abs(e.Y-start.Y)<Px(6))return;
            dragged=true;moving=active;active=null;result=null;
            var item=moving;
            using(var ghost=new Ghost())
            using(var pulse=new System.Windows.Forms.Timer{Interval=16}){
                ghost.ClientSize=new Size(Px(280),Px(66));
                var title=Txt(ghost,Path.GetFileName(item.set[0].path),Px(14),Px(4),Px(252),Px(30),heavy,Color.White);
                var hint=Txt(ghost,"",Px(14),Px(32),Px(252),Px(28),small,Color.White);
                title.BackColor=hint.BackColor=Color.Transparent;
                Action frame=()=>{
                    var p=Control.MousePosition;var bounds=Screen.FromPoint(p).WorkingArea;
                    ghost.Location=new Point(p.X+ghost.Width+Px(20)>bounds.Right?p.X-ghost.Width-Px(16):p.X+Px(16),p.Y+ghost.Height+Px(20)>bounds.Bottom?p.Y-ghost.Height-Px(16):p.Y+Px(16));
                    ghost.Opacity=Math.Min(.97,ghost.Opacity+.06);
                    int row;string key=DropKey(item,p,detach,out row);
                    if(row!=marked){marked=row;grid.Invalidate();}
                    detach.BackColor=key=="-"?green:Color.White;detach.ForeColor=key=="-"?Color.White:ink;
                    ghost.BackColor=key==null?ink:green;
                    hint.Text=key==null?"拖到分组上方  ·  Esc 取消":key=="-"?"松手移出分组":"松手加入  ·  "+Title(key);
                };
                pulse.Tick+=(o,a)=>frame();
                try{
                    frame();ghost.Show(this);pulse.Start();
                    if(grid.DoDragDrop(item,DragDropEffects.Move)!=DragDropEffects.Move)result=null;
                }finally{
                    pulse.Stop();ghost.Hide();marked=-1;grid.Invalidate();moving=null;
                    detach.BackColor=Color.White;detach.ForeColor=ink;
                }
            }
            if(result!=null){string target=result;BeginInvoke(new Action(()=>MoveItems(item.set,target)));}
        };
    }
}
