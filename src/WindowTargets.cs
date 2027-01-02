using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace DefuSnap
{
    // Snapshot z-order before showing the overlay. Do not query text, automation
    // providers or send messages to an unresponsive application while selecting.
    internal sealed partial class WindowTargets {
        [StructLayout(LayoutKind.Sequential)]
        struct Bounds {public int l,t,r,b;public Rectangle Rect{get{return Rectangle.FromLTRB(l,t,r,b);}}}
        delegate bool Visitor(IntPtr h,IntPtr param);
        [DllImport("user32.dll")]static extern bool EnumWindows(Visitor visit,IntPtr l);
        [DllImport("user32.dll")]static extern bool EnumChildWindows(IntPtr h,Visitor visit,IntPtr l);
        [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out Bounds r);
        [DllImport("dwmapi.dll")]static extern int DwmGetWindowAttribute(IntPtr h,int attr,out Bounds r,int size);
        [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")]static extern int DwmValue(IntPtr h,int attr,out int r,int size);
        sealed class Target {internal IntPtr Handle; internal Rectangle Box; internal List<Rectangle> Children;}
        readonly List<Target> top=new List<Target>();
        readonly Rectangle area;
        readonly Bitmap screen;
        readonly byte[] rawPixels;
        readonly int rawStride;
        public WindowTargets(Rectangle desktop,Bitmap frozen):this(desktop,frozen,null,0){}
        public WindowTargets(Rectangle desktop,Bitmap frozen,byte[] pixels,int stride){
            area=desktop;screen=frozen;rawPixels=pixels;rawStride=stride;
#if !TEST_LAYOUT
            Snapshot();
#endif
        }
        void Snapshot(){
            EnumWindows(delegate(IntPtr h,IntPtr unused){
                if(!IsWindowVisible(h)||IsIconic(h))return true;
                int hidden;
                if(DwmValue(h,14,out hidden,4)==0 && hidden!=0)return true;
                Bounds r;
                if(DwmGetWindowAttribute(h,9,out r,16)!=0 && !GetWindowRect(h,out r))return true;
                var b=Relative(r.Rect);
                if(b.Width>=12&&b.Height>=12)top.Add(new Target{Box=b,Handle=h});
                return top.Count<512;
            },IntPtr.Zero);
        }
        Rectangle Relative(Rectangle r){r.Intersect(area);r.Offset(-area.X,-area.Y);return r;}
        public List<Rectangle> At(Point p,Rectangle display){
            var options=new List<Rectangle>();
            foreach(var target in top)if(target.Box.Contains(p)){
                if(target.Children==null){
                    var list=target.Children=new List<Rectangle>();int remaining=720;
                    EnumChildWindows(target.Handle,delegate(IntPtr h,IntPtr unused){
                        Bounds r;
                        if(IsWindowVisible(h)&&GetWindowRect(h,out r)){
                            var b=Rectangle.Intersect(Relative(r.Rect),target.Box);
                            if(b.Width>=38&&b.Height>=22&&b!=target.Box)list.Add(b);
                        }
                        return --remaining>0;
                    },IntPtr.Zero);
                    list.Sort(delegate(Rectangle a,Rectangle b){return ((long)a.Width*a.Height).CompareTo((long)b.Width*b.Height);});
                }
                foreach(var child in target.Children)if(child.Contains(p)&&!options.Contains(child))options.Add(child);
                options.Add(target.Box);
                break;
            }
            if(!options.Contains(display))options.Add(display);
            return options;
        }
        // Detect panel boundaries in owner-drawn applications (browsers, WPF).
        // Require a real continuous border with uniform color on at least one
        // side so dense text/icons (e.g. sidebars, lists) are never misread as frames.
        static unsafe bool Line(byte* start,int along,int step){
            int found=0;
            for(int j=-6;j<=6;j++){
                var a=start+j*along;var b=a-step;
                int delta=Math.Abs(a[0]-b[0])+Math.Abs(a[1]-b[1])+Math.Abs(a[2]-b[2]);
                if(delta>=54)found++;
                if(found+(6-j)<11)return false;
            }
            return found>=11;
        }
        static unsafe int Seek(byte* p,int along,int step,int pos,int min,int max,int sign){
            for(int i=pos+(sign>0?1:0);i>min && i<max;i+=sign)
                if(Line(p+(i-pos)*step,along,step))return i;
            return sign<0?min:max;
        }
        static unsafe bool VerifyEdge(byte* src,int stride,int fixedCoord,int start,int end,bool vertical,int innerSign){
            int span=end-start;
            if(span<48)return false;
            int samples=Math.Min(32,Math.Max(14,span/8));
            int pad=Math.Max(4,span/12);
            int s0=start+pad,s1=end-pad;
            if(s1<=s0)return false;
            int stepCount=samples-1;
            int edgeHits=0,uniformIn=0,uniformOut=0;
            int prevInB=-1,prevInG=0,prevInR=0;
            int prevOutB=-1,prevOutG=0,prevOutR=0;
            for(int i=0;i<samples;i++){
                int c=s0+(int)((long)(s1-s0)*i/stepCount);
                int x=vertical?fixedCoord:c;
                int y=vertical?c:fixedCoord;
                byte* pIn=src+y*stride+x*4;
                byte* pOut=vertical?(pIn-innerSign*4):(pIn-innerSign*stride);
                int d=Math.Abs(pIn[0]-pOut[0])+Math.Abs(pIn[1]-pOut[1])+Math.Abs(pIn[2]-pOut[2]);
                if(d>=48)edgeHits++;
                if(prevInB>=0){
                    if(Math.Abs(pIn[0]-prevInB)+Math.Abs(pIn[1]-prevInG)+Math.Abs(pIn[2]-prevInR)<=24)uniformIn++;
                    if(Math.Abs(pOut[0]-prevOutB)+Math.Abs(pOut[1]-prevOutG)+Math.Abs(pOut[2]-prevOutR)<=24)uniformOut++;
                }
                prevInB=pIn[0];prevInG=pIn[1];prevInR=pIn[2];
                prevOutB=pOut[0];prevOutG=pOut[1];prevOutR=pOut[2];
            }
            if(edgeHits*100<samples*85)return false;
            int bestUniform=Math.Max(uniformIn,uniformOut);
            return bestUniform*100>=(samples-1)*80;
        }
        static unsafe Rectangle ScanPanel(byte* src,int stride,Point p,Rectangle box){
            int x=Math.Max(box.Left+32,Math.Min(box.Right-33,p.X)),y=Math.Max(box.Top+26,Math.Min(box.Bottom-27,p.Y));
            byte* vertical=src+stride*y+4*p.X;
            byte* horizontal=src+stride*p.Y+4*x;
            int left=Seek(vertical,stride*4,4,p.X,box.Left,box.Right,-1),right=Seek(vertical,stride*4,4,p.X,box.Left,box.Right,1);
            int t=Seek(horizontal,20,stride,p.Y,box.Top,box.Bottom,-1),b=Seek(horizontal,20,stride,p.Y,box.Top,box.Bottom,1);
            var r=Rectangle.FromLTRB(left,t,right,b);
            if(r.Width<110||r.Height<75||!r.Contains(p)||(r.Width>=box.Width-9&&r.Height>=box.Height-9))return Rectangle.Empty;
            // Ignore narrow horizontal header/tab strips sliced by subtle divider lines
            if(r.Height<130 && r.Width>r.Height*3.4)return Rectangle.Empty;
            // Verify every detected interior edge is a genuine continuous UI border, not text/icons
            if(r.Left>box.Left+2 && !VerifyEdge(src,stride,r.Left,r.Top,r.Bottom,true,1))return Rectangle.Empty;
            if(r.Right<box.Right-2 && !VerifyEdge(src,stride,r.Right-1,r.Top,r.Bottom,true,-1))return Rectangle.Empty;
            if(r.Top>box.Top+2 && !VerifyEdge(src,stride,r.Top,r.Left,r.Right,false,1))return Rectangle.Empty;
            if(r.Bottom<box.Bottom-2 && !VerifyEdge(src,stride,r.Bottom-1,r.Left,r.Right,false,-1))return Rectangle.Empty;
            return r;
        }
        public unsafe Rectangle PanelAt(Point p,Rectangle box){
            box.Intersect(new Rectangle(Point.Empty,screen.Size));
            if(box.Width<120||box.Height<88 || !box.Contains(p))return Rectangle.Empty;
            if(rawPixels!=null && rawStride>0){
                fixed(byte* src=rawPixels)return ScanPanel(src,rawStride,p,box);
            }
            if(screen.PixelFormat!=PixelFormat.Format32bppRgb)return Rectangle.Empty;
            var bits=screen.LockBits(new Rectangle(0,0,screen.Width,screen.Height),ImageLockMode.ReadOnly,screen.PixelFormat);
            try{
                return ScanPanel((byte*)bits.Scan0,bits.Stride,p,box);
            }finally{screen.UnlockBits(bits);}
        }
    }
}
