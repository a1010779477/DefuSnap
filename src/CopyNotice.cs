using System;
using System.Drawing;
using System.Windows.Forms;
namespace DefuSnap {
    // Let the user paste straight away. Do not take focus back from the target.
    internal sealed class CopyNotice:Form {
        readonly Timer lifetime=new Timer{Interval=1550};
        readonly SnapUi u=new SnapUi(260,58);
        CopyNotice(Rectangle work){
            AutoScaleMode=AutoScaleMode.None;ShowInTaskbar=false;
            StartPosition=FormStartPosition.Manual;FormBorderStyle=FormBorderStyle.None;
            DoubleBuffered=true;BackColor=Color.FromArgb(26,45,56);
            int w=u.P(236),h=u.P(49);
            Bounds=new Rectangle(work.Left+(work.Width-w)/2,work.Top+Math.Min(work.Height/4,u.P(66)),w,h);
            lifetime.Tick+=delegate{Close();};
        }
        protected override bool ShowWithoutActivation{get{return true;}}
        protected override CreateParams CreateParams{
            get{var cp=base.CreateParams;cp.ExStyle|=0x080800a8;return cp;}
        }
        protected override void WndProc(ref Message m){
            if(m.Msg==0x84){m.Result=new IntPtr(-1);return;}
            base.WndProc(ref m);
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            var g=e.Graphics;
            g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using(var p=new Pen(Color.FromArgb(110,246,204),u.P(2))){
                g.DrawLines(p,new[]{new Point(u.P(30),u.P(24)),new Point(u.P(36),u.P(30)),new Point(u.P(46),u.P(18))});
            }
            u.Text(g,"识别文字已复制",u.Strong,Color.White,u.R(53,0,158,49),ContentAlignment.MiddleCenter);
        }
        protected override void Dispose(bool d){if(d){lifetime.Dispose();u.Dispose();}base.Dispose(d);}
        internal static void Display(Rectangle work){
            try{
                var notice=new CopyNotice(work);
                notice.Opacity=.97;notice.Show();notice.lifetime.Start();
            }catch(Exception ex){AppLog.Fault("复制提示",ex);}
        }
    }
}
