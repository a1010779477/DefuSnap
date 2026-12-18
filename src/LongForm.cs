using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Diagnostics;

namespace DefuSnap
{
    internal sealed class LongForm:Form
    {
        public event Action<Bitmap> Finished;
        readonly int axis;
        readonly Rectangle rect,work;
        readonly SnapUi u=new SnapUi(768,260);
        readonly Timer timer=new Timer {Interval=75};
        readonly Stopwatch clock=Stopwatch.StartNew();
        readonly ContextMenuStrip popup=new ContextMenuStrip();
        readonly string[] names={"竖向","横向","全向"};
        readonly string[] arrows={"↓ 向下","→ 向右","↑ 向上","← 向左"};
        readonly Rectangle[] boxes;
        Stitcher engine;
        ScrollBridge bridge;
        Outline outline;
        Bitmap preview;
        string message="请稍候，正在获取第一帧";
        bool protectedBar,drag,disposed,large,finishing,started,working,enter,esc,pauseMenu,notice;
        bool unresolved,holes,refreshPreview;
        Point offset;
        int direction,hover=-1,automation,attempts,stale,ticks,lastDir=-1;
        Size total;
        double fill;
        long nextStep,lastChanged,readyAt,finalAt;
        public LongForm(Rectangle selected,int mode)
        {
            axis=mode;rect=selected;total=rect.Size;work=Screen.FromRectangle(rect).WorkingArea;
            direction=axis==1?1:0;
            boxes=new[]{u.R(11,9,86,58),u.R(328,17,86,40),u.R(422,17,90,40),u.R(520,17,90,40),u.R(619,17,78,40),u.R(704,17,37,40)};
            FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
            TopMost=true;AutoScaleMode=AutoScaleMode.None;
            DoubleBuffered=true;BackColor=Color.White;
            Text="德芙截图工具 · "+names[axis]+"长截图";
            popup.Font=new Font("Microsoft YaHei UI",9.5f);
            popup.Closed+=delegate{pauseMenu=false;};
            LayoutBar();
            timer.Tick+=OnTick;
        }
        void LayoutBar(){
            int w=u.P(752),h=u.P(large?336:76);
            int y=rect.Bottom+u.P(7);
            if(y+h>work.Bottom)y=rect.Top-u.P(7)-h;
            if(y<work.Top)y=work.Bottom-h-u.P(9);
            int x=rect.Right-w;
            if(IsHandleCreated){x=Left;y=Top;}
            Bounds=new Rectangle(Math.Max(work.Left,Math.Min(work.Right-w,x)),Math.Max(work.Top,Math.Min(work.Bottom-h,y)),w,h);
            using(var r=Rounded()){ Region=new Region(r); }
            Invalidate();
        }
        GraphicsPath Rounded(){
            var p=new GraphicsPath();float d=u.P(24);
            p.AddArc(0,0,d,d,180,90);p.AddArc(Width-d,0,d,d,270,90);
            p.AddArc(Width-d,Height-d,d,d,0,90);p.AddArc(0,Height-d,d,d,90,90);p.CloseFigure();return p;
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams{
            get{var p=base.CreateParams;p.ExStyle|=0x08000000|0x80;return p;}
        }
        protected override void OnShown(EventArgs e){
            base.OnShown(e);
            protectedBar=ScrollBridge.SetWindowDisplayAffinity(Handle,0x11);
            outline=new Outline(rect,Math.Max(2,u.P(2)));outline.Show(this);
            enter=ScrollBridge.RegisterHotKey(Handle,21,0x4000,(uint)Keys.Enter);
            esc=ScrollBridge.RegisterHotKey(Handle,22,0x4000,(uint)Keys.Escape);
            readyAt=clock.ElapsedMilliseconds+145;
            timer.Start();
        }
        protected override void WndProc(ref Message m){
            if(m.Msg==0x312 && !pauseMenu && !notice){
                if(m.WParam.ToInt32()==21){Finish();return;}
                if(m.WParam.ToInt32()==22){Close();return;}
            }
            if(m.Msg==0x21){m.Result=new IntPtr(3);return;}
            base.WndProc(ref m);
        }
        Bitmap Grab(){
            if(protectedBar || !Bounds.IntersectsWith(rect))return Program.Grab(rect);
            try{Hide();ScrollBridge.DwmFlush();return Program.Grab(rect);}
            finally{Show();if(outline!=null)outline.Show();}
        }
        async void OnTick(object sender,EventArgs e)
        {
            if(disposed || working || notice || pauseMenu || clock.ElapsedMilliseconds<readyAt)return;
            working=true;
            try{
                if(!started){
                    bridge=new ScrollBridge(rect,Handle,axis);
                    bridge.Horizontal=axis==1;
                    using(var b=Grab())engine=new Stitcher(b,axis);
                    started=true;
                    message=IdleMessage();
                    UpdatePreview();
                    Invalidate();return;
                }
                bool good;
                int oldArea=total.Width*total.Height;
                double oldFill=fill;
                engine.LockBounds=automation==2;
                using(Bitmap frame=Grab()){
                    good=await Task.Run(()=>engine.Add(frame));
                }
                if(disposed)return;
                if(good){
                    unresolved=false;
                    lastChanged=clock.ElapsedMilliseconds;
                    if(finishing)finalAt=lastChanged+160;
                    UpdatePreview();attempts=0;
                    if(automation==2 && fill>oldFill+0.000001)stale=0;
                    if(automation==1 && total.Width*total.Height!=oldArea)stale=0;
                    message=holes?"橙色是缺口，可自动补齐":"已对齐，可滚动或拖动滚动条";
                    Invalidate();
                }else if(!engine.Unchanged){
                    unresolved=true;
                    if(automation!=0 && clock.ElapsedMilliseconds-lastChanged>340)Stop(engine.Status);
                    else{message=engine.Status;Invalidate();}
                }else if(unresolved){
                    unresolved=false;message=IdleMessage();Invalidate();
                }
                if(refreshPreview){UpdatePreview();Invalidate();}
                if(finishing && clock.ElapsedMilliseconds>=finalAt){FinishFrame();return;}
                if(automation!=0 && !finishing)Advance();
            }catch(Exception ex){
                if(!disposed){timer.Stop();Close();Program.Error("无法继续长截图。\n"+ex.Message);}
            }finally{
                working=false;
                if(disposed && engine!=null){engine.Dispose();engine=null;}
            }
        }
        string IdleMessage(){
            if(holes)return "橙色是缺口，可自动补齐";
            if(direction%2==1)return bridge!=null && !bridge.Hooked?"拖动横向滚动条或自动滚动":"滚轮横移，也可拖动滚动条";
            return axis==2?"先滚动，再点方向切换横向":"慢滚或拖动滚动条，保留重叠";
        }
        void UpdatePreview(){
            total=engine.Size;holes=engine.HasHoles;fill=engine.Coverage;
            if(preview!=null)preview.Dispose();
            preview=engine.Preview(u.P(large?710:112),u.P(large?240:74));refreshPreview=false;
        }
        void Stop(string text){
            automation=0;attempts=stale=ticks=0;message=text;Invalidate();
        }
        void Start(int mode){
            if(!started || finishing)return;
            if(automation==mode){Stop("已暂停，可手动滚动");return;}
            if(mode==2 && !holes)return;
            automation=mode;attempts=stale=ticks=0;lastDir=-1;
            nextStep=clock.ElapsedMilliseconds;
            message=mode==2?"正在定位缺口…":"准备自动滚动…";Invalidate();
        }
        int FillDirection(){
            Point? gap=engine.Gap;if(!gap.HasValue)return -1;
            int x=gap.Value.X-engine.Position.X,y=gap.Value.Y-engine.Position.Y;
            // Move one axis at a time so there is always a recognizable overlap.
            if(x>=0 && x<rect.Width){
                if(y<0)return 2;if(y>=rect.Height)return 0;
            }
            if(y>=0 && y<rect.Height){
                if(x<0)return 3;if(x>=rect.Width)return 1;
            }
            if(lastDir==0 && y>=rect.Height)return 0;
            if(lastDir==2 && y<0)return 2;
            if(x<0)return 3;if(x>=rect.Width)return 1;
            return -1;
        }
        void Advance(){
            if(automation==2 && !holes){Stop("已补齐，点完成检查长图");return;}
            long now=clock.ElapsedMilliseconds;
            if(now<nextStep || now-lastChanged<155 || unresolved)return;
            int d=automation==1?direction:FillDirection();
            if(d<0){Stop("请检查预览，必要时手动补齐");return;}
            if(lastDir!=d)attempts=0;
            if(attempts>=3){
                Stop(d%2==1?"未继续横移，可换方式或拖动":"已到边界或页面未响应");return;
            }
            if(stale>=55 || ticks>=600){Stop("已暂停，检查预览后可继续");return;}
            if(!bridge.Step(d%2==1,d>=2?-1:1)){
                Stop("窗口被遮挡或不支持自动滚动");return;
            }
            lastDir=d;attempts++;ticks++;stale++;nextStep=now+365;
            message=(automation==2?"补齐中  ":"自动滚动  ")+arrows[d]+"  ·  点暂停停止";
            Invalidate();
        }
        public void Finish(){
            if(!started || finishing || pauseMenu || notice || disposed)return;
            Stop("正在检查最后一帧…");
            finishing=true;finalAt=clock.ElapsedMilliseconds+220;
        }
        void FinishFrame(){
            finishing=false;notice=true;
            try{
                if(holes){
                    DialogResult r=MessageBox.Show(this,"还差 "+Math.Max(1,Math.Ceiling((1-fill)*100))+"% 的区域。是否自动滚动补齐？\n\n选“否”将保留白色缺口进入编辑，选“取消”可手动继续。","全向长截图",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);
                    if(r==DialogResult.Yes){Start(2);return;}
                    if(r!=DialogResult.No){Stop(IdleMessage());return;}
                }else if(unresolved){
                    if(MessageBox.Show(this,"最后一帧未能对齐，仅使用之前已拼接的画面吗？\n选择“否”后可回滚一些再试。","检查长截图",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes){
                        Stop(engine.Status);return;
                    }
                }
                timer.Stop();
                var b=engine.Render();
                if(Finished!=null)Finished(b);else b.Dispose();
                Close();
            }finally{notice=false;}
        }
        void ChooseDirection(){
            Stop(IdleMessage());pauseMenu=true;popup.Items.Clear();
            for(int i=0;i<4;i++){
                if(axis!=2 && axis!=i%2)continue;
                int d=i;
                var item=new ToolStripMenuItem(arrows[d]+(d%2==0?"  竖向":"  横向"));
                item.Checked=d==direction;
                item.Click+=delegate{direction=d;bridge.Horizontal=d%2==1;Stop(IdleMessage());};
                popup.Items.Add(item);
            }
            if(axis!=0){
                popup.Items.Add(new ToolStripSeparator());
                string[] captions={"横移方式  ·  横向滚轮","横移方式  ·  Shift + 滚轮","横移方式  ·  横滚动条"};
                for(int i=0;i<3;i++){
                    int method=i;var item=new ToolStripMenuItem(captions[i]);item.Checked=i==bridge.Method;
                    item.Click+=delegate{bridge.Method=method;if(direction%2==0)direction=1;bridge.Horizontal=true;Stop(IdleMessage());};
                    popup.Items.Add(item);
                }
            }
            popup.Show(this,new Point(boxes[1].Left,boxes[1].Bottom));
        }
        int Hit(Point p){for(int i=0;i<boxes.Length;i++)if(boxes[i].Contains(p))return i;return -1;}
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);
            if(drag){
                Point screen=PointToScreen(e.Location);
                Location=new Point(Math.Max(work.Left,Math.Min(work.Right-Width,screen.X-offset.X)),Math.Max(work.Top,Math.Min(work.Bottom-Height,screen.Y-offset.Y)));return;
            }
            int i=Hit(e.Location);
            if(i!=hover){hover=i;Invalidate();}
            Cursor=i<0?Cursors.SizeAll:Cursors.Hand;
        }
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=-1;Invalidate();}
        protected override void OnMouseDown(MouseEventArgs e){
            base.OnMouseDown(e);
            if(e.Button!=MouseButtons.Left)return;
            if(Hit(e.Location)==-1){drag=true;offset=e.Location;Capture=true;}
        }
        protected override void OnMouseUp(MouseEventArgs e){
            base.OnMouseUp(e);
            if(drag){Capture=false;drag=false;return;}
            if(e.Button!=MouseButtons.Left)return;
            int i=Hit(e.Location);
            if(i==5){Close();return;}
            if(!started || finishing)return;
            switch(i){
                case 0: large=!large;refreshPreview=true;LayoutBar();break;
                case 1: ChooseDirection();break;
                case 2: Start(1);break;
                case 3: if(axis==2)Start(2);else ChooseDirection();break;
                case 4: Finish();break;
            }
        }
        void Picture(Graphics g,Rectangle box){
            u.Box(g,box,7,SnapUi.Background,SnapUi.Line);
            if(preview==null)return;
            float zoom=Math.Min((box.Width-6f)/preview.Width,(box.Height-6f)/preview.Height);
            int w=Math.Max(1,(int)Math.Round(preview.Width*zoom)),h=Math.Max(1,(int)Math.Round(preview.Height*zoom));
            g.DrawImage(preview,new Rectangle(box.Left+(box.Width-w)/2,box.Top+(box.Height-h)/2,w,h));
        }
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            u.Box(g,ClientRectangle,12,Color.White,Color.FromArgb(125,155,167));
            Picture(g,boxes[0]);
            u.Text(g,names[axis]+"  "+total.Width+" × "+total.Height+(axis==2 && started?"   "+Math.Floor(fill*100)+"%":""),u.Strong,SnapUi.Ink,u.R(110,12,215,25));
            u.Text(g,message,u.Mid,unresolved?SnapUi.Danger:SnapUi.Muted,u.R(110,37,215,26));
            string[] labels={"",arrows[direction]+" ▾",automation==1?"暂停滚动":"自动滚动",automation==2?"暂停补齐":"自动补齐","完成","×"};
            for(int i=1;i<6;i++){
                bool enabled=started && !finishing && (i!=3 || holes);
                if(i==5)enabled=true;
                if(i==3 && axis!=2){
                    u.Text(g,enter?"Enter 完成":"拖动浮窗",u.Small,SnapUi.Muted,boxes[i],ContentAlignment.MiddleCenter);continue;
                }
                Color fillColor=i==4?SnapUi.Accent:hover==i && enabled?SnapUi.Mint:i==1?SnapUi.Background:Color.White;
                Color ink=i==4?Color.White:i==5?SnapUi.Muted:hover==i || i==3?SnapUi.Dark:SnapUi.Ink;
                if(!enabled){fillColor=SnapUi.Background;ink=Color.FromArgb(164,173,181);}
                u.Box(g,boxes[i],8,fillColor,i>=4?Color.Empty:SnapUi.Line);
                u.Text(g,labels[i],i==5?u.Title:u.Strong,ink,boxes[i],ContentAlignment.MiddleCenter);
            }
            if(large)Picture(g,u.R(12,76,728,248));
        }
        protected override void Dispose(bool managed){
            if(managed && !disposed){
                disposed=true;timer.Dispose();
                if(IsHandleCreated){
                    if(enter)ScrollBridge.UnregisterHotKey(Handle,21);
                    if(esc)ScrollBridge.UnregisterHotKey(Handle,22);
                }
                if(bridge!=null)bridge.Dispose();
                if(outline!=null)outline.Dispose();
                if(!working && engine!=null){engine.Dispose();engine=null;}
                if(preview!=null)preview.Dispose();
                popup.Dispose();u.Dispose();
            }
            base.Dispose(managed);
        }
    }
}
