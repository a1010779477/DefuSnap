using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DefuSnap
{
    // Keep the ball anchored as the adjacent menu expands. Both windows are
    // nonactivating layered windows so hover never dismisses a document menu.
    internal sealed partial class QuickBall : PinGlass
    {
        static readonly string[] keys={"snap","delay","history","images","stickers","pins","logs","settings","help"};
        static readonly string[] labels={"开始截图","延时截图","历史截图","图片功能","管理贴画","页面钉设置","运行日志","软件设置","使用说明"};
        readonly Action<string> execute;
        readonly Func<string[],bool> save;
        readonly Flyout panel;
        string[] shortcuts;
        Point start,origin;
        bool pressed,moved,hot,waitForMove;
        Point shownAt;

        internal static string[] Normalize(string[] input)
        {
            var result=new string[3];
            // Keep each valid slot, even if its neighbour has been removed
            // in a later release. Fill remaining positions with unused defaults.
            if(input!=null)for(int i=0;i<Math.Min(3,input.Length);i++){
                string id=input[i];
                if(Array.IndexOf(keys,id)>=0 && Array.IndexOf(result,id)<0)result[i]=id;
            }
            for(int i=0;i<3;i++)if(result[i]==null){
                foreach(string id in keys)if(Array.IndexOf(result,id)<0){result[i]=id;break;}
            }
            return result;
        }
        internal QuickBall(Action<string> execute,Func<string[],bool> save,string[] initial) : base(null)
        {
            Text="德芙截图工具 · 悬浮球";AccessibleName="截图悬浮球";
            AccessibleDescription="单击截图，拖动移位，悬停打开快捷功能。";
            this.execute=execute;this.save=save;
            shortcuts=Normalize(initial);
            panel=new Flyout(this);
            ClientSize=new Size(P(60),P(60));
            var work=Screen.PrimaryScreen.WorkingArea;
            Location=new Point(work.Right-P(78),work.Top+(work.Height-Height)/2);
            Cursor=Cursors.Hand;
        }
        void Run(string key)
        {
            int n=Array.IndexOf(keys,key);
            if(!Visible || IsDisposed || Disposing || n<0)return;
            // The host restores visibility from its live busy/settings state.
            panel.Dismiss();
            Hide();
            if(key!="logs")AppLog.Write("悬浮球 · "+labels[n]);
            execute(key);
        }
        bool Commit(string[] draft)
        {
            var next=Normalize(draft);
            if(!save((string[])next.Clone()))return false;
            shortcuts=next;
            AppLog.Write("悬浮球 · 保存快捷功能");
            return true;
        }
        internal static Point Constrain(Point location,Size size,Rectangle work)
        {
            return new Point(Math.Max(work.Left,Math.Min(work.Right-size.Width,location.X)),
                Math.Max(work.Top,Math.Min(work.Bottom-size.Height,location.Y)));
        }
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if(IsDisposed || Disposing || panel==null)return;
            if(Visible){
                Location=Constrain(Location,Size,Screen.FromRectangle(Bounds).WorkingArea);
                shownAt=Cursor.Position;
                waitForMove=Bounds.Contains(shownAt);
                DrawBall();
            }else{
                panel.Dismiss();
                pressed=hot=false;
                if(Capture)Capture=false;
                Cursor=Cursors.Hand;
            }
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if(e.Button==MouseButtons.Right){panel.ShowMenu();return;}
            if(e.Button!=MouseButtons.Left)return;
            panel.Dismiss();
            start=PointToScreen(e.Location);origin=Location;
            moved=false;pressed=true;Capture=true;DrawBall();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if(!pressed){
                if(waitForMove && !Moved(shownAt,PointToScreen(e.Location)))return;
                waitForMove=false;
                if(e.Button==MouseButtons.None)panel.ShowBar();
                return;
            }
            var at=PointToScreen(e.Location);
            if(!moved && !Moved(start,at))return;
            moved=true;Cursor=Cursors.SizeAll;
            Location=Constrain(new Point(origin.X+at.X-start.X,origin.Y+at.Y-start.Y),Size,Screen.FromPoint(at).WorkingArea);
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if(!Capture && pressed){pressed=false;Cursor=Cursors.Hand;DrawBall();}
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if(!pressed || e.Button!=MouseButtons.Left)return;
            pressed=false;Capture=false;Cursor=Cursors.Hand;
            if(moved){AppLog.Write("悬浮球 · 移动");DrawBall();return;}
            Run("snap");
        }
        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);hot=true;
            if(!pressed && !waitForMove && Control.MouseButtons==MouseButtons.None)panel.ShowBar();
            DrawBall();
        }
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);waitForMove=hot=false;DrawBall();}
        void DrawBall()
        {
            if(!Visible || IsDisposed || Disposing)return;
            using(var b=Canvas(60,60)){
                using(var g=BeginPaint(b)){
                    for(int i=0;i<5;i++)Dot(g,Color.FromArgb(17,17,43,65),30,31.5f,23+i);
                    float radius=pressed?20:hot?24:22;
                    var bounds=Rect(30-radius,30-radius,2*radius,2*radius);
                    using(var color=new LinearGradientBrush(bounds,C(0x16bf96),C(0x067c8e),58f))
                        g.FillEllipse(color,bounds);
                    using(var rim=new Pen(Color.FromArgb(222,255,255,255),1.3f))g.DrawEllipse(rim,bounds);
                    using(var mark=new Pen(Color.White,2.2f){
                        StartCap=LineCap.Round, EndCap=LineCap.Round, LineJoin=LineJoin.Round}){
                        foreach(int x in new[]{-1,1})
                        foreach(int y in new[]{-1,1})
                            g.DrawLines(mark,new Point[]{new Point(30+5*x,30+10*y),new Point(30+11*x,30+10*y),new Point(30+11*x,30+4*y)});
                        g.DrawEllipse(mark,25.5f,25.5f,9,9);
                    }
                }
                Display(b,Location);
            }
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing && panel!=null)panel.Dispose();
            base.Dispose(disposing);
        }
    }
}
