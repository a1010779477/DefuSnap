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
        readonly string file;
        internal int Seconds {get;private set;}
        internal bool DelayHotkey {get;private set;}
        internal string[] Slots {get;private set;}
        public QuickPreferences(string folder){
            file=Path.Combine(folder,"quick.ini");
            Seconds=3;Slots=QuickBall.Normalize(null);
            try{
                if(!File.Exists(file) || new FileInfo(file).Length>1024)return;
                var rows=File.ReadAllLines(file);
                int n;
                if(rows.Length>0 && int.TryParse(rows[0],out n) && n>=1 && n<=10)Seconds=n;
                if(rows.Length>1)DelayHotkey=rows[1]=="1";
                if(rows.Length>2)Slots=QuickBall.Normalize(rows[2].Split(','));
            }catch(Exception ex){AppLog.Fault("读取快捷操作设置",ex);}
        }
        public bool Save(int seconds,bool viaKey,string[] buttons){
            if(seconds<1||seconds>10)return false;
            var slots=QuickBall.Normalize(buttons);
            string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllLines(temp,new[]{seconds.ToString(),viaKey?"1":"0",string.Join(",",slots)});
                if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
                Seconds=seconds;DelayHotkey=viaKey;Slots=slots;
                return true;
            }catch(Exception ex){
                AppLog.Fault("保存快捷操作设置",ex);
                try{File.Delete(temp);}catch{}
                return false;
            }
        }
    }

    internal sealed class DelayPicker:Form
    {
        readonly SnapUi u=new SnapUi(458,352);
        readonly SnapButton[] choices=new SnapButton[10];
        readonly CheckBox useKey;
        readonly string hotkey;
        internal int Seconds {get;private set;}
        internal bool UseKey {get{return useKey.Checked;}}
        internal DelayPicker(int seconds,bool key,string name){
            hotkey=name;
            Text="延时设置 · 德芙截图工具";
            FormBorderStyle=FormBorderStyle.FixedDialog;MinimizeBox=MaximizeBox=false;
            StartPosition=FormStartPosition.CenterScreen;ShowInTaskbar=false;
            AutoScaleMode=AutoScaleMode.None;BackColor=SnapUi.Background;
            DoubleBuffered=true;ClientSize=u.R(0,0,458,352).Size;
            for(int i=0;i<10;i++){
                int n=i+1;
                choices[i]=u.Button(this,n+" 秒","","normal",u.R(24+i%5*84,91+i/5*51,74,42),delegate{SelectTime(n);});
                choices[i].AccessibleName="延时 "+n+" 秒";
            }
            useKey=new CheckBox{Text="截图快捷键也使用延时",Font=u.Normal,Bounds=u.R(27,201,246,34),
                ForeColor=SnapUi.Ink,Checked=key,Cursor=Cursors.Hand};
            Controls.Add(useKey);useKey.CheckedChanged+=delegate{Invalidate();};
            CancelButton=u.Button(this,"取消","","normal",u.R(206,287,90,42),delegate{DialogResult=DialogResult.Cancel;});
            AcceptButton=u.Button(this,"保存设置","save","primary",u.R(308,287,126,42),delegate{DialogResult=DialogResult.OK;});
            SelectTime(seconds);
        }
        void SelectTime(int seconds){
            Seconds=Math.Max(1,Math.Min(10,seconds));
            for(int i=0;i<10;i++)choices[i].Highlight(i+1==Seconds);
            Invalidate();
        }
        protected override bool ProcessCmdKey(ref Message m,Keys key){
            if(key>=Keys.D0 && key<=Keys.D9){SelectTime(key==Keys.D0?10:(int)key-(int)Keys.D0);return true;}
            if(key>=Keys.NumPad0 && key<=Keys.NumPad9){SelectTime(key==Keys.NumPad0?10:(int)key-(int)Keys.NumPad0);return true;}
            return base.ProcessCmdKey(ref m,key);
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            u.Text(g,"延时设置",u.Title,SnapUi.Ink,u.R(24,13,196,37));
            u.Text(g,"已选 "+Seconds+" 秒",u.Strong,SnapUi.Dark,u.R(228,16,206,32),ContentAlignment.MiddleRight);
            u.Text(g,"保存后，点「延时截图」直接倒计时。时间到后单击或拖动框选。",u.Mid,SnapUi.Muted,u.R(24,49,414,30));
            u.Text(g,hotkey,u.Strong,SnapUi.Dark,u.R(250,201,183,34),ContentAlignment.MiddleRight);
            u.Text(g,UseKey?"按快捷键开始倒计时，「开始截图」仍会立即截图。":"未勾选时，按截图快捷键仍会立即截图。",u.Small,SnapUi.Muted,u.R(26,235,410,24));
            using(var pen=new Pen(SnapUi.Line))g.DrawLine(pen,u.P(24),u.P(270),u.P(434),u.P(270));
        }
        protected override void Dispose(bool d){base.Dispose(d);if(d)u.Dispose();}
    }

    // No Activate, SetForegroundWindow or simulated input during the countdown.
    // Remove the badge and wait for composition before the real capture.
    internal sealed class CountdownBadge:Form
    {
        readonly Timer pulse=new Timer{Interval=35};
        readonly Stopwatch clock=new Stopwatch();
        readonly SnapUi u=new SnapUi(244,56);
        readonly int duration;
        readonly Action<bool> complete;
        readonly Rectangle close;
        bool bound,done,hover;
        const int EscapeId=19710;
        internal CountdownBadge(int seconds,Action<bool> callback){
            duration=Math.Max(1,Math.Min(10,seconds))*1000;complete=callback;
            Text="延时截图";ShowInTaskbar=false;
            FormBorderStyle=FormBorderStyle.None;AutoScaleMode=AutoScaleMode.None;
            DoubleBuffered=true;BackColor=Color.FromArgb(25,43,55);
            StartPosition=FormStartPosition.Manual;
            var work=Screen.FromPoint(Cursor.Position).WorkingArea;
            int w=u.P(236),h=u.P(54);
            Bounds=new Rectangle(work.Right-w-u.P(24),work.Bottom-h-u.P(28),w,h);
            close=u.R(194,6,36,38);pulse.Tick+=Tick;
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
            if(clock.ElapsedMilliseconds>=duration)End(true);
            else Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            Color mint=Color.FromArgb(104,239,201);
            int seconds=Math.Max(1,SecondsLeft(duration,clock.ElapsedMilliseconds));
            u.Glyph(g,"timer",mint,u.P(22),u.P(25),19);
            u.Text(g,seconds+" 秒后截图",u.Strong,Color.White,u.R(40,5,91,40));
            u.Text(g,bound?"Esc 取消":"点 × 取消",u.Small,Color.FromArgb(189,208,217),u.R(129,5,64,40));
            if(hover)u.Box(g,close,7,Color.FromArgb(51,72,86),Color.Empty);
            u.Text(g,"×",u.Title,Color.White,close,ContentAlignment.MiddleCenter);
            float f=Math.Max(0,1f-(float)clock.ElapsedMilliseconds/duration);
            using(var b=new SolidBrush(mint))g.FillRectangle(b,0,Height-u.P(3),Width*f,u.P(3));
        }
        protected override void OnMouseMove(MouseEventArgs e){
            bool over=close.Contains(e.Location);if(hover!=over){hover=over;Cursor=hover?Cursors.Hand:Cursors.Default;Invalidate();}
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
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
