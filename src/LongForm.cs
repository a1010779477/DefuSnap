using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Diagnostics;

namespace DefuSnap
{
    internal sealed partial class LongForm:Form
    {
        public event Action<Bitmap> Finished;
        readonly int axis;
        readonly Rectangle rect,work;
        readonly SnapUi u=new SnapUi(786,390);
        readonly Timer timer=new Timer {Interval=34};
        readonly Stopwatch clock=Stopwatch.StartNew();
        readonly ContextMenuStrip popup=new ContextMenuStrip();
        readonly string[] names={"竖向","横向","全向"};
        readonly string[] arrows={"↓ 向下","→ 向右","↑ 向上","← 向左"};
        readonly Rectangle[] boxes;
        Stitcher engine;
        ScrollBridge bridge;
        Outline outline;
        Bitmap preview;
        string message="正在准备第一帧…";
        bool protectedBar,drag,disposed,large,finishing,started,working,enter,esc,pauseMenu,notice;
        bool holes,refreshPreview,verticalDone,horizontalDone;
        Point offset;
        int phase,direction,hover=-1,automation,verticalDir,horizontalDir=1;
        Size total;
        double fill;
        long readyAt,finalAt;
        int BarHeight {get{return axis==2?108:84;}}
        public LongForm(Rectangle selected,int mode)
        {
            axis=mode;rect=selected;total=rect.Size;work=Screen.FromRectangle(rect).WorkingArea;
            phase=axis==2?-1:axis;direction=axis==1?1:0;
            int y=axis==2?57:22;
            boxes=new[]{u.R(12,11,84,BarHeight-22),u.R(338,y,104,39),u.R(451,y,122,39),
                u.R(584,y,125,39),u.R(717,(BarHeight-40)/2,38,40),
                u.R(338,11,67,36),u.R(408,11,76,36),u.R(497,11,67,36),u.R(567,11,76,36),u.R(654,11,55,36)};
            FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
            TopMost=true;AutoScaleMode=AutoScaleMode.None;
            DoubleBuffered=true;BackColor=Color.White;
            Text="德芙截图工具 · "+names[axis]+"长截图";
            popup.Font=new Font("Microsoft YaHei UI",9.5f);
            popup.Closed+=delegate{pauseMenu=false;readyAt=clock.ElapsedMilliseconds+110;};
            LayoutBar();
            timer.Tick+=OnTick;
        }
        void LayoutBar(){
            int w=u.P(764),h=u.P(BarHeight+(large?260:0));
            int y=rect.Bottom+u.P(7);
            if(y+h>work.Bottom)y=rect.Top-u.P(7)-h;
            if(y<work.Top)y=work.Bottom-h-u.P(9);
            int x=rect.Right-w;
            if(IsHandleCreated){
                x=Left;
                // Prefer a location outside the capture when expanding.
                if(!large || (Top+h<=work.Bottom && (Top>=rect.Bottom || Top+h<=rect.Top)))y=Top;
            }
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
            Hotkeys(true);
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

        void Hotkeys(bool on){
            if(!IsHandleCreated)return;
            if(on){
                if(!enter)enter=ScrollBridge.RegisterHotKey(Handle,21,0x4000,(uint)Keys.Enter);
                if(!esc)esc=ScrollBridge.RegisterHotKey(Handle,22,0x4000,(uint)Keys.Escape);
            }else{
                if(enter)ScrollBridge.UnregisterHotKey(Handle,21);
                if(esc)ScrollBridge.UnregisterHotKey(Handle,22);
                enter=esc=false;
            }
        }
        void Say(string text){
            if(message!=text){message=text;Invalidate();}
        }
        string IdleMessage(){
            if(axis==2){
                if(phase<0)return "先选竖向，再截横向，最后补齐";
                if(phase==2)return holes?"点全向自动，补齐橙色区域":"区域已完整，可继续或完成";
                return phase==0?"滚到目标行，点竖向完成":"滚到目标列，点横向完成";
            }
            return direction%2==1?"可横滚、拖动滚动条或自动截":"滚动滚轮或拖动滚动条";
        }
        string AutoLabel{
            get{
                if(repairing)return "停止补接";
                if(automation==2)return "停止补齐";
                if(automation==1)return "停止"+names[direction%2];
                if(axis!=2)return "自动滚动";
                return phase<0?"自动截图":names[phase]+"自动";
            }
        }
        void SelectPhase(int value){
            if(!started || finishing || (axis!=2 && value!=axis))return;
            Halt();
            phase=value;
            if(phase==0){direction=verticalDir;verticalDone=false;}
            if(phase==1){direction=horizontalDir;horizontalDone=false;}
            bridge.Horizontal=direction%2==1;
            Say(IdleMessage());Invalidate();
        }
        void CompletePhase(){
            if(phase==0){verticalDone=true;SelectPhase(1);}
            else if(phase==1){horizontalDone=true;SelectPhase(2);}
        }
        void ToggleAuto(){
            if(!started || finishing)return;
            if(repairing || automation!=0){
                bool horizontal=automation==1 && phase==1 && axis==2;
                Halt();
                if(horizontal)CompletePhase();else Say("已停止，可继续手动滚动");
                return;
            }
            if(phase<0)SelectPhase(0);
            Halt();automation=phase==2?2:1;
            nextStep=clock.ElapsedMilliseconds+110;
            Say(automation==2?"正在检查缺口…":"准备自动滚动…");Invalidate();
        }
        void UpdatePreview(){
            total=engine.Size;holes=engine.HasHoles;fill=engine.Coverage;
            if(preview!=null)preview.Dispose();
            preview=engine.Preview(u.P(large?725:112),u.P(large?240:92));refreshPreview=false;
            Invalidate();
        }
        public void Finish(){
            if(!started || finishing || pauseMenu || notice || disposed)return;
            Halt();finishing=true;finalAt=clock.ElapsedMilliseconds+230;
            Say("正在检查最后一帧…");
        }
        void FinishFrame(){
            finishing=false;notice=true;
            bool pace=bridge.Pace;
            try{
                if(holes){
                    Hotkeys(false);bridge.Pace=false;
                    DialogResult r=MessageBox.Show(this,"预览中还有 "+Math.Max(1,Math.Ceiling((1-fill)*100))+"% 的区域尚未截到。是否自动滚动补齐？\n\n选「否」保留空白进入编辑，选「取消」可继续滚动。","全向长截图",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);
                    if(r==DialogResult.Yes){SelectPhase(2);ToggleAuto();return;}
                    if(r!=DialogResult.No){Say(IdleMessage());return;}
                }
                timer.Stop();
                var b=engine.Render();
                if(Finished!=null)Finished(b);else b.Dispose();
                Close();
            }finally{
                notice=false;
                if(!disposed){Hotkeys(true);bridge.Pace=pace;}
            }
        }
        void ChooseDirection(){
            Halt();pauseMenu=true;popup.Items.Clear();
            for(int i=0;i<4;i++){
                if(axis!=2 && axis!=i%2)continue;
                int d=i;
                var item=new ToolStripMenuItem(arrows[d]+"  "+names[d%2]);
                item.Checked=d==direction;
                item.Click+=delegate{
                    if(d%2==0)verticalDir=d;else horizontalDir=d;
                    SelectPhase(d%2);
                };
                popup.Items.Add(item);
            }
            if(axis!=0 && sheet==null){
                popup.Items.Add(new ToolStripSeparator());
                string[] captions={"横移方式  ·  横向滚轮","横移方式  ·  Shift + 滚轮","横移方式  ·  横滚动条"};
                for(int i=0;i<3;i++){
                    int method=i;var item=new ToolStripMenuItem(captions[i]);item.Checked=i==bridge.Method;
                    item.Click+=delegate{bridge.Method=method;SelectPhase(1);};
                    popup.Items.Add(item);
                }
            }
            popup.Items.Add(new ToolStripSeparator());
            var step=new ToolStripMenuItem("滚轮分步接图"){Checked=bridge.Pace,Enabled=bridge.Hooked};
            step.Click+=delegate{bridge.Pace=!bridge.Pace;Say(bridge.Pace?IdleMessage():"已使用系统原始滚轮");};
            popup.Items.Add(step);
            if(sheet!=null){
                var native=new ToolStripMenuItem("关闭 Excel 定位，改用画面识别");
                native.Click+=delegate{sheet.Dispose();sheet=null;Say("已切换到画面识别");Invalidate();};
                popup.Items.Add(native);
            }
            var align=new ToolStripMenuItem("手动微调拼接位置…");
            align.Click+=delegate{alignRequested=true;};
            popup.Items.Add(align);
            popup.Show(this,new Point(boxes[1].Left,boxes[1].Bottom));
        }
        int Hit(Point p){
            if(large && p.Y>=u.P(BarHeight))return 0;
            for(int i=0;i<(axis==2?10:5);i++)if(boxes[i].Contains(p))return i;
            return -1;
        }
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

            if(i==4){Close();return;}
            if(!started || finishing)return;
            switch(i){
                case 0: large=!large;refreshPreview=true;LayoutBar();break;
                case 1: ChooseDirection();break;
                case 2: ToggleAuto();break;
                case 3: Finish();break;
                case 5: SelectPhase(0);break;
                case 6: if(phase==0)CompletePhase();break;
                case 7: SelectPhase(1);break;
                case 8: if(phase==1)CompletePhase();break;
                case 9: SelectPhase(2);break;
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
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            u.Box(g,ClientRectangle,12,Color.White,Color.FromArgb(125,155,167));
            Picture(g,boxes[0]);
            int y=axis==2?12:15;
            u.Text(g,names[axis]+"  "+total.Width+" × "+total.Height+(axis==2 && started?"   "+Math.Floor(fill*100)+"%":""),u.Strong,SnapUi.Ink,u.R(110,y,222,25));
            u.Text(g,message,u.Mid,SnapUi.Muted,u.R(110,y+26,224,25));
            if(axis==2){
                var info=sheet!=null?"Excel 定位":"画面识别";
                u.Text(g,info+"  ·  "+(holes?"橙色为待补区域":"点预览可放大"),u.Small,holes?Color.FromArgb(181,96,15):SnapUi.Dark,u.R(110,68,224,25));
            }
            string[] labels={"",arrows[direction]+"  ▾",AutoLabel,"完成截图","×","竖向",verticalDone?"已完成":"竖向完成","横向",horizontalDone?"已完成":"横向完成","全向"};
            for(int i=1;i<(axis==2?10:5);i++){
                bool enabled=i==4 || (started && !finishing && (i!=6 || phase==0) && (i!=8 || phase==1));
                bool active=(i==5 && phase==0)||(i==7 && phase==1)||(i==9 && phase==2);
                Color bg=i==3?SnapUi.Accent:active || i==2 || hover==i?SnapUi.Mint:Color.White;
                Color border=i==3 || i==4?Color.Empty:active?SnapUi.Accent:SnapUi.Line;
                Color ink=i==3?Color.White:active || hover==i || i==2?SnapUi.Dark:SnapUi.Ink;
                if(i==2 && (automation!=0 || repairing)){bg=Color.FromArgb(255,238,235);ink=SnapUi.Danger;}
                if(!enabled){bg=SnapUi.Background;ink=Color.FromArgb(148,159,169);}
                u.Box(g,boxes[i],8,bg,border);
                u.Text(g,labels[i],i==4?u.Title:i==6 || i==8?u.Mid:u.Strong,ink,boxes[i],ContentAlignment.MiddleCenter);
            }
            if(large)Picture(g,u.R(12,BarHeight,740,248));
        }
        protected override void Dispose(bool managed){
            if(managed && !disposed){
                disposed=true;timer.Dispose();Hotkeys(false);
                if(bridge!=null)bridge.Dispose();
                if(sheet!=null)sheet.Dispose();
                if(outline!=null)outline.Dispose();
                if(!working)ReleaseCapture();
                if(preview!=null)preview.Dispose();
                popup.Dispose();u.Dispose();
            }
            base.Dispose(managed);
        }
    }
}
