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
        if(detach.Visible&&detach.ClientRectangle.Contains(detach.PointToClient(screen)))return source.child?"-":null;
        Point p=grid.PointToClient(screen);
        if(!grid.ClientRectangle.Contains(p)||p.Y<grid.ColumnHeadersHeight)return null;
        var hit=grid.HitTest(p.X,p.Y);
        if(hit.RowIndex<0)return hit.Type==DataGridViewHitTestType.None&&source.child?"-":null;
        var line=(Line)grid.Rows[hit.RowIndex].Tag;
        if(line.key==source.key||(!line.parent&&!line.child))return null;
        row=hit.RowIndex;return line.key;
    }
    int markerEdge;
    string DragTarget(Line source,Point screen,Button detach,out int row,out int edge){
        edge=0;
        string fallback=DropKey(source,screen,detach,out row);
        if(fallback=="-")return fallback;
        var p=grid.PointToClient(screen);
        var hit=grid.HitTest(p.X,p.Y);
        if(hit.RowIndex<0){
            if(!source.child&&hit.Type==DataGridViewHitTestType.None&&grid.ClientRectangle.Contains(p)&&p.Y>grid.ColumnHeadersHeight&&grid.Rows.Count>0){
                row=grid.Rows.Count-1;edge=1;return "";
            }
            return null;
        }
        int index=hit.RowIndex;
        var target=(Line)grid.Rows[index].Tag;
        var bounds=grid.GetRowDisplayRectangle(index,false);
        int y=p.Y-bounds.Top;
        if(source.child){
            if(!target.child||target.key!=source.key)return fallback;
            if(target.set[0]==source.set[0])return null;
        }else{
            if(source.key==target.key)return null;
            if(!source.parent&&(target.parent||target.child)&&y>=bounds.Height/4&&y<bounds.Height*3/4)return fallback;
        }
        edge=y<bounds.Height/2?-1:1;
        if(!source.child){
            while(edge<0&&index>0&&((Line)grid.Rows[index].Tag).child)index--;
            while(edge>0&&index+1<grid.Rows.Count&&((Line)grid.Rows[index+1].Tag).child)index++;
        }
        row=index;return "";
    }
    sealed class DragInput:IMessageFilter {
        public Action<int> wheel;
        public Action<bool> finish;
        public bool PreFilterMessage(ref Message m){
            if(m.Msg==0x20A){wheel((short)(m.WParam.ToInt64()>>16));return true;}
            if(m.Msg==0x100&&m.WParam.ToInt64()==27){finish(false);return true;}
            if(m.Msg==0x202)finish(true);
            if(m.Msg==0x204)finish(false);
            return m.Msg==0x200;
        }
    }
    int wheelRemainder;
    void ScrollDrag(int delta){
        wheelRemainder+=delta;
        int steps=wheelRemainder/120;wheelRemainder%=120;
        int top=grid.FirstDisplayedScrollingRowIndex;
        if(top<0||steps==0||grid.DisplayedRowCount(false)>=grid.Rows.Count)return;
        int lines=SystemInformation.MouseWheelScrollLines;
        if(lines<0)lines=Math.Max(1,grid.DisplayedRowCount(false)-1);
        grid.FirstDisplayedScrollingRowIndex=Math.Max(0,Math.Min(grid.Rows.Count-1,top-steps*lines));
    }
    Button detachTest;
    void WireDrag(Button detach){
        detachTest=detach;
        grid.RowPostPaint+=(s,e)=>{
            if(e.RowIndex!=marked)return;
            var r=e.RowBounds;r.Width-=2;r.Height-=2;
            if(markerEdge!=0){
                int y=markerEdge<0?r.Top+1:r.Bottom-1;
                using(var pen=new Pen(green,Px(3)))e.Graphics.DrawLine(pen,r.Left+Px(5),y,r.Right-Px(5),y);
                return;
            }
            using(var brush=new SolidBrush(Color.FromArgb(41,0,177,135)))e.Graphics.FillRectangle(brush,r);
            using(var pen=new Pen(green,Px(2)))e.Graphics.DrawRectangle(pen,r);
        };
        Line active=null;Point start=Point.Empty;
        grid.MouseDown+=(s,e)=>{
            var hit=grid.HitTest(e.X,e.Y);active=null;
            if(e.Button!=MouseButtons.Left||hit.RowIndex<0||hit.ColumnIndex!=0)return;
            var line=(Line)grid.Rows[hit.RowIndex].Tag;
            active=line;start=e.Location;
        };
        var pulse=new System.Windows.Forms.Timer{Interval=16};
        Ghost ghost=null;Line moving=null;Label hint=null;
        var input=new DragInput();
        int edgeTicks=0;
        Action frame=()=>{
            if(moving==null)return;
            var item=moving;
            var p=Control.MousePosition;var local=grid.PointToClient(p);
            int direction=local.Y<grid.ColumnHeadersHeight+Px(16)?1:local.Y>grid.Height-Px(18)?-1:0;
            if(!grid.ClientRectangle.Contains(local)||direction==0)edgeTicks=0;
            else if(++edgeTicks>=14){
                edgeTicks=0;
                int top=grid.FirstDisplayedScrollingRowIndex;
                if(top>=0&&grid.DisplayedRowCount(false)<grid.Rows.Count)
                    grid.FirstDisplayedScrollingRowIndex=Math.Max(0,Math.Min(grid.Rows.Count-1,top-direction));
            }
            var bounds=Screen.FromPoint(p).WorkingArea;
            ghost.Location=new Point(p.X+ghost.Width+Px(20)>bounds.Right?p.X-ghost.Width-Px(16):p.X+Px(16),p.Y+ghost.Height+Px(20)>bounds.Bottom?p.Y-ghost.Height-Px(16):p.Y+Px(16));
            ghost.Opacity=Math.Min(.97,ghost.Opacity+.06);
            int row,edge;string key=DragTarget(item,p,detach,out row,out edge);
            if(row!=marked||edge!=markerEdge){marked=row;markerEdge=edge;grid.Invalidate();}
            detach.BackColor=key=="-"?green:Color.White;detach.ForeColor=key=="-"?Color.White:ink;
            ghost.BackColor=key==null?ink:green;
            hint.Text=edge!=0?"松手调整顺序":key==null?"上下拖动排序  ·  Esc 取消":key=="-"?"松手移出分组":"松手加入  ·  "+Title(key);
        };

        input.wheel=delta=>{ScrollDrag(delta);frame();};
        input.finish=commit=>{
            if(moving==null)return;
            var item=moving;moving=null;
            Application.RemoveMessageFilter(input);pulse.Stop();
            int row=-1,edge=0;string target=commit?DragTarget(item,Control.MousePosition,detach,out row,out edge):null;
            Line anchor=edge==0?null:(Line)grid.Rows[row].Tag;markerEdge=0;
            detach.Visible=false;ghost.Hide();ghost.Dispose();ghost=null;marked=-1;
            grid.Capture=false;grid.Invalidate();detach.BackColor=Color.White;detach.ForeColor=ink;
            if(target!=null&&!closed)BeginInvoke(new Action(()=>{if(closed)return;if(anchor!=null)Reorder(item,anchor,edge>0);else MoveItems(item.set,target);}));
        };
        pulse.Tick+=(o,a)=>{
            if(!grid.Capture)input.finish(false);
            else if((Control.MouseButtons&MouseButtons.Left)==0)input.finish(true);
            else frame();
        };
        Deactivate+=(s,e)=>input.finish(false);
        FormClosing+=(s,e)=>{input.finish(false);pulse.Dispose();};
        grid.MouseMove+=(s,e)=>{
            if(active==null||e.Button!=MouseButtons.Left||dragged||Math.Abs(e.X-start.X)+Math.Abs(e.Y-start.Y)<Px(6))return;
            dragged=true;moving=active;active=null;wheelRemainder=edgeTicks=0;
            ghost=new Ghost{ClientSize=new Size(Px(280),Px(66))};
            var title=Txt(ghost,moving.parent?Title(moving.key):DisplayName(moving.set[0],moving.child),Px(14),Px(4),Px(252),Px(30),heavy,Color.White);
            hint=Txt(ghost,"",Px(14),Px(32),Px(252),Px(28),small,Color.White);
            title.BackColor=hint.BackColor=Color.Transparent;
            detach.Visible=moving.child;frame();ghost.Show(this);grid.Capture=true;
            Application.AddMessageFilter(input);pulse.Start();
        };
    }
}
