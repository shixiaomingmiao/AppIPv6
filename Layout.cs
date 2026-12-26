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
    string[] Records(){
        var lines=folders.Select(p=>"G\t"+p.Key+"\t"+p.Value.name+"\t"+p.Value.art).ToList();
        foreach(var x in entries){
            string k;int m;desired.TryGetValue(x.path,out m);
            lines.Add("P\t"+x.path+"\t"+m+"\t"+(owner.TryGetValue(x.path,out k)?k:""));
        }
        return lines.ToArray();
    }
    void Persist(){
        if(!verify&&!closed)Registry.SetValue(Settings,"Layout2",Records(),RegistryValueKind.MultiString);
    }
    void ParseLayout(string[] lines){
        foreach(var raw in lines){
            var p=raw.Split('\t');if(p.Length!=4)continue;
            if(p[0]=="G")try{folders[p[1]]=new Folder(p[2],p[3]);}catch{folders[p[1]]=new Folder(p[2],"0");}
            if(p[0]=="P"){
                if(p[3]!="")owner[p[1]]=p[3];
                int m;if(int.TryParse(p[2],out m)&&m>0&&m<=3)desired[p[1]]=m;
            }
        }
    }
    bool restoring;
    void RestoreLayout(){
        ParseLayout(Registry.GetValue(Settings,"Layout2",null) as string[]??new string[0]);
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
            if(!folders.ContainsKey(prev)&&entries.Count(x=>GroupOf(x)==prev)>1)
                folders[prev]=new Folder(GroupTitle(prev),"0");
            owner[item.path]=target;
        }
        if(target!="-")open.Add(target);
        Persist();Refill();
    }
    Color[] tones={Color.Teal,Color.RoyalBlue,Color.DarkOrange,Color.MediumPurple};
    void PaintFolder(Graphics g,Rectangle bounds,Line l){
        int y=bounds.Y+(bounds.Height-Px(22))/2;
        var box=new Rectangle(bounds.X+Px(28),y,Px(22),Px(22));
        TextRenderer.DrawText(g,open.Contains(l.key)?"▾":"▸",heavy,new Rectangle(bounds.X,y,Px(27),Px(22)),ink,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
        Folder f;folders.TryGetValue(l.key,out f);
        if(f!=null&&f.image!=null){g.DrawImage(f.image,box);return;}
        int j=0;if(f!=null)int.TryParse(f.art,out j);
        if(j==0)foreach(var x in l.set){Icon icon;if(icons.TryGetValue(x.path,out icon)&&icon!=null){g.DrawIcon(icon,box);return;}}
        using(var b=new SolidBrush(tones[Math.Max(0,Math.Min(3,j-1))])){
            g.FillRectangle(b,box.X,y+Px(3),Px(10),Px(5));g.FillRectangle(b,box.X,y+Px(6),box.Width,Px(14));
        }
    }
    void EditFolder(string key){
        bool create=key==null;
        Folder old=null;if(!create)folders.TryGetValue(key,out old);
        string art=old==null?"0":old.art;
        using(var f=new Form{Text=create?"新建分组":"编辑分组",ClientSize=new Size(405,210),Font=normal,BackColor=paper,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false}){
            var name=new TextBox{MaxLength=32,Text=create?"新分组":Title(key)};name.SetBounds(20,20,365,32);f.Controls.Add(name);
            var combo=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
            combo.Items.AddRange(new object[]{"应用图标","青色文件夹","蓝色文件夹","橙色文件夹","紫色文件夹","自选图片"});
            combo.SetBounds(20,67,225,36);f.Controls.Add(combo);
            int i;combo.SelectedIndex=int.TryParse(art,out i)&&i>=0&&i<=4?i:5;
            Btn(f,"选择图片…",255,63,130,()=>{
                using(var d=new OpenFileDialog{Filter="图片|*.png;*.jpg;*.jpeg;*.bmp"}){
                    if(d.ShowDialog(f)!=DialogResult.OK)return;
                    try{
                        using(var img=Image.FromFile(d.FileName))
                        using(var bmp=new Bitmap(64,64))
                        using(var ms=new MemoryStream()){
                            float ratio=64f/Math.Max(img.Width,img.Height);
                            using(var g=Graphics.FromImage(bmp))g.DrawImage(img,(64-img.Width*ratio)/2,(64-img.Height*ratio)/2,img.Width*ratio,img.Height*ratio);
                            bmp.Save(ms,System.Drawing.Imaging.ImageFormat.Png);art=Convert.ToBase64String(ms.ToArray());combo.SelectedIndex=5;
                        }
                    }catch{MessageBox.Show(f,"图片无法读取");}
                }
            });
            Txt(f,create?"将加入已选的 "+picked.Count+" 个程序":"修改图标或名称不会改变网络模式",20,105,370,31,small,muted);
            f.AcceptButton=Btn(f,"保存",270,151,115,()=>{
                if(name.Text.Trim()==""||name.Text.Contains("\t")){name.Focus();return;}
                if(combo.SelectedIndex==5&&art.Length<2){MessageBox.Show(f,"请先选择图片");return;}
                f.DialogResult=DialogResult.OK;
            },true);
            f.CancelButton=Btn(f,"取消",140,151,115,()=>f.Close());
            f.Scale(new SizeF(scale,scale));
            if(f.ShowDialog(this)!=DialogResult.OK)return;
            if(create)key="group:"+Guid.NewGuid().ToString("N");
            if(old!=null&&old.image!=null)old.image.Dispose();
            folders[key]=new Folder(name.Text.Trim(),combo.SelectedIndex==5?art:combo.SelectedIndex.ToString());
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
                        if(Preference.Video(host)&&Convert.ToInt64(o["TimeToLive"])>0)result.Add(new[]{host,Convert.ToString(o["Data"])});
                    }
                }
                return result;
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
            e.TextColor=e.Item.ForeColor==Color.Firebrick?Color.Firebrick:e.Item.Selected?green:ink;
            TextRenderer.DrawText(e.Graphics,e.Text,normal,new Rectangle(Px(38),0,e.Item.Width-Px(53),e.Item.Height),e.TextColor,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
        }
    }
    ContextMenuStrip actions;
    readonly Dictionary<string,Bitmap> glyphs=new Dictionary<string,Bitmap>();
    Bitmap Glyph(string code){
        Bitmap b;if(glyphs.TryGetValue(code,out b))return b;
        int size=Px(18);b=new Bitmap(size,size);
        using(var g=Graphics.FromImage(b))
        using(var f=new Font("Segoe MDL2 Assets",Px(14),GraphicsUnit.Pixel))
        using(var brush=new SolidBrush(code=="\uE8D7"?Color.Firebrick:green))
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
    void PrepareMenu(Line l){
        if(actions.Visible)actions.Close();
        while(actions.Items.Count!=0)actions.Items[0].Dispose();
        var items=actions.Items;
        if(l.parent){
            items.Add(CommandItem("编辑分组","\uE70F",()=>EditFolder(l.key)));
            items.Add(new ToolStripSeparator());
            var dissolve=CommandItem("解散分组","\uE8D7",()=>Dissolve(l));
            dissolve.ForeColor=Color.Firebrick;dissolve.ToolTipText="保留所有程序和网络模式";items.Add(dissolve);
        }else{
            var targets=grid.Rows.Cast<DataGridViewRow>().Select(r=>(Line)r.Tag).Where(t=>t.parent&&t.key!=l.key).ToArray();
            if(targets.Length>0){
                var move=CommandItem("移到分组","\uE8DE",null);
                move.DropDown.Renderer=actions.Renderer;move.DropDown.ImageScalingSize=actions.ImageScalingSize;
                foreach(var dest in targets)move.DropDownItems.Add(CommandItem(Title(dest.key),"\uE8B7",()=>MoveItems(l.set,dest.key)));
                items.Add(move);
            }
            if(l.child)items.Add(CommandItem("移出分组","\uE8A7",()=>MoveItems(l.set,"-")));
            items.Add(CommandItem("新建分组…","\uE8F4",()=>{Pick(l.set,false);EditFolder(null);}));
            items.Add(new ToolStripSeparator());
            items.Add(CommandItem("恢复自动分组","\uE777",()=>{owner.Remove(l.set[0].path);Persist();Refill();}));
        }
    }
    bool dragged;
    void InitFolders(){
        Btn(this,"＋ 新建分组",747,19,130,()=>EditFolder(null)).Anchor=AnchorStyles.Top|AnchorStyles.Right;
        var outButton=Btn(this,"移出分组",831,74,120,()=>MoveItems(picked.ToArray(),"-"));
        modeHint.SetToolTip(outButton,"展开分组，将程序拖到这里或表格空白处单独显示");
        WireDrag(outButton);
        actions=new ContextMenuStrip{Renderer=new MenuSkin(),Font=normal,ImageScalingSize=new Size(Px(18),Px(18)),Padding=new Padding(1,Px(5),1,Px(5))};
        FormClosed+=(s,e)=>{actions.Dispose();foreach(var b in glyphs.Values)b.Dispose();};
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
