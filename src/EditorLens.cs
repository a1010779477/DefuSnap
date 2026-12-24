using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        // The dragged rectangle is the *source* in guided mode. The draggable
        // frame is the destination. Keep snapshots immutable when either moves.
        static RectangleF LensSourceBox(Decal d)
        {
            float k=lensLevels[d.Value],w=d.Width/k,h=d.Height/k;
            PointF c=d.SampleCenter;
            return new RectangleF(c.X-w/2,c.Y-h/2,w,h);
        }
        static void SetLensCenter(ref Decal d,PointF sourceCenter)
        {
            var offset=new PointF(sourceCenter.X-d.X,sourceCenter.Y-d.Y);
            if(d.Guided && d.Nodes[1]==offset)return;
            d.Nodes=new[]{d.Nodes[0],offset,d.Nodes[d.Nodes.Length-1]};
        }
        bool MovingLensView(Decal d)
        {
            return d.Guided && drag==Drag.Sticker && !dragLensSource && d.Size==decalStart.Size
                && d.SampleCenter==decalStart.SampleCenter;
        }
        bool OnLensSource(Decal d,Point p)
        {
            var rel=RelativeToDecal(d,p);
            rel.X/=scale*d.VectorScale;rel.Y/=scale*d.VectorScale;
            // The destination is drawn on top, so it wins when the two overlap.
            using(var destination=PathOf(d,false,0))
            using(var sourceOutline=SourceOutline(d))
                return !destination.IsVisible(rel) && sourceOutline.IsVisible(rel);
        }
        static float FitCenter(float pos,float extent,float low,float high,float margin)
        {
            // An oversized view can be panned to show either end.
            float pad=extent/2;
            if(extent+2*margin<=high-low)pad+=margin;
            else if(extent>high-low)pad=0;
            return Math.Max(low+pad,Math.Min(high-pad,pos));
        }
        Decal ClampGuided(Decal d,PointF center)
        {
            float k=lensLevels[d.Value];
            d.Size=Math.Max(k*2,Math.Min(d.Size,Math.Max(selection.Width,selection.Height)*k));
            float margin=d.Line*d.VectorScale*.5f+1;
            d.X=FitCenter(d.X,d.Width,selection.Left,selection.Right,margin);
            d.Y=FitCenter(d.Y,d.Height,selection.Top,selection.Bottom,margin);
            center.X=FitCenter(center.X,d.Width/k,selection.Left,selection.Right,0);
            center.Y=FitCenter(center.Y,d.Height/k,selection.Top,selection.Bottom,0);
            SetLensCenter(ref d,center);
            return d;
        }
        static void ScaleLensFrame(ref Decal d,float ratio)
        {
            float w=d.Extent.Width*ratio,h=d.Extent.Height*ratio;
            d.Extent=new SizeF(w,h);d.Size*=ratio;
            d.Nodes=new[]{new PointF(-w/2,-h/2),new PointF(w/2,h/2)};
        }
        void ChangeGuidedZoom(ref Decal d,int index)
        {
            if(index==d.Value)return;
            PointF center=d.SampleCenter;
            ScaleLensFrame(ref d,lensLevels[index]/lensLevels[d.Value]);
            d.Value=index;
            d=ClampGuided(d,center);
        }
        void ProjectLens(ref Decal d,float ratio)
        {
            PointF center=d.SampleCenter;
            d.Angle=0;
            ScaleLensFrame(ref d,ratio);
            float k=lensLevels[d.Value],w=d.Width,h=d.Height;
            float dx=w*(1+1/k)*.5f,dy=h*(1+1/k)*.5f;
            float gap=Math.Max(U(42)/scale,Math.Min(U(86)/scale,Math.Min(dx,dy)*.65f));
            float margin=1+d.Line*d.VectorScale*.5f;
            var visible=Rectangle.Intersect(selection,Rect(Local(canvas.Location),Local(new Point(canvas.Right,canvas.Bottom))));
            if(visible.Width<w+2*margin || visible.Height<h+2*margin)visible=selection;
            // Prefer the first clear space to the right, then left, below or
            // above the source. In a tight crop favour the least overlap.
            float best=float.MinValue;
            foreach(var delta in new[]{new PointF(dx+gap,0),new PointF(-dx-gap,0),new PointF(0,dy+gap),new PointF(0,-dy-gap)}){
                float x=FitCenter(center.X+delta.X,w,visible.Left,visible.Right,margin);
                float y=FitCenter(center.Y+delta.Y,h,visible.Top,visible.Bottom,margin);
                float score=Math.Max(Math.Abs(x-center.X)-dx,Math.Abs(y-center.Y)-dy);
                Rectangle target=View(Rectangle.Ceiling(new RectangleF(x-w/2,y-h/2,w,h)));
                if(target.IntersectsWith(bar) || target.IntersectsWith(pop))score-=gap;
                if(score>best){d.X=x;d.Y=y;best=score;}
                if(score>=gap-.01f)break;
            }
            SetLensCenter(ref d,center);
        }
        void SetLensMode(bool guided)
        {
            if(MarkSelected && decals[active].Guided!=guided){
                var d=decals[active];
                if(guided)ProjectLens(ref d,1);
                else {
                    PointF center=d.SampleCenter;d.X=center.X;d.Y=center.Y;
                    d.Nodes=new[]{d.Nodes[0],d.Nodes[2]};
                }
                ModifyMark(d);
            }
            guidedLens=guided;
            SaveToolValue("Guided",guided?1:0);
        }
        // Geometry below is in unscaled coordinates relative to the destination.
        static GraphicsPath SourceOutline(Decal d)
        {
            float k=lensLevels[d.Value],w=d.Extent.Width/k,h=d.Extent.Height/k;
            var p=d.Nodes[1];
            var r=new RectangleF(p.X/d.VectorScale-w/2,p.Y/d.VectorScale-h/2,w,h);
            var path=new GraphicsPath();
            if(d.Shape==1)path.AddEllipse(r);else path.AddRectangle(r);
            return path;
        }
        static PointF[] BeamCorners(Decal d)
        {
            float k=lensLevels[d.Value],a=d.Extent.Width/(2*k),b=d.Extent.Height/(2*k);
            float sx=d.Nodes[1].X/d.VectorScale,sy=d.Nodes[1].Y/d.VectorScale;
            // In units of the source radii, the two ellipses are circles.
            // Each external tangent has the same normal at both contacts.
            float x=-sx/a,y=-sy/b,t=k-1;
            PointF n0,n1;
            if(d.Shape==1){
                float distance=(float)Math.Sqrt(x*x+y*y);
                if(distance<=t)return null; // Source entirely behind the view.
                x/=distance;y/=distance;
                float u=-t/distance,v=(float)Math.Sqrt(Math.Max(0,1-u*u));
                n0=new PointF(u*x-v*y,u*y+v*x);
                n1=new PointF(u*x+v*y,u*y-v*x);
            }else{
                // Rectangles share supporting corners. For diagonal separation
                // use opposite corners; otherwise use the two on the far side.
                if(Math.Abs(x)<=t && Math.Abs(y)<=t)return null;
                float ix=x<0?-1:1,iy=y<0?-1:1;
                n0=new PointF(-ix,Math.Abs(y)>t && Math.Abs(x)<=t?-iy:iy);
                n1=new PointF(Math.Abs(x)>t && Math.Abs(y)<=t?-ix:ix,-iy);
            }
            var p=new PointF(sx+a*n0.X,sy+b*n0.Y);
            var q=new PointF(a*k*n0.X,b*k*n0.Y);
            var r=new PointF(a*k*n1.X,b*k*n1.Y);
            var s=new PointF(sx+a*n1.X,sy+b*n1.Y);
            // Match the winding of GDI+'s ellipse and rectangle paths so the
            // joined shape has no holes in selection, erasing or history.
            return (q.X-p.X)*(s.Y-p.Y)>(q.Y-p.Y)*(s.X-p.X)?new[]{p,q,r,s}:new[]{s,r,q,p};
        }
        static void AddGuidedArea(GraphicsPath path,Decal d)
        {
            using(var outline=SourceOutline(d))path.AddPath(outline,false);
            var points=BeamCorners(d);
            if(points!=null)path.AddPolygon(points);
        }
        static void DrawLightBeam(Graphics g,Decal d)
        {
            using(var outline=SourceOutline(d))
            using(var line=MarkPen(d,d.Tint)){
                PointF[] points=BeamCorners(d);
                if(points!=null){
                    var state=g.Save();
                    g.SetClip(outline,CombineMode.Exclude);
                    PointF center=new PointF(d.Nodes[1].X/d.VectorScale,d.Nodes[1].Y/d.VectorScale);
                    using(var beam=new LinearGradientBrush(center,PointF.Empty,Color.FromArgb(92,d.Tint),Color.FromArgb(16,d.Tint))){
                        beam.WrapMode=WrapMode.TileFlipXY;
                        g.FillPolygon(beam,points);
                    }
                    line.Width=Math.Max(.9f,d.Line*.54f);
                    line.Color=Color.FromArgb(185,d.Tint);
                    g.DrawLine(line,points[0],points[1]);
                    g.DrawLine(line,points[2],points[3]);
                    g.Restore(state);
                }
                line.Width=d.Line;line.Color=d.Tint;
                g.DrawPath(line,outline);
            }
        }
    }
}
