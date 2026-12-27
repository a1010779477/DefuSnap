using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        // Keep the small controls upright and clickable at every image zoom.
        // Left column: increment, decrement, resize. Right: remove, add note.
        Rectangle StepBox(Decal d,int index)
        {
            PointF c=DecalCenter(d);
            int radius=(int)Math.Round(d.Size*scale*.5f);
            int size=Math.Max(14,U(19)),half=size/2;
            int x=Math.Max(radius+U(3),size+U(2));
            int y=Math.Max(radius+U(6),size+U(3));
            x=Math.Min(x,Math.Max(size+1,(canvas.Width-size)/2));
            y=Math.Min(y,Math.Max(size+1,(canvas.Height-size)/2));
            int left=Bound((int)Math.Round(c.X)-half,canvas.Left+x,canvas.Right-x-size);
            int top=Bound((int)Math.Round(c.Y)-half,canvas.Top+y,canvas.Bottom-y-size);
            return new Rectangle(left+(index==5?0:index<3?-x:x),
                top+(index==1?0:index==2 || index==4?y:-y),size,size);
        }

        int NumberButtonAt(Decal d,Point p)
        {
            if(EditingNumberNote || drag!=Drag.None || !canvas.Contains(p) || OverTool(p))return -1;
            for(int i=0;i<6;i++)if(StepBox(d,i).Contains(p))return i;
            return -1;
        }

        Drag NumberControl(Decal d,Point p)
        {
            int button=NumberButtonAt(d,p);
            if(button==2)return Drag.Scale;
            if(button==5)return Drag.Rotate;
            return Drag.None;
        }

        void RemoveNumber()
        {
            var previous=Snapshot();
            decals.RemoveAt(active);
            active=-1;
            Remember(new Change{Overlay=previous});
            RestoreToolStyle(Mode.Number);
            LayoutTools();RefreshHover();Invalidate();
        }

        void PaintNumberSteps(Graphics g,Decal d)
        {
            var c=DecalCenter(d);
            float r=d.Size*scale*.5f+U(3);
            using(var edgePen=new Pen(Color.FromArgb(200,Color.White),Math.Max(1,dpi)))
            using(var shadow=new Pen(Color.FromArgb(110,Color.Black),Math.Max(1,dpi)+2)){
                g.DrawRectangle(shadow,c.X-r,c.Y-r,2*r,2*r);
                g.DrawRectangle(edgePen,c.X-r,c.Y-r,2*r,2*r);
            }
            if(drag!=Drag.None || OverTool(mouse))return;
            int hot=NumberButtonAt(d,mouse);
            var panel=Rectangle.Union(StepBox(d,0),StepBox(d,4));
            if(hot<0 && !Expanded(panel,U(6)).Contains(mouse))return;
            pointerObstacles.Add(panel);
            for(int i=0;i<6;i++){
                var b=StepBox(d,i);
                Color fill=i==3?SnapUi.Danger:SnapUi.Primary;
                if(i==hot)fill=i==3?Color.FromArgb(192,35,45):SnapUi.PrimaryHot;
                FillRound(g,b,Math.Max(1,U(3)),Color.White);
                var inside=b;inside.Inflate(-Math.Max(1,U(1)),-Math.Max(1,U(1)));
                FillRound(g,inside,Math.Max(1,U(2)),fill);
                if(i==4){Label(g,"A",b,Color.White,12,true);continue;}
                float x=b.X+b.Width*.5f,y=b.Y+b.Height*.5f,a=b.Width*.215f;
                using(var pen=new Pen(Color.White,Math.Max(1,dpi*1.6f)){StartCap=LineCap.Round,EndCap=LineCap.Round}){
                    if(i==0 || i==1){
                        g.DrawLine(pen,x-a,y,x+a,y);
                        if(i==0)g.DrawLine(pen,x,y-a,x,y+a);
                    }else if(i==2){
                        g.DrawLine(pen,x-a,y+a,x+a,y-a);
                        g.DrawLine(pen,x+a,y-a,x+a,y);
                        g.DrawLine(pen,x-a,y+a,x-a,y);
                        g.DrawLine(pen,x-a,y+a,x,y+a);
                        g.DrawLine(pen,x+a,y-a,x,y-a);
                    }else if(i==3){
                        g.DrawLine(pen,x-a,y-a,x+a,y+a);
                        g.DrawLine(pen,x+a,y-a,x-a,y+a);
                    }else{
                        g.DrawArc(pen,x-a,y-a,2*a,2*a,0,275);
                        g.DrawLine(pen,x,y-a,x-a*.5f,y-a*.4f);
                    }
                }
            }
        }

        [DllImport("user32.dll")]
        static extern IntPtr CreateCursor(IntPtr instance,int x,int y,int width,int height,byte[] andMask,byte[] xorMask);
        [DllImport("user32.dll")]
        static extern bool DestroyCursor(IntPtr cursor);
        Cursor numberCursor;
        Cursor NumberPreviewCursor()
        {
            // Only replace the editor's crosshair, never change the system
            // cursor visibility count or hide the pointer in other windows.
            if(numberCursor==null){
                var mask=new byte[128];
                for(int i=0;i<mask.Length;i++)mask[i]=255;
                IntPtr handle=CreateCursor(IntPtr.Zero,0,0,32,32,mask,new byte[128]);
                if(handle==IntPtr.Zero)return Cursors.Cross;
                numberCursor=new Cursor(handle);
                Disposed+=delegate{numberCursor.Dispose();DestroyCursor(handle);};
            }
            return numberCursor;
        }

        bool CanPreviewNumber()
        {
            if(drag!=Drag.None || PickingColor || ratios || space || OverTool(mouse) ||
               !canvas.Contains(mouse) || !View(selection).Contains(mouse) ||
               (MarkSelected && NumberButtonAt(decals[active],mouse)>=0) ||
               (EditingNumberNote && (OverNumberText(mouse) ||
                 Rectangle.Union(StepBox(numberDraft,0),StepBox(numberDraft,4)).Contains(mouse))))return false;
            return DecalHit(mouse)<0;
        }

        // The next number follows the mouse in the editor only. It must never
        // enter the overlay list, undo history, clipboard or saved pixels.
        void PaintNumberPreview(Graphics g)
        {
            if(EditingNumberNote)PaintNumberCaret(g);
            if(!CanPreviewNumber())return;
            int argb;
            var p=Local(mouse);
            var d=new Decal{Kind=Mode.Number,X=p.X,Y=p.Y,Value=numberNext,
                Size=Preference("Number.Size",Math.Max(32,U(42)),240,14),
                Style=Preference("Number.Style",0,numberStyles.Length-1),
                Tint=toolDefaults.TryGetValue("Number.Ink",out argb)?Color.FromArgb(argb):preferredInk};
            var state=g.Save();
            g.TranslateTransform(d.X,d.Y);
            PaintNumber(g,d);
            g.Restore(state);
        }
    }
}
