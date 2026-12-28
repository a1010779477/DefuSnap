using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed class OcrGrid : Control
    {
        readonly SnapUi ui;
        readonly Font glyph, latin;
        readonly VScrollBar scroll=new VScrollBar();
        readonly Timer pan=new Timer {Interval=75};
        readonly ContextMenuStrip menu=new ContextMenuStrip {ShowImageMargin=false};
        readonly int step, margin;
        int pitch;
        int hover=-1, caret=-1, visible, columns;
        Point pointer;
        List<OcrSelection.Row> rows;
        // Marks use the recognizer's UTF-16 offsets. Keep them out of the
        // result text so that copying a table leaves all separators intact.
        HashSet<int> uncertain=new HashSet<int>();
        string markedText;
        internal int ReviewCount {get{return uncertain.Count;}}
        internal bool NeedsReview(int index){return uncertain.Contains(Model.Position(index));}
        internal static Color ReviewInk {get{return AppTheme.Pick(Color.FromArgb(144,64,0),Color.FromArgb(255,202,111));}}
        public OcrSelection Model { get; private set; }
        public event Action Changed;
        public event Action<int> EditRequested;
        public event Action<string> Hint;
        static readonly string[][] alternatives={
            new[]{"0","O","o","〇"},new[]{"1","I","l"},new[]{"B","8"},new[]{"S","5"},
            new[]{"，",","},new[]{"。","."},
            new[]{"：",":"},new[]{"；",";"},new[]{"？","?"},new[]{"！","!"},new[]{"（","("},new[]{"）",")"}
        };

        public OcrGrid(SnapUi u)
        {
            ui=u;
            step=u.P(30); pitch=u.P(35); margin=u.P(42);
            glyph=new Font("Microsoft YaHei UI",u.P(16),FontStyle.Regular,GraphicsUnit.Pixel);
            latin=new Font("Consolas",u.P(18),FontStyle.Regular,GraphicsUnit.Pixel);
            AccessibleName="逐字选择识别结果";
            BackColor=SnapUi.Surface; TabStop=true;
            SetStyle(ControlStyles.Selectable|ControlStyles.UserPaint|ControlStyles.ResizeRedraw|
                ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
            scroll.Dock=DockStyle.Right; scroll.TabStop=false; scroll.Visible=false;
            scroll.ValueChanged+=delegate{Invalidate();};
            Controls.Add(scroll);
            pan.Tick+=delegate{
                if(Model==null || !Model.Dragging){pan.Stop();return;}
                int delta=pointer.Y<0 ? -1 : pointer.Y>=Height ? 1 : 0;
                if(delta==0){pan.Stop();return;}
                ScrollRows(delta);
                Extend(pointer);
            };
            menu.Font=ui.Normal;
            LightMenu.Style(menu);
        }

        public void SetText(string value,OcrLayout layout=null)
        {
            Model=Model==null ? new OcrSelection(value) : Model.Edited(value);
            if(layout!=null){
                uncertain.Clear();
                markedText=Model.Text;
                foreach(var glyph in layout.Glyphs){
                    int pos=glyph.Offset;
                    if(glyph.Uncertain && pos>=0 && pos<markedText.Length && "1Il0Oo〇B8S5|一".IndexOf(markedText[pos])>=0)
                        uncertain.Add(pos);
                }
            }else TrackEdit(Model.Text);
            SetHover(-1);caret=-1;
            LayoutGrid();
            Notify();
        }

        // Track one edit at a time while the grid is hidden. The caret
        // distinguishes which repeated glyph was inserted or deleted.
        internal void TrackEdit(string text,int caretAfter=-1)
        {
            if(uncertain.Count==0 || markedText==text)return;
            int delta=text.Length-markedText.Length,limit=Math.Min(text.Length,markedText.Length);
            int front=0,back=0;
            while(front<limit && markedText[front]==text[front])front++;
            while(back<limit && markedText[markedText.Length-1-back]==text[text.Length-1-back])back++;
            if(front+back>limit && caretAfter>=0)
                front=Math.Max(limit-back,Math.Min(front,caretAfter-Math.Max(0,delta)));
            back=Math.Min(back,limit-front);
            var kept=new HashSet<int>();
            foreach(int pos in uncertain){
                if(pos<front)kept.Add(pos);
                else if(pos>=markedText.Length-back)kept.Add(pos+delta);
            }
            uncertain=kept;
            markedText=text;
        }

        void LayoutGrid()
        {
            if(Model==null)return;
            visible=Math.Max(1,ClientSize.Height/ui.P(35));
            pitch=Math.Max(1,ClientSize.Height/visible);
            columns=Math.Max(1,(Width-margin-scroll.Width)/step);
            rows=Model.Wrap(columns);
            scroll.LargeChange=visible;
            scroll.Maximum=Math.Max(0,rows.Count-1);
            scroll.Value=Math.Min(scroll.Value,Math.Max(0,rows.Count-visible));
            scroll.Visible=rows.Count>visible;
            Invalidate();
        }
        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);LayoutGrid();
        }

        void ScrollRows(int delta)
        {
            if(rows==null)return;
            scroll.Value=Math.Max(0,Math.Min(scroll.Value+delta,rows.Count-visible));
            SetHover(-1);
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            ScrollRows(-Math.Sign(e.Delta)*Math.Max(1,Math.Abs(e.Delta)/120)*3);
            if(Model!=null && Model.Dragging)Extend(e.Location);
            else SetHover(Hit(e.Location,false));
        }

        int Hit(Point point,bool extending)
        {
            if(rows==null || Model.Count==0)return -1;
            int line=Math.Min(rows.Count-1,scroll.Value+Math.Min(visible-1,Math.Max(0,point.Y)/pitch));
            var row=rows[line];
            int col=(point.X-margin)/step;
            if(!extending && (!ClientRectangle.Contains(point) || point.Y/pitch>=visible || point.Y/pitch+scroll.Value>=rows.Count ||
                point.X<margin || col>=row.Count))return -1;
            if(row.Count==0 && caret<row.First)return Math.Max(0,row.First-1);
            return Math.Min(Model.Count-1,row.First+Math.Max(0,Math.Min(row.Count-1,col)));
        }
        void Notify()
        {
            Invalidate();
            if(Changed!=null)Changed();
        }
        internal void SelectFromImage(int anchor,int index)
        {
            Model.SelectAll(false);
            Model.Begin(anchor);Model.Extend(index);Model.End();
            caret=index;
            RevealCaret();
            Notify();
        }
        void Extend(Point point)
        {
            int index=Hit(point,true);
            if(index<0 || caret==index)return;
            caret=index;
            Model.Extend(index);
            Notify();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int index=Hit(e.Location,false);
            if(index<0)return;
            Focus();
            if(e.Button==MouseButtons.Right){Correct(index,e.Location);return;}
            if(e.Button!=MouseButtons.Left)return;
            pointer=e.Location; caret=index;
            Model.Begin(index); Capture=true; Notify();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            pointer=e.Location;
            if(Model!=null && Model.Dragging)
            {
                Extend(pointer);
                pan.Enabled=pointer.Y<0 || pointer.Y>=Height;
            }
            SetHover(Hit(pointer,false));
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if(e.Button==MouseButtons.Left && Model!=null && Model.Dragging)
            {
                Extend(e.Location); Model.End();pan.Stop();Capture=false;Notify();
            }
            base.OnMouseUp(e);
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if(!Capture && Model!=null && Model.Dragging){Model.End();pan.Stop();Notify();}
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);SetHover(-1);
        }

        static string Description(string c)
        {
            switch(c){
                case "O":return "大写字母 O";
                case "o":return "小写字母 o";
                case "0":return "数字 0";
                case "〇":return "汉字 〇";
                case "I":return "大写字母 I";
                case "l":return "小写字母 l";
                case "1":return "数字 1";
                case "B":case "S":return "大写字母 "+c;
                case "8":case "5":return "数字 "+c;
                case ",":return "英文逗号 ,";
                case "，":return "中文逗号 ，";
                case "。":return "中文句号 。";
                case ".":return "英文句点 .";
                default:return ((int)c[0]<128 ? "半角 " : "全角 ")+c;
            }
        }
        static string[] Alternatives(string symbol)
        {
            foreach(string[] group in alternatives)if(Array.IndexOf(group,symbol)>=0)return group;
            return null;
        }
        void SetHover(int value)
        {
            if(hover==value)return;
            hover=value;Cursor=hover>=0 ? Cursors.Hand : Cursors.Default;
            string info=null;
            if(hover>=0)
            {
                string c=Model[hover];
                if(NeedsReview(hover))info="待核对 "+Description(c)+" · 右键校对";
                else if(Alternatives(c)!=null)info=Description(c)+"    ·    右键可快速替换";
                if(String.IsNullOrWhiteSpace(c))info="空白字符    ·    原样复制";
            }
            if(Hint!=null)Hint(info);
            Invalidate();
        }
        void Resolve(int index,string replacement)
        {
            int pos=Model.Position(index);
            uncertain.Remove(pos);
            SetText(Model.Text.Remove(pos,Model[index].Length).Insert(pos,replacement));
        }
        void Correct(int index,Point location)
        {
            if(BuildCorrections(index))menu.Show(this,location);
            else if(EditRequested!=null)EditRequested(index);
        }
        bool BuildCorrections(int index)
        {
            var group=Alternatives(Model[index]);
            if(group==null && NeedsReview(index) && (Model[index]=="|" || Model[index]=="一"))
                group=new[]{"1","I","l"};
            if(group==null)return false;
            while(menu.Items.Count>0){var item=menu.Items[0];menu.Items.RemoveAt(0);item.Dispose();}
            if(NeedsReview(index))
                menu.Items.Add("确认是 "+Description(Model[index]),null,delegate{Resolve(index,Model[index]);});
            foreach(string c in group)
            {
                if(c==Model[index])continue;
                string replacement=c;
                menu.Items.Add("换为 "+Description(c),null,delegate{Resolve(index,replacement);});
            }
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("编辑这段文字",null,delegate{if(EditRequested!=null)EditRequested(index);});
            return true;
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch(keyData & Keys.KeyCode){
                case Keys.Up:case Keys.Down:case Keys.Left:case Keys.Right:
                case Keys.Home:case Keys.End:case Keys.PageUp:case Keys.PageDown:
                case Keys.Space:return true;
            }
            return base.IsInputKey(keyData);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if(Model==null || Model.Count==0 || Model.Dragging)return;
            int i=Math.Max(0,caret);
            switch(e.KeyCode){
                case Keys.Home:i=0;break;
                case Keys.End:i=Model.Count-1;break;
                case Keys.Left:i--;break;
                case Keys.Right:i++;break;
                case Keys.PageUp:ScrollRows(-visible);i=rows[scroll.Value].First;break;
                case Keys.PageDown:ScrollRows(visible);i=rows[scroll.Value].First;break;
                case Keys.Up:case Keys.Down:
                    int line=RowOf(i);
                    int dest=Math.Max(0,Math.Min(rows.Count-1,line+(e.KeyCode==Keys.Up ? -1 : 1)));
                    i=rows[dest].First+Math.Max(0,Math.Min(i-rows[line].First,rows[dest].Count-1));break;
                case Keys.Space:Model.Begin(i);Model.End();Notify();break;
                default:return;
            }
            e.Handled=e.SuppressKeyPress=true;
            caret=Math.Max(0,Math.Min(Model.Count-1,i));
            RevealCaret();
        }
        void RevealCaret()
        {
            int row=RowOf(caret);
            if(row<scroll.Value)scroll.Value=row;
            if(row>=scroll.Value+visible)scroll.Value=row-visible+1;
            SetHover(-1);Invalidate();
        }
        int RowOf(int index)
        {
            return rows.FindIndex(r=>r.First<=index && r.First+r.Count>index);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if(Model==null)return;
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            int side=step-ui.P(3), top=scroll.Value;
            for(int r=top;r<Math.Min(rows.Count,top+visible);r++)
            {
                var row=rows[r];
                int y=(r-top)*pitch+(pitch-side)/2;
                bool hotRow=hover>=row.First && hover<row.First+row.Count;
                if(row.Number>0)
                    ui.Text(g,row.Number.ToString(),ui.Small,hotRow?SnapUi.Dark:SnapUi.Muted,new Rectangle(0,y,margin-ui.P(10),side),ContentAlignment.MiddleRight);
                for(int c=0;c<row.Count;c++)
                {
                    int i=row.First+c;
                    bool sel=Model.Selected(i),hot=hover==i || (caret==i && Focused && ShowFocusCues);
                    var cell=new Rectangle(margin+c*step,y,side,side);
                    if(hot){
                        // Leave the hit rectangle in the fixed grid, even while dragging.
                        ui.Box(g,cell,6,SnapUi.Mint,Color.Empty);
                        cell.Offset(0,-Math.Max(1,ui.P(1)));
                    }
                    bool review=NeedsReview(i);
                    Color fill=sel ? (hot?SnapUi.PrimaryHot:SnapUi.Primary) : hot ? SnapUi.Hover : SnapUi.Surface;
                    Color edge=hot ? SnapUi.Accent : sel ? SnapUi.Primary : SnapUi.Line;
                    if(review && !sel){
                        fill=AppTheme.Pick(Color.FromArgb(255,242,205),Color.FromArgb(83,56,23));
                        edge=AppTheme.Pick(Color.FromArgb(213,121,16),Color.FromArgb(234,163,59));
                    }
                    ui.Box(g,cell,6,fill,edge);
                    if(review){
                        int inset=ui.P(7);
                        using(var marker=new SolidBrush(sel ? Color.FromArgb(255,220,109) : ReviewInk))
                            g.FillRectangle(marker,cell.Left+inset,cell.Bottom-ui.P(4),side-2*inset,ui.P(2));
                    }
                    string label=Model[i];
                    bool blank=String.IsNullOrWhiteSpace(label);
                    if(blank)label=label=="\t" ? "→" : "·";
                    ui.Text(g,label,label[0]<128 ? latin : glyph,sel ? Color.White : review ? ReviewInk : hot ? SnapUi.Dark : blank ? SnapUi.Muted : SnapUi.Ink,cell,ContentAlignment.MiddleCenter);
                }
            }
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing){pan.Dispose();menu.Dispose();glyph.Dispose();latin.Dispose();}
            base.Dispose(disposing);
        }
    }
}
