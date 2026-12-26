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
    ToolTip modeHint=new ToolTip();Button[] bulk=new Button[5];Label count;
    void SetupBar(){
        selectAll.SetBounds(37,76,78,34);selectAll.Click+=(s,e)=>SelectSet(entries.ToArray());Controls.Add(selectAll);
        count=Txt(this,"",116,76,128,34,small,muted);
        for(int j=0;j<4;j++){int mode=j;bulk[j]=Btn(this,modes[j],245+110*j,74,102,()=>ApplySet(picked.ToArray(),mode));}
        bulk[4]=Btn(this,"移出列表",701,74,112,()=>RemoveSet(picked.ToArray()));bulk[4].ForeColor=Color.Firebrick;
        grid.Columns.Add(new DataGridViewCheckBoxColumn{ThreeState=true,HeaderText="",Width=42,DisplayIndex=0,SortMode=DataGridViewColumnSortMode.NotSortable});
        grid.Columns[8].DisplayIndex=0;
        modeHint.SetToolTip(bulk[3],"双栈目标优先尝试 IPv6，验证失败保留 IPv4。点击节点数查看详情。");
        InitFolders();
        grid.CellMouseClick+=(s,e)=>{
            if(e.RowIndex<0||e.ColumnIndex<0||e.Button!=MouseButtons.Left)return;
            if(dragged)return;var line=(Line)grid.Rows[e.RowIndex].Tag;if(line.set.Length==0){if(e.ColumnIndex==7)Dissolve(line);else EditFolder(line.key);return;}
            if(e.ColumnIndex==6){ShowNodes(line.set);return;}if(e.ColumnIndex==7){RemoveSet(line.set);return;}
            if(e.ColumnIndex==0&&line.parent&&e.X<=Px(53)){
                if(!open.Add(line.key))open.Remove(line.key);Refill();return;
            }
            Pick(line.set,e.ColumnIndex==8||(ModifierKeys&Keys.Control)!=0);
        };
        grid.KeyDown+=(s,e)=>{
            if(e.KeyCode==Keys.Space&&grid.CurrentRow!=null){SelectSet(((Line)grid.CurrentRow.Tag).set);e.Handled=true;e.SuppressKeyPress=true;}
        };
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
            bool full=a.Length>0&&a.All(picked.Contains);
            r.DefaultCellStyle.BackColor=r.DefaultCellStyle.SelectionBackColor=full?Color.FromArgb(220,243,237):((Line)r.Tag).child?paper:Color.White;
            r.Cells[8].Value=full?CheckState.Checked:a.Any(picked.Contains)?CheckState.Indeterminate:CheckState.Unchecked;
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
    void RemoveSet(Entry[] a){
        if(!verify&&a.Length>1&&MessageBox.Show("从列表移除 "+a.Length+" 个程序并解除限制？","移出列表",MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return;
        ApplySet(a,0);if(a.Any(x=>x.mode!=0))return;
        foreach(var x in a){picked.Remove(x);entries.Remove(x);owner.Remove(x.path);desired.Remove(x.path);}Save();Refill();
    }
    void Render(Entry[] a,string key,bool child){
        bool parent=!child&&IsGroup(key,a.Length);
        string title=parent?Title(key)+" ("+a.Length+")":child?Path.GetFileName(a[0].path):a[0].title;
        var r=grid.Rows[grid.Rows.Add(title,"","—","—","—","—","—","×",CheckState.Unchecked)];
        r.Tag=new Line{set=a,key=key,child=child,parent=parent};r.Cells[6].ToolTipText="查看智能切换的下载节点";r.Cells[0].ToolTipText=String.Join("\n",a.Select(x=>x.path));
        if(child){r.DefaultCellStyle.BackColor=paper;r.Height=Px(49);r.Cells[0].Style.Font=small;r.Cells[0].Style.Padding=new Padding(Px(53),0,0,0);}
        if(parent){r.Cells[0].Style.Padding=new Padding(Px(56),0,0,0);r.Cells[0].Style.Font=heavy;}
        r.Cells[1].ToolTipText="点击选中，再使用上方按钮";r.Cells[7].ToolTipText="移出列表";r.Cells[7].Style.ForeColor=muted;r.Cells[1].Style.Font=heavy;
        foreach(int col in new[]{3,5})r.Cells[col].Style.ForeColor=green;
    }
    void Refill(){
        int top=grid.FirstDisplayedScrollingRowIndex;grid.Rows.Clear();
        foreach(var g in entries.GroupBy(GroupOf,StringComparer.OrdinalIgnoreCase)){
            var a=g.OrderBy(x=>x.path).ToArray();Render(a,g.Key,false);
            if(IsGroup(g.Key,a.Length)&&open.Contains(g.Key))foreach(var x in a)Render(new[]{x},g.Key,true);
        }
        foreach(var key in folders.Keys.Where(k=>!entries.Any(x=>String.Equals(GroupOf(x),k,StringComparison.OrdinalIgnoreCase))))Render(new Entry[0],key,false);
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
            r.Cells[1].Style.ForeColor=a.Any(x=>x.mode!=0)?green:ink;}
    }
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
            for(int j=0;j<5;j++)if(Convert.ToString(r.Cells[j+2].Value)!=vals[j])r.Cells[j+2].Value=vals[j];
        }
        summary.Text=entries.Select(GroupOf).Distinct(StringComparer.OrdinalIgnoreCase).Count()+" 个应用   ·   "+entries.Count+" 个程序     "+(ok?"本次收发    IPv4  "+SizeText(total4)+"     IPv6  "+SizeText(total6):"");
    }

    void ShowNodes(Entry[] apps){
        var f=new Form{Text="节点详情 · "+apps[0].title,Font=normal,ClientSize=new Size(945,380),StartPosition=FormStartPosition.CenterParent,BackColor=paper};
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
    void Choose(){
        if(changing)return;changing=true;
        try{using(var f=new Form{Text="添加应用",BackColor=paper,Font=normal,ClientSize=new Size(768,575),StartPosition=FormStartPosition.CenterParent,MinimizeBox=false,MaximizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog}){
            var query=new TextBox{Font=normal};query.SetBounds(22,22,480,32);f.Controls.Add(query);
            var info=Txt(f,"正在扫描…",514,17,235,34,small,muted);
            var allButton=new CheckBox{Text="全选",AutoCheck=false};allButton.SetBounds(24,57,250,32);f.Controls.Add(allButton);
            var tree=new TreeView{CheckBoxes=true,ShowLines=false,ShowPlusMinus=true,ShowRootLines=true,FullRowSelect=true,HideSelection=false,BorderStyle=BorderStyle.None,ItemHeight=31,ShowNodeToolTips=true};
            tree.SetBounds(22,95,724,409);f.Controls.Add(tree);
            var all=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);var chosen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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
                updating=true;tree.BeginUpdate();tree.Nodes.Clear();
                var matches=Match(all,query.Text);visible=matches.SelectMany(x=>x).ToArray();
                foreach(var a in matches){
                    string key=Key(a[0]);string title=a.Length==1?all[a[0]]+"     ·     "+a[0]:GroupTitle(key);
                    var node=tree.Nodes.Add(title);node.Tag=a;node.ToolTipText=String.Join("\n",a);
                    if(a.Length>1){
                        foreach(var p in a){var sub=node.Nodes.Add(Path.GetFileName(p)+"     ·     "+Path.GetDirectoryName(p));sub.Tag=new[]{p};sub.ToolTipText=p;sub.ForeColor=muted;}
                        if(expanded.Contains(key))node.Expand();
                    }
                }
                sync();tree.EndUpdate();
            };
            tree.AfterExpand+=(s,e)=>expanded.Add(Key(((string[])e.Node.Tag)[0]));
            tree.AfterCollapse+=(s,e)=>expanded.Remove(Key(((string[])e.Node.Tag)[0]));
            tree.NodeMouseClick+=(s,e)=>{if(e.Node.Nodes.Count>0&&tree.HitTest(e.Location).Location==TreeViewHitTestLocations.Label)e.Node.Toggle();};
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
                try{var results=await Task.Run(()=>{var d=Inventory();foreach(var p in d.Keys)Key(p);return d;});if(f.IsDisposed||!f.Visible)return;
                    foreach(var pair in results)if(!entries.Any(x=>x.path.Equals(pair.Key,StringComparison.OrdinalIgnoreCase)))all[pair.Key]=pair.Value;
                    draw();
                    if(verify){
                        query.Text="米哈游启动器";
                        var group=tree.Nodes.Cast<TreeNode>().Single(x=>x.Nodes.Count>=5&&GroupTitle(Key(((string[])x.Tag)[0]))=="米哈游启动器");if(group.Nodes.Count<5)throw new Exception("picker group failed");
                        group.Checked=true;if(chosen.Count!=group.Nodes.Count)throw new Exception("picker check failed");
                        query.Text="HYPHelper.exe";int before=chosen.Count;toggleVisible();
                        if(chosen.Count!=before-1)throw new Exception("filtered deselect failed");
                        toggleVisible();if(chosen.Count!=before)throw new Exception("filtered select failed");
                        query.Text="米哈游启动器";tree.Nodes.Cast<TreeNode>().First(x=>x.Nodes.Count>=5).Expand();
                        using(var bmp=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(bmp,new Rectangle(Point.Empty,f.Size));bmp.Save("picker.png");}
                        f.Close();
                    }
                }catch(Exception err){if(verify){File.WriteAllText("picker-errors.txt",err.ToString());Environment.Exit(8);}if(!f.IsDisposed)info.Text="可手动选择程序";}
            };
            f.Scale(new SizeF(scale,scale));tree.ItemHeight=Px(31);f.ShowDialog(this);
        }}finally{changing=false;}
    }
    async Task CheckUI(){
        Preferences();Download();Preference.Test();var testEntry=new Entry("demo","demo");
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
        var member=line.set[0];MoveItems(new[]{member},"-");
        if(GroupOf(member)==line.key)throw new Exception("detach");
        folders["test"]=new Folder("测试","2");MoveItems(new[]{member},"test");desired[member.path]=3;
        var saved=Records();owner.Clear();folders.Clear();desired.Clear();ParseLayout(saved);
        if(GroupOf(member)!="test"||Title("test")!="测试"||desired[member.path]!=3)throw new Exception("restore");
        owner.Clear();folders.Clear();desired.Clear();open.Clear();Refill();
        Pick(entries.ToArray(),false);Pick(line.set,false);if(picked.Count!=line.set.Length)throw new Exception("single click");
        Pick(new[]{entries.First()},true);if(picked.Count!=line.set.Length+1)throw new Exception("multi click");
        Pick(line.set,false);int n=grid.Rows.Count;open.Add(line.key);Refill();
        if(grid.Rows.Count!=n+line.set.Length||picked.Count!=line.set.Length)throw new Exception("group");
        SelectSet(entries.ToArray());if(picked.Count!=entries.Count)throw new Exception("select all");
        SelectSet(entries.ToArray());SelectSet(line.set);
        line.set[0].c.v4=300;line.set[1].c.v4=200;
        foreach(var x in line.set)x.c.peers[IPAddress.Parse("192.0.2.1")]=Meter.Clock.ElapsedMilliseconds;
        Stats(1,true);
        var row=grid.Rows.Cast<DataGridViewRow>().First(r=>((Line)r.Tag).parent);
        if((string)row.Cells[4].Value!="500 B"||(string)row.Cells[6].Value!="1")throw new Exception("totals");
        foreach(var x in line.set){x.c.v4=0;x.a=0;x.c.peers.Clear();}
        Refill();Tick();foreach(var z in line.set){z.mode=3;z.six=500;}DrawModes();
        row=grid.Rows.Cast<DataGridViewRow>().First(r=>((Line)r.Tag).parent);
        int hit;var box=grid.GetCellDisplayRectangle(0,row.Index,false);
        var src=new Line{key="source",child=true};
        if(DropKey(src,grid.PointToScreen(new Point(box.X+8,box.Y+8)),detachTest,out hit)!=line.key||hit!=row.Index)throw new Exception("group target");
        if(DropKey(src,detachTest.PointToScreen(new Point(5,5)),detachTest,out hit)!="-")throw new Exception("detach target");
        if(DropKey(line,grid.PointToScreen(new Point(box.X+8,box.Y+8)),detachTest,out hit)!=null)throw new Exception("cancel");
        if((string)row.Cells[1].Value!="智能切换")throw new Exception("mode label");
        var child=grid.Rows.Cast<DataGridViewRow>().Select(r=>(Line)r.Tag).First(t=>t.child);
        for(int pass=0;pass<12;pass++){
            PrepareMenu(pass%2==0?child:line);actions.Show(grid,new Point(Px(88),Px(60)));
            if(pass==0)using(var image=new Bitmap(actions.Width,actions.Height)){actions.DrawToBitmap(image,actions.ClientRectangle);image.Save("menu-test.png");}
            actions.Close(ToolStripDropDownCloseReason.AppClicked);
            if(actions.IsDisposed)throw new Exception("disposed menu");
        }
        int oldHeight=grid.Height;grid.Height=Px(170);
        if(SystemInformation.MouseWheelScrollLines!=0){
            ScrollDrag(-120);if(grid.FirstDisplayedScrollingRowIndex<=0)throw new Exception("wheel down");
            ScrollDrag(120);
        }
        grid.FirstDisplayedScrollingRowIndex=0;grid.Height=oldHeight;
        Lamp(lamp4,true);Lamp(lamp6,false);
        using(var bmp=new Bitmap(Width,Height)){DrawToBitmap(bmp,new Rectangle(Point.Empty,Size));bmp.Save("groups.png");}foreach(var z in line.set){z.mode=0;z.six=0;}
        RemoveSet(picked.ToArray());if(picked.Count!=0||grid.Rows.Count!=n-1)throw new Exception("remove");
        Choose();
        if(admin){
            var pre=entries.ToArray();var probe=new[]{new Entry(Path.GetFullPath("MeterTest.exe"),"MeterTest"),new Entry(Path.GetFullPath("AppIPv6-Test.exe"),"GateTest")};
            foreach(int mode in new[]{1,2,3,0}){ApplySet(probe,mode);if(probe.Any(x=>x.mode!=mode)||pre.Any(x=>x.mode!=0))throw new Exception("batch failed");}
        }
        if(admin){
            var dummy=new Entry(Path.GetFullPath("MeterTest.exe"),"isolated");entries.Add(dummy);
            dummy.Set(3);lock(dummy.c){dummy.c.pref.Observe("st.dl.eccdnx.com","1.1.1.1;2606:4700:4700::1111",0);dummy.c.pref.Record(IPAddress.Parse("1.1.1.1"),80,2048,1);dummy.c.pref.Record(IPAddress.Parse("2606:4700:4700::1111"),80,4096,1);}
            dummy.Update(2);if(dummy.rule==null||dummy.rule.Count!=1)throw new Exception("prefer rule");
            dummy.Update(6000);if(dummy.rule!=null)throw new Exception("expired");
            dummy.Fresh();var pref=dummy.c.pref;pref.Observe("cdn.bilivideo.com","1.1.1.1;2606:4700:4700::1111",1);
            pref.Record(IPAddress.Parse("1.1.1.1"),443,200,10,true);pref.Record(IPAddress.Parse("2606:4700:4700::1111"),443,300,10,true);
            dummy.Update(20);if(dummy.rule==null||dummy.rule.Count!=2)throw new Exception("video rules");dummy.Fresh();
            foreach(int m in new[]{3,1,2}){dummy.Set(m);SwitchNetwork("changed"+m);if(dummy.mode!=m)throw new Exception("mode lost");}
            dummy.Set(0);entries.Remove(dummy);
        }
        File.WriteAllText("group-test.txt", "settings UI, download UI, menu reopen, wheel, drop targets, lights, row selection, smart CDN, one byte, cache, persisted groups, login protection, shared IP, cooldown, network change, picker OK, admin batch "+admin+"; "+all.Count+" files, "+Match(all,"").Count+" groups; "+hoyo.Length+" HYP components; PASS");Close();
    }
}
