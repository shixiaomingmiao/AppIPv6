using System;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Net;
using System.Text.RegularExpressions;

partial class DesktopApp{
    static Dictionary<string,string> products=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    static string Product(string p){
        lock(products){
            string t;
            if(!products.TryGetValue(p,out t)){
                try{t=(FileVersionInfo.GetVersionInfo(p).ProductName??"").Trim();}catch{t="";}
                products[p]=t;
            }return t;
        }
    }
    static string Key(string p){
        string dir=Path.GetDirectoryName(p),exe=Path.GetFileName(p);
        var m=Regex.Match(dir,@"^(.+\\miHoYo Launcher)(?:\\[\d.]+)?$",RegexOptions.IgnoreCase);
        if(m.Success&&Regex.IsMatch(exe,@"^(HYP|HYPHelper|HYPWorker|HYUpdater|launcher)\.exe$",RegexOptions.IgnoreCase))return m.Groups[1].Value+@"|米哈游启动器";
        m=Regex.Match(dir,@"^(.+\\Steam)(?:\\bin(?:\\.*)?)?$",RegexOptions.IgnoreCase);
        if(m.Success&&Regex.IsMatch(exe,@"^steam.*\.exe$",RegexOptions.IgnoreCase))return m.Groups[1].Value+"|Steam";
        m=Regex.Match(dir,@"^(.+\\(?:Microsoft\\Edge|Google\\Chrome|BraveSoftware\\Brave-Browser)\\Application)(?:\\[\d.]+)?$",RegexOptions.IgnoreCase);
        if(m.Success&&Regex.IsMatch(exe,@"^(msedge|chrome|brave|msedge_proxy|chrome_proxy|notification_helper|identity_helper|elevation_service)\.exe$",RegexOptions.IgnoreCase))return m.Groups[1].Value+"|"+(dir.IndexOf("Microsoft",StringComparison.OrdinalIgnoreCase)>=0?"Microsoft Edge":dir.IndexOf("Brave",StringComparison.OrdinalIgnoreCase)>=0?"Brave":"Google Chrome");
        string product=Product(p);
        if(product.Length<2||Regex.IsMatch(product,"^(Microsoft® Windows|Windows®|Microsoft Office|Electron$|Chromium$|Java\\(TM\\)|Node\\.js|Python$|Qt |Unreal Engine|Unity Player)",RegexOptions.IgnoreCase))return p+"|";
        string root=Regex.Replace(dir,@"(?:\\(?:app-[\d.]+|v?[\d.]+|x64|x86|bin|helpers?|resources|runtime|win32|win64|tools|plugins|subprocess|cef|lib|support|application))+$","",RegexOptions.IgnoreCase);
        if(root.Length<4||Regex.IsMatch(root,@"\\(Downloads|Desktop|Program Files( \(x86\))?|Temp|Local|Roaming|Common Files)$",RegexOptions.IgnoreCase))return p+"|";
        return root+"|"+product;
    }
    static string GroupTitle(string k){return k.Substring(k.LastIndexOf('|')+1);}
    static List<string[]> Match(Dictionary<string,string> all,string text){
        var result=new List<string[]>();string q=text.Trim();
        foreach(var g in all.Keys.GroupBy(Key,StringComparer.OrdinalIgnoreCase)){
            var a=g.Where(p=>(GroupTitle(g.Key)+" "+p+" "+all[p]).IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0).OrderBy(p=>p).ToArray();
            if(a.Length>0)result.Add(a);
        }
        return result.OrderBy(a=>a.Length>1?GroupTitle(Key(a[0])):all[a[0]]).ToList();
    }
    static void Mark<T>(HashSet<T> picked,IEnumerable<T> items,bool on){
        foreach(var x in items)if(on)picked.Add(x);else picked.Remove(x);
    }
    class Line{
        public Entry[] set;public string key;public bool child;public bool parent;
    }
    HashSet<string> open=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    HashSet<Entry> picked=new HashSet<Entry>();
    CheckBox selectAll=new CheckBox{AutoCheck=false,Text="全选"};
    ToolTip modeHint=new ToolTip();Button[] bulk=new Button[4];Label count;
    void SetupBar(){
        selectAll.SetBounds(37,76,78,34);selectAll.Click+=(s,e)=>SelectSet(entries.ToArray());Controls.Add(selectAll);
        count=Txt(this,"",116,76,128,34,small,muted);
        for(int j=0;j<4;j++){int mode=j;bulk[j]=Btn(this,modes[j],245+110*j,74,102,()=>ApplySet(picked.ToArray(),mode));}
        grid.Columns.Add(new DataGridViewCheckBoxColumn{ThreeState=true,HeaderText="",Width=42,DisplayIndex=0,SortMode=DataGridViewColumnSortMode.NotSortable});
        grid.Columns[8].DisplayIndex=0;
        modeHint.SetToolTip(bulk[3],"双栈目标优先尝试 IPv6，验证失败保留 IPv4。点击节点数查看详情。");
        InitFolders();
        int hot=-1;
        grid.CellMouseEnter+=(s,e)=>{if(e.RowIndex>=0&&e.ColumnIndex==7){hot=e.RowIndex;grid.InvalidateCell(7,hot);}};
        grid.CellMouseLeave+=(s,e)=>{if(e.ColumnIndex==7){hot=-1;if(e.RowIndex>=0&&e.RowIndex<grid.Rows.Count)grid.InvalidateCell(7,e.RowIndex);}};
        grid.RowsRemoved+=(s,e)=>hot=-1;
        grid.CellPainting+=(s,e)=>{
            if(e.ColumnIndex!=7||e.RowIndex<0)return;
            bool hover=hot==e.RowIndex;
            e.Paint(e.ClipBounds,DataGridViewPaintParts.Background|DataGridViewPaintParts.Border);
            var rect=e.CellBounds;
            if(hover)using(var fill=new SolidBrush(Color.FromArgb(255,231,230)))e.Graphics.FillRectangle(fill,rect);
            int side=Px(28);
            var button=new Rectangle(rect.X+(rect.Width-side)/2,rect.Y+(rect.Height-side)/2,side,side);
            using(var fill=new SolidBrush(hover?Color.FromArgb(189,48,51):Color.FromArgb(239,243,246)))e.Graphics.FillRectangle(fill,button);
            int x=button.X+side/2,y=button.Y+side/2,d=Px(4);
            using(var pen=new Pen(hover?Color.White:muted,Math.Max(1.5f,scale*1.5f))){
                e.Graphics.DrawLine(pen,x-d,y-d,x+d,y+d);e.Graphics.DrawLine(pen,x+d,y-d,x-d,y+d);
            }
            e.Handled=true;
        };
        grid.CellMouseClick+=(s,e)=>{
            if(e.RowIndex<0||e.ColumnIndex<0||e.Button!=MouseButtons.Left)return;
            if(dragged)return;var line=(Line)grid.Rows[e.RowIndex].Tag;if(line.set.Length==0){if(e.ColumnIndex==7){if(ConfirmRemoval("移出空分组「"+Title(line.key)+"」？"))Dissolve(line);}else EditFolder(line.key);return;}
            if(e.ColumnIndex==6){ShowNodes(line.set);return;}if(e.ColumnIndex==7){RemoveSet(line.set);return;}
            if(line.parent&&e.ColumnIndex!=8){ToggleGroup(line);return;}
            SelectSet(line.set);
        };
        grid.KeyDown+=(s,e)=>{
            if(e.KeyCode==Keys.Space&&grid.CurrentRow!=null){SelectSet(((Line)grid.CurrentRow.Tag).set);e.Handled=true;e.SuppressKeyPress=true;}
        };
    }
    void ToggleGroup(Line line){
        if(!open.Add(line.key))open.Remove(line.key);
        Refill();
    }
    void Pick(Entry[] set,bool toggle){
        if(toggle){SelectSet(set);return;}
        picked.Clear();Mark(picked,set,true);Selection();
    }
    void SelectSet(Entry[] a){Mark(picked,a,!a.All(picked.Contains));Selection();}
    void Selection(){
        selectAll.Enabled=entries.Count>0;
        selectAll.CheckState=picked.Count==0?CheckState.Unchecked:picked.Count==entries.Count?CheckState.Checked:CheckState.Indeterminate;
        count.Text="已选 "+picked.Count+" 个程序";
        foreach(var b in bulk)b.Enabled=picked.Count>0;
        foreach(DataGridViewRow r in grid.Rows){
            var a=((Line)r.Tag).set;
            bool any=a.Any(picked.Contains),full=any&&a.All(picked.Contains);
            r.DefaultCellStyle.BackColor=r.DefaultCellStyle.SelectionBackColor=any?Color.FromArgb(220,243,237):((Line)r.Tag).child?paper:Color.White;
            r.Cells[8].Value=full?CheckState.Checked:any?CheckState.Indeterminate:CheckState.Unchecked;
        }
    }
    void ApplySet(Entry[] a,int m){
        if(!admin&&m!=0){Elevate(m);return;}
        var old=a.ToDictionary(x=>x,x=>x.mode);
        try{
            if(m==3&&!verify&&(meter==null||!meter.listening))throw new Exception("无法监测双栈连接");
            if(m==3&&meter!=null)meter.Dns(true);
            if(m==3)SwitchNetwork(Net());
            foreach(var x in a)x.Set(m);if(!restoring){foreach(var x in a)desired[x.path]=m;Persist();}
        }
        catch(Exception ex){
            var errors=new List<string>();foreach(var x in a)try{x.Set(old[x]);}catch{errors.Add(x.title);}
            MessageBox.Show(ex.Message+(errors.Count==0?"\n已恢复原设置。":"\n请检查 "+String.Join("、",errors)));
        }if(meter!=null&&!entries.Any(x=>x.mode==3))try{meter.Dns(false);}catch{status.Text="DNS 监测将在退出时结束";}DrawModes();
    }
    Func<string,bool> testConfirmation;
    bool ConfirmRemoval(string message){
        if(verify)return testConfirmation==null||testConfirmation(message);
        return MessageBox.Show(this,message,"移出列表",MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.OK;
    }
    void RemoveSet(Entry[] a){
        if(a.Length==0)return;
        string target=a.Length==1?"「"+DisplayName(a[0])+"」 ("+Path.GetFileName(a[0].path)+")":a.Length+" 个程序";
        if(!ConfirmRemoval("确定从列表移出"+target+"并解除网络限制？"))return;
        ApplySet(a,0);if(a.Any(x=>x.mode!=0))return;
        foreach(var k in a.Select(GroupOf).Distinct().ToArray())if(folders.ContainsKey(k)&&!entries.Any(x=>GroupOf(x)==k&&!a.Contains(x))){var folder=folders[k];if(folder.image!=null)folder.image.Dispose();folders.Remove(k);open.Remove(k);}
        foreach(var x in a){picked.Remove(x);entries.Remove(x);ForgetLabel(x.path);owner.Remove(x.path);desired.Remove(x.path);}Save();Refill();
    }
    void Render(Entry[] a,string key,bool child){
        bool parent=!child&&IsGroup(key,a.Length);
        string title=parent?Title(key)+" ("+a.Length+")":DisplayName(a[0],child);
        var r=grid.Rows[grid.Rows.Add(title,"","—","—","—","—","—","×",CheckState.Unchecked)];
        r.Tag=new Line{set=a,key=key,child=child,parent=parent};r.Cells[6].ToolTipText="查看智能切换的下载节点";r.Cells[0].ToolTipText=String.Join("\n",a.Select(x=>x.path));
        if(child){r.DefaultCellStyle.BackColor=paper;r.Height=Px(49);r.Cells[0].Style.Font=small;r.Cells[0].Style.Padding=new Padding(Px(53),0,0,0);}
        if(parent){r.Cells[0].ToolTipText="左键展开或收起，右键选择整组";r.Cells[0].Style.Padding=new Padding(Px(44),0,0,0);r.Cells[0].Style.Font=heavy;}
        r.Cells[1].ToolTipText="点击选中，再使用上方按钮";r.Cells[7].ToolTipText="移出列表";r.Cells[7].Style.ForeColor=muted;r.Cells[1].Style.Font=heavy;r.Cells[1].Style.ForeColor=Color.Black;r.Cells[1].Style.SelectionForeColor=Color.Black;
        foreach(int col in new[]{2,3,4,5}){
            var style=r.Cells[col].Style;style.ForeColor=style.SelectionForeColor=Color.Black;
        }
    }
    void Refill(){
        int top=grid.FirstDisplayedScrollingRowIndex;grid.Rows.Clear();
        var groups=entries.ToLookup(GroupOf,StringComparer.OrdinalIgnoreCase);
        SyncOrder(topOrder,groups.Select(g=>g.Key).Concat(folders.Keys).ToArray());
        SyncOrder(childOrder,entries.Select(x=>x.path).OrderBy(p=>p).ToArray());
        var rank=childOrder.Select((path,i)=>new{path,i}).ToDictionary(x=>x.path,x=>x.i,StringComparer.OrdinalIgnoreCase);
        foreach(var key in topOrder){
            var a=groups[key].OrderBy(x=>rank[x.path]).ToArray();Render(a,key,false);
            if(IsGroup(key,a.Length)&&open.Contains(key))foreach(var x in a)Render(new[]{x},key,true);
        }
        if(top>0&&grid.Rows.Count>0)grid.FirstDisplayedScrollingRowIndex=Math.Min(top,grid.Rows.Count-1);
        empty.Visible=grid.Rows.Count==0;grid.ClearSelection();DrawModes();Selection();Map();
    }
    void DrawModes(){
        foreach(DataGridViewRow r in grid.Rows){var a=((Line)r.Tag).set;if(a.Length==0){r.Cells[1].Value="拖入程序";continue;}int m=admin||verify?a[0].mode:(desired.ContainsKey(a[0].path)?desired[a[0].path]:0);
            bool same=a.All(x=>(admin||verify?x.mode:(desired.ContainsKey(x.path)?desired[x.path]:0))==m),smart=same&&m==3&&(admin||verify);
            long u=a.Sum(x=>x.four),v=a.Sum(x=>x.six);
            string state=same?modes[m]:"混合";
            var cell=r.Cells[1];
            if(Convert.ToString(cell.Value)!=state){
                cell.Style.WrapMode=DataGridViewTriState.True;cell.Style.Font=heavy;cell.Value=state;
            }
            cell.ToolTipText=smart?"近 15 秒实际收发占比（不代表硬性限制）"+(u+v>0?" IPv6 "+(100.0*v/(u+v)).ToString("F1")+"%":"")+"\n"+String.Join("\n",a.Select(x=>Path.GetFileName(x.path)+" "+x.rules)):"点击选中，再使用上方按钮";
            }
    }
    static readonly Color speedBackground=Color.FromArgb(146,232,183);
    void Stats(double sec,bool ok){
        long total4=0,total6=0;var cache=new Dictionary<Entry,long[]>();var peers=new Dictionary<Entry,IPAddress[]>();
        long since=Meter.Clock.ElapsedMilliseconds-30000;
        foreach(var x in entries){
            long a,b;lock(x.c){a=x.c.v4;b=x.c.v6;x.c.Recent();peers[x]=x.c.peers.Where(p=>p.Value>=since).Select(p=>p.Key).ToArray();}
            if(ok&&x.mode!=0)x.Sample(since+30000,a-x.a,b-x.b);
            cache[x]=new long[]{a-x.a,b-x.b,a,b};x.a=a;x.b=b;total4+=a;total6+=b;
        }
        DrawModes();if(ok)foreach(DataGridViewRow r in grid.Rows){
            var a=((Line)r.Tag).set;var totals=Enumerable.Range(0,4).Select(i=>a.Sum(x=>cache[x][i])).ToArray();
            string[] vals={SizeText((long)(totals[0]/sec))+"/s",SizeText((long)(totals[1]/sec))+"/s",SizeText(totals[2]),SizeText(totals[3]),a.SelectMany(x=>peers[x]).Distinct().Count().ToString()};
            for(int col=2;col<=3;col++){
                var style=r.Cells[col].Style;
                var color=totals[col-2]>0?speedBackground:Color.Empty;
                if(style.BackColor!=color)style.BackColor=style.SelectionBackColor=color;
            }
            for(int j=0;j<5;j++)if(Convert.ToString(r.Cells[j+2].Value)!=vals[j])r.Cells[j+2].Value=vals[j];
        }
        summary.Text=entries.Select(GroupOf).Distinct(StringComparer.OrdinalIgnoreCase).Count()+" 个应用   ·   "+entries.Count+" 个程序     "+(ok?"本次收发    IPv4  "+SizeText(total4)+"     IPv6  "+SizeText(total6):"");
    }

    void ShowNodes(Entry[] apps){
        var f=new Form{Text="节点详情 · "+DisplayName(apps[0]),Font=normal,ClientSize=new Size(945,380),StartPosition=FormStartPosition.CenterParent,BackColor=paper};
        var table=new ListView{Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,GridLines=false,BorderStyle=BorderStyle.None};
        string[] titles={"程序","域名","远端地址","处理方式","接收速度","累计接收"};
        int[] widths={125,192,224,180,105,94};
        for(int i=0;i<titles.Length;i++)table.Columns.Add(titles[i],widths[i]);
        var note=new Label{Dock=DockStyle.Bottom,Height=43,TextAlign=ContentAlignment.MiddleCenter,ForeColor=muted};
        f.Controls.Add(table);f.Controls.Add(note);
        var timer=new System.Windows.Forms.Timer{Interval=1200};
        Action refresh=()=>{
            var lines=new List<string[]>();long now=Meter.Clock.ElapsedMilliseconds;
            foreach(var app in apps)lock(app.c){
                if(app.c.pref==null)continue;
                foreach(var d in app.c.pref.Details(now))lines.Add(new[]{Path.GetFileName(app.path),d[0],d[1],d[2],d[3],d[4]});
            }
            table.BeginUpdate();table.Items.Clear();
            foreach(var row in lines.OrderByDescending(x=>Int64.Parse(x[4]))){
                row[4]=SizeText(Int64.Parse(row[4]))+"/s";row[5]=SizeText(Int64.Parse(row[5]));table.Items.Add(new ListViewItem(row));
            }
            table.EndUpdate();
            note.Text=apps.All(x=>x.mode!=3)?"选择智能切换后可查看下载节点":"仅列出智能模式近 30 秒收到数据的公网 TCP 80 / 443 和 UDP 443 节点。";
        };
        timer.Tick+=(s,e)=>refresh();f.FormClosed+=(s,e)=>timer.Dispose();f.Scale(new SizeF(scale,scale));for(int i=0;i<widths.Length;i++)table.Columns[i].Width=Px(widths[i]);f.Show(this);refresh();timer.Start();
    }
    static readonly string pickerTestName="picker-"+Guid.NewGuid().ToString("N")+".tsv";
    static string pickerFile{get{return Path.Combine(verify?Path.GetTempPath():Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"IPv6Tool"),
        verify?pickerTestName:"picker-v1.tsv");}}
    static Dictionary<string,string> ReadPicker(){
        var data=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        try{
            foreach(string row in File.ReadAllLines(pickerFile)){
                var parts=row.Split('\t');
                if(parts.Length!=3||parts[1].Length==0||!Valid(parts[0]))continue;
                data[parts[0]]=parts[1];
                lock(products)if(!products.ContainsKey(parts[0]))products[parts[0]]=parts[2];
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return data;
    }
    static string PickerText(string text){return text.Replace('\t',' ').Replace('\r',' ').Replace('\n',' ');}
    static void WritePicker(Dictionary<string,string> data){
        string temp=pickerFile+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(pickerFile));
            using(var output=new StreamWriter(temp)){
                foreach(var pair in data){
                    string product;
                    lock(products)products.TryGetValue(pair.Key,out product);
                    output.WriteLine(pair.Key+"\t"+PickerText(pair.Value)+"\t"+PickerText(product??""));
                }
            }
            if(File.Exists(pickerFile))File.Replace(temp,pickerFile,null);
            else File.Move(temp,pickerFile);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    Task<Dictionary<string,string>> pickerScan;
    Task<Dictionary<string,string>> RefreshPicker(Dictionary<string,string> cache){
        if(pickerScan!=null&&!pickerScan.IsCompleted)return pickerScan;
        return pickerScan=Task.Run(()=>{
            var merged=new Dictionary<string,string>(cache,StringComparer.OrdinalIgnoreCase);
            foreach(var pair in Inventory()){
                if(!merged.ContainsKey(pair.Key))Key(pair.Key);
                merged[pair.Key]=pair.Value;
            }
            try{WritePicker(merged);}catch(IOException){}catch(UnauthorizedAccessException){}
            return merged;
        });
    }
    void Choose(){
        if(changing)return;changing=true;
        try{using(var pictures=new ImageList())using(var loader=new System.Windows.Forms.Timer{Interval=20})using(var f=new Form{Text="添加应用",BackColor=paper,Font=normal,ClientSize=new Size(768,575),StartPosition=FormStartPosition.CenterParent,MinimizeBox=false,MaximizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog}){
            var query=new TextBox{Font=normal};query.Tag="搜索应用名称或程序路径";query.SetBounds(22,15,480,32);f.Controls.Add(query);
            var info=Txt(f,"",514,17,235,34,small,muted);
            var allButton=new CheckBox{Text="全选",AutoCheck=false};allButton.SetBounds(24,57,250,32);f.Controls.Add(allButton);
            var tree=new TreeView{Font=normal,CheckBoxes=true,ShowLines=false,ShowPlusMinus=true,ShowRootLines=true,FullRowSelect=true,HideSelection=false,BorderStyle=BorderStyle.None,ItemHeight=31,ShowNodeToolTips=true};
            // TreeView places its image slot directly against the native checkbox.
            int size=Px(20),leftGap=Px(7),rightGap=Px(3);
            pictures.ColorDepth=ColorDepth.Depth32Bit;
            pictures.ImageSize=new Size(leftGap+size+rightGap,size);
            pictures.Handle.ToInt64(); // Materialize images before disposing the temporary bitmaps.
            Func<Icon,int> addIcon=icon=>{
                using(var image=new Bitmap(pictures.ImageSize.Width,size)){
                    using(var g=Graphics.FromImage(image))g.DrawIcon(icon,new Rectangle(leftGap,0,size,size));
                    pictures.Images.Add(image);
                    return pictures.Images.Count-1;
                }
            };
            addIcon(SystemIcons.Application);
            tree.ImageList=pictures;tree.ImageIndex=tree.SelectedImageIndex=0;
            var indices=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            var pending=new Queue<TreeNode>();
            Action<TreeNode,string> decorate=(node,path)=>{
                int index;
                if(indices.TryGetValue(path,out index))node.ImageIndex=node.SelectedImageIndex=index;
                else pending.Enqueue(node);
            };
            Action loadBatch=()=>{
                for(int i=0;i<10&&pending.Count>0;i++){
                    var node=pending.Dequeue();var path=((string[])node.Tag)[0];int index;
                    if(!indices.TryGetValue(path,out index)){
                        index=0;
                        try{using(var icon=Icon.ExtractAssociatedIcon(path)){
                            if(icon!=null)index=addIcon(icon);
                        }}catch{}
                        indices[path]=index;
                    }
                    node.ImageIndex=node.SelectedImageIndex=index;
                }
                if(pending.Count==0)loader.Stop();
            };
            loader.Tick+=(s,e)=>loadBatch();
            tree.SetBounds(22,95,724,409);f.Controls.Add(tree);
            var all=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);var chosen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var scanning=Txt(f,"正在扫描…",300,56,440,32,small,muted);
            scanning.TextAlign=ContentAlignment.MiddleRight;
            bool updating=false;var visible=new string[0];var expanded=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action sync=()=>{
                updating=true;
                foreach(TreeNode parent in tree.Nodes){
                    var a=(string[])parent.Tag;int n=a.Count(chosen.Contains);parent.Checked=n==a.Length;
                    if(a.Length>1){parent.Text=GroupTitle(Key(a[0]))+"  ("+(n==0||n==a.Length?a.Length.ToString():n+" / "+a.Length)+")";parent.ForeColor=n>0?green:ink;}
                    foreach(TreeNode child in parent.Nodes)child.Checked=chosen.Contains(((string[])child.Tag)[0]);
                }
                allButton.Text=query.Text.Trim()==""?"全选":"全选搜索结果";
                int hit=visible.Count(chosen.Contains);allButton.Enabled=visible.Length>0;
                allButton.CheckState=hit==0?CheckState.Unchecked:hit==visible.Length?CheckState.Checked:CheckState.Indeterminate;
                info.Text=tree.Nodes.Count+" 个结果   ·   已选 "+chosen.Count+" 个程序";updating=false;
            };
            Action draw=()=>{
                updating=true;tree.BeginUpdate();pending.Clear();tree.Nodes.Clear();
                var matches=Match(all,query.Text);visible=matches.SelectMany(x=>x).ToArray();
                foreach(var a in matches){
                    string key=Key(a[0]);string title=a.Length==1?all[a[0]]+"     ·     "+a[0]:GroupTitle(key);
                    var node=tree.Nodes.Add(title);node.Tag=a;decorate(node,a[0]);node.ToolTipText=String.Join("\n",a);
                    if(a.Length>1){
                        foreach(var p in a){var sub=node.Nodes.Add(Path.GetFileName(p)+"     ·     "+Path.GetDirectoryName(p));sub.Tag=new[]{p};decorate(sub,p);sub.ToolTipText=p;sub.ForeColor=muted;}
                        if(expanded.Contains(key))node.Expand();
                    }
                }
                sync();tree.EndUpdate();loader.Start();
            };
            tree.AfterExpand+=(s,e)=>expanded.Add(Key(((string[])e.Node.Tag)[0]));
            tree.AfterCollapse+=(s,e)=>expanded.Remove(Key(((string[])e.Node.Tag)[0]));
            Action<TreeNode,TreeViewHitTestLocations> toggleRow=(node,where)=>{
                if((where&(TreeViewHitTestLocations.Label|TreeViewHitTestLocations.RightOfLabel|TreeViewHitTestLocations.Image))!=0)
                    node.Checked=!node.Checked;
            };
            tree.NodeMouseClick+=(s,e)=>{if(e.Button==MouseButtons.Left&&e.Clicks==1)toggleRow(e.Node,tree.HitTest(e.Location).Location);};
            tree.AfterCheck+=(s,e)=>{if(updating)return;Mark(chosen,(string[])e.Node.Tag,e.Node.Checked);sync();};
            Action toggleVisible=()=>{Mark(chosen,visible,!visible.All(chosen.Contains));sync();};allButton.Click+=(s,e)=>toggleVisible();
            query.TextChanged+=(s,e)=>draw();
            Btn(f,"浏览 EXE…",22,519,136,()=>{
                using(var d=new OpenFileDialog{Filter="应用程序|*.exe",Multiselect=true})if(d.ShowDialog()==DialogResult.OK){
                    foreach(var p in d.FileNames){if(Valid(p)){all[p]=TitleFor(p);chosen.Add(p);}else MessageBox.Show("请选择本地非系统目录下的程序。");}
                    query.Text="";draw();
                }
            });
            Btn(f,"取消",496,519,110,()=>f.Close());
            Btn(f,"添加",618,519,128,()=>{AddChosen(chosen);f.Close();},true);
            f.Shown+=async(s,e)=>{
                try{
                    var cache=await Task.Run(()=>ReadPicker());
                    var scan=RefreshPicker(cache);
                    if(f.IsDisposed||!f.Visible)return;
                    var listed=new HashSet<string>(entries.Select(x=>x.path),StringComparer.OrdinalIgnoreCase);
                    Func<Dictionary<string,string>,bool> merge=data=>{
                        bool changed=false;
                        foreach(var pair in data){
                            if(listed.Contains(pair.Key)||all.ContainsKey(pair.Key))continue;
                            all.Add(pair.Key,pair.Value);changed=true;
                        }
                        return changed;
                    };
                    if(merge(cache)){
                        scanning.Text="已加载本地列表，正在扫描新应用…";
                        draw();
                    }
                    if(verify){
                        query.Text="HYPHelper.exe";
                        if(visible.Length!=1)throw new Exception("cached picker not ready");
                        toggleVisible();
                    }
                    var results=await scan;
                    if(f.IsDisposed||!f.Visible)return;
                    scanning.Text="";
                    if(merge(results)||all.Count==0){
                        var top=tree.TopNode;
                        string anchor=top==null?null:((string[])top.Tag)[0];
                        draw();
                        if(anchor!=null)foreach(TreeNode node in tree.Nodes){
                            if(((string[])node.Tag).Contains(anchor,StringComparer.OrdinalIgnoreCase)){
                                tree.TopNode=node;break;
                            }
                        }
                    }
                    if(verify){
                        if(query.Text!="HYPHelper.exe"||visible.Length!=1||!chosen.SetEquals(visible)||all.Count<5)
                            throw new Exception("picker merge lost selection");
                        toggleVisible();
                        query.Text="米哈游启动器";
                        var group=tree.Nodes.Cast<TreeNode>().Single(x=>x.Nodes.Count>=5&&GroupTitle(Key(((string[])x.Tag)[0]))=="米哈游启动器");if(group.Nodes.Count<5)throw new Exception("picker group failed");
                        while(pending.Count>0)loadBatch();if(group.ImageIndex<=0||group.Nodes[0].ImageIndex<=0)throw new Exception("picker icons");toggleRow(group,TreeViewHitTestLocations.Image);if(chosen.Count!=group.Nodes.Count)throw new Exception("picker check failed");
                        query.Text="HYPHelper.exe";int before=chosen.Count;toggleVisible();
                        using(var bmp=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(bmp,new Rectangle(Point.Empty,f.Size));bmp.Save("picker-single.png");}
                        if(chosen.Count!=before-1)throw new Exception("filtered deselect failed");
                        toggleVisible();if(chosen.Count!=before)throw new Exception("filtered select failed");
                        query.Text="米哈游启动器";tree.Nodes.Cast<TreeNode>().First(x=>x.Nodes.Count>=5).Expand();
                        using(var bmp=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(bmp,new Rectangle(Point.Empty,f.Size));bmp.Save("picker.png");}
                        f.Close();
                    }
                }catch(Exception err){if(verify){File.WriteAllText("picker-errors.txt",err.ToString());Environment.Exit(8);}if(!f.IsDisposed&&f.Visible)scanning.Text="扫描未完成，可浏览本地程序";}
            };
            f.Scale(new SizeF(scale,scale));StyleDialog(f);tree.ItemHeight=Px(31);f.ShowDialog(this);
        }}finally{changing=false;}
    }
    async Task CheckUI(){
        Preferences();Download();EditFolder(null);Preference.Test();var testEntry=new Entry("demo","demo");
        testEntry.Sample(0,10,0);testEntry.Sample(1000,0,20);testEntry.Sample(15000,0,0);
        if(testEntry.four!=0||testEntry.six!=20||Entry.State(10,20)!="IPv6 优先"||Entry.State(20,10)!="IPv4 优先")throw new Exception("window");
        var all=await Task.Run(()=>Inventory());
        var hoyo=Match(all,"miHoYo Launcher").First(a=>a.Length>=5);
        var chosen=new HashSet<string>();var filter=Match(all,"HYPHelper.exe").SelectMany(a=>a).ToArray();
        Mark(chosen,filter,true);
        if(chosen.Count!=1||!chosen.All(p=>p.EndsWith("HYPHelper.exe")))throw new Exception("filtered selection");
        var outside=entries.First().path;chosen.Add(outside);Mark(chosen,filter,false);
        if(chosen.Count!=1||!chosen.Contains(outside))throw new Exception("hidden selection");
        foreach(var path in hoyo)Add(path);Refill();
        var line=grid.Rows.Cast<DataGridViewRow>().Select(r=>(Line)r.Tag).First(r=>r.parent);
        var first=(Line)grid.Rows[0].Tag;
        Reorder(line,first,false);
        var sortRecord=Records();topOrder.Clear();ParseLayout(sortRecord);Refill();
        if(((Line)grid.Rows[0].Tag).key!=line.key)throw new Exception("order restore");
        ToggleGroup(line);
        var child1=(Line)grid.Rows[1].Tag;var child2=(Line)grid.Rows[2].Tag;
        Reorder(child2,child1,false);
        if(((Line)grid.Rows[1].Tag).set[0]!=child2.set[0])throw new Exception("child order");
        Reorder(child1,child2,false);ToggleGroup(line);Reorder(first,line,false);
        var member=line.set[0];MoveItems(new[]{member},"-");
        if(GroupOf(member)==line.key)throw new Exception("detach");
        folders["test"]=new Folder("测试","2");MoveItems(new[]{member},"test");desired[member.path]=3;
        var saved=Records();owner.Clear();folders.Clear();desired.Clear();ParseLayout(saved);
        if(GroupOf(member)!="test"||Title("test")!="测试"||desired[member.path]!=3)throw new Exception("restore");
        owner.Clear();folders.Clear();desired.Clear();open.Clear();Refill();
        Pick(entries.ToArray(),false);Pick(line.set,false);if(picked.Count!=line.set.Length)throw new Exception("single click");
        Pick(new[]{entries.First()},true);if(picked.Count!=line.set.Length+1)throw new Exception("multi click");
        picked.Clear();int n=grid.Rows.Count;ToggleGroup(line);
        if(grid.Rows.Count!=n+line.set.Length||picked.Count!=0)throw new Exception("group");
        SelectSet(new[]{entries.First()});ToggleGroup(line);
        if(picked.Count!=1||!picked.Contains(entries.First())||open.Contains(line.key))throw new Exception("toggle off");
        ToggleGroup(line);SelectSet(new[]{entries.First()});
        PrepareMenu(line);if(!picked.SetEquals(line.set)||actions.Items[0].Text!="选择分组")throw new Exception("group selection");
        ToggleGroup(line);ToggleGroup(line);if(!picked.SetEquals(line.set))throw new Exception("preserve group");
        SelectSet(entries.ToArray());if(picked.Count!=entries.Count)throw new Exception("select all");
        SelectSet(entries.ToArray());SelectSet(line.set);
        line.set[0].c.v4=300;line.set[1].c.v4=200;
        foreach(var x in line.set)x.c.peers[IPAddress.Parse("192.0.2.1")]=Meter.Clock.ElapsedMilliseconds;
        Stats(1,true);
        var row=grid.Rows.Cast<DataGridViewRow>().First(r=>((Line)r.Tag).parent);
        if(row.Cells[2].InheritedStyle.BackColor!=speedBackground||row.Cells[2].InheritedStyle.ForeColor!=Color.Black||row.Cells[3].Style.BackColor!=Color.Empty||row.Cells[3].Style.ForeColor!=Color.Black||row.Cells[5].Style.ForeColor!=Color.Black)throw new Exception("v4 speed");
        line.set[0].c.v6=200;Stats(1,true);
        if(row.Cells[2].Style.ForeColor!=Color.Black||row.Cells[3].InheritedStyle.BackColor!=speedBackground||row.Cells[3].InheritedStyle.SelectionBackColor!=speedBackground||row.Cells[3].InheritedStyle.ForeColor!=Color.Black||row.Cells[2].InheritedStyle.BackColor!=row.DefaultCellStyle.BackColor)throw new Exception("v6 speed");
        using(var shot=new Bitmap(grid.Width,grid.Height)){
            grid.DrawToBitmap(shot,grid.ClientRectangle);
            using(var crop=shot.Clone(new Rectangle(0,0,grid.Width,Math.Min(grid.Height,Px(210))),shot.PixelFormat))crop.Save("speed-cells-test.png");
        }
        line.set[0].c.v6=0;line.set[0].b=0;
        if((string)row.Cells[4].Value!="500 B"||(string)row.Cells[6].Value!="1")throw new Exception("totals");
        foreach(var x in line.set){x.c.v4=0;x.a=0;x.c.peers.Clear();}
        Refill();Tick();foreach(var z in line.set){z.mode=3;z.six=500;}DrawModes();
        row=grid.Rows.Cast<DataGridViewRow>().First(r=>((Line)r.Tag).parent);
        int hit;var box=grid.GetCellDisplayRectangle(0,row.Index,false);
        var src=new Line{key="source",child=true};
        if(DropKey(src,grid.PointToScreen(new Point(box.X+8,box.Y+8)),detachTest,out hit)!=line.key||hit!=row.Index)throw new Exception("group target");
        detachTest.Visible=true;
        if(DropKey(src,detachTest.PointToScreen(new Point(5,5)),detachTest,out hit)!="-")throw new Exception("detach target");
        detachTest.Visible=false;
        if(DropKey(line,grid.PointToScreen(new Point(box.X+8,box.Y+8)),detachTest,out hit)!=null)throw new Exception("cancel");
        if((string)row.Cells[1].Value!="智能切换")throw new Exception("mode label");
        if(row.Cells[1].InheritedStyle.ForeColor!=Color.Black||row.Cells[1].InheritedStyle.SelectionForeColor!=Color.Black)throw new Exception("mode color");
        int confirmations=0;testConfirmation=msg=>{confirmations++;return false;};
        RemoveSet(new[]{line.set[0]});RemoveSet(line.set);testConfirmation=null;
        if(confirmations!=2||!line.set.All(entries.Contains)||line.set.Any(x=>x.mode!=3))throw new Exception("cancel removal");
        var child=grid.Rows.Cast<DataGridViewRow>().Select(r=>(Line)r.Tag).First(t=>t.child);
        Pick(line.set,false);
        if(ContextSelection(child).Length!=line.set.Length)throw new Exception("batch context");
        picked.Clear();if(ContextSelection(child).Length!=1)throw new Exception("single context");
        if(row.DefaultCellStyle.BackColor!=Color.FromArgb(220,243,237)||(CheckState)row.Cells[8].Value!=CheckState.Indeterminate)throw new Exception("partial highlight");
        SelectSet(child.set);
        if(row.DefaultCellStyle.BackColor!=Color.White||(CheckState)row.Cells[8].Value!=CheckState.Unchecked)throw new Exception("clear highlight");
        Pick(line.set,false);
        folders["menu-demo"]=new Folder("演示组","1");Refill();
        var solo=grid.Rows.Cast<DataGridViewRow>().Select(r=>(Line)r.Tag).First(t=>!t.parent&&!t.child);
        var example=solo.set[0];
        labels[example.path]=new Folder("演示应用","0");
        var labelRecords=Records();ForgetLabel(example.path);ParseLayout(labelRecords.Where(v=>v.StartsWith("A\t")).ToArray());
        if(DisplayName(example,true)!="演示应用")throw new Exception("app label");
        ForgetLabel(example.path);EditFolder(null,example);
        PrepareMenu(solo);if(actions.Items[0].Text!="编辑应用"||actions.Items.Count!=5||actions.Items[4].Text!="移出列表 (1)"||actions.Items[2].Text!="创建分组")throw new Exception("solo menu");
        Pick(line.set,false);
        for(int pass=0;pass<12;pass++){
            if(pass==1)picked.Remove(line.set[0]);
            if(pass==3)picked.Add(entries.First());
            PrepareMenu(pass%2==0?child:line);
            if(pass%2==0?(actions.Items.Count!=5||actions.Items[0].Text!="编辑应用"||actions.Items[2].Text!="移出分组"||actions.Items[4].Text!="移出列表 ("+picked.Count+")"||actions.Items[4].ForeColor!=Color.Firebrick):(actions.Items.Count!=3||actions.Items[2].Text!="解散分组"))throw new Exception("context menu");
            actions.Show(grid,new Point(Px(88),Px(60)));
            if(pass==0){
                var move=actions.Items.OfType<ToolStripMenuItem>().FirstOrDefault(m=>m.HasDropDownItems);
                if(move==null)throw new Exception("missing submenu");else{move.ShowDropDown();await Task.Delay(80);if(Math.Min(Math.Abs(move.DropDown.Left-actions.Right),Math.Abs(actions.Left-move.DropDown.Right))>2)throw new Exception("submenu gap "+actions.Bounds+" "+move.DropDown.Bounds);move.HideDropDown();}
            }
            if(pass==0)using(var image=new Bitmap(actions.Width,actions.Height)){actions.DrawToBitmap(image,actions.ClientRectangle);image.Save("menu-test.png");}
            if(pass==2){
                actions.Close(ToolStripDropDownCloseReason.AppClicked);
                var down=Message.Create(grid.Handle,0x201,IntPtr.Zero,IntPtr.Zero);
                var up=Message.Create(grid.Handle,0x202,IntPtr.Zero,IntPtr.Zero);
                if(!guard.PreFilterMessage(ref down)||!guard.PreFilterMessage(ref up)||guard.PreFilterMessage(ref down))throw new Exception("outside click");
            }
            if(pass==3){
                if(actions.Items[0].Text!="取消选择")throw new Exception("cancel label");
                actions.Items[0].PerformClick();
                if(actions.Visible||picked.Count!=1||!picked.Contains(entries.First())||!open.Contains(line.key))throw new Exception("group deselect");
                Pick(line.set,false);
            }
            if(pass==1){if(actions.Items[0].Text!="选择分组")throw new Exception("partial group");actions.Items[0].PerformClick();if(actions.Visible||!picked.SetEquals(line.set))throw new Exception("dismiss menu");}
            actions.Close(ToolStripDropDownCloseReason.AppClicked);
            if(actions.IsDisposed)throw new Exception("disposed menu");
        }
        folders.Remove("menu-demo");Refill();int oldHeight=grid.Height;grid.Height=Px(170);
        if(SystemInformation.MouseWheelScrollLines!=0){
            ScrollDrag(-120);if(grid.FirstDisplayedScrollingRowIndex<=0)throw new Exception("wheel down");
            ScrollDrag(120);
        }
        grid.FirstDisplayedScrollingRowIndex=0;grid.Height=oldHeight;
        Lamp(lamp4,true);Lamp(lamp6,false);
        using(var bmp=new Bitmap(Width,Height)){DrawToBitmap(bmp,new Rectangle(Point.Empty,Size));bmp.Save("groups.png");}foreach(var z in line.set){z.mode=0;z.six=0;}
        SelectSet(solo.set);PrepareMenu(solo);
        if(actions.Items[4].Text!="移出列表 ("+(line.set.Length+1)+")")throw new Exception("mixed selection");
        PrepareMenu(child);actions.Items[4].PerformClick();await Task.Delay(100);
        if(picked.Count!=0||grid.Rows.Count!=n-2||entries.Contains(solo.set[0])||line.set.Any(entries.Contains))throw new Exception("remove");
        try{
            WritePicker(new Dictionary<string,string>{{filter[0],all[filter[0]]}});
            Choose();
            var refreshed=ReadPicker();
            if(!refreshed.ContainsKey(filter[0])||refreshed.Count<5)throw new Exception("picker cache update");
        }finally{File.Delete(pickerFile);}
        if(admin){
            var pre=entries.ToArray();var probe=new[]{new Entry(Path.GetFullPath("MeterTest.exe"),"MeterTest"),new Entry(Path.GetFullPath(Path.GetFileNameWithoutExtension(Application.ExecutablePath)+"-Test.exe"),"GateTest")};
            foreach(int mode in new[]{1,2,3,0}){ApplySet(probe,mode);if(probe.Any(x=>x.mode!=mode)||pre.Any(x=>x.mode!=0))throw new Exception("batch failed");}
        }
        if(admin){
            var dummy=new Entry(Path.GetFullPath("MeterTest.exe"),"isolated");entries.Add(dummy);
            dummy.Set(3);lock(dummy.c){dummy.c.pref.Observe("st.dl.eccdnx.com","1.1.1.1;2606:4700:4700::1111",0);dummy.c.pref.Record(IPAddress.Parse("1.1.1.1"),80,2048,1);dummy.c.pref.Record(IPAddress.Parse("2606:4700:4700::1111"),80,4096,1);}
            dummy.Update(2);if(dummy.rule==null||dummy.rule.Count!=1)throw new Exception("prefer rule");
            dummy.Update(6000);if(dummy.rule!=null)throw new Exception("expired");
            dummy.Fresh();var pref=dummy.c.pref;pref.Observe("cdn.bilivideo.com","1.1.1.1;2606:4700:4700::1111",1);
            pref.Record(IPAddress.Parse("1.1.1.1"),443,200,10,true);pref.Record(IPAddress.Parse("2606:4700:4700::1111"),443,300,10,true);
            dummy.Update(20);if(dummy.rule==null||dummy.rule.Count!=1)throw new Exception("UDP only");
            pref.Record(IPAddress.Parse("2606:4700:4700::1111"),443,1,21);
            dummy.Update(22);if(dummy.rule==null||dummy.rule.Count!=2)throw new Exception("dual protocol");dummy.Fresh();
            Preference.policy=new Preference.Policy{force=true};dummy.Fresh();
            dummy.c.pref.Record(IPAddress.Parse("1.1.1.1"),443,8<<20,1);
            dummy.c.pref.Record(IPAddress.Parse("1.1.1.1"),443,8<<20,2,true);
            dummy.Update(3);if(!dummy.rules.Contains("下载限制=2"))throw new Exception("download gate");
            Preference.policy=new Preference.Policy();dummy.Fresh();
            foreach(int m in new[]{3,1,2}){dummy.Set(m);SwitchNetwork("changed"+m);if(dummy.mode!=m)throw new Exception("mode lost");}
            dummy.Set(0);entries.Remove(dummy);
        }
        InitTray();background=true;Close();
        if(Visible||closed)throw new Exception("hide to tray");
        RestoreWindow();if(!Visible)throw new Exception("tray restore");
        exiting=true;
        File.WriteAllText("group-test.txt", "row sorting, speed colors, picker cache and merge, tray, labels, force, retry thresholds, busy retry, backoff, shared IPv6, TCP/UDP, fields, dropdowns, arrow keys, settings UI, download UI, picker icons, group toggle, cancel removal, black modes, partial highlight, mixed batch removal, three menus, deselect group, outside click, wheel, drop targets, lights, row selection, smart CDN, one byte, cache, persisted groups, login protection, shared IP, cooldown, network change, picker OK, admin batch "+admin+"; "+all.Count+" files, "+Match(all,"").Count+" groups; "+hoyo.Length+" HYP components; PASS");Close();
    }
}
