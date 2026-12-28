using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using System.IO;
using Microsoft.Win32;

partial class DesktopApp {
    class Folder {
        public string name,art;
        public Bitmap image;
        public Folder(string title,string data){
            name=title;art=data;
            if(data.Length>1)using(var stream=new MemoryStream(Convert.FromBase64String(data)))
                using(var src=Image.FromStream(stream))image=new Bitmap(src,64,64);
        }
    }
    Dictionary<string,Folder> folders=new Dictionary<string,Folder>(StringComparer.OrdinalIgnoreCase);
    Dictionary<string,string> owner=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    Dictionary<string,int> desired=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
    string GroupOf(Entry e){
        string k;return owner.TryGetValue(e.path,out k)?(k=="-"?"solo:"+e.path:k):Key(e.path);
    }
    bool IsGroup(string k,int n){return n>1||folders.ContainsKey(k);}
    string Title(string k){return folders.ContainsKey(k)?folders[k].name:GroupTitle(k);}
    Dictionary<string,Folder> labels=new Dictionary<string,Folder>(StringComparer.OrdinalIgnoreCase);
    void ForgetLabel(string path){
        Folder value;
        if(labels.TryGetValue(path,out value)&&value.image!=null)value.image.Dispose();
        labels.Remove(path);
    }
    string DisplayName(Entry x,bool child=false){
        Folder value;
        return labels.TryGetValue(x.path,out value)&&value.name!=""?value.name:child?Path.GetFileName(x.path):x.title;
    }
    readonly List<string> topOrder=new List<string>(),childOrder=new List<string>();
    static void SyncOrder(List<string> order,IEnumerable<string> items){
        var live=new HashSet<string>(items,StringComparer.OrdinalIgnoreCase);
        order.RemoveAll(key=>!live.Remove(key));
        foreach(var key in items)if(live.Remove(key))order.Add(key);
    }
    void Reorder(Line source,Line target,bool after){
        if(source==null||target==null)return;
        bool child=source.child;
        if(child&&(!target.child||source.key!=target.key))return;
        var order=child?childOrder:topOrder;
        string from=child?source.set[0].path:source.key,to=child?target.set[0].path:target.key;
        int i=order.FindIndex(k=>String.Equals(k,from,StringComparison.OrdinalIgnoreCase));
        int dest=order.FindIndex(k=>String.Equals(k,to,StringComparison.OrdinalIgnoreCase));
        if(i<0||dest<0||i==dest)return;
        order.RemoveAt(i);if(i<dest)dest--;
        order.Insert(dest+(after?1:0),from);
        Refill();Persist();
    }
    string[] Records(){
        var lines=folders.Select(p=>"G\t"+p.Key+"\t"+p.Value.name+"\t"+p.Value.art).ToList();
        foreach(var x in entries){
            Folder label;
            if(labels.TryGetValue(x.path,out label))lines.Add("A\t"+x.path+"\t"+label.name+"\t"+label.art);
            string k;int m;desired.TryGetValue(x.path,out m);
            lines.Add("P\t"+x.path+"\t"+m+"\t"+(owner.TryGetValue(x.path,out k)?k:""));
        }
        lines.AddRange(topOrder.Select(k=>"O\t"+k+"\t0\t0"));
        lines.AddRange(childOrder.Select(k=>"C\t"+k+"\t0\t0"));
        return lines.ToArray();
    }
    void Persist(){
        if(!verify&&!closed)Registry.SetValue(Settings,"Layout2",Records(),RegistryValueKind.MultiString);
    }
    void ParseLayout(string[] lines){topOrder.Clear();childOrder.Clear();
        foreach(var raw in lines){
            var p=raw.Split('\t');if(p.Length!=4)continue;
            if(p[0]=="O")topOrder.Add(p[1]);if(p[0]=="C")childOrder.Add(p[1]);if(p[0]=="A"){
                ForgetLabel(p[1]);
                try{labels[p[1]]=new Folder(p[2],p[3]);}catch{labels[p[1]]=new Folder(p[2],"0");}
            }
            if(p[0]=="G")try{folders[p[1]]=new Folder(p[2],p[3]);}catch{folders[p[1]]=new Folder(p[2],"0");}
            if(p[0]=="P"){
                if(p[3]!="")owner[p[1]]=p[3];
                int m;if(int.TryParse(p[2],out m)&&m>0&&m<=3)desired[p[1]]=m;
            }
        }
    }
    bool restoring;
    void RestoreLayout(){
        ParseLayout(ReadSetting("Layout2") as string[]??new string[0]);
        if(!admin)return;
        restoring=true;
        try{foreach(int m in new[]{1,2,3}){
            var a=entries.Where(x=>desired.ContainsKey(x.path)&&desired[x.path]==m).ToArray();
            if(a.Length>0)ApplySet(a,m);
        }}finally{restoring=false;}
    }
    void MoveItems(Entry[] items,string target){
        foreach(var item in items){
            string prev=GroupOf(item);
            if(prev==target)continue;
            if(!folders.ContainsKey(prev)&&entries.Count(x=>GroupOf(x)==prev)>1&&entries.Any(x=>GroupOf(x)==prev&&!items.Contains(x)))
                folders[prev]=new Folder(GroupTitle(prev),"0");
            owner[item.path]=target;
        }
        if(target!="-")open.Add(target);
        Persist();Refill();
    }
    Color[] tones={Color.Teal,Color.RoyalBlue,Color.DarkOrange,Color.MediumPurple};
    void PaintFolder(Graphics g,Rectangle bounds,Line l){
        int y=bounds.Y+(bounds.Height-Px(23))/2;
        var box=new Rectangle(bounds.X+Px(12),y,Px(23),Px(23));
        Folder f;folders.TryGetValue(l.key,out f);
        if(f!=null&&f.image!=null){g.DrawImage(f.image,box);return;}
        int j=0;if(f!=null)int.TryParse(f.art,out j);
        if(j==0)foreach(var x in l.set){Icon icon;if(icons.TryGetValue(x.path,out icon)&&icon!=null){g.DrawIcon(icon,box);return;}}
        using(var b=new SolidBrush(tones[Math.Max(0,Math.Min(3,j-1))])){
            g.FillRectangle(b,box.X,y+Px(3),Px(10),Px(5));g.FillRectangle(b,box.X,y+Px(6),box.Width,Px(14));
        }
    }
    void EditFolder(string key,Entry app=null){
        bool create=key==null;
        Folder old=null;if(app!=null)labels.TryGetValue(app.path,out old);else if(!create)folders.TryGetValue(key,out old);
        string art=old==null?"0":old.art;
        using(var f=new Form{Text=app!=null?"编辑应用":create?"新建分组":"编辑分组",ClientSize=new Size(405,210),Font=normal,BackColor=paper,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false}){
            var name=new TextBox{MaxLength=app!=null?64:32,Tag=app!=null?"留空使用原名称":null,Text=app!=null?(old==null?"":old.name):create?"新分组":Title(key)};name.SetBounds(20,16,365,32);f.Controls.Add(name);
            var combo=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
            if(app!=null)combo.Items.AddRange(new object[]{"原应用图标","自选图片"});else combo.Items.AddRange(new object[]{"应用图标","青色文件夹","蓝色文件夹","橙色文件夹","紫色文件夹","自选图片"});
            combo.SetBounds(20,63,225,36);f.Controls.Add(combo);
            int custom=app==null?5:1;
            int i;combo.SelectedIndex=app!=null?(art.Length>1?custom:0):int.TryParse(art,out i)&&i>=0&&i<=4?i:5;
            Btn(f,"选择图片…",255,63,130,()=>{
                using(var d=new OpenFileDialog{Filter="图片|*.png;*.jpg;*.jpeg;*.bmp;*.ico"}){
                    if(d.ShowDialog(f)!=DialogResult.OK)return;
                    try{
                        using(var img=Image.FromFile(d.FileName))
                        using(var bmp=new Bitmap(64,64))
                        using(var ms=new MemoryStream()){
                            float ratio=64f/Math.Max(img.Width,img.Height);
                            using(var g=Graphics.FromImage(bmp))g.DrawImage(img,(64-img.Width*ratio)/2,(64-img.Height*ratio)/2,img.Width*ratio,img.Height*ratio);
                            bmp.Save(ms,System.Drawing.Imaging.ImageFormat.Png);art=Convert.ToBase64String(ms.ToArray());combo.SelectedIndex=custom;
                        }
                    }catch{MessageBox.Show(f,"图片无法读取");}
                }
            });
            Txt(f,app!=null?"仅修改这一项，名称留空可恢复默认":create?"将加入已选的 "+picked.Count+" 个程序":"修改图标或名称不会改变网络模式",20,105,370,31,small,muted);
            f.AcceptButton=Btn(f,"保存",270,151,115,()=>{
                if((app==null&&name.Text.Trim()=="")||name.Text.Contains("\t")){name.Focus();return;}
                if(combo.SelectedIndex==custom&&art.Length<2){MessageBox.Show(f,"请先选择图片");return;}
                f.DialogResult=DialogResult.OK;
            },true);
            f.CancelButton=Btn(f,"取消",140,151,115,()=>f.Close());
            if(verify){ShowPopup(f,app==null?"folder":"entry");return;}
            f.Scale(new SizeF(scale,scale));StyleDialog(f);
            if(f.ShowDialog(this)!=DialogResult.OK)return;
            if(app!=null){
                string title=name.Text.Trim();
                if(title==""&&combo.SelectedIndex==0)labels.Remove(app.path);
                else labels[app.path]=new Folder(title,combo.SelectedIndex==custom?art:"0");
                try{Persist();}catch(Exception ex){
                    ForgetLabel(app.path);if(old!=null)labels[app.path]=old;
                    MessageBox.Show(this,ex.Message,"保存失败");return;
                }
                if(old!=null&&old.image!=null)old.image.Dispose();
                Refill();return;
            }
            if(create)key="group:"+Guid.NewGuid().ToString("N");
            if(old!=null&&old.image!=null)old.image.Dispose();
            folders[key]=new Folder(name.Text.Trim(),combo.SelectedIndex==custom?art:combo.SelectedIndex.ToString());
            MoveItems(create?picked.ToArray():new Entry[0],key);
        }
    }
    void Dissolve(Line line){
        foreach(var x in line.set)owner[x.path]="-";
        Folder f;if(folders.TryGetValue(line.key,out f)&&f.image!=null)f.image.Dispose();
        folders.Remove(line.key);open.Remove(line.key);Persist();Refill();
    }
    long nextCache;
    bool querying;
    async void VideoCache(long now){
        if(querying||now<nextCache||verify)return;
        nextCache=now+10000;
        var active=entries.Where(x=>x.mode==3&&Regex.IsMatch(Path.GetFileName(x.path),@"^(msedge|chrome|brave|firefox)\.exe$",RegexOptions.IgnoreCase)).ToArray();
        if(active.Length==0)return;
        querying=true;var oldNetwork=network;
        try{
            var rows=await Task.Run(()=>{
                var result=new List<string[]>();
                using(var search=new System.Management.ManagementObjectSearcher(@"root\StandardCimv2","SELECT Entry,Data,TimeToLive FROM MSFT_DNSClientCache WHERE Type=1 OR Type=28"))
                using(var list=search.Get()){
                    foreach(System.Management.ManagementObject o in list)using(o){
                        string host=Convert.ToString(o["Entry"]).TrimEnd('.').ToLowerInvariant();
                        if(Convert.ToInt64(o["TimeToLive"])>0)result.Add(new[]{host,Convert.ToString(o["Data"]),Convert.ToString(o["TimeToLive"])});
                    }
                }
                var ips=new HashSet<string>(result.Where(r=>Preference.Video(r[0])).Select(r=>r[1]));
                return result.Where(r=>ips.Contains(r[1])).ToList();
            });
            if(closed||oldNetwork!=network)return;
            foreach(var x in active)lock(x.c)if(x.c.pref!=null)x.c.pref.ImportVideo(rows,Meter.Clock.ElapsedMilliseconds);
        }catch(Exception ex){TraceLocal.Write("视频缓存不可用 "+ex.GetType().Name);nextCache=now+120000;}
        finally{querying=false;}
    }
    sealed class MenuSkin:ToolStripProfessionalRenderer{
        public MenuSkin(){RoundedEdges=false;}
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){e.Graphics.Clear(Color.White);}
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e){}
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){
            using(var pen=new Pen(Color.FromArgb(208,219,226)))e.Graphics.DrawRectangle(pen,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e){
            if(!e.Item.Selected)return;
            using(var b=new SolidBrush(e.Item.ForeColor==Color.Firebrick?Color.MistyRose:Color.FromArgb(224,245,240)))
                e.Graphics.FillRectangle(b,Px(3),1,e.Item.Width-Px(6),e.Item.Height-2);
        }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e){
            using(var pen=new Pen(Color.FromArgb(228,234,238)))e.Graphics.DrawLine(pen,Px(10),e.Item.Height/2,e.Item.Width-Px(10),e.Item.Height/2);
        }
        protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e){
            if(e.Image!=null)e.Graphics.DrawImageUnscaled(e.Image,Px(11),(e.Item.Height-e.Image.Height)/2);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){
            e.TextColor=!e.Item.Enabled?Color.Gray:e.Item.ForeColor==Color.Firebrick?Color.Firebrick:e.Item.Selected?green:ink;
            int left=Px(e.Item.Image==null?14:38);
            TextRenderer.DrawText(e.Graphics,e.Text,normal,new Rectangle(left,0,e.Item.Width-left-Px(15),e.Item.Height),e.TextColor,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
        }
    }
    ContextMenuStrip actions;
    readonly Dictionary<string,Bitmap> glyphs=new Dictionary<string,Bitmap>();
    Bitmap Glyph(string code){
        Bitmap b;if(glyphs.TryGetValue(code,out b))return b;
        int size=Px(18);b=new Bitmap(size,size);
        using(var g=Graphics.FromImage(b))
        using(var f=new Font("Segoe MDL2 Assets",Px(14),GraphicsUnit.Pixel))
        using(var brush=new SolidBrush((code=="\uE8A7"||code=="\uE74D")?Color.Firebrick:green))
        using(var format=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center})
            {g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;g.DrawString(code,f,brush,new RectangleF(0,0,size,size),format);}
        glyphs[code]=b;return b;
    }
    ToolStripMenuItem CommandItem(string label,string glyph,Action run){
        var item=new ToolStripMenuItem(label.Replace("&","&&"),Glyph(glyph)){
            Font=normal,ForeColor=ink,Padding=new Padding(Px(6),Px(8),Px(30),Px(8)),ImageScaling=ToolStripItemImageScaling.None};
        item.AutoSize=false;item.Size=new Size(Math.Max(Px(178),Math.Min(Px(360),TextRenderer.MeasureText(label,normal).Width+Px(72))),Px(37));
        if(run!=null)item.Click+=(s,e)=>{if(!closed)BeginInvoke(new Action(()=>{if(!closed)run();}));};
        return item;
    }
    Entry[] ContextSelection(Line line){
        if(line.parent){Mark(picked,line.set,true);Selection();}
        else if(!line.set.All(picked.Contains))Pick(line.set,false);
        return entries.Where(picked.Contains).ToArray();
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int width,int height,uint flags);
    void JoinMenu(ToolStripMenuItem move){
        var sub=move.DropDown;
        sub.Renderer=actions.Renderer;sub.ImageScalingSize=actions.ImageScalingSize;
        Action align=()=>{
            if(sub.IsDisposed||!sub.Visible||!actions.Visible)return;
            var area=Screen.FromControl(actions).WorkingArea;
            int x=actions.Right-1;
            if(x+sub.Width>area.Right)x=actions.Left-sub.Width+1;
            SetWindowPos(sub.Handle,IntPtr.Zero,Math.Max(area.Left,x),sub.Top,0,0,0x15);
        };
        sub.Opened+=(s,e)=>{align();BeginInvoke(align);};
    }
    void PrepareMenu(Line l){
        if(actions.Visible)actions.Close();
        while(actions.Items.Count!=0)actions.Items[0].Dispose();
        var items=actions.Items;
        bool wasFull=l.parent&&l.set.Length>0&&l.set.All(picked.Contains);
        var batch=ContextSelection(l);
        if(l.parent){
            var select=CommandItem(wasFull?"取消选择":"选择分组",wasFull?"\uE739":"\uE73E",null);
            select.Enabled=l.set.Length>0;select.Click+=(s,e)=>{if(wasFull){Mark(picked,l.set,false);Selection();}actions.Close();};items.Add(select);
            items.Add(CommandItem("编辑分组","\uE70F",()=>EditFolder(l.key)));
            var dissolve=CommandItem("解散分组","\uE8D7",()=>Dissolve(l));
            dissolve.ToolTipText="保留所有程序和网络模式";items.Add(dissolve);
            return;
        }
        var rows=grid.Rows.Cast<DataGridViewRow>().Select(r=>(Line)r.Tag).Where(t=>t.parent).ToArray();
        var targets=rows.Where(t=>batch.Any(x=>!t.set.Contains(x))).ToArray();
        var move=CommandItem("移到分组","\uE8DE",null);
        if(targets.Length>0){
            JoinMenu(move);
            foreach(var dest in targets)move.DropDownItems.Add(CommandItem(Title(dest.key),"\uE8B7",()=>MoveItems(batch,dest.key)));
        }else move.Enabled=false;
        items.Add(CommandItem("编辑应用","\uE70F",()=>EditFolder(null,l.set[0])));
        items.Add(move);
        if(l.child){
            var grouped=batch.Where(x=>rows.Any(t=>t.set.Contains(x))).ToArray();
            var leave=CommandItem("移出分组","\uE8A7",()=>MoveItems(grouped,"-"));
            leave.ForeColor=Color.Firebrick;items.Add(leave);
        }else items.Add(CommandItem("创建分组","\uE8F4",()=>{Pick(batch,false);EditFolder(null);}));
        items.Add(new ToolStripSeparator());
        var remove=CommandItem("移出列表 ("+batch.Length+")","\uE74D",()=>RemoveSet(batch));
        remove.ForeColor=Color.Firebrick;items.Add(remove);
    }
    sealed class MenuGuard:IMessageFilter{
        readonly ContextMenuStrip menu;
        bool eatUp;
        public bool justClosed;
        public MenuGuard(ContextMenuStrip m){menu=m;}
        public bool PreFilterMessage(ref Message m){
            if(m.Msg==0x202||m.Msg==0xA2){
                bool handled=eatUp;eatUp=false;return handled;
            }
            if(m.Msg!=0x201&&m.Msg!=0x203&&m.Msg!=0xA1&&m.Msg!=0xA3)return false;
            eatUp=false;
            if(!menu.Visible&&!justClosed)return false;
            var widget=Control.FromChildHandle(m.HWnd);
            if(widget is ToolStripDropDown)return false;
            if(menu.Visible){
                var point=Control.MousePosition;
                if(menu.Bounds.Contains(point)||menu.Items.OfType<ToolStripMenuItem>().Any(i=>i.HasDropDownItems&&i.DropDown.Visible&&i.DropDown.Bounds.Contains(point)))return false;
                menu.Close(ToolStripDropDownCloseReason.AppClicked);
            }
            justClosed=false;eatUp=true;return true;
        }
    }
    MenuGuard guard;
    bool dragged;
    void InitFolders(){
        Btn(this,"＋ 新建分组",747,19,130,()=>EditFolder(null)).Anchor=AnchorStyles.Top|AnchorStyles.Right;
        var outButton=Btn(this,"松手移出分组",831,74,145,()=>{});outButton.Visible=false;
        modeHint.SetToolTip(outButton,"展开分组，将程序拖到这里或表格空白处单独显示");
        WireDrag(outButton);
        actions=new ContextMenuStrip{Renderer=new MenuSkin(),Font=normal,ImageScalingSize=new Size(Px(18),Px(18)),Padding=new Padding(1,Px(5),1,Px(5))};
        guard=new MenuGuard(actions);Application.AddMessageFilter(guard);
        // WinForms may close the menu before filtering the same mouse press.
        actions.Closed+=(s,e)=>{
            if(e.CloseReason!=ToolStripDropDownCloseReason.AppClicked||!IsHandleCreated||closed)return;
            guard.justClosed=true;
            BeginInvoke(new Action(()=>guard.justClosed=false));
        };
        FormClosed+=(s,e)=>{Application.RemoveMessageFilter(guard);actions.Dispose();foreach(var b in glyphs.Values)b.Dispose();};
        grid.MouseDown+=(s,e)=>{
            dragged=false;
            var h=grid.HitTest(e.X,e.Y);if(h.RowIndex<0)return;
            var l=(Line)grid.Rows[h.RowIndex].Tag;
            if(e.Button==MouseButtons.Right){
                PrepareMenu(l);actions.Show(grid,e.Location);
            }
        };
    }
}
