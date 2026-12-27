using System;
using System.Drawing;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        PointF[] arrowEditNodes;
        PointF arrowGrabOffset;
        int arrowHandle;
        Decal framedArrow;
        SizeF arrowReach;
        bool ArrowDrag { get {return (drag==Drag.ArrowBend || drag==Drag.Sticker) &&
            active>=0 && decals[active].Kind==Mode.Arrow;} }

        PointF ArrowLocal(Decal d,Point p)
        {
            PointF rel=RelativeToDecal(d,p);
            float factor=scale*d.VectorScale;
            return new PointF(rel.X/factor,rel.Y/factor);
        }

        bool MoveWholeArrow(Decal d,Point p,Keys modifiers)
        {
            if((modifiers&Keys.Control)!=0)return true;
            if(String.IsNullOrEmpty(d.ArrowLabel))return false;
            using(var box=ArrowLabelArea(d))return box.IsVisible(ArrowLocal(d,p));
        }

        int ArrowHandleAt(Decal d,PointF relative)
        {
            float factor=scale*d.VectorScale;
            float best=U(7);
            int index=-1;
            var dimension=DimensionStyle(ArrowStyle(d))?ArrowCenterline(d):null;
            float length=dimension!=null?ArrowArcLength(dimension):0;
            for(int i=0;i<d.Nodes.Length;i++){
                var n=d.Nodes[i];
                var target=new PointF(n.X*factor,n.Y*factor);
                // Grabbing either end of a transverse mark moves that end
                // of the dimension, rather than adding an unintended bend.
                if(length>.001f && (i==0 || i==d.Nodes.Length-1)){
                    var v=DimensionNormal(dimension,length,d.Line,i==0);
                    float projection=((relative.X-target.X)*v.X+(relative.Y-target.Y)*v.Y)/
                        Math.Max(.0001f,v.X*v.X+v.Y*v.Y);
                    float t=Math.Max(-factor,Math.Min(factor,projection));
                    target.X+=v.X*t;target.Y+=v.Y*t;
                }
                float distance=Distance(relative,target);
                if(distance<=best){best=distance;index=i;}
            }
            if(index>=0 && d.Cuts!=null && IsCut(d,new PointF(relative.X/scale,relative.Y/scale)))return -1;
            return index;
        }

        void BeginArrowDrag(Keys modifiers)
        {
            var d=decalStart;
            if(MoveWholeArrow(d,down,modifiers)){drag=Drag.Sticker;return;}
            // An endpoint drag keeps the original preset. Only a shaft drag
            // converts its arc or elbow to editable control points.
            PointF relative=RelativeToDecal(d,down),local=ArrowLocal(d,down);
            arrowHandle=ArrowHandleAt(d,relative);
            if(arrowHandle<0){
                d.Nodes=EditableArrowNodes(d);
                arrowHandle=ArrowHandleAt(d,relative);
            }
            if(arrowHandle<0){
                if(d.Nodes.Length>=MaxArrowNodes){drag=Drag.Sticker;return;}
                arrowHandle=ArrowInsertIndex(d,local);
                arrowEditNodes=new PointF[d.Nodes.Length+1];
                Array.Copy(d.Nodes,arrowEditNodes,arrowHandle);
                arrowEditNodes[arrowHandle]=local;
                Array.Copy(d.Nodes,arrowHandle,arrowEditNodes,arrowHandle+1,d.Nodes.Length-arrowHandle);
            }else arrowEditNodes=d.Nodes;
            var knot=arrowEditNodes[arrowHandle];
            arrowGrabOffset=new PointF(knot.X-local.X,knot.Y-local.Y);
            drag=Drag.ArrowBend;
        }

        Decal BendArrow(Decal d)
        {
            if(Distance(down,mouse)<Math.Max(2,U(3)))return d;
            PointF target=ArrowLocal(d,Clamp(mouse,View(selection)));
            target.X+=arrowGrabOffset.X;target.Y+=arrowGrabOffset.Y;
            int i=arrowHandle;
            float factor=d.VectorScale,minimum=2/(scale*factor);
            if((i>0 && Distance(target,arrowEditNodes[i-1])<minimum) ||
               (i+1<arrowEditNodes.Length && Distance(target,arrowEditNodes[i+1])<minimum))return d;

            // All changes are based on mouse-down coordinates. Snapshots and
            // duplicates may share the old arrays, so never edit them in place.
            d.Nodes=(PointF[])arrowEditNodes.Clone();
            d.Nodes[i]=target;
            return ReframeArrow(d);
        }

        static Decal ReframeArrow(Decal d)
        {
            float factor=d.VectorScale;
            var first=d.Nodes[0];
            float l=first.X,r=l,t=first.Y,b=t;
            foreach(var p in d.Nodes){
                l=Math.Min(l,p.X);r=Math.Max(r,p.X);t=Math.Min(t,p.Y);b=Math.Max(b,p.Y);
            }
            float x=(l+r)*.5f,y=(t+b)*.5f;
            var offset=d.Offset((d.Mirrored?-x:x)*factor,y*factor);
            d.X+=offset.X;d.Y+=offset.Y;
            for(int n=0;n<d.Nodes.Length;n++){d.Nodes[n].X-=x;d.Nodes[n].Y-=y;}
            var old=d.Extent;
            d.Extent=new SizeF(Math.Max(1,r-l),Math.Max(1,b-t));
            d.Size=factor*Math.Max(d.Extent.Width,d.Extent.Height);
            // Preserve erased areas in image space across the change of origin.
            if(d.Cuts!=null)d.Cuts=Array.ConvertAll(d.Cuts,cut=>new Cutout(
                Array.ConvertAll(cut.Nodes,p=>new PointF((p.X*old.Width-x)/d.Extent.Width,
                    (p.Y*old.Height-y)/d.Extent.Height)),cut.Types));
            return d;
        }

        SizeF ArrowFrameReach(Decal d)
        {
            // The rotation handle must clear the label even on a perfectly
            // horizontal arrow. Drawing and hit testing share the same bounds.
            d.Cuts=null;
            if(!framedArrow.Equals(d)){
                using(var shape=ArrowArea(d,0)){
                    var box=shape.GetBounds();
                    arrowReach=new SizeF(Math.Max(d.Extent.Width*.5f,Math.Max(-box.Left,box.Right)),
                        Math.Max(d.Extent.Height*.5f,Math.Max(-box.Top,box.Bottom)));
                }
                framedArrow=d;
            }
            float factor=scale*d.VectorScale;
            return new SizeF(arrowReach.Width*factor+U(12),arrowReach.Height*factor+U(12));
        }

        void ArrowHandles(Graphics g,Decal d,Pen pen)
        {
            float factor=scale*d.VectorScale;
            using(var label=String.IsNullOrEmpty(d.ArrowLabel)?null:ArrowLabelArea(d)){
                for(int i=0;i<d.Nodes.Length;i++){
                    PointF p=d.Nodes[i];
                    if(label!=null && label.IsVisible(p))continue;
                    if(d.Cuts!=null && IsCut(d,new PointF(p.X*d.VectorScale,p.Y*d.VectorScale)))continue;
                    float x=(d.Mirrored?-p.X:p.X)*factor,y=p.Y*factor,r=U(4);
                    if(i==0 || i==d.Nodes.Length-1){
                        g.FillRectangle(Brushes.White,x-r,y-r,2*r,2*r);
                        g.DrawRectangle(pen,x-r,y-r,2*r,2*r);
                    }else{
                        g.FillEllipse(Brushes.White,x-r,y-r,2*r,2*r);
                        g.DrawEllipse(pen,x-r,y-r,2*r,2*r);
                    }
                }
                if(label==null && d.Nodes.Length==2 && d.Cuts==null && d.Size*scale>U(40)){
                    float angle;
                    var p=ArrowMidpoint(d,out angle);
                    float x=(d.Mirrored?-p.X:p.X)*factor,y=p.Y*factor,r=U(3);
                    g.FillEllipse(Brushes.White,x-r,y-r,2*r,2*r);
                    g.DrawEllipse(pen,x-r,y-r,2*r,2*r);
                }
            }
        }
    }
}
