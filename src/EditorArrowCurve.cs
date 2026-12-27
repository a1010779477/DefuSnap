using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        // Hermite form of an interpolating cardinal spline. Share the
        // tangent at a knot, limiting its length by the shorter adjacent
        // chord so dragging two handles close together cannot create a loop.
        static PointF CurveTangent(PointF[] nodes,int i)
        {
            PointF a=nodes[Math.Max(0,i-1)],b=nodes[i],c=nodes[Math.Min(nodes.Length-1,i+1)];
            if(i==0)return new PointF(c.X-b.X,c.Y-b.Y);
            if(i==nodes.Length-1)return new PointF(b.X-a.X,b.Y-a.Y);
            float before=Distance(a,b),after=Distance(b,c);
            if(before<.001f || after<.001f)return PointF.Empty;
            float scale=.5f*Math.Min(before,after);
            return new PointF(scale*((b.X-a.X)/before+(c.X-b.X)/after),
                scale*((b.Y-a.Y)/before+(c.Y-b.Y)/after));
        }

        static PointF[] CurveLine(PointF[] nodes,int[] ends)
        {
            var points=new List<PointF>{nodes[0]};
            int limit=Math.Max(2,Math.Min(96,4096/nodes.Length));
            PointF u=CurveTangent(nodes,0);
            for(int i=1;i<nodes.Length;i++) {
                PointF a=nodes[i-1],b=nodes[i],v=CurveTangent(nodes,i);
                float length=Distance(a,b);
                if(length>=.001f) {
                    int steps=Math.Min(limit,Math.Max(5,(int)Math.Ceiling(Math.Sqrt(2*length))));
                    for(int j=1;j<steps;j++) {
                        float t=(float)j/steps,s=1-t;
                        PointF p=Towards(a,b,t*t*(3-2*t));
                        p.X+=t*s*(s*u.X-t*v.X);
                        p.Y+=t*s*(s*u.Y-t*v.Y);
                        if(Distance(points[points.Count-1],p)>.001f && Distance(p,b)>.001f)points.Add(p);
                    }
                    points.Add(b);
                }
                if(ends!=null)ends[i]=points.Count-1;
                u=v;
            }
            return points.ToArray();
        }

        static PointF[] ArrowCenterline(Decal d)
        {
            if(d.Nodes==null || d.Nodes.Length<2)return new PointF[0];
            if(d.Nodes.Length>2)return CurveLine(d.Nodes,null);
            PointF a=d.Nodes[0],b=d.Nodes[1];
            if(!ArrowRoutePreset(ArrowStyle(d)) || Distance(a,b)<.001f)return new[]{a,b};
            // Reuse the original elbow, rounded corner and circular arc
            // geometry, extending its shortened stem through the tip.
            using(var stem=new GraphicsPath())
            using(var heads=new GraphicsPath()) {
                ArrowParts(d,stem,heads);
                if(stem.PointCount<2)return new[]{a,b};
                stem.AddLine(stem.GetLastPoint(),b);
                stem.Flatten(null,.2f);
                return stem.PathPoints;
            }
        }

        // Seed the first edit of a preset with a few landmarks, not all of
        // its flattened vertices. Subsequent drags operate on those handles.
        static PointF[] EditableArrowNodes(Decal d)
        {
            if(d.Nodes==null)return new PointF[0];
            int style=ArrowStyle(d);
            if(d.Nodes.Length!=2 || !ArrowRoutePreset(style))return (PointF[])d.Nodes.Clone();
            PointF a=d.Nodes[0],b=d.Nodes[1];
            if(style==6 || style==7) {
                var line=ArrowCenterline(d);
                float length=ArrowArcLength(line);
                int arcs=style==6?4:6;
                if(length<arcs*3)return new[]{a,b};
                var nodes=new PointF[arcs+1];
                nodes[0]=a;nodes[arcs]=b;
                for(int i=1;i<arcs;i++)nodes[i]=ArrowAt(line,length*i/arcs);
                return nodes;
            }
            float dx=Math.Abs(b.X-a.X),dy=Math.Abs(b.Y-a.Y);
            if(dx<=2*d.Line || dy<=2*d.Line)return new[]{a,b};
            PointF corner=style==5?new PointF(a.X,b.Y):new PointF(b.X,a.Y);
            float radius=Math.Min(18,Math.Min(dx,dy)*.3f);
            if(style==8) {
                PointF shaft;
                ArrowHead(corner,b,d,out shaft);
                radius=CornerRadius(a,corner,shaft);
            }
            if(radius<3)return new[]{a,corner,b};
            PointF before=Towards(corner,a,radius/Distance(a,corner));
            PointF after=Towards(corner,b,radius/Distance(b,corner));
            var middle=style==8?Towards(corner,Towards(before,after,.5f),.5858f):corner;
            return new[]{a,before,middle,after,b};
        }

        static int ArrowInsertIndex(Decal d,PointF local)
        {
            if(d.Nodes==null || d.Nodes.Length<=2)return 1;
            var ends=new int[d.Nodes.Length];
            var line=CurveLine(d.Nodes,ends);
            int best=1;
            float closest=float.MaxValue;
            for(int i=1;i<ends.Length;i++)for(int j=ends[i-1]+1;j<=ends[i];j++) {
                PointF a=line[j-1],b=line[j];
                float dx=b.X-a.X,dy=b.Y-a.Y,l2=dx*dx+dy*dy;
                if(l2<.000001f)continue;
                float t=((local.X-a.X)*dx+(local.Y-a.Y)*dy)/l2;
                float distance=Distance(local,Towards(a,b,Math.Min(1,Math.Max(0,t))));
                if(distance<closest){closest=distance;best=i;}
            }
            return best;
        }

        static float ArrowArcLength(PointF[] line)
        {
            float sum=0;
            for(int i=1;i<line.Length;i++)sum+=Distance(line[i-1],line[i]);
            return sum;
        }

        static PointF ArrowAt(PointF[] line,float offset)
        {
            for(int i=1;i<line.Length;i++){
                float span=Distance(line[i-1],line[i]);
                if(span>.0001f && offset<=span)return Towards(line[i-1],line[i],Math.Max(0,offset/span));
                offset-=span;
            }
            return line[line.Length-1];
        }

        static PointF ArrowMidpoint(Decal d,out float angle)
        {
            float length;
            return ArrowMidpoint(d,out angle,out length);
        }
        static PointF ArrowMidpoint(Decal d,out float angle,out float length)
        {
            var line=ArrowCenterline(d);
            length=ArrowArcLength(line);
            angle=0;
            if(line.Length==0)return PointF.Empty;
            float mid=length*.5f;
            float step=Math.Min(mid,Math.Max(1,d.Line));
            PointF a=ArrowAt(line,mid-step),b=ArrowAt(line,mid+step);
            angle=(float)(Math.Atan2(b.Y-a.Y,b.X-a.X)*180/Math.PI);
            if(angle>90)angle-=180;
            if(angle< -90)angle+=180;
            return ArrowAt(line,mid);
        }

        // The cap points along the final tangent. On a tight bend reduce the
        // cap's reach until its base fits the curved stem, keeping the tip fixed.
        static PointF[] CurveTip(PointF[] line,float length,Decal d,bool start,out PointF shaft)
        {
            PointF tip=start?line[0]:line[line.Length-1];
            PointF adjacent=start?line[1]:line[line.Length-2];
            float unit=Distance(adjacent,tip);
            float x=(tip.X-adjacent.X)/unit,y=(tip.Y-adjacent.Y)/unit;
            int style=ArrowStyle(d);
            float reach=ArrowHeadReach(d,DoubleTip(style)?length*.5f:length);
            for(int n=0;n<5;n++) {
                PointF back=ArrowAt(line,start?reach:length-reach);
                float dx=tip.X-back.X,dy=tip.Y-back.Y;
                if(dx*x+dy*y>reach*.82f && Math.Abs(dx*y-dy*x)<reach*.28f)break;
                reach*=.7f;
            }
            float wing=reach*(style==1?.4f:style==DistanceArrow?.38f:.32f);
            shaft=new PointF(tip.X-x*reach,tip.Y-y*reach);
            return new[]{tip,new PointF(shaft.X-y*wing,shaft.Y+x*wing),
                new PointF(shaft.X+y*wing,shaft.Y-x*wing)};
        }

        // A dimension mark is perpendicular to the local tangent. Keep it
        // separate from the centreline so it never affects label placement.
        static PointF DimensionNormal(PointF[] line,float length,int width,bool first)
        {
            PointF p=first?line[0]:line[line.Length-1];
            PointF next=first?line[1]:line[line.Length-2];
            float half=Math.Min(length*.15f,Math.Min(5*width,2.6f*width+length*.007f));
            float scale=half/Math.Max(.001f,Distance(p,next));
            return new PointF((next.Y-p.Y)*scale,(p.X-next.X)*scale);
        }

        static void DimensionTick(GraphicsPath stem,PointF p,PointF normal)
        {
            stem.StartFigure();
            stem.AddLine(p.X-normal.X,p.Y-normal.Y,p.X+normal.X,p.Y+normal.Y);
        }

        static void CurveArrowParts(Decal d,GraphicsPath stem,GraphicsPath heads,GraphicsPath guard,float taperPad)
        {
            var line=ArrowCenterline(d);
            float length=ArrowArcLength(line);
            if(length<.001f)return;
            int style=ArrowStyle(d);
            PointF first=line[0],last;
            if(DimensionStyle(style)) {
                DimensionTick(stem,first,DimensionNormal(line,length,d.Line,true));
                DimensionTick(stem,line[line.Length-1],DimensionNormal(line,length,d.Line,false));
                stem.StartFigure();
                if(style==DimensionLine){stem.AddLines(line);return;}
            }
            var cap=CurveTip(line,length,d,false,out last);
            if(style==3) {
                stem.AddLines(line);
                stem.StartFigure();
                var wings=new[]{cap[1],cap[0],cap[2]};
                stem.AddLines(wings);
                if(guard!=null)guard.AddLines(wings);
                return;
            }
            if(DoubleTip(style))heads.AddPolygon(CurveTip(line,length,d,true,out first));
            if(style==1)last=Towards(last,cap[0],.06f);
            float from=Distance(first,line[0]),to=length-Distance(last,cap[0]),along=0;
            var body=new List<PointF>{first};
            for(int i=1;i<line.Length-1;i++) {
                along+=Distance(line[i-1],line[i]);
                if(along>from && along<to)body.Add(line[i]);
            }
            body.Add(last);
            if(style!=1) {
                stem.AddLines(body.ToArray());
                heads.AddPolygon(cap);
                return;
            }
            // Offset both sides along the local normal. Taper by distance,
            // not by point number, so moving a handle never changes the slope.
            if(guard!=null)guard.AddPolygon(cap);
            float neck=Distance(cap[1],cap[2])*.195f,tail=Math.Min(.8f,neck*.3f);
            if(taperPad>0) {
                neck+=taperPad;tail+=taperPad;
                body[0]=Towards(first,line[1],-taperPad/Distance(first,line[1]));
                cap[0]=Towards(cap[0],last,-taperPad/Math.Max(.001f,Distance(cap[0],last)));
                PointF basePoint=Towards(cap[1],cap[2],.5f);
                float widen=-taperPad/Math.Max(.001f,Distance(basePoint,cap[1]));
                cap[1]=Towards(cap[1],basePoint,widen);
                cap[2]=Towards(cap[2],basePoint,widen);
            }
            var polygon=new PointF[2*body.Count+3];
            along=0;
            for(int i=0;i<body.Count;i++) {
                PointF p=body[i],a=body[Math.Max(0,i-1)],b=i+1<body.Count?body[i+1]:cap[0];
                if(i>0)along+=Distance(a,p);
                float width=i==body.Count-1?neck:tail+(neck-tail)*Math.Min(1,along/to);
                if(i==body.Count-1)a=p;
                float f=width/Math.Max(.001f,Distance(a,b));
                float x=(b.Y-a.Y)*f,y=(b.X-a.X)*f;
                polygon[i]=new PointF(p.X-x,p.Y+y);
                polygon[polygon.Length-1-i]=new PointF(p.X+x,p.Y-y);
            }
            polygon[body.Count]=cap[1];polygon[body.Count+1]=cap[0];polygon[body.Count+2]=cap[2];
            heads.AddPolygon(polygon);
        }
    }
}
