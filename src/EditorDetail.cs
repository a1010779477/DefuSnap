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
        bool ShowingDetail { get { return drag==Drag.Resize || drag==Drag.New || drag==Drag.Crop || drag==Drag.Vertex; } }
        bool ChangeDetail(int delta)
        {
            if(!ShowingDetail)return false;
            int next=Bound(detailIndex+Math.Sign(delta),0,DetailScales.Length-1);
            if(next!=detailIndex){detailIndex=next;SavePreference("Capture.Zoom",next);}
            Invalidate();return true;
        }
        // End is an edge in pixel coordinates. Right/bottom are exclusive,
        // so center the crosshair on the boundary, not a half-pixel past it.
        void PaintDetail(Graphics g)
        {
            Rectangle bounds=PointerMonitor();
            int zoom=DetailScales[detailIndex], margin=U(10), gap=U(23);
            int side=Math.Min(Math.Min(bounds.Width,bounds.Height-U(63))-2*margin,U(200));
            if(side<90)return;
            side-=side%2;
            int width=side+U(8),height=width+U(45);
            int x=mouse.X+gap,y=mouse.Y+gap;
            if(x+width+margin>bounds.Right)x=mouse.X-gap-width;
            if(y+height+margin>bounds.Bottom)y=mouse.Y-gap-height;
            x=Bound(x,bounds.Left+margin,bounds.Right-width-margin);
            y=PreviewTop(bounds,x,y,width,height,margin);
            Rectangle frame=new Rectangle(x,y,width,height);
            lastDetailBox=frame;
            pointerObstacles.Add(frame);
            Rectangle glass=new Rectangle(x+U(4),y+U(4),side,side);
            int cx=glass.Left+side/2,cy=glass.Top+side/2;
            FillRound(g,Expanded(frame,U(2)),U(11),Color.FromArgb(65,0,0,0));
            FillRound(g,frame,U(9),SnapUi.InkTone.Day);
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
            using(var path=drag==Drag.Vertex?OutlineAt(inside):null){
                var v=g.Save();
                if(path!=null)g.SetClip(path,CombineMode.Exclude);
                else g.ExcludeClip(inside);
                using(Brush veil=new SolidBrush(Color.FromArgb(69,23,38,58)))g.FillRectangle(veil,glass);
                g.Restore(v);
                using(var cross=new Pen(Color.FromArgb(210,SnapUi.InkTone.Day),Math.Max(1,U(1)))) {
                    cross.DashStyle=DashStyle.Dash;
                    using(var guide=new Pen(Color.FromArgb(205,Color.White),cross.Width)){
                        g.DrawLine(guide,glass.Left,cy,glass.Right,cy);
                        g.DrawLine(guide,cx,glass.Top,cx,glass.Bottom);
                    }
                    g.DrawLine(cross,glass.Left,cy,glass.Right,cy);
                    g.DrawLine(cross,cx,glass.Top,cx,glass.Bottom);
                }
                using(var border=new Pen(accent,Math.Max(2,U(2)))){
                    if(path!=null)g.DrawPath(border,path);
                    else g.DrawRectangle(border,inside);
                }
            }
            g.Restore(state);
            Label(g,zoom+"×",new Rectangle(x+U(8),glass.Bottom+U(2),U(46),U(21)),Color.FromArgb(133,192,255),13,true);
            Label(g,selected.Width+" × "+selected.Height+" px",new Rectangle(x+U(53),glass.Bottom+U(2),width-U(60),U(21)),Color.White,13,true);
            Label(g,drag==Drag.Vertex?"拖动调整顶点 · 滚轮调倍数":"蓝线为选区边缘 · 滚轮调倍数",new Rectangle(x,glass.Bottom+U(22),width,U(21)),AppTheme.Pick(edge,SnapUi.Muted),11);
        }

        internal event Action<Bitmap> PinRequested;
        internal bool PinEnabled {get;private set;}
        internal string EditLabel {get;private set;}
        bool keepLossless;
        internal bool Lossless {get{return keepLossless || IsShaped;}}
        internal void Configure(bool pinEnabled,string label,bool lossless=false)
        {
            PinEnabled=pinEnabled;keepLossless=lossless;
            EditLabel=label;
            if(!String.IsNullOrEmpty(label))Text="一得截图工具 · "+label;
            LayoutTools();
        }
        // OCR uses the unwatermarked selection, even during a normal screenshot.
        Bitmap FlattenSelection(bool forOutput=false)
        {
            var result=IsShaped?new Bitmap(selection.Width,selection.Height,System.Drawing.Imaging.PixelFormat.Format32bppArgb):source.Clone(selection,source.PixelFormat);
            try {
                if(IsShaped)using(var g=Graphics.FromImage(result)){
                    g.CompositingMode=CompositingMode.SourceCopy;
                    g.DrawImageUnscaled(source,-selection.X,-selection.Y);
                }
                if (decals.Count>0) using (Graphics g=Graphics.FromImage(result)) {
                    g.TranslateTransform(-selection.X,-selection.Y); RenderDecals(g);
                }
                if(forOutput && HasWatermark)using(var g=Graphics.FromImage(result))
                    PaintWatermarks(g,new Rectangle(Point.Empty,result.Size));
                MaskShape(result);
                return result;
            }catch{result.Dispose();throw;}
        }
        internal bool SaveHistory=true;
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
                    OcrClipboard.Copy(value,8,50);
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
        bool CaptureOcr {get{return !panoramic || LongCaptureRegion.HasValue;}}
        void EndRecognition(DialogResult result)
        {
            if(IsDisposed || disposing)return;
            if(CaptureOcr && result==DialogResult.OK){
                // The clipboard contains text. Do not publish the screenshot over it.
                consumed=true;StopCaptureKeys();Hide();Close();return;
            }
            if(DirectAction=="ocr"){Close();return;}
            Activate();RefreshHover();Invalidate();
        }
        static bool IsCjk(char c)
        {
            return (c>=0x4E00 && c<=0x9FFF) || (c>=0x3400 && c<=0x4DBF) || (c>=0x3000 && c<=0x303F) || (c>=0xFF00 && c<=0xFFEF);
        }
        static string CleanOcrText(string raw)
        {
            if(string.IsNullOrWhiteSpace(raw))return "";
            var lines=raw.Replace("\r\n","\n").Replace('\r','\n').Split('\n');
            var cleaned=new System.Collections.Generic.List<string>(lines.Length);
            foreach(var line in lines){
                string s=line.Trim();
                if(s.Length==0)continue;
                var sb=new System.Text.StringBuilder(s.Length);
                bool pendingSpace=false;
                for(int i=0;i<s.Length;i++){
                    char c=s[i];
                    if(c==' ' || c=='\t' || c=='\u3000'){
                        pendingSpace=sb.Length>0;
                        continue;
                    }
                    if(pendingSpace){
                        char prev=sb[sb.Length-1];
                        if(!(IsCjk(prev) && IsCjk(c)))sb.Append(' ');
                        pendingSpace=false;
                    }
                    sb.Append(c);
                }
                string row=sb.ToString().Trim();
                if(row.Length>0)cleaned.Add(row);
            }
            return string.Join(Environment.NewLine,cleaned);
        }
        void SilentRecognizeAndCopy()
        {
            Bitmap image=null;
            try{
                image=FlattenSelection();
            }catch(Exception ex){
                AppLog.Fault("静默识字截图",ex);
                consumed=true;StopCaptureKeys();Hide();Close();
                return;
            }
            consumed=true;StopCaptureKeys();Hide();Close();
            System.Threading.Tasks.Task.Run(delegate{
                try{
                    long started=PreviewTrace.Now;
                    AppLog.Stage("直接识字","开始静默识别",-1,image.Width,image.Height);
                    string value=CleanOcrText(OcrWorker.Recognize(image,System.Threading.CancellationToken.None));
                    AppLog.Stage("直接识字",string.IsNullOrWhiteSpace(value)?"未识别到文字":"静默识别成功",PreviewTrace.Now-started,image.Width,image.Height);
                    if(string.IsNullOrWhiteSpace(value))return;
                    var thread=new System.Threading.Thread(new System.Threading.ThreadStart(delegate{
                        try{Program.CopyText(value);AppLog.Write("OCR 静默已复制");}
                        catch(Exception copyEx){AppLog.Fault("静默复制文字",copyEx);}
                    }));
                    thread.SetApartmentState(System.Threading.ApartmentState.STA);
                    thread.IsBackground=true;
                    thread.Start();
                    thread.Join(2000);
                }catch(Exception ex){
                    AppLog.Fault("静默识字",ex);
                }finally{
                    image.Dispose();
                }
            });
        }
        void RecognizeSelection()
        {
            if(selection.IsEmpty || consumed)return;
            tip=hovered=null;tipTimer.Stop();Invalidate();
            if(DirectAction=="ocr"){SilentRecognizeAndCopy();return;}
            AppLog.Write(AutoText?"OCR 直接复制":"OCR 逐字选择");
            if(AutoText){CopyRecognition();return;}
            var result=DialogResult.Cancel;
            try{
                using(var image=FlattenSelection())
                using(var dialog=new OcrForm(image,CaptureOcr)){
                    dialog.TopMost=TopMost;
                    result=dialog.ShowDialog(this);
                }
            }catch(Exception ex){AppLog.Fault("OCR",ex);Program.Error("无法识别此选区。\r\n"+ex.Message);}
            EndRecognition(result);
        }
    }
}
