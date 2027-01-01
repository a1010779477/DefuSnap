using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Collections.Generic;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        struct Decal
        {
            public Bitmap Image;
            public Point[] RepairLoop;
            public bool Mirrored;
            public Mode Kind;
            public int Line,Shape,Style,Value;
            public Color Tint;
            public PointF[] Nodes;
            public Cutout[] Cuts;
            public bool IsMark { get {return Nodes!=null;} }
            // The two end nodes describe the lens. A third, middle node records
            // the source centre relative to the destination, in image pixels.
            public bool Guided { get {return Kind==Mode.Lens && Nodes!=null && Nodes.Length==3;} }
            public PointF SampleCenter {get{return Guided?new PointF(X+Nodes[1].X,Y+Nodes[1].Y):new PointF(X,Y);}}
            public bool Permanent {get{return !IsText && (!IsMark || Kind==Mode.Mask);}}
            public float VectorScale { get {return Size/Math.Max(1f,Math.Max(Extent.Width,Extent.Height));} }
            public string Caption;
            public string ArrowLabel;
            public string NumberNote;
            public bool NumberNoteLeft;
            public TextLook Look;
            public SizeF Extent;
            public bool IsText { get { return Caption!=null; } }
            public float X,Y,Size,Angle;
            public float Width { get { return IsText?Extent.Width:IsMark?Extent.Width*VectorScale:Image.Width*Size/Math.Max(Image.Width,Image.Height); } }
            public float Height { get { return IsText?Extent.Height:IsMark?Extent.Height*VectorScale:Image.Height*Size/Math.Max(Image.Width,Image.Height); } }
            public PointF Offset(float x,float y)
            {
                double a=Angle*Math.PI/180;
                return new PointF((float)(x*Math.Cos(a)-y*Math.Sin(a)),(float)(x*Math.Sin(a)+y*Math.Cos(a)));
            }
        }
        int active=-1;
        List<Decal> decals=new List<Decal>();
        readonly List<Bitmap> assets=new List<Bitmap>();
        Decal decalStart;
        bool dragLensSource;
        bool IsDecalDrag { get { return drag==Drag.Sticker || drag==Drag.Rotate || drag==Drag.Scale || drag==Drag.ArrowBend || drag==Drag.ShapeNode; } }

        void PruneAssets()
        {
            if (assets.Count==0) return;
            HashSet<Bitmap> live=new HashSet<Bitmap>();
            foreach (Decal d in decals) live.Add(d.Image);
            foreach (Change c in undo) if (c.Overlay!=null) foreach (Decal d in c.Overlay) live.Add(d.Image);
            for (int i=assets.Count-1;i>=0;i--) if (!live.Contains(assets[i])) {
                assets[i].Dispose(); assets.RemoveAt(i);
            }
        }
        List<Decal> Snapshot() { return new List<Decal>(decals); }
        void PickSticker()
        {
            using (var f=new StickerPicker(false))
            {
                if (f.ShowDialog(this)!=DialogResult.OK) return;
                Bitmap img=f.TakeSticker();
                if (img==null) return;
                PlaceSticker(img);
            }
        }
        void PlaceSticker(Bitmap img)
        {
            assets.Add(img);
            Rectangle visible=Rectangle.Intersect(View(selection),canvas);
            Point center=Local(new Point(visible.Left+visible.Width/2,visible.Top+visible.Height/2));
            float size=Math.Min(U(152),Math.Min(visible.Width,visible.Height)*.45f)/scale;
            List<Decal> prev=Snapshot();
            decals.Add(new Decal { Image=img, X=center.X, Y=center.Y, Size=Math.Max(1,Math.Min(1600,size)) });
            Remember(new Change { Overlay=prev });
            active=decals.Count-1;
            Choose(Mode.Sticker);
        }
        bool WheelLayer(MouseEventArgs e){return WheelLayer(e,ModifierKeys);}
        bool WheelLayer(MouseEventArgs e,Keys modifiers)
        {
            if(e.Delta==0 || drag!=Drag.None || modifiers!=Keys.None || selection.IsEmpty || PickingColor || fastBusy)return false;
            int steps=Math.Sign(e.Delta)*Math.Max(1,Math.Abs(e.Delta)/120);
            if(input!=null){
                if(EditingNumberNote)return true;
                if(input.Composing)return false;
                textLook.Pixels=Bound(textLook.Pixels+steps*2,MinTextPx,MaxTextPx);
                int px=Bound((int)Math.Round(textLook.Pixels*scale),Math.Max(13,U(13)),Math.Max(48,U(54)));
                var old=input.Font;input.Font=CaptionFont(textLook,px);old.Dispose();
                SizeInput();Invalidate();return true;
            }
            if(!canvas.Contains(e.Location) && !pop.Contains(e.Location))return false;
            if(panoramic && active>=0 && !pop.Contains(e.Location) && DecalHit(e.Location)!=active)return false;
            if(mode==Mode.Text) {
                var look=textLook;
                look.Pixels+=steps*Math.Max(1,(int)Math.Round(.08*look.Pixels));
                SetLook(look);return true;
            }
            if(mode==Mode.Number){
                int next=Bound(numberSize+steps*Math.Max(2,(int)Math.Round(.08*numberSize)),14,240);
                if(MarkSelected){var layer=decals[active];layer.Size=next;ModifyMark(layer);}
                numberSize=next;SaveToolSize();Invalidate();return true;
            }
            if(active>=0){
                DecalCommand(steps>0?"larger":"smaller");
                return true;
            }
            if(panoramic && !pop.Contains(e.Location))return false;
            if(mode==Mode.Eraser || mode>=Mode.Box && mode<=Mode.Pen || mode==Mode.Polyline || mode==Mode.Lens){
                SetSliderValue(Bound(SliderValue+steps*(mode==Mode.Eraser?4:1),SliderMin,SliderMax));
                SaveToolSize();
                Invalidate();return true;
            }
            return false;
        }
        void DecalCommand(string key)
        {
            if (active<0) return;
            List<Decal> prev=Snapshot();
            Decal d=decals[active];
            if (key=="remove") { decals.RemoveAt(active); active=-1; mode=Mode.Select; }
            else
            {
                if (key=="duplicate") {
                    float offset=Math.Min(d.Size*.58f,U(36)/scale);
                    d.X+=d.X+offset+d.Width/2>selection.Right?-offset:offset;
                    d.Y+=d.Y+offset+d.Height/2>selection.Bottom?-offset:offset;
                    active=decals.Count; decals.Add(d);
                }
                if (key=="larger" || key=="smaller") {
                    float ratio=key=="larger"?1.2f:1/1.2f;
                    if (d.IsText) {ScaleCaption(ref d,ratio);SaveCaptionStyle(d.Look,"txtSize");}
                    else d.Size*=ratio;
                }
                if (key=="rotateL") d.Angle-=15;
                if (key=="rotateR") d.Angle+=15;
                d=ClampDecal(d);
                if(!SampleMark(ref d,active)){decals=prev;active=-1;Choose(Mode.Select);return;}
                decals[active]=d;
            }
            Remember(new Change { Overlay=prev });
            LayoutTools(); RefreshHover(); Invalidate();
        }
        Decal ClampDecal(Decal d)
        {
            if(d.Guided)return ClampGuided(d,d.SampleCenter);
            d.X=Math.Max(selection.Left,Math.Min(selection.Right,d.X));
            d.Y=Math.Max(selection.Top,Math.Min(selection.Bottom,d.Y));
            if(d.IsMark && d.Kind==Mode.Number)d.Size=Math.Max(14,Math.Min(240,d.Size));
            else if (!d.IsText) d.Size=Math.Min(Math.Max(selection.Width,selection.Height)*1.5f,Math.Max(5,d.Size));
            d.Angle=(d.Angle%360+360)%360;
            return d;
        }
        PointF DecalCenter(Decal d) { return new PointF(origin.X+d.X*scale, origin.Y+d.Y*scale); }
        PointF RelativeToDecal(Decal d,Point p)
        {
            PointF c=DecalCenter(d);
            d.Angle=-d.Angle;
            PointF local=d.Offset(p.X-c.X,p.Y-c.Y);
            if(d.Mirrored)local.X=-local.X;
            return local;
        }
        SizeF FrameReach(Decal d)
        {
            if(d.Kind==Mode.Arrow)return ArrowFrameReach(d);
            // Leave room for both a line's endpoints and the original scale grips.
            if(EditableShape(d) && !FrameShape(d))
                return new SizeF(d.Width*scale*.5f+U(12),d.Height*scale*.5f+U(12));
            return new SizeF(d.Width*scale*.5f+U(3),d.Height*scale*.5f+U(3));
        }
        Drag DecalControl(Point p)
        {
            if (active<0) return Drag.None;
            Decal d=decals[active];
            if(d.Kind==Mode.Number)return NumberControl(d,p);
            PointF rel=RelativeToDecal(d,p);
            if(EditableShape(d) && ShapeHandleAt(d,rel)>=0)return Drag.ShapeNode;
            if(d.Kind==Mode.Arrow && ArrowHandleAt(d,rel)>=0)
                return MoveWholeArrow(d,p,ModifierKeys) ? Drag.Sticker : Drag.ArrowBend;
            var reach=FrameReach(d);
            float w=reach.Width,h=reach.Height;
            if (!d.Guided && Math.Abs(rel.X)<U(10) && Math.Abs(rel.Y+h+U(23))<U(10)) return Drag.Rotate;
            if(FrameShape(d))return Drag.None;
            if (Math.Abs(Math.Abs(rel.X)-w)<U(8) && Math.Abs(Math.Abs(rel.Y)-h)<U(8)) return Drag.Scale;
            return Drag.None;
        }
        int DecalHit(Point p,bool allTools=false)
        {
            if (!View(selection).Contains(p)) return -1;
            for (int i=decals.Count-1;i>=0;i--)
            {
                Decal d=decals[i];
                if(d.Kind==Mode.Repair)continue; // Repairs stay aligned with the underlying pixels.
                if(!allTools){
                    if(mode==Mode.Arrow && d.Kind!=Mode.Arrow)continue;
                    if(mode==Mode.Highlighter && d.Kind!=Mode.Highlighter)continue;
                    if(mode!=Mode.Select && d.IsMark && mode!=d.Kind)continue;
                    if(mode==Mode.Number && d.Kind!=Mode.Number)continue;
                    if(mode==Mode.Mask && style==6 && shape!=2 && !SolidFill(d))continue;
                }
                PointF rel=RelativeToDecal(d,p);
                rel.X/=scale;rel.Y/=scale;
                if(d.Kind==Mode.Number && !String.IsNullOrEmpty(d.NumberNote) &&
                    (Math.Abs(rel.Y)>d.Size*.65f+2 || (d.NumberNoteLeft?-rel.X:rel.X)<-d.Size*.5f))continue;
                float pad=(d.Kind==Mode.Arrow?d.Line*5:d.Line)*d.VectorScale+U(4)/scale;
                if(!d.Guided && d.Kind!=Mode.Arrow && String.IsNullOrEmpty(d.NumberNote) &&
                    (Math.Abs(rel.X)>d.Width*.5f+pad || Math.Abs(rel.Y)>d.Height*.5f+pad))continue;
                if(d.Cuts!=null && IsCut(d,rel))continue;
                if(!d.IsMark)return i;
                float factor=d.Kind==Mode.Number?1:d.VectorScale;
                using(var path=PathOf(d,true,U(5)/scale/factor))
                    if(path.IsVisible(rel.X/factor,rel.Y/factor))return i;
            }
            return -1;
        }
        bool GrabDecal()
        {
            drag=DecalControl(mouse);
            if (drag==Drag.None) {
                int i=DecalHit(mouse); if (i<0) return false;
                active=i;
                Decal selected=decals[i];
                mode=selected.IsText ? Mode.Text : selected.IsMark ? selected.Kind : Mode.Sticker;
                if(selected.IsMark) LoadMarkStyle(selected);
                drag=Drag.Sticker;
                if (decals[i].IsText) textLook=decals[i].Look;
            }
            decalStart=decals[active];
            if(drag==Drag.ShapeNode)shapeHandle=ShapeHandleAt(decalStart,RelativeToDecal(decalStart,mouse));
            if(ArrowDrag)BeginArrowDrag(ModifierKeys);
            dragLensSource=decalStart.Guided && drag==Drag.Sticker && OnLensSource(decalStart,mouse);
            return true;
        }
        void AdjustDecal()
        {
            Decal d=decalStart;
            if(drag==Drag.ShapeNode){
                decals[active]=AdjustShape(d);
                if(SolidFill(d) && shapeHandle==CornerRadiusHandle)maskRadius=decals[active].Value;
                return;
            }
            if(drag==Drag.ArrowBend){decals[active]=BendArrow(d);return;}
            PointF c=DecalCenter(d);
            double x=mouse.X-c.X,y=mouse.Y-c.Y,x0=down.X-c.X,y0=down.Y-c.Y;
            if (drag==Drag.Sticker && d.Guided) {
                float dx=(float)(x-x0)/scale,dy=(float)(y-y0)/scale;
                var center=d.SampleCenter;
                if(dragLensSource){center.X+=dx;center.Y+=dy;}
                else {d.X+=dx;d.Y+=dy;}
                decals[active]=ClampGuided(d,center);
                return;
            }
            if (drag==Drag.Sticker) { d.X+=(float)(x-x0)/scale; d.Y+=(float)(y-y0)/scale; }
            else if (drag==Drag.Rotate)
                d.Angle+=(float)((Math.Atan2(y,x)-Math.Atan2(y0,x0))*180/Math.PI);
            else {
                float ratio=(float)(Math.Sqrt(x*x+y*y)/Math.Max(1,Math.Sqrt(x0*x0+y0*y0)));
                if (d.IsText) ScaleCaption(ref d,ratio);
                else d.Size*=ratio;
            }
            decals[active]=ClampDecal(d);
        }
        void CommitDecal()
        {
            if (decals[active].Equals(decalStart)) return;
            Decal obj=decals[active];
            if(!MovingLensView(obj) && !SampleMark(ref obj,active)){decals[active]=decalStart;return;}
            decals[active]=obj;
            if(SolidFill(obj) && obj.Value!=decalStart.Value)SaveToolValue("Radius",obj.Value);
            if(obj.Kind==Mode.Number && obj.Size!=decalStart.Size){
                numberSize=(int)Math.Round(obj.Size);SaveToolSize();
            }
            if(obj.IsText && obj.Look.Pixels!=decalStart.Look.Pixels)SaveCaptionStyle(obj.Look,"txtSize");
            List<Decal> prev=Snapshot(); prev[active]=decalStart;
            Remember(new Change { Overlay=prev });
        }
        void RenderDecals(Graphics g,bool previewNote=false)
        {
            GraphicsState state=g.Save();
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            for (int i=0;i<decals.Count;i++)
            {
                if (editing==i && input!=null) continue;
                var item=decals[i];
                if(previewNote && i==active && EditingNumberNote)item=numberDraft;
                if(i==active && IsDecalDrag && item.Kind==Mode.Lens && !item.Equals(decalStart) && !MovingLensView(item)) {
                    // The temporary view uses current world coordinates. It never
                    // enters assets or undo; mouse-up commits one full-size sample.
                    if(SampleMark(ref item,i,true)){
                        using(item.Image)RenderLayer(g,item);
                        continue;
                    }
                    item.Image=null;
                }
                RenderLayer(g,item);
            }
            g.Restore(state);
        }
        static void RenderLayer(Graphics g,Decal d)
        {
            GraphicsState a=g.Save();
            try{
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.TranslateTransform(d.X,d.Y); g.RotateTransform(d.Angle);
                if(d.Mirrored)g.ScaleTransform(-1,1);
                if(d.Cuts!=null)foreach(var cut in d.Cuts)
                    using(var path=cut.Restore(d))g.SetClip(path,CombineMode.Exclude);
                if(d.IsText)DrawCaption(g,d);
                else if(d.IsMark)DrawVector(g,d);
                else if(d.Kind==Mode.Repair) {
                    // A patch replaces pixels, including alpha, instead of blending over old text.
                    g.CompositingMode=CompositingMode.SourceCopy;
                    g.InterpolationMode=InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode=PixelOffsetMode.Half;
                    // Transparent padding would punch holes in the source.
                    // Constrain SourceCopy itself, in decal-local coordinates.
                    if(d.RepairLoop!=null) {
                        using(var loop=new GraphicsPath(FillMode.Alternate))
                        using(var transform=new Matrix(d.Width/d.Image.Width,0,0,d.Height/d.Image.Height,-d.Width/2,-d.Height/2)) {
                            loop.AddPolygon(d.RepairLoop);
                            loop.Transform(transform);
                            g.SetClip(loop,CombineMode.Intersect);
                        }
                    }
                    g.DrawImage(d.Image,-d.Width/2,-d.Height/2,d.Width,d.Height);
                }
                else g.DrawImage(d.Image,-d.Width/2,-d.Height/2,d.Width,d.Height);
            }finally{g.Restore(a);}
        }
        void DecalFrame(Graphics g)
        {
            if (active<0) return;
            Decal d=decals[active];
            if(d.Kind==Mode.Number){PaintNumberSteps(g,d);return;}
            PointF c=DecalCenter(d);
            GraphicsState a=g.Save();
            g.TranslateTransform(c.X,c.Y); g.RotateTransform(d.Angle);
            var reach=FrameReach(d);
            float w=reach.Width,h=reach.Height;
            using (Pen p=new Pen(accent,dpi*1.5f)) {
                if(d.Kind==Mode.Arrow){
                    using(var guide=new Pen(Color.FromArgb(115,accent),dpi){DashStyle=DashStyle.Dash})
                        g.DrawRectangle(guide,-w,-h,2*w,2*h);
                    ArrowHandles(g,d,p);
                }else if(EditableShape(d)){
                    if(!FrameShape(d))
                        using(var guide=new Pen(Color.FromArgb(115,accent),dpi){DashStyle=DashStyle.Dash})
                            g.DrawRectangle(guide,-w,-h,2*w,2*h);
                    DrawShapeHandles(g,d,p);
                }
                else g.DrawRectangle(p,-w,-h,2*w,2*h);
                if(!d.Guided)g.DrawLine(p,0,-h,0,-h-U(22));
                if(!FrameShape(d))for (int i=0;i<4;i++) {
                    float x=(i%2==0?w:-w)-U(4), y=(i<2?h:-h)-U(4);
                    g.FillEllipse(Brushes.White,x,y,U(8),U(8));
                    g.DrawEllipse(p,x,y,U(8),U(8));
                }
                if(!d.Guided){
                    g.FillEllipse(Brushes.White,-U(8),-h-U(31),U(16),U(16));
                    g.DrawEllipse(p,-U(8),-h-U(31),U(16),U(16));
                    g.DrawArc(p,-U(4),-h-U(27),U(8),U(8),0,275);
                    g.DrawLine(p,0,-h-U(27),-U(2),-h-U(25));
                }
            }
            g.Restore(a);
        }
    }
}
