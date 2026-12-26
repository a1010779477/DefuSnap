using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed class ToolbarDialog : SnapForm
    {
        int Columns {get{return draft.IsTray?2:4;}}
        int Rows {get{return (tiles.Length+Columns-1)/Columns;}}
        int ExtraHeight {get{return draft.IsTray?0:48;}}
        readonly Func<ToolbarLayout,bool> commit;
        ToolbarLayout previous;
        readonly SnapUi u;
        ToolbarLayout draft;
        readonly Tile[] tiles;
        readonly SnapButton all;
        int shown,from=-1,to=-1;

        internal ToolbarDialog(ToolbarLayout draft,Func<ToolbarLayout,bool> commit=null)
        {
            this.draft=draft;this.commit=commit;
            u=new SnapUi(704,470+ExtraHeight);
            Text=draft.IsTray?"托盘菜单 · 一得截图工具":"工具栏设置 · 一得截图工具";
            StartPosition=draft.IsTray?FormStartPosition.CenterScreen:FormStartPosition.Manual;
            FormBorderStyle=FormBorderStyle.FixedDialog;
            AutoScaleMode=AutoScaleMode.None;
            MinimizeBox=MaximizeBox=ShowInTaskbar=false;
            BackColor=SnapUi.Surface;DoubleBuffered=true;
            ClientSize=u.R(0,0,704,470+ExtraHeight).Size;
            tiles=new Tile[draft.Count];
            for(int i=0;i<tiles.Length;i++){
                tiles[i]=new Tile(this,i){Bounds=u.R(20+i%Columns*(672/Columns),84+i/Columns*48,672/Columns-8,40)};
                Controls.Add(tiles[i]);
            }
            all=u.Button(this,"全部隐藏","","normal",u.R(584,13,100,33),delegate{
                for(int i=0;i<tiles.Length;i++)if(this.draft.IsVisible(i)==(shown!=0))this.draft.Toggle(i);
                Sync();
            });
            u.Button(this,"恢复默认","","flat",u.R(20,415+ExtraHeight,100,38),delegate{this.draft.Reset();Sync();});
            AcceptButton=CancelButton=u.Button(this,"关闭","","primary",u.R(573,415+ExtraHeight,111,38),Close);
            Sync();
        }
        void Sync()
        {
            if(previous!=null && commit!=null && !commit(new ToolbarLayout(draft))){
                draft=previous;
                Program.Error("未能保存菜单设置，已恢复原来的布局。请检查数据目录写入权限。");
            }
            previous=new ToolbarLayout(draft);
            shown=0;
            foreach(var tile in tiles){
                tile.Text=tile.AccessibleName=draft.Label(tile.Index);
                tile.Checked=draft.IsVisible(tile.Index);
                if(tile.Checked)shown++;
            }
            all.Text=shown==0?"全部显示":"全部隐藏";
            Invalidate(true);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g=e.Graphics;
            u.Text(g,draft.IsTray?"自定义托盘菜单":"自定义工具栏",u.Title,SnapUi.Ink,u.R(20,11,320,36));
            u.Text(g,"已勾选  "+shown+" / "+tiles.Length,u.Mid,SnapUi.Dark,u.R(410,13,159,33),ContentAlignment.MiddleRight);
            u.Text(g,draft.IsTray?"勾选要显示的功能，按住拖动排序。菜单按从左到右、从上到下的顺序排列。":"勾选要显示的工具，按住拖动排序。修改自动保存，部分工具仅在对应场景显示。",u.Mid,SnapUi.Muted,u.R(20,46,664,29));
            u.Text(g,draft.IsTray?"自动保存。「自定义托盘菜单」和「退出」始终保留。":"隐藏后快捷键仍可用，点「…」可随时恢复。",u.Small,SnapUi.Muted,u.R(20,367+ExtraHeight,350,30));
            u.Text(g,"空格键勾选    Ctrl + 方向键排序",u.Small,SnapUi.Muted,u.R(375,367+ExtraHeight,309,30),ContentAlignment.MiddleRight);
            using(var pen=new Pen(SnapUi.Line))g.DrawLine(pen,u.P(20),u.P(400+ExtraHeight),u.P(684),u.P(400+ExtraHeight));
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys data)
        {
            var tile=ActiveControl as Tile;
            if(tile!=null && from<0 && (data&~Keys.Control)==(data&Keys.KeyCode)){
                int step;
                switch(data&Keys.KeyCode){
                    case Keys.Left:step=-1;break;
                    case Keys.Right:step=1;break;
                    case Keys.Up:step=-Columns;break;
                    case Keys.Down:step=Columns;break;
                    default:return base.ProcessCmdKey(ref msg,data);
                }
                int next=tile.Index+step;
                if(next>=0 && next<tiles.Length){
                    if((data&Keys.Control)!=0){draft.Move(tile.Index,next);Sync();}
                    tiles[next].Focus();
                }
                return true;
            }
            return base.ProcessCmdKey(ref msg,data);
        }
        // Keep hit areas fixed while previewing the exact order after a drop.
        int PreviewIndex(int index)
        {
            if(to<0)return index;
            if(index==to)return from;
            if(index>=from && index<to)return index+1;
            if(index<=from && index>to)return index-1;
            return index;
        }
        int Target(Point p)
        {
            var grid=u.R(16,80,672,Rows*48);
            if(!grid.Contains(p))return -1;
            int column=(p.X-grid.Left)*Columns/grid.Width,row=(p.Y-grid.Top)*Rows/grid.Height;
            return Math.Min(tiles.Length-1,row*Columns+column);
        }
        protected override void Dispose(bool disposing){base.Dispose(disposing);if(disposing)u.Dispose();}

        sealed class Tile : CheckBox
        {
            internal readonly int Index;
            readonly ToolbarDialog form;
            Point start;
            bool pressed;
            readonly SnapHover hover;
            internal Tile(ToolbarDialog form,int index)
            {
                this.form=form;Index=index;
                Name="tool"+index;AutoSize=AutoCheck=false;
                Cursor=Cursors.Hand;DoubleBuffered=true;
                hover=new SnapHover(this);
            }
            protected override void OnClick(EventArgs e)
            {
                if(form.from>=0)return;
                form.draft.Toggle(Index);form.Sync();
                base.OnClick(e);
            }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if(e.Button==MouseButtons.Left){start=e.Location;pressed=true;}
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if(!pressed || e.Button!=MouseButtons.Left)return;
                if(form.from<0 && Math.Max(Math.Abs(e.X-start.X),Math.Abs(e.Y-start.Y))<form.u.P(5))return;
                form.from=Index;Cursor=Cursors.SizeAll;
                int next=form.Target(new Point(Left+e.X,Top+e.Y));
                if(next!=form.to){form.to=next;form.Invalidate(true);}
            }
            protected override void OnMouseUp(MouseEventArgs e)
            {
                if(e.Button==MouseButtons.Left)pressed=false;
                base.OnMouseUp(e);
                if(e.Button!=MouseButtons.Left || form.from!=Index)return;
                int next=form.Target(new Point(Left+e.X,Top+e.Y));
                EndDrag();
                if(next>=0 && next!=Index){form.draft.Move(Index,next);form.Sync();form.tiles[next].Focus();}
            }
            void EndDrag()
            {
                form.from=form.to=-1;Cursor=Cursors.Hand;form.Invalidate(true);
            }
            protected override void OnMouseCaptureChanged(EventArgs e)
            {
                base.OnMouseCaptureChanged(e);
                if(!Capture && pressed){pressed=false;if(form.from==Index)EndDrag();}
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;var u=form.u;
                int i=form.PreviewIndex(Index);
                string key=form.draft.KeyAt(i);
                bool selected=form.draft.IsVisible(i),target=form.to==Index;
                float hot=target?1:form.from>=0?0:Focused && ShowFocusCues?1:hover.Value;
                g.SmoothingMode=SmoothingMode.AntiAlias;
                var background=SnapUi.Mix(selected?SnapUi.Surface:SnapUi.Background,SnapUi.Hover,hot);
                u.Box(g,ClientRectangle,8,target?SnapUi.Mint:background,SnapUi.Mix(SnapUi.Line,SnapUi.Accent,hot));
                var check=u.R(10,11,18,18);
                u.Box(g,check,4,selected?AppTheme.Pick(SnapUi.Accent,SnapUi.Primary):SnapUi.Surface,selected?Color.Empty:SnapUi.Muted);
                if(selected)using(var p=new Pen(Color.White,2*u.Scale){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round})
                    g.DrawLines(p,new[]{new Point(u.P(14),u.P(20)),new Point(u.P(18),u.P(24)),new Point(u.P(24),u.P(16))});
                Color ink=SnapUi.Mix(selected?SnapUi.Ink:SnapUi.Muted,SnapUi.Dark,hot);
                if(form.draft.IsTray){
                    u.Text(g,(Index+1).ToString("00"),u.Small,SnapUi.Muted,u.R(40,0,34,40));
                    u.Text(g,key,u.Mid,ink,u.R(82,0,213,40));
                }else{
                    EditorForm.DrawToolbarIcon(g,key,ink,u.P(45),u.P(20),u.Scale);
                    u.Text(g,form.draft.Label(i),u.Mid,ink,u.R(61,0,77,40));
                }
                using(var b=new SolidBrush(SnapUi.Mix(Color.FromArgb(162,174,193),SnapUi.Dark,hot)))
                    for(int x=form.draft.IsTray?311:143;x<=(form.draft.IsTray?316:148);x+=5)for(int y=14;y<=24;y+=5)g.FillEllipse(b,u.R(x,y,2.5f,2.5f));
            }
        }
    }
}
