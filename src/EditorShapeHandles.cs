using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        // Box.Value was the incidental lens index (0..5) in older DFE files.
        // Reserve a separate range so an existing rectangle stays square.
        const int BoxRadiusBase=100;
        static bool SolidFill(Decal d){return d.Kind==Mode.Mask && d.Style==6 && d.Shape!=2;}
        static bool CanRound(Decal d){return d.Kind==Mode.Box || (SolidFill(d) && d.Shape==0);}
        static int BoxRadius(Decal d)
        {
            if(SolidFill(d) && d.Shape==0)return d.Value;
            return d.Kind==Mode.Box && d.Value>BoxRadiusBase && d.Value<=BoxRadiusBase+50
                ? d.Value-BoxRadiusBase : 0;
        }
        static bool FrameShape(Decal d){return d.Kind==Mode.Box || d.Kind==Mode.Oval || d.Kind==Mode.Highlighter || SolidFill(d);}
        static bool EditableShape(Mode kind)
        {
            return kind==Mode.Box || kind==Mode.Oval || kind==Mode.Highlighter || kind==Mode.Line || kind==Mode.Dash || kind==Mode.Polyline;
        }
        static bool EditableShape(Decal d){return EditableShape(d.Kind) || SolidFill(d);}

        // Edge bits are left, right, top, bottom in the unrotated layer.
        const int CornerRadiusHandle=16;
        static readonly int[] frameHandles={5,6,9,10,1,2,4,8};
        int shapeHandle;

        PointF FramePoint(Decal d,int handle)
        {
            float x=d.Width*scale/2,y=d.Height*scale/2;
            if(handle==CornerRadiusHandle){
                float half=Math.Min(x,y);
                // Keep the radius grip away from the corner resize grips even
                // at 0%. Small boxes use a single grip just above the frame.
                if(half<U(19))return new PointF(x-U(12),-y-U(14));
                float inset=U(10)+(half-U(16))*BoxRadius(d)/50;
                return new PointF(x-inset,-y+inset);
            }
            return new PointF((handle&1)!=0?-x:(handle&2)!=0?x:0,
                              (handle&4)!=0?-y:(handle&8)!=0?y:0);
        }
        int ShapeHandleAt(Decal d,PointF relative)
        {
            float best=U(7);
            int index=-1;
            if(FrameShape(d)){
                foreach(int h in frameHandles){
                    float distance=Distance(relative,FramePoint(d,h));
                    if(distance<=best){best=distance;index=h;}
                }
                if(CanRound(d) && Distance(relative,FramePoint(d,CornerRadiusHandle))<=best)
                    return CornerRadiusHandle;
            }else{
                float k=d.VectorScale*scale;
                for(int i=0;i<d.Nodes.Length;i++){
                    var pt=d.Nodes[i];
                    float distance=Distance(relative,new PointF(k*pt.X,k*pt.Y));
                    if(distance<=best){best=distance;index=i;}
                }
            }
            return index;
        }
        Cursor ShapeCursor(Decal d,int h)
        {
            if(!FrameShape(d) || h>=CornerRadiusHandle)return Cursors.Hand;
            PointF pt=FramePoint(d,h);
            double angle=d.Angle+Math.Atan2(Math.Sign(pt.Y),Math.Sign(pt.X)*(d.Mirrored?-1:1))*180/Math.PI;
            switch(((int)Math.Round(angle/45))&3){
                case 0:return Cursors.SizeWE;
                case 1:return Cursors.SizeNWSE;
                case 2:return Cursors.SizeNS;
                default:return Cursors.SizeNESW;
            }
        }
        void DrawShapeHandles(Graphics g,Decal d,Pen p)
        {
            if(d.Mirrored)g.ScaleTransform(-1,1);
            float r=U(4);
            if(FrameShape(d)){
                float w=d.Width*scale,h=d.Height*scale;
                using(var guide=new Pen(Color.FromArgb(135,accent),Math.Max(1,dpi)){DashStyle=DashStyle.Dash})
                    g.DrawRectangle(guide,-w/2,-h/2,w,h);
                foreach(int edgeId in frameHandles){
                    PointF a=FramePoint(d,edgeId);
                    g.FillRectangle(Brushes.White,a.X-r,a.Y-r,2*r,2*r);
                    g.DrawRectangle(p,a.X-r,a.Y-r,2*r,2*r);
                }
                if(CanRound(d))using(var dot=new SolidBrush(accent)){
                    PointF a=FramePoint(d,CornerRadiusHandle);
                    g.FillEllipse(Brushes.White,a.X-r,a.Y-r,2*r,2*r);
                    g.DrawEllipse(p,a.X-r,a.Y-r,2*r,2*r);
                    g.FillEllipse(dot,a.X-r/2,a.Y-r/2,r,r);
                }
            }else{
                float k=d.VectorScale*scale;
                foreach(var node in d.Nodes){
                    float x=node.X*k-r,y=node.Y*k-r;
                    g.FillEllipse(Brushes.White,x,y,2*r,2*r);
                    g.DrawEllipse(p,x,y,2*r,2*r);
                }
            }
            if(d.Mirrored)g.ScaleTransform(-1,1);
        }
        Decal AdjustShape(Decal d)
        {
            if(mouse==down)return d;
            int h=shapeHandle;
            bool round=h==CornerRadiusHandle && CanRound(d);
            PointF a=ArrowLocal(d,down),b=ArrowLocal(d,round?mouse:Clamp(mouse,View(selection)));
            float dx=b.X-a.X,dy=b.Y-a.Y;
            if(round){
                float side=Math.Min(d.Extent.Width,d.Extent.Height);
                float shift=Math.Abs(dx)>Math.Abs(dy)?-dx:dy;
                int pct=Bound(BoxRadius(d)+(int)Math.Round(shift*100/side),0,50);
                if(pct!=BoxRadius(d))d.Value=d.Kind==Mode.Mask?pct:BoxRadiusBase+pct;
                return d;
            }
            float minimum=2/(scale*d.VectorScale);
            if(FrameShape(d)){
                var r=NodeBox(d);
                float l=r.Left,t=r.Top,right=r.Right,bottom=r.Bottom;
                if((h&1)!=0)l=Math.Min(right-minimum,l+dx);
                if((h&2)!=0)right=Math.Max(l+minimum,right+dx);
                if((h&4)!=0)t=Math.Min(bottom-minimum,t+dy);
                if((h&8)!=0)bottom=Math.Max(t+minimum,bottom+dy);
                if(l==r.Left && t==r.Top && right==r.Right && bottom==r.Bottom)return d;
                d.Nodes=new[]{new PointF(l,t),new PointF(right,bottom)};
            }else{
                var p=d.Nodes[h];
                p.X+=dx;p.Y+=dy;
                if((h>0 && Distance(p,d.Nodes[h-1])<minimum) ||
                   (h+1<d.Nodes.Length && Distance(p,d.Nodes[h+1])<minimum))return d;
                d.Nodes=(PointF[])d.Nodes.Clone();
                d.Nodes[h]=p;
            }
            // Same local coordinates, mirroring and eraser cuts as arrow nodes.
            return ReframeArrow(d);
        }
    }
}
