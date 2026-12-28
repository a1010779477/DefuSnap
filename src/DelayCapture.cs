using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace DefuSnap
{
    // Keep shortcut preferences independent from the main form and its
    // new shortcuts. Changes here never commit pending edits in SettingsForm.
    internal sealed class QuickPreferences
    {
        internal const int MaxSeconds=999;
        readonly string file;
        internal int Seconds {get;private set;}
        internal bool DelayHotkey {get;private set;}
        internal string[] Slots {get;private set;}
        internal Point? BallPosition {get;private set;}
        internal DockStyle BallEdge {get;private set;}
        public QuickPreferences(string folder){
            file=Path.Combine(folder,"quick.ini");
            Seconds=3;Slots=QuickBall.Normalize(null);
            try{
                if(!File.Exists(file) || new FileInfo(file).Length>1024)return;
                var rows=File.ReadAllLines(file);
                int n;
                if(rows.Length>0 && int.TryParse(rows[0],out n) && n>=1 && n<=MaxSeconds)Seconds=n;
                if(rows.Length>1)DelayHotkey=rows[1]=="1";
                if(rows.Length>2)Slots=QuickBall.Normalize(rows[2].Split(','));
                if(rows.Length>3){
                    string[] v=rows[3].Split(',');
                    int x,y,edge;
                    if(v.Length==3 && int.TryParse(v[0],out x) && int.TryParse(v[1],out y) &&
                        int.TryParse(v[2],out edge) && edge>=0 && edge<(int)DockStyle.Fill &&
                        Math.Abs((long)x)<1000000 && Math.Abs((long)y)<1000000){
                        BallPosition=new Point(x,y);BallEdge=(DockStyle)edge;
                    }
                }
            }catch(Exception ex){AppLog.Fault("读取快捷操作设置",ex);}
        }
        public bool Save(int seconds,bool viaKey,string[] buttons){
            return Save(seconds,viaKey,buttons,BallPosition,BallEdge);
        }
        internal bool SaveBall(Point? position,DockStyle edge){
            return Save(Seconds,DelayHotkey,Slots,position,edge);
        }
        bool Save(int seconds,bool viaKey,string[] buttons,Point? position,DockStyle edge){
            if(seconds<1||seconds>MaxSeconds)return false;
            var slots=QuickBall.Normalize(buttons);
            string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                string location=position.HasValue?position.Value.X+","+position.Value.Y+","+(int)edge:"";
                File.WriteAllLines(temp,new[]{seconds.ToString(),viaKey?"1":"0",string.Join(",",slots),location});
                if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
                Seconds=seconds;DelayHotkey=viaKey;Slots=slots;
                BallPosition=position;BallEdge=edge;
                return true;
            }catch(Exception ex){
                AppLog.Fault("保存快捷操作设置",ex);
                try{File.Delete(temp);}catch{}
                return false;
            }
        }
    }

    internal sealed class DelayPicker:SnapForm
    {
        readonly SnapUi u=new SnapUi(458,410);
        readonly SnapButton[] choices=new SnapButton[10];
        readonly CheckBox useKey;
        readonly TextBox custom;
        static bool Parse(string raw,out int value){
            return Int32.TryParse(raw,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out value)
                && value>=1 && value<=QuickPreferences.MaxSeconds;
        }
        readonly string hotkey;
        internal event Action Changed;
        internal int Seconds {get;private set;}
        internal bool UseKey {get{return useKey.Checked;}}
        internal DelayPicker(int seconds,bool key,string name){
            hotkey=name;
            Text="延时设置 · 一得截图工具";
            FormBorderStyle=FormBorderStyle.FixedDialog;MinimizeBox=MaximizeBox=false;
            StartPosition=FormStartPosition.CenterScreen;ShowInTaskbar=false;
            AutoScaleMode=AutoScaleMode.None;BackColor=SnapUi.Background;
            DoubleBuffered=true;ClientSize=u.R(0,0,458,410).Size;
            for(int i=0;i<10;i++){
                int n=i+1;
                choices[i]=u.Button(this,n+" 秒","","normal",u.R(24+i%5*84,91+i/5*51,74,42),delegate{SelectTime(n);});
                choices[i].AccessibleName="延时 "+n+" 秒";
            }
            custom=new TextBox{Font=u.Strong,MaxLength=3,AccessibleName="自定义秒数，1 至 999",
                TextAlign=HorizontalAlignment.Center,ImeMode=ImeMode.Disable,ForeColor=SnapUi.Ink,
                Bounds=u.R(295,208,105,32),BorderStyle=BorderStyle.FixedSingle};
            custom.KeyPress+=delegate(object sender,KeyPressEventArgs e){
                if(!Char.IsControl(e.KeyChar) && (e.KeyChar<'0'||e.KeyChar>'9'))e.Handled=true;};
            custom.Enter+=delegate{custom.SelectAll();};
            custom.TextChanged+=delegate{
                int n;bool valid=Parse(custom.Text,out n);
                custom.ForeColor=valid?SnapUi.Ink:SnapUi.Danger;
                Seconds=valid?n:0;
                for(int i=0;i<choices.Length;i++)choices[i].Highlight(i+1==Seconds);
                if(valid && Changed!=null)Changed();
                Invalidate();
            };
            Controls.Add(custom);
            u.FrameInput(custom,u.R(295,203,105,36));
            useKey=new DelayCheck(u){Text="截图快捷键也使用延时",Font=u.Normal,Bounds=u.R(27,259,219,34),
                ForeColor=SnapUi.Ink,Checked=key,Cursor=Cursors.Hand};
            Controls.Add(useKey);useKey.CheckedChanged+=delegate{if(Seconds>0 && Changed!=null)Changed();Invalidate();};
            AcceptButton=CancelButton=u.Button(this,"关闭","","primary",u.R(308,345,126,42),Close);
            SelectTime(seconds);
        }
        sealed class DelayCheck : CheckBox
        {
            readonly SnapUi ui;
            readonly SnapHover hover;
            internal DelayCheck(SnapUi ui){
                this.ui=ui;
                hover=new SnapHover(this);
                UseVisualStyleBackColor=false;
                BackColor=SnapUi.Background;
                DoubleBuffered=true;
                AutoSize=false;
            }
            protected override void OnPaint(PaintEventArgs e){
                var g=e.Graphics;
                g.Clear(BackColor);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                var box=ui.R(3,7,20,20);
                var fill=Checked?SnapUi.Mix(SnapUi.Primary,SnapUi.PrimaryHot,hover.Value):SnapUi.Mix(SnapUi.Surface,SnapUi.Hover,hover.Value);
                ui.Box(g,box,5,fill,Checked?Color.Empty:SnapUi.Mix(SnapUi.Muted,SnapUi.Primary,hover.Value));
                if(Checked)ui.Glyph(g,"check",Color.White,box.Left+box.Width/2,box.Top+box.Height/2,16);
                if(Focused&&ShowFocusCues)ui.Box(g,ui.R(0,4,26,26),6,Color.Transparent,SnapUi.Primary);
                ui.Text(g,Text,Font,SnapUi.Mix(ForeColor,SnapUi.Dark,hover.Value),ui.R(32,0,186,34));
            }
        }
        void SelectTime(int seconds){
            custom.Text=Math.Max(1,Math.Min(QuickPreferences.MaxSeconds,seconds)).ToString();
            custom.SelectAll();
        }
        protected override bool ProcessCmdKey(ref Message m,Keys key){
            if(custom.Focused)return base.ProcessCmdKey(ref m,key);
            if(key>=Keys.D0 && key<=Keys.D9){SelectTime(key==Keys.D0?10:(int)key-(int)Keys.D0);return true;}
            if(key>=Keys.NumPad0 && key<=Keys.NumPad9){SelectTime(key==Keys.NumPad0?10:(int)key-(int)Keys.NumPad0);return true;}
            return base.ProcessCmdKey(ref m,key);
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            u.Text(g,"延时设置",u.Title,SnapUi.Ink,u.R(24,13,196,37));
            u.Text(g,Seconds>0?"已选 "+Seconds+" 秒":"请输入 1–999",u.Strong,Seconds>0?SnapUi.Dark:SnapUi.Danger,u.R(228,16,206,32),ContentAlignment.MiddleRight);
            u.Text(g,"自动保存有效秒数。点「延时截图」开始倒计时。",u.Mid,SnapUi.Muted,u.R(24,49,414,30));
            u.Text(g,"自定义秒数",u.Strong,SnapUi.Ink,u.R(27,202,101,36));
            u.Text(g,"1–999 秒",u.Mid,SnapUi.Muted,u.R(131,202,124,36));
            u.Text(g,"秒",u.Normal,SnapUi.Ink,u.R(407,202,28,36));
            u.Text(g,hotkey,u.Mid,SnapUi.Dark,u.R(250,259,183,34),ContentAlignment.MiddleRight);
            u.Text(g,UseKey?"按快捷键开始倒计时，「开始截图」仍会立即截图。":"未勾选时，按截图快捷键仍会立即截图。",u.Small,SnapUi.Muted,u.R(26,293,410,24));
            using(var pen=new Pen(SnapUi.Line))g.DrawLine(pen,u.P(24),u.P(328),u.P(434),u.P(328));
        }
        protected override void Dispose(bool d){base.Dispose(d);if(d)u.Dispose();}
    }

    // No Activate, SetForegroundWindow or simulated input during the countdown.
    // Remove the badge and wait for composition before the real capture.
    internal sealed class CountdownBadge:SnapForm
    {
        readonly Timer pulse=new Timer{Interval=35};
        readonly Stopwatch clock=new Stopwatch();
        readonly SnapUi u=new SnapUi(284,56);
        readonly int duration;
        readonly Action<bool> complete;
        readonly Rectangle close;
        bool bound,done,hover;
        readonly SnapHover closeHover;
        const int EscapeId=19710;
        internal CountdownBadge(int seconds,Action<bool> callback){
            duration=Math.Max(1,Math.Min(QuickPreferences.MaxSeconds,seconds))*1000;complete=callback;
            Text="延时截图";ShowInTaskbar=false;
            FormBorderStyle=FormBorderStyle.None;AutoScaleMode=AutoScaleMode.None;
            DoubleBuffered=true;BackColor=SnapUi.Surface;
            StartPosition=FormStartPosition.Manual;
            var work=Screen.FromPoint(Cursor.Position).WorkingArea;
            int w=u.P(276),h=u.P(54);
            Bounds=new Rectangle(work.Right-w-u.P(24),work.Bottom-h-u.P(28),w,h);
            close=u.R(234,6,36,38);pulse.Tick+=Tick;
            closeHover=new SnapHover(this,false,delegate{Invalidate(close);});
        }
        protected override bool ShowWithoutActivation{get{return true;}}
        protected override CreateParams CreateParams{get{var cp=base.CreateParams;cp.ExStyle|=0x08000088;return cp;}}
        protected override void WndProc(ref Message m){
            if(m.Msg==0x21){m.Result=(IntPtr)3;return;}
            if(m.Msg==0x312 && m.WParam.ToInt32()==EscapeId){End(false);return;}
            base.WndProc(ref m);
        }
        protected override void OnShown(EventArgs e){
            base.OnShown(e);
            if(done)return;
            try{ScrollBridge.SetWindowDisplayAffinity(Handle,0x11);}catch{}
            bound=ScrollBridge.RegisterHotKey(Handle,EscapeId,0x4000,(uint)Keys.Escape);
            clock.Start();pulse.Start();Invalidate();
        }
        internal static int SecondsLeft(int totalMs,long elapsed){
            return (int)((Math.Max(0L,totalMs-elapsed)+999)/1000);
        }
        void Tick(object sender,EventArgs args){
            if(done)return;
            if(Program.EscapeDown)End(false);
            else if(clock.ElapsedMilliseconds>=duration)End(true);
            else Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            int seconds=Math.Max(1,SecondsLeft(duration,clock.ElapsedMilliseconds));
            using(var border=new Pen(SnapUi.Line,Math.Max(1,u.Scale)))g.DrawRectangle(border,0,0,Width-1,Height-1);
            u.Glyph(g,"timer",SnapUi.Symbol,u.P(22),u.P(25),19);
            u.Text(g,seconds+" 秒后截图",u.Strong,SnapUi.Ink,u.R(40,5,118,40));
            u.Text(g,bound?"Esc 取消":"点 × 取消",u.Small,SnapUi.Muted,u.R(161,5,73,40));
            u.Box(g,close,7,SnapUi.Mix(BackColor,SnapUi.Hover,closeHover.Value),Color.Empty);
            u.Text(g,"×",u.Title,SnapUi.Mix(SnapUi.Muted,SnapUi.Dark,closeHover.Value),close,ContentAlignment.MiddleCenter);
            float f=Math.Max(0,1f-(float)clock.ElapsedMilliseconds/duration);
            using(var b=new SolidBrush(SnapUi.Accent))g.FillRectangle(b,0,Height-u.P(3),Width*f,u.P(3));
        }
        protected override void OnMouseMove(MouseEventArgs e){
            bool over=close.Contains(e.Location);if(hover!=over){hover=over;Cursor=hover?Cursors.Hand:Cursors.Default;closeHover.Set(over);}
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e){hover=false;Cursor=Cursors.Default;closeHover.Set(false);base.OnMouseLeave(e);}
        protected override void OnMouseUp(MouseEventArgs e){
            base.OnMouseUp(e);if(e.Button==MouseButtons.Left && close.Contains(e.Location))End(false);
        }
        void Release(){
            pulse.Stop();clock.Stop();
            if(bound && IsHandleCreated)ScrollBridge.UnregisterHotKey(Handle,EscapeId);
            bound=false;
        }
        internal void End(bool take){
            if(done)return;
            done=true;Release();Hide();Close();
            complete(take);
        }
        protected override void OnFormClosed(FormClosedEventArgs e){
            bool notify=!done;
            done=true;Release();base.OnFormClosed(e);
            if(notify)complete(false);
        }
        protected override void Dispose(bool d){
            if(d && !IsDisposed){Release();pulse.Dispose();u.Dispose();}
            base.Dispose(d);
        }
    }
}
