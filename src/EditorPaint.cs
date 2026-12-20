using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        static GraphicsPath Rounded(RectangleF r,float radius)
        {
            GraphicsPath p=new GraphicsPath();
            float d=Math.Min(Math.Min(r.Width,r.Height),2*radius);
            p.AddArc(r.Left,r.Top,d,d,180,90); p.AddArc(r.Right-d,r.Top,d,d,270,90);
            p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90); p.AddArc(r.Left,r.Bottom-d,d,d,90,90);
            p.CloseFigure(); return p;
        }
        static void FillRound(Graphics g,RectangleF r,float radius,Color color)
        { using (GraphicsPath p=Rounded(r,radius)) using (Brush b=new SolidBrush(color)) g.FillPath(b,p); }
        void PanelFace(Graphics g,Rectangle r)
        {
            if (r.IsEmpty) return;
            for (int i=5;i>0;i--) {
                Rectangle s=Expanded(r,U(i)); s.Offset(0,U(2));
                FillRound(g,s,U(11+i),Color.FromArgb(6+2*(5-i),16,36,55));
            }
            FillRound(g,r,U(11),Color.White);
            using (GraphicsPath p=Rounded(r,U(11))) using (Pen line=new Pen(Color.FromArgb(48,105,131,143)))
                g.DrawPath(line,p);
        }
        void Label(Graphics g,string text,Rectangle r,Color c,int size,bool bold=false,bool left=false)
        {
            using (Font font=new Font("Microsoft YaHei UI",size*dpi,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
            using (StringFormat fmt=new StringFormat(StringFormat.GenericTypographic))
            using (Brush inkBrush=new SolidBrush(c)) {
                fmt.LineAlignment=StringAlignment.Center; fmt.Alignment=left?StringAlignment.Near:StringAlignment.Center;
                fmt.FormatFlags|=StringFormatFlags.NoWrap; fmt.Trimming=StringTrimming.EllipsisCharacter;
                g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.DrawString(text,font,inkBrush,r,fmt);
            }
        }
        void Badge(Graphics g,string text,Point at,bool right=false)
        {
            Size sz;
            using (Font font=new Font("Microsoft YaHei UI",13*dpi,GraphicsUnit.Pixel)) sz=TextRenderer.MeasureText(text,font);
            Rectangle r=new Rectangle(at.X-(right?sz.Width+U(16):0),at.Y,sz.Width+U(16),U(29));
            r.X=Bound(r.X,monitor.Left+U(5),monitor.Right-r.Width-U(5));
            r.Y=Bound(r.Y,monitor.Top+U(5),monitor.Bottom-r.Height-U(5));
            FillRound(g,r,U(6),Color.FromArgb(237,24,40,52));
            Label(g,text,r,Color.White,13);
        }
        void PaintButton(Graphics g,ButtonItem b)
        {
            Rectangle r=b.R;
            Color c=b.Off?Color.FromArgb(183,193,202):b.Lit?sea:dark;
            float cx=r.X+r.Width*.5f,cy=r.Y+r.Height*.5f;
            if (b.Key=="|") {
                using (Pen line=new Pen(edge,dpi)) g.DrawLine(line,cx,cy-U(10),cx,cy+U(10));
                return;
            }
            if (b.Key=="confirm") {
                FillRound(g,r,U(7),hovered==b?sea:accent); c=Color.White;
            }
            else if (b.Lit) FillRound(g,r,U(7),pale);
            else if (hovered==b && !b.Off) {
                if (b.Key=="cancel" || b.Key=="remove") { c=Color.Firebrick; FillRound(g,r,U(7),Color.FromArgb(255,236,236)); }
                else FillRound(g,r,U(7),Color.FromArgb(239,244,248));
            }
            if(b.Key=="uiSlider"){PaintSlider(g,r);return;}
            if(b.Key.StartsWith("ui") || b.Key=="ratio"){Label(g,b.Label,r,c,b.Key=="uiPrev" || b.Key=="uiNext"?18:13,b.Lit);return;}
            if(b.Key=="Number"){
                using(var border=new Pen(c,Math.Max(1f,dpi*1.5f)))g.DrawEllipse(border,cx-U(10),cy-U(10),2*U(10),2*U(10));
                Label(g,"序",r,c,12,true);return;
            }
            if (b.Key=="ocr") {
                using(var line=new Pen(c,Math.Max(1,dpi*1.4f))){
                    float radius=U(10),arm=U(4);
                    for(int a=-1;a<=1;a+=2)for(int d=-1;d<=1;d+=2) {
                        g.DrawLine(line,cx+a*radius,cy+d*radius,cx+a*(radius-arm),cy+d*radius);
                        g.DrawLine(line,cx+a*radius,cy+d*radius,cx+a*radius,cy+d*(radius-arm));
                    }
                }
                Label(g,"文",r,c,14,true);return;
            }
            if (b.Key.StartsWith("txt")) { PaintTextTool(g,b,c); return; }
            if (b.Key=="%") { Label(g, (scale*100).ToString(scale<.1f?"0.0":"0")+"%",r,dark,13,true); return; }
            if (b.Key.StartsWith("color") || b.Key=="more")
            {
                if (b.Key=="more" && !b.Lit) {
                    Color[] colors={Color.Red,Color.Orange,Color.Yellow,Color.LimeGreen,Color.DeepSkyBlue,Color.MediumPurple};
                    for (int i=0;i<colors.Length;i++) using (Brush brush=new SolidBrush(colors[i]))
                        g.FillPie(brush,cx-U(9),cy-U(9),U(18),U(18),i*60,61);
                    g.FillEllipse(Brushes.White,cx-U(4),cy-U(4),U(8),U(8));
                } else {
                    Color col=b.Key=="more"?ink:palette[int.Parse(b.Key.Substring(5))];
                    using (Brush brush=new SolidBrush(col)) g.FillEllipse(brush,cx-U(8),cy-U(8),U(16),U(16));
                    if (col.ToArgb()==Color.White.ToArgb()) using (Pen p=new Pen(Color.Silver))
                        g.DrawEllipse(p,cx-U(8),cy-U(8),U(16),U(16));
                    if (b.Lit) using (Pen p=new Pen(sea,dpi*1.5f))
                        g.DrawEllipse(p,cx-U(11),cy-U(11),U(22),U(22));
                }
                return;
            }
            if (b.Key.StartsWith("diam")) {
                if (b.Label!="") Label(g,b.Label,r,c,13,true);
                else {
                    int i=int.Parse(b.Key.Substring(b.Key.Length-1));
                    float radius=dpi*(b.Key.StartsWith("diam")?2+i*2:1.5f+i*1.55f);
                    using (Brush brush=new SolidBrush(c)) g.FillEllipse(brush,cx-radius,cy-radius,radius*2,radius*2);
                }
                return;
            }
            if (b.Key.StartsWith("style") || b.Key=="place" || b.Key=="fit" || b.Key=="one")
            { Label(g,b.Label,r,c,13,b.Lit); return; }
            if (b.Label!="") {
                cx=r.X+U(b.Width>72?18:16);
                Label(g,b.Label,Rectangle.FromLTRB(r.X+U(b.Width>72?30:27),r.Y,r.Right-U(5),r.Bottom),c,13,b.Lit || b.Key=="confirm");
            }
            var state=g.Save();
            g.TranslateTransform(cx,cy);
            g.ScaleTransform(dpi,dpi);
            IconShape(g,b.Key,c);
            g.Restore(state);
        }
        static void IconShape(Graphics g,string key,Color c)
        {
            using (Pen p=new Pen(c,1.8f))
            using (Brush fill=new SolidBrush(c))
            {
                p.StartCap=p.EndCap=LineCap.Round; p.LineJoin=LineJoin.Round;
                switch (key) {
                    case "pin":
                        g.RotateTransform(35);
                        g.DrawPolygon(p,new Point[]{new Point(-5,-8),new Point(5,-8),new Point(4,-6),new Point(4,-2),
                            new Point(7,2),new Point(-7,2),new Point(-4,-2),new Point(-4,-6)});
                        g.DrawLine(p,0,2,0,10);break;
                    case "grip":
                        for (int y=-5;y<=5;y+=5) for (int x=-2;x<=2;x+=4)
                            g.FillEllipse(Brushes.Silver,x-1,y-1,2,2); break;
                    case "Box": case "shape0": g.DrawRectangle(p,-8,-6,16,12); break;
                    case "Oval": case "shape1": g.DrawEllipse(p,-8,-7,16,14); break;
                    case "Arrow": g.DrawLine(p,-7,7,7,-7); g.DrawLine(p,7,-7,7,1); g.DrawLine(p,7,-7,-1,-7); break;
                    case "Polyline":
                        g.DrawLines(p,new[]{new Point(-9,6),new Point(-3,-6),new Point(4,3),new Point(9,-8)});
                        g.FillEllipse(fill,-5,-8,4,4);g.FillEllipse(fill,2,1,4,4);break;
                    case "Lens":
                        g.DrawEllipse(p,-9,-9,14,14);g.DrawLine(p,3,3,9,9);
                        g.DrawLine(p,-5,-2,1,-2);g.DrawLine(p,-2,-5,-2,1);break;
                    case "Eraser":
                        g.DrawPolygon(p,new[]{new Point(-9,2),new Point(1,-8),new Point(9,0),new Point(1,8),new Point(-3,8)});
                        g.DrawLine(p,-5,-2,3,6);g.DrawLine(p,-3,8,9,8);break;
                    case "Line": g.DrawLine(p,-7,7,7,-7); break;
                    case "Dash": p.DashPattern=new float[]{2.25f,1.4f}; g.DrawLine(p,-8,7,8,-7); break;
                    case "Pen": case "shape2":
                        g.DrawPolygon(p,new Point[]{new Point(-8,8),new Point(-7,3),new Point(4,-8),new Point(8,-4),new Point(-3,7)});
                        g.DrawLine(p,1,-5,5,-1); break;
                    case "Text": g.DrawLine(p,-7,-7,7,-7); g.DrawLine(p,0,-7,0,7); g.DrawLine(p,-4,7,4,7);
                        g.DrawLine(p,-7,-7,-7,-4); g.DrawLine(p,7,-7,7,-4); break;
                    case "Mask":
                        for (int i=0;i<3;i++) for (int j=0;j<3;j++)
                            using (Brush tile=new SolidBrush(Color.FromArgb((i+j)%2==0?230:80,c)))
                                g.FillRectangle(tile,-8+i*5,-8+j*5,5,5);
                        break;
                    case "Long":
                        g.DrawLine(p,-7,-8,7,-8); g.DrawLine(p,-7,8,7,8);
                        g.DrawLine(p,-6,-4,-6,4); g.DrawLine(p,6,-4,6,4);
                        g.DrawLine(p,0,-4,0,4); g.DrawLine(p,0,4,3,1); g.DrawLine(p,0,4,-3,1); break;
                    case "Crop":
                        g.DrawLine(p,-5,-8,-5,5); g.DrawLine(p,-5,5,8,5);
                        g.DrawLine(p,5,8,5,-5); g.DrawLine(p,5,-5,-8,-5); break;
                    case "history": g.DrawArc(p,-7,-7,14,14,209,300); g.DrawLine(p,-7,-7,-7,-2); g.DrawLine(p,-7,-2,-3,-2);
                        g.DrawLine(p,0,-4,0,0); g.DrawLine(p,0,0,3,2); break;
                    case "undo": case "redo":
                        if (key=="redo") g.ScaleTransform(-1,1);
                        g.DrawLine(p,-7,-3,2,-3); g.DrawArc(p,-2,-3,9,9,270,180); g.DrawLine(p,-7,-3,-3,-7); g.DrawLine(p,-7,-3,-3,1);
                        g.DrawLine(p,2,6,-4,6); break;
                    case "save":
                        g.DrawLine(p,0,-8,0,2); g.DrawLine(p,0,2,-4,-2); g.DrawLine(p,0,2,4,-2);
                        g.DrawLine(p,-7,3,-7,7); g.DrawLine(p,-7,7,7,7); g.DrawLine(p,7,7,7,3); break;
                    case "cancel": g.DrawLine(p,-6,-6,6,6); g.DrawLine(p,6,-6,-6,6); break;
                    case "confirm": p.Width=2.3f; g.DrawLine(p,-7,0,-2,5); g.DrawLine(p,-2,5,7,-5); break;
                    case "pick":
                        g.DrawEllipse(p,-8,-8,16,16); g.FillEllipse(fill,-4,-3,2,3); g.FillEllipse(fill,2,-3,2,3); g.DrawArc(p,-4,-3,8,7,25,130); break;
                    case "in": case "larger": g.DrawLine(p,0,-6,0,6); goto case "out";
                    case "out": case "smaller": g.DrawLine(p,-6,0,6,0); break;
                    case "axis0": case "axis1": case "axis2":
                        if (key=="axis1") g.RotateTransform(90);
                        for (int i=0;i<(key=="axis2"?4:2);i++) {
                            g.DrawLine(p,0,0,0,-8); g.DrawLine(p,0,-8,-3,-5); g.DrawLine(p,0,-8,3,-5); g.RotateTransform(i==1?90:180);
                        }
                        break;
                    case "rotateL": case "rotateR":
                        if (key=="rotateR") g.ScaleTransform(-1,1);
                        g.DrawArc(p,-7,-7,14,14,220,300); g.DrawLine(p,-6,-7,-6,-3); g.DrawLine(p,-6,-3,-2,-3); break;
                    case "duplicate": g.DrawRectangle(p,-3,-3,10,10); g.DrawLine(p,-7,3,-7,-7); g.DrawLine(p,-7,-7,3,-7); break;
                    case "remove": g.DrawLine(p,-7,-5,7,-5); g.DrawLine(p,-2,-8,2,-8);
                        g.DrawRectangle(p,-5,-5,10,12); g.DrawLine(p,0,-1,0,3); break;
                }
            }
        }
        Bitmap preview;
        Rectangle previewRegion;
        void ResetPreview()
        {
            if (preview==null) return;
            preview.Dispose(); preview=null;
        }
        void PaintPanorama(Graphics g,Rectangle r)
        {
            // Reuse the downsampled image on large pages when only controls or overlays change.
            bool cache=scale<.7f && (long)selection.Width*selection.Height>4000000 &&
                       (long)r.Width*r.Height<=6000000 && Math.Max(r.Width,r.Height)<24000;
            if (preview!=null && (!cache || preview.Size!=r.Size || previewRegion!=selection)) ResetPreview();
            if (cache && preview==null)
            {
                long from=PreviewTrace.Now;
                preview=new Bitmap(r.Width,r.Height);
                previewRegion=selection;
                using (Graphics small=Graphics.FromImage(preview))
                {
                    small.InterpolationMode=InterpolationMode.HighQualityBilinear;
                    small.PixelOffsetMode=PixelOffsetMode.Half;
                    small.DrawImage(source,new Rectangle(Point.Empty,r.Size),selection,GraphicsUnit.Pixel);
                }
                AppLog.Stage("编辑预览","缩放缓存已生成",PreviewTrace.Now-from,r.Width,r.Height);
            }
            if (preview!=null) g.DrawImageUnscaled(preview,r.Location);
            else {
                g.InterpolationMode=scale>=1?InterpolationMode.NearestNeighbor:InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode=PixelOffsetMode.Half;
                g.DrawImage(source,r,selection,GraphicsUnit.Pixel);
            }
        }
        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e)
        {
            long now=PreviewTrace.Now;
            try{
                DrawEditor(e);
                if(firstFrame!=null)firstFrame.Painted(now,Width,Height);
            }catch{
                if(firstFrame!=null)firstFrame.Failed(now);
                throw;
            }
        }
        void DrawEditor(PaintEventArgs e)
        {
            Graphics g=e.Graphics;
            Rectangle r=View(selection);
            Rectangle actual=drag==Drag.Crop?View(Rect(start,end)):r;
            g.SmoothingMode=SmoothingMode.None;
            if (!panoramic) g.DrawImageUnscaled(source,0,0);
            else
            {
                g.Clear(Color.FromArgb(37,47,59));
                var a=g.Save();
                g.SetClip(canvas);
                PaintPanorama(g,r);
                g.Restore(a);
            }
            if (!selection.IsEmpty)
            {
                GraphicsState s=g.Save();
                g.SetClip(Rectangle.Intersect(r,canvas));
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.TranslateTransform(origin.X,origin.Y); g.ScaleTransform(scale,scale);
                if (decals.Count!=0) {
                    if(drag==Drag.Mark && mode==Mode.Eraser && eraseType>0) {
                        var previewState=g.Save();
                        using(var path=ErasePath())if(path.PointCount>0)g.SetClip(path,CombineMode.Exclude);
                        RenderDecals(g);
                        g.Restore(previewState);
                    }else RenderDecals(g);
                }
                if (drag==Drag.Mark) DrawMark(g);
                if (bends.Count>0) PaintBends(g);
                g.Restore(s);
            }
            if (!panoramic || drag==Drag.Crop) {
                GraphicsState a=g.Save(); g.SetClip(canvas); g.ExcludeClip(actual);
                using (Brush b=new SolidBrush(shade)) g.FillRectangle(b,canvas);
                g.Restore(a);
            }
            g.SmoothingMode=SmoothingMode.AntiAlias;
            if (selection.IsEmpty && drag!=Drag.New && drag!=Drag.Resize) {
                PaintCandidate(g);
                if(RatioBox().Contains(mouse))return;
                int px=mouse.X+U(22),py=mouse.Y+U(26);
                if (px+U(335)>monitor.Right) px=mouse.X-U(352);
                if (py+U(32)>monitor.Bottom) py=mouse.Y-U(44);
                Badge(g,"单击选窗口 · 拖动框选 · Tab 切换区域 · Esc 退出",new Point(px,py));
                return;
            }
            if (actual.Width>0 && actual.Height>0)
            {
                GraphicsState a=g.Save();
                g.SetClip(canvas);
                if (!panoramic || drag==Drag.Crop)
                {
                    using (Pen p=new Pen(accent,Math.Max(1,U(1.8f)))) g.DrawRectangle(p,actual);
                    if (mode==Mode.Select && drag!=Drag.New) DrawHandles(g,actual);
                }
                if (active>=0 && input==null) DecalFrame(g);
                if (((mode==Mode.Mask && shape==2) || (mode==Mode.Eraser && eraseType<2)) && drag==Drag.None && r.Contains(mouse) && !OverTool(mouse)) {
                    float radius=(mode==Mode.Eraser?eraseSize:brushes[diameter])*scale/2;
                    using (Pen p=new Pen(Color.White,3)) g.DrawEllipse(p,mouse.X-radius,mouse.Y-radius,2*radius,2*radius);
                    g.DrawEllipse(Pens.Black,mouse.X-radius,mouse.Y-radius,2*radius,2*radius);
                }
                g.Restore(a);
                if (!panoramic && (mode==Mode.Select || drag==Drag.New || drag==Drag.Crop)) {
                    Rectangle real=drag==Drag.Crop?Rect(start,end):selection;
                    Badge(g,real.Width+" × "+real.Height,new Point(actual.Left,actual.Top-U(38)));
                }
            }
            if (panoramic) PaintTop(g);
            if(ShowingDetail)PaintDetail(g);
            if ((drag==Drag.None || drag==Drag.Panel || drag==Drag.Pan || drag==Drag.Slider) && input==null && !PickingColor) {
                if(mode==Mode.Polyline && bends.Count>0)Badge(g,"继续点选折点 · 双击或回车结束 · Esc 取消",new Point(monitor.Left+U(20),panoramic?canvas.Top+U(10):monitor.Top+U(10)));
                if (mode==Mode.Crop) Badge(g,"拖动框选保留范围，松开应用裁剪    Esc 取消",
                    new Point(monitor.Left+(monitor.Width-U(287))/2,panoramic?canvas.Top+U(8):monitor.Top+U(8)));
                PanelFace(g,bar); PanelFace(g,pop);
                foreach (ButtonItem b in buttons) PaintButton(g,b);
                if (tip!=null && tip.Help!="") {
                    Rectangle u=pop.IsEmpty?bar:Rectangle.Union(bar,pop);
                    int top=u.Top-U(36);
                    if (top<monitor.Top) top=u.Bottom+U(6);
                    if (panoramic && tip.R.Y<canvas.Top) top=canvas.Top+U(4);
                    Badge(g,tip.Help,new Point(tip.R.X-U(8),top));
                }
            } else if (input!=null) {
                int y=input.Top-U(34);
                if (y<monitor.Top) y=input.Bottom+U(4);
                Badge(g,"回车应用    Shift+回车换行    Esc 取消",new Point(input.Left,y));
            }
            PaintEditorExtras(g);
            if(PickingColor)PreviewSample(g);
        }
        void PaintTop(Graphics g)
        {
            g.FillRectangle(Brushes.White,0,0,area.Width,canvas.Top);
            Label(g,EditLabel??"长图编辑",new Rectangle(U(18),0,U(91),canvas.Top),dark,16,true,true);
            Label(g,selection.Width+" × "+selection.Height+" px",new Rectangle(U(108),0,U(164),canvas.Top),dim,13,false,true);
            if (area.Width>U(1030)) Label(g,"滚轮浏览  ·  Ctrl + 滚轮缩放  ·  空格拖动画面",new Rectangle(U(283),0,area.Width-U(610),canvas.Top),dim,13);
        }
        void DrawHandles(Graphics g, Rectangle r)
        {
            int d=U(4);
            using (Pen p=new Pen(sea,1.3f*dpi))
                for (int i=0;i<9;i++) {
                    if (i==4 || (i%3==1 && r.Width<U(36)) || (i/3==1 && r.Height<U(36))) continue;
                    int x=r.Left+(i%3)*r.Width/2-d,y=r.Top+(i/3)*r.Height/2-d;
                    g.FillRectangle(Brushes.White,x,y,2*d,2*d); g.DrawRectangle(p,x,y,2*d,2*d);
                }
        }
    }
}
