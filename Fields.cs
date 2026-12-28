using System;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Runtime.InteropServices;

partial class DesktopApp{
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr SendMessageW(IntPtr hwnd,int msg,IntPtr wp,string text);
    static GraphicsPath Outline(RectangleF r){
        var path=new GraphicsPath();
        float d=Px(12);
        path.AddArc(r.Left,r.Top,d,d,180,90);
        path.AddArc(r.Right-d,r.Top,d,d,270,90);
        path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);
        path.AddArc(r.Left,r.Bottom-d,d,d,90,90);
        path.CloseFigure();return path;
    }
    sealed class FieldFrame:Panel{
        readonly Control field;
        readonly ComboBox list;
        readonly Font face;
        ContextMenuStrip choices;
        bool dismissedByPress;
        bool hover;
        public FieldFrame(Control c){
            field=c;list=c as ComboBox;
            DoubleBuffered=true;TabStop=false;TabIndex=c.TabIndex;BackColor=paper;
            SetBounds(c.Left,c.Top,c.Width,Px(39));
            face=new Font("Microsoft YaHei UI",Px(14),FontStyle.Regular,GraphicsUnit.Pixel);
            c.Font=face;c.ForeColor=ink;c.BackColor=Color.White;
            var box=c as TextBox;
            if(box!=null){
                box.BorderStyle=BorderStyle.None;
                box.AutoSize=true;
                box.SetBounds(Px(12),(Height-box.PreferredHeight)/2,Width-Px(24),box.PreferredHeight);
                Cursor=Cursors.IBeam;
            }else{
                c.Visible=false;TabStop=true;SetStyle(ControlStyles.Selectable,true);
                AccessibleRole=AccessibleRole.ComboBox;
                choices=new ContextMenuStrip{ShowImageMargin=false,ShowCheckMargin=false,Renderer=new ChoiceRenderer(),Padding=new Padding(1,3,1,3)};
                for(int i=0;i<list.Items.Count;i++){
                    int index=i;
                    var action=new ToolStripMenuItem(list.GetItemText(list.Items[i])){AutoSize=false,Size=new Size(Width-2,Px(35)),Font=normal};
                    action.Click+=(s,e)=>{list.SelectedIndex=index;Invalidate();};
                    choices.Items.Add(action);
                }
                choices.Closed+=(s,e)=>{
                    Invalidate();
                    // WinForms can dismiss the popup before dispatching the same press to this field.
                    if(e.CloseReason!=ToolStripDropDownCloseReason.AppClicked||!IsHandleCreated||Disposing)return;
                    dismissedByPress=true;
                    BeginInvoke(new Action(()=>dismissedByPress=false));
                };
                list.SelectedIndexChanged+=(s,e)=>Invalidate();
            }
            Controls.Add(c);
            c.GotFocus+=(s,e)=>Invalidate(true);c.LostFocus+=(s,e)=>Invalidate(true);
            c.EnabledChanged+=(s,e)=>Invalidate(true);
            EventHandler entered=(s,e)=>{hover=true;Invalidate();};
            EventHandler left=(s,e)=>{hover=ClientRectangle.Contains(PointToClient(Control.MousePosition));Invalidate();};
            MouseEnter+=entered;c.MouseEnter+=entered;MouseLeave+=left;c.MouseLeave+=left;
            MouseDown+=(s,e)=>{
                if(!field.Enabled||e.Button!=MouseButtons.Left)return;
                if(list==null)field.Focus();
                else if(dismissedByPress)dismissedByPress=false;
                else if(choices.Visible)choices.Close();
                else OpenList();
            };
        }
        sealed class ChoiceRenderer:ToolStripProfessionalRenderer{
            public ChoiceRenderer(){RoundedEdges=false;}
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){e.Graphics.Clear(Color.White);}
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){
                using(var p=new Pen(Color.FromArgb(201,215,221)))e.Graphics.DrawRectangle(p,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
            }
            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e){
                if(e.Item.Selected)using(var b=new SolidBrush(Color.FromArgb(220,244,238)))e.Graphics.FillRectangle(b,2,0,e.Item.Width-4,e.Item.Height);
            }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){
                var r=new Rectangle(Px(11),0,e.Item.Width-Px(20),e.Item.Height);
                TextRenderer.DrawText(e.Graphics,e.Item.Text,normal,r,e.Item.Selected?green:ink,TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
                if(true.Equals(e.Item.Tag)){
                    int x=e.Item.Width-Px(20),y=e.Item.Height/2;
                    e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                    using(var pen=new Pen(green,Px(2)))e.Graphics.DrawLines(pen,new[]{new Point(x-Px(6),y),new Point(x-Px(2),y+Px(4)),new Point(x+Px(6),y-Px(5))});
                }
            }
        }
        public void VerifyChoice(string id){
            if(list==null)return;
            int before=list.SelectedIndex;
            OpenList();
            if(!choices.Visible||choices.Width!=Width||choices.Items.Count!=list.Items.Count)throw new Exception("open dropdown");
            using(var image=new Bitmap(choices.Width,choices.Height)){choices.DrawToBitmap(image,choices.ClientRectangle);image.Save(id+"-choices.png");}
            var press=new MouseEventArgs(MouseButtons.Left,1,Width/2,Height/2,0);
            OnMouseDown(press);
            if(choices.Visible)throw new Exception("toggle close");
            OnMouseDown(press);choices.Close(ToolStripDropDownCloseReason.AppClicked);OnMouseDown(press);
            if(choices.Visible||list.SelectedIndex!=before)throw new Exception("same press reopened");
            OnMouseDown(press);choices.Close(ToolStripDropDownCloseReason.Keyboard);
            if(choices.Visible||list.SelectedIndex!=before)throw new Exception("keyboard dismiss");
            OnMouseDown(press);if(!choices.Visible)throw new Exception("reopen dropdown");
            int next=(before+1)%list.Items.Count;
            choices.Items[next].PerformClick();choices.Close();
            if(list.SelectedIndex!=next||list.Text!=choices.Items[next].Text)throw new Exception("choice binding");
            var msg=new Message();ProcessCmdKey(ref msg,next==0?Keys.Down:Keys.Up);
            if(list.SelectedIndex!=(next==0?1:next-1))throw new Exception("arrow key");
            list.SelectedIndex=before;
        }
        void OpenList(){
            if(!list.Enabled||choices.Visible)return;
            Focus();
            for(int i=0;i<choices.Items.Count;i++)choices.Items[i].Tag=i==list.SelectedIndex;
            choices.AutoSize=false;choices.Size=new Size(Width,choices.Items.Count*Px(35)+choices.Padding.Vertical+2);
            choices.Show(this,new Point(0,Height+Px(3)));
            if(list.SelectedIndex>=0)choices.Items[list.SelectedIndex].Select();
            Invalidate();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key){
            if(list!=null&&list.Enabled){
                if(key==Keys.Space||key==Keys.F4||key==Keys.Enter||key==(Keys.Alt|Keys.Down)){OpenList();return true;}
                if(key==Keys.Down||key==Keys.Up){list.SelectedIndex=Math.Max(0,Math.Min(list.Items.Count-1,list.SelectedIndex+(key==Keys.Down?1:-1)));return true;}
            }
            return base.ProcessCmdKey(ref msg,key);
        }
        protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);Render(e.Graphics);
        }
        void Render(Graphics g){
            bool focus=Focused||field.Focused||(list!=null&&choices.Visible);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            float w=focus?Math.Max(2,scale*1.45f):Math.Max(1,scale);
            using(var path=Outline(new RectangleF(w/2,w/2,Width-w-1,Height-w-1)))
            using(var pen=new Pen(focus?green:hover?Color.FromArgb(134,163,172):Color.FromArgb(203,215,223),w)){
                g.FillPath(Brushes.White,path);g.DrawPath(pen,path);
            }
            if(list!=null){
                TextRenderer.DrawText(g,list.Text,normal,new Rectangle(Px(12),0,Width-Px(46),Height),list.Enabled?ink:muted,TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
                int x=Width-Px(19),y=Height/2,d=Px(5),h=choices.Visible?-Px(2):Px(2);
                using(var pen=new Pen(focus?green:muted,scale*1.6f)){
                    pen.StartCap=pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;
                    g.DrawLines(pen,new[]{new Point(x-d,y-h),new Point(x,y+h),new Point(x+d,y-h)});
                }
            }
        }
        protected override void Dispose(bool disposing){base.Dispose(disposing);if(disposing){if(choices!=null)choices.Dispose();face.Dispose();}}
    }
    static void StyleDialog(Control form){
        form.SuspendLayout();
        foreach(var c in form.Controls.Cast<Control>().ToArray()){
            if(c is TextBox||c is ComboBox){
                var frame=new FieldFrame(c);form.Controls.Add(frame);
                var box=c as TextBox;
                if(box!=null&&box.Tag is string){
                    EventHandler cue=(s,e)=>SendMessageW(box.Handle,0x1501,new IntPtr(1),(string)box.Tag);
                    box.HandleCreated+=cue;if(box.IsHandleCreated)cue(null,EventArgs.Empty);
                }
            }
            if(c is Button && !Object.Equals(c.Tag,"settingsTab")){
                var button=(Button)c;
                bool main=button.BackColor==green;
                button.FlatAppearance.BorderSize=0;
                button.Paint+=(s,e)=>{
                    var g=e.Graphics;g.Clear(form.BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
                    bool hover=button.ClientRectangle.Contains(button.PointToClient(Control.MousePosition));
                    var bg=main?(button.Enabled?hover?Color.FromArgb(0,93,87):green:Color.FromArgb(132,166,163)):hover?Color.FromArgb(234,245,244):Color.White;
                    using(var path=Outline(new RectangleF(1,1,button.Width-3,button.Height-3)))
                    using(var fill=new SolidBrush(bg))
                    using(var border=new Pen(button.Focused?green:main?bg:Color.FromArgb(208,219,226),scale)){
                        g.FillPath(fill,path);g.DrawPath(border,path);
                    }
                    TextRenderer.DrawText(g,button.Text,normal,button.ClientRectangle,main?Color.White:button.Enabled?ink:Color.Gray,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                    if(button.Focused)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(button.ClientRectangle,-Px(5),-Px(5)),button.ForeColor,bg);
                };
            }
        }
        form.ResumeLayout(true);
    }
}
