using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        // Before 1.4, the unused fields of an arrow inherited the current mask
        // style and lens index (0..5). Keep that representation as "classic".
        const int ArrowId=100;
        const int DimensionLine=9,DistanceArrow=10;
        int arrowStyle,preferredArrow;
        static readonly string[] arrowNames={"经典","渐宽实心","双向","空心折角","直角横折","直角竖折","90° 弧线","180° 回转","圆角折线","尺寸线","距离箭头"};
        static int ArrowStyle(Decal d)
        { return d.Value>=ArrowId && d.Value<ArrowId+arrowNames.Length?d.Value-ArrowId:0; }
        static bool ArrowRoutePreset(int style){return style>=4 && style<=8;}
        static bool DimensionStyle(int style){return style==DimensionLine || style==DistanceArrow;}
        static bool DoubleTip(int style){return style==2 || style==DistanceArrow;}
        static float Distance(PointF start,PointF end)
        {
            double dx=end.X-start.X,dy=end.Y-start.Y;
            return (float)Math.Sqrt(dx*dx+dy*dy);
        }
        static PointF Towards(PointF a,PointF b,float t)
        {return new PointF(a.X+(b.X-a.X)*t,a.Y+(b.Y-a.Y)*t);}
        static float ArrowHeadReach(Decal d,float span)
        {
            int style=ArrowStyle(d);
            float width=d.Line;
            if(style==DimensionLine)return 0;
            if(style==DistanceArrow)
                return Math.Min(span*.44f,Math.Min(7.5f*width,3.4f*width+.034f*span));
            float reach=style==1?Math.Min(span*.55f,Math.Min(13*width,6*width+.08f*span)):
                Math.Min(span*.72f,Math.Min(12*width,5*width+span*.036f));
            if(String.IsNullOrEmpty(d.ArrowLabel))return reach;
            // With a centred label, leave room for the shaft on both sides.
            // Each end of a double arrow is calculated on half the path.
            float length=DoubleTip(style)?span*2:span;
            return Math.Min(reach,Math.Min(length*.28f,Math.Max(length*.19f,width*2)));
        }
        static PointF ArrowTip(GraphicsPath heads,PointF from,PointF tip,Decal d)
        {
            PointF shaft;
            var triangle=ArrowHead(from,tip,d,out shaft);
            if(triangle!=null)heads.AddPolygon(triangle);
            return shaft;
        }
        static float CornerRadius(PointF a,PointF corner,PointF shaft)
        {
            return Math.Min(58,Math.Min(Distance(a,corner)*.6f,Distance(corner,shaft)*.8f));
        }
        static void ArrowParts(Decal d,GraphicsPath stem,GraphicsPath heads,GraphicsPath guard=null,float taperPad=0)
        {
            if(d.Nodes==null || d.Nodes.Length<2)return;
            int style=ArrowStyle(d);
            if(d.Nodes.Length>2 || DimensionStyle(style)){
                CurveArrowParts(d,stem,heads,guard,taperPad);
                return;
            }
            PointF a=d.Nodes[0],b=d.Nodes[1];
            float dx=b.X-a.X,dy=b.Y-a.Y,len=Distance(a,b),width=d.Line;
            if(len<.001f)return;
            if(style==1){
                float hx=dx/len,hy=dy/len;
                float reach=ArrowHeadReach(d,len);
                float wing=reach*.40f,neck=wing*.39f,tail=Math.Min(.8f,neck*.3f);
                PointF shoulder=new PointF(b.X-hx*reach,b.Y-hy*reach);
                PointF inside=new PointF(shoulder.X+hx*reach*.06f,shoulder.Y+hy*reach*.06f);
                if(taperPad>0) {
                    wing+=taperPad;neck+=taperPad;tail+=taperPad;
                    a=new PointF(a.X-hx*taperPad,a.Y-hy*taperPad);
                    b=new PointF(b.X+hx*taperPad,b.Y+hy*taperPad);
                }
                var polygon=new[]{
                    new PointF(a.X-hy*tail,a.Y+hx*tail),
                    new PointF(inside.X-hy*neck,inside.Y+hx*neck),
                    new PointF(shoulder.X-hy*wing,shoulder.Y+hx*wing), b,
                    new PointF(shoulder.X+hy*wing,shoulder.Y-hx*wing),
                    new PointF(inside.X+hy*neck,inside.Y-hx*neck),
                    new PointF(a.X+hy*tail,a.Y-hx*tail)};
                heads.AddPolygon(polygon);
                if(guard!=null)guard.AddPolygon(new[]{polygon[2],b,polygon[4]});
            }else if(style==2){
                PointF middle=Towards(a,b,.5f);
                stem.AddLine(ArrowTip(heads,middle,a,d),ArrowTip(heads,middle,b,d));
            }else if(style==3){
                PointF shaft;
                var tip=ArrowHead(a,b,d,out shaft);
                if(tip!=null){
                    stem.AddLine(a,b);stem.StartFigure();
                    stem.AddLines(new[]{tip[1],b,tip[2]});
                    if(guard!=null)guard.AddLines(new[]{tip[1],b,tip[2]});
                }
            }else if((style==4 || style==5 || style==8) && Math.Abs(dx)>width*2 && Math.Abs(dy)>width*2){
                PointF corner=style==5?new PointF(a.X,b.Y):new PointF(b.X,a.Y);
                PointF shaft=ArrowTip(heads,corner,b,d);
                if(style==8){
                    float radius=CornerRadius(a,corner,shaft);
                    PointF before=Towards(corner,a,radius/Distance(a,corner));
                    PointF after=Towards(corner,shaft,radius/Distance(corner,shaft));
                    stem.AddLine(a,before);
                    stem.AddBezier(before,Towards(before,corner,.5523f),Towards(after,corner,.5523f),after);
                    stem.AddLine(after,shaft);
                }else stem.AddLines(new[]{a,corner,shaft});
            }else if(style==6 || style==7){
                // A circular arc through the two chosen points. The pointer
                // always marks the tip, including after rotation or scaling.
                const float k=.55228475f;
                PointF mid=new PointF((a.X+b.X)*.5f,(a.Y+b.Y)*.5f);
                if(style==6){
                    var t1=new PointF(.5f*(dx+dy),.5f*(dy-dx));
                    var t2=new PointF(.5f*(dx-dy),.5f*(dy+dx));
                    var end=ArrowTip(heads,new PointF(b.X-t2.X,b.Y-t2.Y),b,d);
                    var last=Towards(end,b,.45f);
                    stem.AddBezier(a,new PointF(a.X+k*t1.X,a.Y+k*t1.Y),
                        new PointF(last.X-k*.8f*t2.X,last.Y-k*.8f*t2.Y),last);
                }else{
                    PointF apex=new PointF(mid.X+.5f*dy,mid.Y-.5f*dx);
                    PointF end=ArrowTip(heads,new PointF(b.X+.5f*dy,b.Y-.5f*dx),b,d);
                    PointF last=Towards(end,b,.45f);
                    stem.AddBezier(a,new PointF(a.X+k*.5f*dy,a.Y-k*.5f*dx),
                        new PointF(apex.X-k*.5f*dx,apex.Y-k*.5f*dy),apex);
                    stem.AddBezier(apex,new PointF(apex.X+k*.5f*dx,apex.Y+k*.5f*dy),
                        new PointF(last.X+k*.4f*dy,last.Y-k*.4f*dx),last);
                }
            }else stem.AddLine(a,ArrowTip(heads,a,b,d));
        }
        static GraphicsPath ArrowArea(Decal d,float extra){
            var shape=new GraphicsPath(FillMode.Winding);
            using(var stem=new GraphicsPath())
            using(var heads=new GraphicsPath(FillMode.Winding)){
                ArrowParts(d,stem,heads,null,extra*.5f);
                if(stem.PointCount>1){
                    using(var pen=MarkPen(d,Color.Black,extra))stem.Widen(pen);
                    shape.AddPath(stem,false);
                }
                if(heads.PointCount>0)shape.AddPath(heads,false);
            }
            if(!String.IsNullOrWhiteSpace(d.ArrowLabel))using(var label=ArrowLabelArea(d)){
                if(label.PointCount>0) {
                    // A tapered polygon and a widened stroke can have opposite
                    // winding. Keep the whole label hittable in either case.
                    shape.AddPath(label,false);
                    float angle;
                    if(!shape.IsVisible(ArrowMidpoint(d,out angle)))shape.AddPath(label,false);
                }
            }
            return shape;
        }
        static void DrawArrow(Graphics g,Decal d,Pen pen,Brush brush){
            bool labelled=!String.IsNullOrWhiteSpace(d.ArrowLabel);
            using(var stroke=new GraphicsPath())
            using(var heads=new GraphicsPath(FillMode.Winding))
            using(var guard=labelled?new GraphicsPath():null){
                ArrowParts(d,stroke,heads,guard);
                GraphicsState saved=labelled?g.Save():null;
                try {
                    // Subtract only from this arrow, leaving the photograph
                    // and any earlier annotations intact beneath the text.
                    if(labelled)using(var label=ArrowLabelArea(d)){
                        if(label.PointCount>0)using(var gap=new Region(label)){
                            if(guard.PointCount>0) {
                                if(ArrowStyle(d)==3)guard.Widen(pen);
                                gap.Exclude(guard);
                            }else if(heads.PointCount>0)gap.Exclude(heads);
                            g.SetClip(gap,CombineMode.Exclude);
                        }
                    }
                    if(stroke.PointCount>1)g.DrawPath(pen,stroke);
                    if(heads.PointCount>0)g.FillPath(brush,heads);
                } finally { if(saved!=null)g.Restore(saved); }
                if(labelled)DrawArrowLabel(g,d);
            }
        }
        // The chosen default is independent of an old annotation being edited.
        void PickArrowStyle(int index,string path=null)
        {
            if(index<0 || index>=arrowNames.Length)return;
            arrowStyle=preferredArrow=index;
            StoreDrawingStyle(path,5);
            if(MarkSelected && decals[active].Kind==Mode.Arrow){
                var d=decals[active];
                // Elbow and arc presets define a route between the endpoints.
                // Choosing one explicitly replaces a hand-drawn route in one undo step.
                if(ArrowRoutePreset(index) && d.Nodes.Length>2 && Distance(d.Nodes[0],d.Nodes[d.Nodes.Length-1])>.001f){
                    d.Nodes=new[]{d.Nodes[0],d.Nodes[d.Nodes.Length-1]};
                    d=ReframeArrow(d);
                }
                d.Value=ArrowId+index;ModifyMark(d);
            }
            LayoutTools();RefreshHover();Invalidate();
        }
        void ShowArrows()
        {
            ButtonItem item=buttons.Find(b=>b.Key=="uiArrow");if(item==null)return;
            if(textPopup!=null)textPopup.Dispose();
            var menu=textPopup=new ContextMenuStrip{ShowImageMargin=true,ShowCheckMargin=false,ImageScalingSize=new Size(U(68),U(29))};
            LightMenu.Style(menu);
            for(int i=0;i<arrowNames.Length;i++){
                int index=i;
                var icon=new Bitmap(menu.ImageScalingSize.Width,menu.ImageScalingSize.Height);
                using(var g=Graphics.FromImage(icon)){
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    g.ScaleTransform(icon.Width/68f,icon.Height/29f);
                    PointF a=new PointF(7,15),b=new PointF(60,15);
                    if(i==4||i==5||i==8){a.Y=5;b.Y=24;}
                    if(i==6){a.Y=b.Y=21;}
                    if(i==7){a=new PointF(16,25);b=new PointF(52,25);}
                    var mark=new Decal{Line=2,Tint=i==arrowStyle?accent:dark,Kind=Mode.Arrow,Nodes=new[]{a,b},Value=ArrowId+i};
                    using(var p=MarkPen(mark,mark.Tint))using(var fill=new SolidBrush(mark.Tint))DrawArrow(g,mark,p,fill);
                }
                var entry=new ToolStripMenuItem(arrowNames[i]+(i==arrowStyle?"  ✓":""),icon);
                entry.Disposed+=delegate{icon.Dispose();};
                entry.Click+=delegate{PickArrowStyle(index);};
                menu.Items.Add(entry);
            }
            ShowToolPopup(menu,item.R,5);
        }
    }
}
