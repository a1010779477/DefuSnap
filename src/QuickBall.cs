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
        static readonly string[] keys={"snap","delay","history","images","stickers","pins","logs","settings","help","ocr","pin","round","circle","ellipse","triangle","free","polygon"};
        static readonly string[] labels={"开始截图","延时截图","历史截图","图片功能","管理贴画","钉图设置","运行日志","软件设置","使用说明","文字识别","钉图截图","圆角矩形","正圆截图","椭圆截图","三角截图","自由手绘","折线多边形"};
        readonly Action<string> execute;
        readonly Func<string[],bool> save;
        readonly Flyout panel;
        readonly Bitmap face = Brand.DrawIcon(128);
        readonly SnapHover hoverRing;
        string[] shortcuts;
        Point start,origin;
        bool pressed,moved,hot,waitForMove;
        Point shownAt;
        int transparency;
        internal int Transparency {
            set{transparency=Math.Max(0,Math.Min(100,value));DrawBall();}
        }
        internal static Point EdgePosition(Point p,Size size,Rectangle work){
            // Leave a reachable portion of the circular touch area even in the corners.
            int x=Math.Max(1,size.Width/3), y=Math.Max(1,size.Height/3);
            return new Point(Math.Max(work.Left-size.Width+x,Math.Min(work.Right-x,p.X)),
                Math.Max(work.Top-size.Height+y,Math.Min(work.Bottom-y,p.Y)));
        }
        internal void ResetPosition(){
            var w=Screen.PrimaryScreen.WorkingArea;
            Location=new Point(w.Right-P(78),w.Top+(w.Height-Height)/2);
            DrawBall();
        }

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
            Text="一得截图工具 · 悬浮球";AccessibleName="截图悬浮球";
            AccessibleDescription="单击截图，拖动移位，悬停打开快捷功能。";
            this.execute=execute;this.save=save;
            shortcuts=Normalize(initial);
            panel=new Flyout(this);
            hoverRing=new SnapHover(this,false,DrawBall);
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
            if(key!="history")Hide();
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
                Location=EdgePosition(Location,Size,Screen.FromRectangle(Bounds).WorkingArea);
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
            Location=EdgePosition(new Point(origin.X+at.X-start.X,origin.Y+at.Y-start.Y),Size,Screen.FromPoint(at).WorkingArea);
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
            base.OnMouseEnter(e);hot=true;hoverRing.Set(true);
            if(!pressed && !waitForMove && Control.MouseButtons==MouseButtons.None)panel.ShowBar();
            DrawBall();
        }
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);waitForMove=hot=false;hoverRing.Set(false);DrawBall();}
        internal override void RedrawTheme() { DrawBall(); }
        void DrawBall()
        {
            if(!Visible || IsDisposed || Disposing)return;
            using(var b=Canvas(60,60)){
                using(var g=BeginPaint(b)){
                    float t=hoverRing.Value;
                    float radius=pressed?21:22+2*t;
                    for(int i=0;i<4;i++)Dot(g,Color.FromArgb(15,10,32,65),30,31.5f,radius+i+1);
                    if(t>0)Dot(g,Color.FromArgb((int)(88*t),SnapUi.Accent),30,30,radius+3.6f);
                    Dot(g,SnapUi.Surface,30,30,radius);
                    float r=radius*.85f;
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                    g.DrawImage(face,Rect(30-r,30-r,2*r,2*r));
                }
                // Keep one alpha step so a fully faded ball still receives hover.
                byte opacity=(byte)(hot || pressed || panel.Visible ? 255 : Math.Max(1,(100-transparency)*255/100));
                Display(b,Location,opacity);
            }
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing){if(panel!=null)panel.Dispose();face.Dispose();}
            base.Dispose(disposing);
        }
    }
}
