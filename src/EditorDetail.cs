using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        static readonly int[] DetailScales={10,20,30,50};
        int detailIndex=1;
        bool ShowingDetail { get { return drag==Drag.Resize || drag==Drag.New || drag==Drag.Crop; } }
        bool ChangeDetail(int delta)
        {
            if(!ShowingDetail)return false;
            detailIndex=Bound(detailIndex+Math.Sign(delta),0,DetailScales.Length-1);
            Invalidate();return true;
        }
        // End is an edge in pixel coordinates. Right/bottom are exclusive,
        // so center the crosshair on the boundary, not a half-pixel past it.
        void PaintDetail(Graphics g)
        {
            Rectangle bounds=monitor;
            if(!panoramic && !bounds.Contains(mouse)){
                bounds=Screen.FromPoint(new Point(area.X+mouse.X,area.Y+mouse.Y)).Bounds;
                bounds.Offset(-area.X,-area.Y);
            }
            int zoom=DetailScales[detailIndex], margin=U(10), gap=U(23);
            int side=Math.Min(Math.Min(bounds.Width,bounds.Height-U(63))-2*margin,U(200));
            if(side<90)return;
            side-=side%2;
            int width=side+U(8),height=width+U(45);
            int x=mouse.X+gap,y=mouse.Y+gap;
            if(x+width+margin>bounds.Right)x=mouse.X-gap-width;
            if(y+height+margin>bounds.Bottom)y=mouse.Y-gap-height;
            x=Bound(x,bounds.Left+margin,bounds.Right-width-margin);
            y=Bound(y,bounds.Top+margin,bounds.Bottom-height-margin);
            Rectangle frame=new Rectangle(x,y,width,height);
            Rectangle glass=new Rectangle(x+U(4),y+U(4),side,side);
            int cx=glass.Left+side/2,cy=glass.Top+side/2;
            FillRound(g,Expanded(frame,U(2)),U(11),Color.FromArgb(65,0,0,0));
            FillRound(g,frame,U(9),Color.FromArgb(21,37,51));
            var selected=drag==Drag.Crop?Rect(start,end):selection;
            Point focus=end;
            if(drag==Drag.Resize){
                if((handle&3)==0)focus.X=Bound(focus.X,before.Left,before.Right);
                if((handle&12)==0)focus.Y=Bound(focus.Y,before.Top,before.Bottom);
            }
            int n=side/(zoom*2)+2;
            Rectangle sample=Rectangle.Intersect(whole,new Rectangle(focus.X-n,focus.Y-n,n*2,n*2));
            var state=g.Save();
            g.SetClip(glass);
            g.SmoothingMode=SmoothingMode.None;
            g.InterpolationMode=InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.FillRectangle(Brushes.DimGray,glass);
            if(sample.Width>0 && sample.Height>0){
                var target=new Rectangle(cx+(sample.Left-focus.X)*zoom,cy+(sample.Top-focus.Y)*zoom,sample.Width*zoom,sample.Height*zoom);
                g.DrawImage(source,target,sample,GraphicsUnit.Pixel);
            }
            Rectangle inside=new Rectangle(cx+(selected.Left-focus.X)*zoom,cy+(selected.Top-focus.Y)*zoom,
                selected.Width*zoom,selected.Height*zoom);
            using(var grid=new Pen(Color.FromArgb(47,71,90,102),1)){
                for(int i=-n;i<=n;i++) {
                    g.DrawLine(grid,cx+i*zoom,glass.Top,cx+i*zoom,glass.Bottom);
                    g.DrawLine(grid,glass.Left,cy+i*zoom,glass.Right,cy+i*zoom);
                }
            }
            var v=g.Save();g.ExcludeClip(inside);
            using(Brush veil=new SolidBrush(Color.FromArgb(69,23,38,58)))g.FillRectangle(veil,glass);
            g.Restore(v);
            using(var cross=new Pen(Color.FromArgb(215,255,112,57),Math.Max(1,U(1)))) {
                g.DrawLine(cross,glass.Left,cy,glass.Right,cy);
                g.DrawLine(cross,cx,glass.Top,cx,glass.Bottom);
            }
            using(var outline=new Pen(Color.FromArgb(0,202,152),Math.Max(2,U(2))))g.DrawRectangle(outline,inside);
            g.Restore(state);
            Label(g,zoom+"×",new Rectangle(x+U(8),glass.Bottom+U(2),U(46),U(21)),Color.FromArgb(100,239,200),13,true);
            Label(g,selected.Width+" × "+selected.Height+" px",new Rectangle(x+U(53),glass.Bottom+U(2),width-U(60),U(21)),Color.White,13,true);
            Label(g,"绿线为选区边缘 · 滚轮调倍数",new Rectangle(x,glass.Bottom+U(22),width,U(21)),Color.FromArgb(205,218,228),11);
        }

        internal event Action<Bitmap> PinRequested;
        internal bool PinEnabled {get;private set;}
        internal string EditLabel {get;private set;}
        internal bool Lossless {get;private set;}
        internal void Configure(bool pinEnabled,string label,bool lossless=false)
        {
            PinEnabled=pinEnabled;Lossless=lossless;
            EditLabel=label;
            if(!String.IsNullOrEmpty(label))Text="德芙截图工具 · "+label;
            LayoutTools();
        }
        Bitmap FlattenSelection()
        {
            var result=source.Clone(selection,source.PixelFormat);
            try {
                if (decals.Count>0) using (Graphics g=Graphics.FromImage(result)) {
                    g.TranslateTransform(-selection.X,-selection.Y); RenderDecals(g);
                }
                return result;
            }catch{result.Dispose();throw;}
        }
        internal bool AutoText{get;set;}
        bool fastBusy;
        System.Threading.CancellationTokenSource fastToken;
        void CancelFast(){
            if(fastToken!=null)fastToken.Cancel();
            fastBusy=false;BadgeNote("已取消识别");
        }
        async void CopyRecognition(){
            if(fastBusy)return;
            var cancel=fastToken=new System.Threading.CancellationTokenSource();
            fastBusy=true;BadgeNote("正在本机识别…");
            try{
                using(var image=FlattenSelection()){
                    long started=PreviewTrace.Now;
                    AppLog.Stage("直接识字","开始识别",-1,image.Width,image.Height);
                    var value=await System.Threading.Tasks.Task.Run(delegate{return OcrWorker.Recognize(image,cancel.Token);});
                    if(cancel.IsCancellationRequested||IsDisposed||disposing||fastToken!=cancel)return;
                    AppLog.Stage("直接识字",string.IsNullOrWhiteSpace(value)?"未识别到文字":"识别成功",PreviewTrace.Now-started,image.Width,image.Height);
                    if(string.IsNullOrWhiteSpace(value)){BadgeNote("没有识别到文字，剪贴板未更改");return;}
                    Clipboard.SetDataObject(value,true,8,50);
                    AppLog.Write("OCR 已复制");
                    var target=Screen.FromPoint(Cursor.Position).WorkingArea;
                    consumed=true;StopCaptureKeys();Hide();Close();
                    CopyNotice.Display(target);
                }
            }catch(OperationCanceledException){}
            catch(Exception ex){
                if(!IsDisposed&&!disposing&&!cancel.IsCancellationRequested){AppLog.Fault("直接复制识别结果",ex);Program.Error("文字识别或复制失败。"+ex.Message);}
            }
            finally{if(fastToken==cancel){fastToken=null;fastBusy=false;}cancel.Dispose();}
        }
        void RecognizeSelection()
        {
            if(selection.IsEmpty || consumed)return;
            tip=hovered=null;tipTimer.Stop();Invalidate();
            AppLog.Write(AutoText?"OCR 直接复制":"OCR 逐字选择");
            if(AutoText){CopyRecognition();return;}
            try{
                using(var image=FlattenSelection())
                using(var dialog=new OcrForm(image)){
                    dialog.TopMost=TopMost;
                    dialog.ShowDialog(this);
                }
            }catch(Exception ex){AppLog.Fault("OCR",ex);Program.Error("无法识别此选区。\r\n"+ex.Message);}
            if(!IsDisposed){Activate();RefreshHover();Invalidate();}
        }
    }
}
