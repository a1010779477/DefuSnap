using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Collections.Generic;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        sealed class Change
        {
            public Rectangle Rect;
            public Bitmap Pixels;
            public List<Decal> Overlay;
            public long Cost { get { return Pixels==null ? 0 : (long)Rect.Width*Rect.Height*4; } }
            public void Dispose() { if (Pixels!=null) Pixels.Dispose(); }
        }
        readonly List<Change> undo=new List<Change>(), redo=new List<Change>();
        static void Clear(List<Change> steps)
        { foreach (Change c in steps) c.Dispose(); steps.Clear(); }
        void Remember(Change c)
        {
            if (c.Pixels!=null) ResetPreview();
            Clear(redo); undo.Add(c);
            long bytes=0;
            for (int i=undo.Count-1;i>=0;i--)
            {
                bytes+=undo[i].Cost;
                if (i!=undo.Count-1 && (bytes>128L*1024*1024 || undo.Count-i>100)) {
                    for (int n=0;n<=i;n++) undo[n].Dispose();
                    undo.RemoveRange(0,i+1); break;
                }
            }
            PruneAssets();
        }
        void RememberSelection() { Remember(new Change { Rect=selection }); }
        void Undo(bool forward)
        {
            List<Change> from=forward?redo:undo;
            if (from.Count==0) return;
            Change c=from[from.Count-1];
            if (mode==Mode.Sticker) { active=-1; mode=Mode.Select; }
            if (c.Overlay!=null) {
                List<Decal> old=decals; decals=c.Overlay; c.Overlay=old;
            }
            else if (c.Pixels!=null) {
                ResetPreview();
                Bitmap prev=source.Clone(c.Rect, source.PixelFormat);
                using (Graphics g=Graphics.FromImage(source)) {
                    g.CompositingMode=CompositingMode.SourceCopy;
                    g.DrawImageUnscaled(c.Pixels,c.Rect.Location);
                }
                c.Dispose(); c.Pixels=prev;
            } else {
                Rectangle r=selection; selection=c.Rect; c.Rect=r;
                if (panoramic) Fit();
            }
            from.RemoveAt(from.Count-1); (forward?undo:redo).Add(c);
            LayoutTools(); RefreshHover(); Invalidate();
        }

        Point textAnchor;
        void StartText()
        {
            textAnchor=start;
            int px=Math.Max(13,(int)Math.Round(sizes[weight]*scale));
            input=new TextBox { ForeColor=ink, BackColor=ink.GetBrightness()>.66f || ink==Color.White ? dark : Color.White,
                BorderStyle=BorderStyle.FixedSingle, Multiline=true, WordWrap=false, AcceptsReturn=true,
                Font=new Font("Microsoft YaHei UI",px,FontStyle.Regular,GraphicsUnit.Pixel) };
            input.TextChanged+=delegate { SizeInput(); };
            input.KeyDown+=delegate(object sender,KeyEventArgs e) {
                if (e.KeyCode==Keys.Enter && !e.Shift) {
                    e.Handled=true; e.SuppressKeyPress=true;
                    EndText(true);
                }
            };
            Controls.Add(input); SizeInput(); input.Focus();
            Invalidate();
        }
        void SizeInput()
        {
            if (input==null) return;
            Size s=TextRenderer.MeasureText(input.Text+"　",input.Font,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix);
            int width=Bound(s.Width+U(18),U(146),monitor.Width-U(14));
            int height=Bound(s.Height+U(12),input.Font.Height+10,monitor.Height-U(24));
            input.Bounds=new Rectangle(Bound(down.X-2,monitor.Left,monitor.Right-width),
                                       Bound(down.Y-2,monitor.Top,monitor.Bottom-height),width,height);
        }
        void EndText(bool apply)
        {
            TextBox done=input; input=null;
            string value=done.Text;
            Controls.Remove(done); done.Font.Dispose(); done.Dispose();
            Focus();
            if (apply && value.Trim().Length!=0)
            {
                using (Font font=new Font("Microsoft YaHei UI",sizes[weight], FontStyle.Regular, GraphicsUnit.Pixel))
                using (StringFormat fmt=new StringFormat(StringFormat.GenericTypographic))
                {
                    fmt.FormatFlags|=StringFormatFlags.NoWrap;
                    SizeF size;
                    using (Graphics g=Graphics.FromImage(source)) size=g.MeasureString(value,font,PointF.Empty,fmt);
                    int w=(int)Math.Ceiling(size.Width)+2,h=(int)Math.Ceiling(size.Height)+2;
                    Point p=new Point(Bound(textAnchor.X,selection.X,selection.Right-w),Bound(textAnchor.Y,selection.Y,selection.Bottom-h));
                    ChangePixels(Expanded(new Rectangle(p,new Size(w,h)),8),delegate(Graphics g,Change c){
                        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                        using (Brush b=new SolidBrush(ink)) g.DrawString(value,font,b,p,fmt);
                    });
                }
            }
            LayoutTools(); Invalidate();
        }
        void ChangePixels(Rectangle r, Action<Graphics,Change> draw)
        {
            r=Rectangle.Intersect(selection,r);
            if (r.Width<=0 || r.Height<=0) return;
            Change c=new Change { Rect=r, Pixels=source.Clone(r,source.PixelFormat) };
            try {
                using (Graphics g=Graphics.FromImage(source)) {
                    g.SetClip(r); g.SmoothingMode=SmoothingMode.AntiAlias; draw(g,c);
                }
                Remember(c);
            }
            catch {
                using (Graphics g=Graphics.FromImage(source)) g.DrawImageUnscaled(c.Pixels,c.Rect.Location);
                c.Dispose();
                MessageBox.Show(this,"这次标记未能应用，请尝试缩小范围后再试。","德芙截图工具");
            }
        }
        bool IsBrush { get { return mode==Mode.Pen || mode==Mode.Mask && shape==2; } }
        void ApplyMark()
        {
            Rectangle r=Rect(start,end);
            if (!IsBrush && (start==end || ((mode==Mode.Mask || mode==Mode.Box || mode==Mode.Oval) && (r.Width<2 || r.Height<2)))) return;
            if (IsBrush)
            {
                int l=start.X,t=start.Y,x=l,y=t;
                foreach (Point p in points) { l=Math.Min(l,p.X); t=Math.Min(t,p.Y); x=Math.Max(x,p.X); y=Math.Max(y,p.Y); }
                r=Rectangle.FromLTRB(l,t,x,y);
            }
            r=Expanded(r, mode==Mode.Mask ? (shape==2 ? brushes[diameter]/2+1 : 0) : (mode==Mode.Arrow ? widths[weight]*4 : widths[weight])+3);
            ChangePixels(r,delegate(Graphics g,Change c) {
                if (mode!=Mode.Mask) DrawMark(g);
                else if (style==6) DrawMasked(g,Brushes.Black);
                else
                {
                    using (Bitmap pixels=c.Pixels.Clone(new Rectangle(Point.Empty,c.Pixels.Size),PixelFormat.Format32bppArgb)) {
                        MaskPixels(pixels, style);
                        using (TextureBrush texture=new TextureBrush(pixels,WrapMode.Clamp))
                        {
                            texture.TranslateTransform(c.Rect.X,c.Rect.Y);
                            g.InterpolationMode=InterpolationMode.NearestNeighbor;
                            DrawMasked(g,texture);
                        }
                    }
                }
            });
        }
        void DrawMasked(Graphics g,Brush b)
        {
            if (shape==0) g.FillRectangle(b,Rect(start,end));
            else if (shape==1) g.FillEllipse(b,Rect(start,end));
            else Stroke(g,b,brushes[diameter]);
        }
        void Stroke(Graphics g,Brush b,float width)
        {
            if (points.Count==1) { g.FillEllipse(b,start.X-width/2,start.Y-width/2,width,width); return; }
            using (Pen p=new Pen(b,width)) {
                p.StartCap=p.EndCap=LineCap.Round; p.LineJoin=LineJoin.Round;
                g.DrawLines(p,points.ToArray());
            }
        }
        void DrawMark(Graphics g)
        {
            Rectangle r=Rect(start,end);
            int w=widths[weight];
            if (mode==Mode.Mask) {
                using (Brush b=new HatchBrush(HatchStyle.LargeCheckerBoard,Color.FromArgb(197,dark),Color.FromArgb(161,Color.White)))
                    DrawMasked(g,b);
                if (shape!=2 && r.Width>0 && r.Height>0)
                using (Pen frame=new Pen(accent,Math.Max(1,1/scale))) {
                    if (shape==0) g.DrawRectangle(frame,r); else g.DrawEllipse(frame,r);
                }
                return;
            }
            using (Pen p=new Pen(ink,w))
            using (Brush b=new SolidBrush(ink))
            {
                p.LineJoin=LineJoin.Round;
                p.StartCap=p.EndCap=LineCap.Round;
                if (mode==Mode.Pen) Stroke(g,b,w);
                else if (mode==Mode.Box) g.DrawRectangle(p,r);
                else if (mode==Mode.Oval && r.Width>0 && r.Height>0) g.DrawEllipse(p,r);
                else if (mode==Mode.Line || mode==Mode.Dash) {
                    if (mode==Mode.Dash) { p.DashPattern=new float[] { 3.3f,2.05f }; p.DashCap=DashCap.Round; }
                    g.DrawLine(p,start,end);
                } else if (mode==Mode.Arrow && start!=end)
                {
                    float dx=end.X-start.X,dy=end.Y-start.Y, len=(float)Math.Sqrt(dx*dx+dy*dy);
                    dx/=len; dy/=len;
                    float back=Math.Min(len*.64f,w*4+6), wing=back*.48f;
                    PointF c=new PointF(end.X-dx*back*.8f,end.Y-dy*back*.8f);
                    g.DrawLine(p,start,c);
                    g.FillPolygon(b,new PointF[] { end, new PointF(end.X-dx*back-dy*wing,end.Y-dy*back+dx*wing),
                        c, new PointF(end.X-dx*back+dy*wing,end.Y-dy*back-dx*wing) });
                }
            }
        }
        // Work on a cropped 32-bit copy. Blur has bounded scratch space even for tall captures.
        static unsafe void BlurPass(byte* first, int jump,int lines,int count,int lineStep,int radius)
        {
            int n=2*radius+1;
            byte[] temp=new byte[count*3];
            for (int l=0;l<lines;l++,first+=lineStep)
            {
                int b=0,g=0,r=0;
                for (int i=-radius;i<=radius;i++)
                {
                    byte* p=first+Bound(i,0,count-1)*jump;
                    b+=p[0]; g+=p[1]; r+=p[2];
                }
                for (int x=0;x<count;x++)
                {
                    temp[x*3]=(byte)(b/n); temp[x*3+1]=(byte)(g/n); temp[x*3+2]=(byte)(r/n);
                    byte* prev=first+Math.Max(0,x-radius)*jump;
                    byte* next=first+Math.Min(count-1,x+radius+1)*jump;
                    b+=next[0]-prev[0]; g+=next[1]-prev[1]; r+=next[2]-prev[2];
                }
                byte* dst=first;
                for (int x=0;x<count;x++,dst+=jump)
                { dst[0]=temp[x*3]; dst[1]=temp[x*3+1]; dst[2]=temp[x*3+2]; dst[3]=255; }
            }
        }
        static unsafe void MaskPixels(Bitmap img,int type)
        {
            int w=img.Width,h=img.Height;
            BitmapData data=img.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadWrite,PixelFormat.Format32bppArgb);
            try
            {
                byte* first=(byte*)data.Scan0;
                if (type==2) {
                    for (int n=0;n<2;n++) {
                        BlurPass(first,4,h,w,data.Stride,10);
                        BlurPass(first,data.Stride,w,h,4,10);
                    }
                    return;
                }
                int tile=type==0?8:type==1?24:type==5?27:16;
                int height=type==5?9:tile;
                for (int y=0;y<h;y+=height)
                for (int x=type==5 && y/height%2==1 ? -tile/2 : 0; x<w; x+=tile)
                {
                    int l=Math.Max(x,0),right=Math.Min(x+tile,w),bottom=Math.Min(y+height,h);
                    int n=(right-l)*(bottom-y),r=0,g=0,b=0;
                    for (int row=y;row<bottom;row++) {
                        byte* p=first+data.Stride*row+l*4;
                        for (int col=l;col<right;col++,p+=4) { b+=p[0]; g+=p[1]; r+=p[2]; }
                    }
                    b/=n; g/=n; r/=n;
                    int avg=unchecked((int)0xFF000000)|(r<<16)|(g<<8)|b;
                    int high=unchecked((int)0xFF000000)|(Math.Min(255,r+32)<<16)|(Math.Min(255,g+32)<<8)|Math.Min(255,b+32);
                    int low=unchecked((int)0xFF000000)|((r*4/5)<<16)|((g*4/5)<<8)|(b*4/5);
                    for (int row=y;row<bottom;row++) {
                        int* p=(int*)(first+data.Stride*row)+l;
                        for (int col=l;col<right;col++,p++) {
                            int dx=2*(col-x)+1-tile, dy=2*(row-y)+1-height;
                            if (type==3) *p=dx*dx+dy*dy<tile*tile*.78 ? avg : unchecked((int)0xFF253445);
                            else if (type==4) *p=dy< -Math.Abs(dx)?high:dy>Math.Abs(dx)?low:avg;
                            else if (type==5) *p=(row==y || col==x)?low:avg;
                            else *p=avg;
                        }
                    }
                }
            }
            finally { img.UnlockBits(data); }
        }
    }
}
