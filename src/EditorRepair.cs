using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        bool repairLasso;

        // The editor has already mapped the pointer through the current view.
        // Keep this trace in original pixels even when the image is enlarged.
        void AddRepairPoint(Point next)
        {
            int n=points.Count;
            if(n>0 && next==points[n-1])return;
            if(n>1){
                Point a=points[n-2],b=points[n-1];
                long dx=b.X-a.X,dy=b.Y-a.Y;
                if(dx*(next.Y-b.Y)==dy*(next.X-b.X) && dx*(next.X-b.X)+dy*(next.Y-b.Y)>0){
                    points[n-1]=next;return;
                }
            }
            if(n<30000)points.Add(next);
            else { CancelDrag();BadgeNote("套索路径太长，请重新圈选"); }
        }

        void DrawRepairBox(Graphics g)
        {
            using(var fill=new SolidBrush(Color.FromArgb(80,255,202,30)))
            using(var edgePen=new Pen(Color.FromArgb(255,181,0),Math.Max(1,dpi)/scale)) {
                if(!repairLasso){
                    Rectangle r=Rect(start,end);
                    if(r.Width==0 || r.Height==0)return;
                    g.FillRectangle(fill,r);
                    g.DrawRectangle(edgePen,r);
                    return;
                }
                if(points.Count==0)return;
                var path=points.ToArray();
                float unit=Math.Max(.75f,dpi)/scale;
                edgePen.Width=1.6f*unit;
                edgePen.LineJoin=LineJoin.Round;
                if(path.Length>=3)g.FillPolygon(fill,path,FillMode.Alternate);
                if(path.Length>=2){
                    g.DrawLines(edgePen,path);
                    edgePen.DashStyle=DashStyle.Dash;
                    if(path.Length>=3 && path[0]!=path[path.Length-1])g.DrawLine(edgePen,path[path.Length-1],path[0]);
                    edgePen.DashStyle=DashStyle.Solid;
                }
                float radius=3*unit;
                var anchor=new RectangleF(start.X-radius,start.Y-radius,2*radius,2*radius);
                g.FillEllipse(Brushes.White,anchor);g.DrawEllipse(edgePen,anchor);
            }
        }

        Point[] RepairPolygon(out Rectangle box)
        {
            box=Rectangle.Empty;
            int count=points.Count;
            if(count>1 && points[0]==points[count-1])count--;
            if(count<3)return null;
            int l=points[0].X,t=points[0].Y,r=l,b=t;
            for(int i=1;i<count;i++){
                var p=points[i];
                l=Math.Min(l,p.X);t=Math.Min(t,p.Y);r=Math.Max(r,p.X);b=Math.Max(b,p.Y);
            }
            box=Rectangle.FromLTRB(l,t,r,b);
            var relative=new Point[count];
            for(int i=0;i<count;i++)relative[i]=new Point(points[i].X-l,points[i].Y-t);
            return relative;
        }

        bool CheckRepairLasso(Rectangle box,Point[] polygon)
        {
            using(var path=new GraphicsPath(FillMode.Alternate))
            using(var g=Graphics.FromImage(source)){
                path.AddPolygon(polygon);
                using(var region=new Region(path)){
                    if(region.IsEmpty(g)){BadgeNote("请圈住要改的文字");return false;}
                    if(!IsShaped)return true;
                    // A tight lasso can fit inside a curved capture even when
                    // the corners of its bounding rectangle do not.
                    region.Translate(box.X,box.Y);
                    using(var outlinePath=OutlineAt(selection))region.Exclude(outlinePath);
                    if(region.IsEmpty(g))return true;
                    BadgeNote("请在截图轮廓内圈选文字");return false;
                }
            }
        }

        void FinishRepairSelection()
        {
            Rectangle box=Rect(start,end);
            var polygon=repairLasso?RepairPolygon(out box):null;
            points.Clear();
            if(!repairLasso && Math.Abs(end.X-start.X)<5 && Math.Abs(end.Y-start.Y)<5){
                int hit=RepairLineAt(start);
                if(hit>=0){
                    var line=repairLines[hit];
                    OpenRepair(line.Box,null,line.Text);
                    return;
                }
            }
            if(repairLasso && polygon==null){BadgeNote("按住左键圈住原字，松手自动闭合");return;}
            OpenRepair(box,polygon);
        }

        // Sample only the selected pixels, including prior fixes and covers.
        // Keep output watermarks and editor chrome out of both OCR and preview.
        Bitmap RepairSample(Rectangle box)
        {
            var sample=new Bitmap(box.Width,box.Height,PixelFormat.Format32bppArgb);
            try {
                using(var g=Graphics.FromImage(sample)) {
                    g.CompositingMode=CompositingMode.SourceCopy;
                    g.DrawImage(source,new Rectangle(Point.Empty,box.Size),box,GraphicsUnit.Pixel);
                    g.CompositingMode=CompositingMode.SourceOver;
                    g.TranslateTransform(-box.Left,-box.Top);
                    RenderDecals(g);
                }
                return sample;
            } catch { sample.Dispose();throw; }
        }

        void OpenRepair(Rectangle box,Point[] polygon=null,string presetText=null)
        {
            if(box.Width<6 || box.Height<6){BadgeNote(polygon==null?"单击文字框或拖动框住要改的字":"范围太小，请重新圈选文字");return;}
            if(box.Width>8192 || box.Height>8192 || (long)box.Width*box.Height>4194304) {
                BadgeNote("范围太大，请一次框选一行文字");return;
            }
            if(!selection.Contains(box) || (polygon==null && !OutlineContains(box))){BadgeNote("请在截图轮廓内框选文字");return;}
            tip=hovered=null;tipTimer.Stop();Invalidate();
            try {
                if(polygon!=null && !CheckRepairLasso(box,polygon))return;
                using(var sample=RepairSample(box))
                using(var dialog=new RepairDialog(sample,polygon,presetText)) {
                    dialog.TopMost=TopMost;
                    if(!ShowEditorDialog(dialog,mouse) || IsDisposed || consumed)return;
                    ApplyRepair(box,dialog.TakeResult(),polygon);
                }
            } catch(Exception ex) {
                AppLog.Fault("离线改字",ex);
                BadgeNote("改字未完成，请缩小范围后重试");
            }
        }

        void ApplyRepair(Rectangle box,Bitmap patch,Point[] polygon=null)
        {
            if(patch==null)return;
            var previous=Snapshot();
            assets.Add(patch);
            decals.Add(new Decal{Kind=Mode.Repair,Image=patch,RepairLoop=polygon,Size=Math.Max(box.Width,box.Height),
                X=box.Left+box.Width*.5f,Y=box.Top+box.Height*.5f});
            Remember(new Change{Overlay=previous});
            active=-1;
            AppLog.Write("离线改字 · 应用");
            if(mode==Mode.Repair)StartRepairLineScan(true);
        }
    }
}
