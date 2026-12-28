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
        int PreviewHeight {get{return draft.IsTray?0:86;}}
        int ExtraHeight {get{return draft.IsTray?0:48+PreviewHeight;}}
        readonly Func<ToolbarLayout,bool> commit;
        ToolbarLayout previous;
        readonly SnapUi u;
        ToolbarLayout draft;
        readonly Tile[] tiles;
        readonly SnapButton all;
        readonly SnapButton oneRow,twoRows;
        int shown,from=-1,to=-1;
        int previewFrom=-1,insert=-1;
        bool lower;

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
                tiles[i]=new Tile(this,i){Bounds=u.R(20+i%Columns*(672/Columns),84+PreviewHeight+i/Columns*48,672/Columns-8,40)};
                Controls.Add(tiles[i]);
            }
            if(!draft.IsTray){
                oneRow=u.Button(this,"一行","","normal",u.R(222,13,72,33),delegate{this.draft.TwoRows=false;Sync();});
                twoRows=u.Button(this,"两行","","normal",u.R(300,13,72,33),delegate{this.draft.TwoRows=true;Sync();});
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
            if(!draft.IsTray){oneRow.Highlight(!draft.TwoRows);twoRows.Highlight(draft.TwoRows);}
            Invalidate(true);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g=e.Graphics;
            u.Text(g,draft.IsTray?"自定义托盘菜单":"自定义工具栏",u.Title,SnapUi.Ink,u.R(20,11,320,36));
            u.Text(g,"已勾选  "+shown+" / "+tiles.Length,u.Mid,SnapUi.Dark,u.R(410,13,159,33),ContentAlignment.MiddleRight);
            u.Text(g,draft.IsTray?"勾选要显示的功能，按住拖动排序。菜单按从左到右、从上到下的顺序排列。":"勾选下方工具，拖动预览中的图标排序或换行。自动保存，各场景只显示可用工具。",u.Mid,SnapUi.Muted,u.R(20,46,664,29));
            if(!draft.IsTray){
                g.SmoothingMode=SmoothingMode.AntiAlias;
                for(int row=0;row<(draft.TwoRows?2:1);row++)PreviewRow(g,row==1,Point.Empty);
            }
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
        // Use the same row geometry for painting, hit testing and insertion.
        int PreviewRow(Graphics g,bool second,Point p)
        {
            int start=second?draft.Split:0,end=!second && draft.TwoRows?draft.Split:draft.Count;
            var row=u.R(20,draft.TwoRows?(second?120:78):96,664,38);
            if(g==null && !row.Contains(p))return -1;
            int count=0;
            for(int i=start;i<end;i++)if(draft.IsVisible(i))count++;
            int step=Math.Min(u.P(36),(row.Width-u.P(14))/Math.Max(count,1));
            int x=row.Left+(row.Width-step*count)/2,y=row.Top+row.Height/2;
            if(g!=null){
                u.Box(g,row,8,SnapUi.Background,SnapUi.Line);
                if(count==0)u.Text(g,"把工具拖到这里",u.Small,SnapUi.Muted,row,ContentAlignment.MiddleCenter);
            }
            int marker=x,hit=-1,slot=end;
            for(int i=start;i<end;i++){
                if(!draft.IsVisible(i))continue;
                int cx=x+step/2;
                if(p.X>=x && p.X<x+step)hit=i;
                if(slot==end && p.X<cx)slot=i;
                if(i<insert)marker=x+step;
                if(g!=null){
                    string key=draft.KeyAt(i);
                    Color c=(i==from || i==previewFrom)?SnapUi.Accent:SnapUi.Ink;
                    EditorForm.DrawToolbarIcon(g,key,c,cx,y,Math.Min(.92f*u.Scale,step/25f));
                }
                x+=step;
            }
            if(g!=null && insert>=0 && second==lower)
                using(var line=new Pen(SnapUi.Accent,Math.Max(2,u.P(2))))g.DrawLine(line,marker,row.Top+u.P(4),marker,row.Bottom-u.P(4));
            if(g==null && (previewFrom>=0 || from>=0)){insert=slot;lower=second;}
            return hit;
        }
        void PreviewTarget(Point point)
        {
            insert=-1;
            if(draft.IsTray)return;
            PreviewRow(null,false,point);
            if(draft.TwoRows)PreviewRow(null,true,point);
            Invalidate();
        }
        protected override void OnMouseDown(MouseEventArgs e){
            base.OnMouseDown(e);
            if(draft.IsTray || e.Button!=MouseButtons.Left)return;
            previewFrom=PreviewRow(null,false,e.Location);
            if(previewFrom<0 && draft.TwoRows)previewFrom=PreviewRow(null,true,e.Location);
            if(previewFrom>=0){Capture=true;Cursor=Cursors.SizeAll;Invalidate();}
        }
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);
            if(previewFrom>=0)PreviewTarget(e.Location);
        }
        protected override void OnMouseUp(MouseEventArgs e){
            base.OnMouseUp(e);
            if(previewFrom<0 || e.Button!=MouseButtons.Left)return;
            PreviewTarget(e.Location);
            if(insert>=0)draft.Drop(previewFrom,insert,lower);
            previewFrom=insert=-1;Cursor=Cursors.Default;Capture=false;Sync();
        }
        protected override void OnMouseCaptureChanged(EventArgs e){
            base.OnMouseCaptureChanged(e);
            if(!Capture && previewFrom>=0){previewFrom=insert=-1;Cursor=Cursors.Default;Invalidate();}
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
            var grid=u.R(16,80+PreviewHeight,672,Rows*48);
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
                form.PreviewTarget(new Point(Left+e.X,Top+e.Y));
                int next=form.Target(new Point(Left+e.X,Top+e.Y));
                if(next!=form.to){form.to=next;form.Invalidate(true);}
            }
            protected override void OnMouseUp(MouseEventArgs e)
            {
                if(e.Button==MouseButtons.Left)pressed=false;
                base.OnMouseUp(e);
                if(e.Button!=MouseButtons.Left || form.from!=Index)return;
                int next=form.Target(new Point(Left+e.X,Top+e.Y));
                form.PreviewTarget(new Point(Left+e.X,Top+e.Y));
                if(form.insert>=0){
                    form.draft.Drop(Index,form.insert,form.lower);EndDrag();form.Sync();return;
                }
                EndDrag();
                if(next>=0 && next!=Index){form.draft.Move(Index,next);form.Sync();form.tiles[next].Focus();}
            }
            void EndDrag()
            {
                form.insert=form.from=form.to=-1;Cursor=Cursors.Hand;form.Invalidate(true);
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
