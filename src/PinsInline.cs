using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DefuSnap
{
    // Geometry is stored in source pixels so zooming or dragging out a pin
    // never compounds rounding errors, even on a scaled display.
    internal sealed class PinStamp
    {
        internal string Kind, Text;
        internal Rectangle Area;
        internal int Size,Transparency=HighlighterInk.Default;
        internal bool IsHighlighter {get{return Kind=="marker" || Kind=="highlight";}}
        internal Color Color;

        internal void DrawPreview(Graphics g,Rectangle frame,Size source){
            var previous=g.Save();
            try{
                g.SetClip(frame);
                g.TranslateTransform(frame.Left,frame.Top);
                g.ScaleTransform(frame.Width/(float)source.Width,frame.Height/(float)source.Height);
                Draw(g);
            }finally{g.Restore(previous);}
        }

        internal void Draw(Graphics g)
        {
            var bounds=Area;
            if(Kind=="text"){
                using(var font=new Font("Microsoft YaHei UI",Size,FontStyle.Bold,GraphicsUnit.Pixel))
                using(var brush=new SolidBrush(Color)){
                    var style=StringFormat.GenericTypographic;
                    using(style){
                        style.FormatFlags|=StringFormatFlags.NoWrap;
                        var extent=g.MeasureString(Text,font,PointF.Empty,style);
                        float left=Math.Max(0,Math.Min(bounds.X,bounds.Right-extent.Width));
                        float top=Math.Max(0,Math.Min(bounds.Y,bounds.Bottom-extent.Height));
                        g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                        g.DrawString(Text,font,brush,left,top,style);
                    }
                }
                return;
            }
            if(IsHighlighter){
                float h=bounds.Height*(Kind=="marker" && Size>0?.36f+.08f*Size:1f);
                using(var brush=new SolidBrush(HighlighterInk.Blend(Color.IsEmpty?PinInkBook.Palette[0]:Color,Transparency)))
                    g.FillRectangle(brush,bounds.Left,bounds.Top+(bounds.Height-h)/2,bounds.Width,h);
                return;
            }
            float width=Size>0?Math.Min(Size,Math.Max(1,bounds.Height*.4f)):Math.Min(8,Math.Max(1,bounds.Height*.065f));
            float y=Kind=="strike"?bounds.Top+bounds.Height*.5f:bounds.Bottom-width;
            using(var pen=new Pen(Color.IsEmpty?Color.FromArgb(226,48,74):Color,width)){
                g.SmoothingMode=SmoothingMode.AntiAlias;
                if(Kind=="wave"){
                    float a=Math.Max(1,Math.Min(10,bounds.Height*.09f));
                    float half=a*2.4f;
                    y-=a;
                    using(var path=new GraphicsPath()){
                        for(float x=bounds.Left;x<bounds.Right;x+=half*2){
                            float end=Math.Min(bounds.Right,x+half*2);
                            path.AddBezier(x,y,x+(end-x)/3,y-a*2.7f,x+(end-x)*2/3,y+a*2.7f,end,y);
                        }
                        g.DrawPath(pen,path);
                    }
                }else g.DrawLine(pen,bounds.Left,y,bounds.Right,y);
            }
        }
    }

    internal sealed partial class PinWindow
    {
        enum PinMode { Move, Select, Type, Highlighter }
        PinMode mode;
        bool picking;
        Rectangle selected;
        Rectangle textBand;
        Point selectionStart;
        PinHighlight highlight;
        CancellationTokenSource copying;
        PinWordMap wordMap;
        PinTextLine hotLine,pickedLine;
        Rectangle sourceSelection;
        int lastTextX;
        CancellationTokenSource probing;
        Task lineRequest;
        bool HasSelection {get{return selected.Width>0 && selected.Height>0;}}

        internal void RefreshTopmost(){
            TopMost=page.OnTop;
            if(highlight!=null)highlight.TopMost=TopMost;
            if(tools!=null){tools.TopMost=TopMost;if(tools.Visible)tools.Open();}
        }
        internal void ToggleTopmost(){
            page.OnTop=!page.OnTop;
            RefreshTopmost();
            AppLog.Write(page.OnTop?"钉图 · 置顶":"钉图 · 取消置顶");
        }
        void EndInline(){
            picking=false;
            if(samplingColor){samplingColor=false;Capture=false;Cursor=Cursors.Default;}
            pickedLine=null;
            sourceSelection=Rectangle.Empty;
            // While changing color or size, paint the newest mark separately
            // over the cached pixels. Decode the source only when necessary.
            if(editingStamp!=null && view!=null){
                using(var g=Graphics.FromImage(view))editingStamp.DrawPreview(g,new Rectangle(Point.Empty,view.Size),page.Size);
            }
            editingStamp=null;
            selected=Rectangle.Empty;
            mode=PinMode.Move;
            if(highlight!=null && !highlight.IsDisposed)highlight.Hide();
            if(copying!=null){var stop=copying;copying=null;stop.Cancel();}
        }
        protected override void OnVisibleChanged(EventArgs e)
        {
            if(!Visible){EndInline();CancelProbe();}
            base.OnVisibleChanged(e);
        }
        void SetMode(PinMode next){
            if(IsDisposed || !Shelf.Active || Shelf.Capturing)return;
            EndInline();mode=next;
            if(next==PinMode.Highlighter)CancelProbe();
            Activate();
            Cursor=next==PinMode.Highlighter?Cursors.Cross:Cursors.IBeam;
            ShowTools();if(tools!=null)tools.Open();
        }
        internal void SelectWords(){SetMode(PinMode.Select);}
        internal void AddText(){SetMode(PinMode.Type);}
        protected override bool IsInputKey(Keys keyData)
        {
            Keys k=keyData & Keys.KeyCode;
            if(k==Keys.Left || k==Keys.Right || k==Keys.Up || k==Keys.Down || k==Keys.Escape)return true;
            return base.IsInputKey(keyData);
        }
        bool HandlePinArrow(Keys keyData)
        {
            Keys arrow=keyData & Keys.KeyCode;
            if(mode!=PinMode.Move || (arrow!=Keys.Left && arrow!=Keys.Right && arrow!=Keys.Up && arrow!=Keys.Down))return false;
            int step=(keyData & Keys.Shift)!=0 ? 10 : 1;
            int dx=arrow==Keys.Left?-step:arrow==Keys.Right?step:0;
            int dy=arrow==Keys.Up?-step:arrow==Keys.Down?step:0;
            var next=image;next.Offset(dx,dy);
            image=Reachable(next,SystemInformation.VirtualScreen,P(32));
            SetWindowPos(Handle,IntPtr.Zero,image.X-pad,image.Y-pad,0,0,0x0015u);
            Location=new Point(image.X-pad,image.Y-pad);
            if(tools!=null && tools.Visible)tools.Open();
            return true;
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if(Shelf.Active && !Shelf.Capturing){
                if(e.KeyCode==Keys.Escape){
                    if(samplingColor){FinishSample(null);e.Handled=true;return;}
                    if(mode!=PinMode.Move || HasSelection || picking){EndInline();Capture=false;HideTools();e.Handled=true;return;}
                    Shelf.Remove(page);e.Handled=true;return;
                }
                if(HandlePinArrow(e.KeyData)){e.Handled=true;return;}
            }
            base.OnKeyDown(e);
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
        {
            if(!Shelf.Active || Shelf.Capturing)return base.ProcessCmdKey(ref msg,keyData);
            if(samplingColor){
                if(keyData==Keys.Escape)FinishSample(null);
                return true;
            }
            if(keyData==Keys.Escape && (mode!=PinMode.Move || HasSelection || picking)){
                EndInline();Capture=false;HideTools();return true;
            }
            if(keyData==Keys.Escape){Shelf.Remove(page);return true;}
            if(Shortcuts.Match(keyData,"pinCopy") || (HasSelection && keyData==(Keys.Control|Keys.C))){
                if(HasSelection && editingStamp==null)CopySelected();else Shelf.Copy(page);
                return true;
            }
            if(Shortcuts.Match(keyData,"pinClose")){Shelf.Remove(page);return true;}
            if(Shortcuts.Match(keyData,"pinEdit")){EndInline();HideTools();Shelf.Edit(page);return true;}
            if(Shortcuts.Match(keyData,"pinOcr")){SelectWords();return true;}
            if(Shortcuts.Match(keyData,"pinText")){AddText();return true;}
            if(Shortcuts.Match(keyData,"pinTop")){ToggleTopmost();return true;}
            if(keyData==(Keys.Control|Keys.Z) && page.HasStamps){UndoStamp();return true;}
            if(HandlePinArrow(keyData))return true;
            return base.ProcessCmdKey(ref msg,keyData);
        }

        Point PixelAt(Point local){
            return new Point((int)Math.Floor((local.X-pad)*(double)page.Size.Width/image.Width),
                             (int)Math.Floor((local.Y-pad)*(double)page.Size.Height/image.Height));
        }
        void CancelProbe(){
            hotLine=null;
            if(probing!=null){var stop=probing;probing=null;stop.Cancel();}
        }
        PinTextLine TextAtPoint(Point local){
            var pixel=PixelAt(local);
            if(hotLine!=null && hotLine.Bounds.Contains(pixel))return hotLine.Empty?null:hotLine;
            if(wordMap==null && view!=null)wordMap=new PinWordMap(view,page.Size);
            hotLine=wordMap==null?null:wordMap.At(pixel);
            return hotLine;
        }
        void ProbeLine(){
            var line=hotLine;
            if(line==null || line.Checked || probing!=null || pressed || picking || HasSelection ||
                mode!=PinMode.Move || Shelf.Capturing || !Shelf.Active || !Visible ||
                (ModifierKeys&(Keys.Shift|Keys.Control))!=0 || !line.Bounds.Contains(PixelAt(PointToClient(Cursor.Position))))return;
            lineRequest=CheckLine(line);
        }
        async Task CheckLine(PinTextLine line){
            line.Checked=true;
            var area=line.Bounds;
            area.Inflate(Math.Max(2,area.Height/7),3);
            area.Intersect(new Rectangle(Point.Empty,page.Size));
            if(area.Width>8192 || area.Height>512 || (long)area.Width*area.Height>1500000)return;
            var source=page;
            var request=new CancellationTokenSource();
            probing=request;
            try{
                string value=await Task.Run(delegate{
                    request.Token.ThrowIfCancellationRequested();
                    using(var part=source.ReadArea(area))return OcrWorker.Recognize(part,request.Token);
                });
                if(IsDisposed || request!=probing || page!=source)return;
                line.Recognized(value);
                if(line==hotLine && line.Empty && !pressed && !picking && !HasSelection &&
                    mode==PinMode.Move && line.Bounds.Contains(PixelAt(PointToClient(Cursor.Position))))Cursor=Cursors.SizeAll;
            }catch(Exception ex){
                if(!request.IsCancellationRequested)AppLog.Fault("钉图 · 文字定位",ex);
            }finally{
                if(probing==request)probing=null;
                request.Dispose();
            }
        }
        bool InlineDown(MouseEventArgs e)
        {
            if((ModifierKeys&Keys.Control)!=0){EndInline();return false;}
            if(mode==PinMode.Highlighter){
                selectionStart=e.Location;
                picking=true;Capture=true;Cursor=Cursors.Cross;
                return true;
            }
            if(mode==PinMode.Type){
                EndInline();
                var pt=new Point(Math.Max(0,e.X-pad),Math.Max(0,e.Y-pad));
                var at=ToSource(new Rectangle(pt,new Size(1,1)),image.Size,page.Size).Location;
                TypeAt(at,PointToScreen(e.Location));return true;
            }
            bool manual=mode==PinMode.Select || (ModifierKeys&Keys.Shift)!=0;
            EndInline();
            if(!manual){
                if(!image.Contains(PointToScreen(e.Location)))return false;
                pickedLine=TextAtPoint(e.Location);
                if(pickedLine==null)return false;
            }
            selectionStart=e.Location;
            if(manual){
                mode=PinMode.Select;
                if(view==null)Draw();
                textBand=GuessLine(view,image.Size,new Point(e.X-pad,e.Y-pad),P(18));
            }
            picking=true;Capture=true;Cursor=Cursors.IBeam;
            return true;
        }
        // For a horizontal sweep, look for the nearest row of contrasting ink.
        // A box drag always uses both corners, including on photos and tables.
        internal static Rectangle GuessLine(Bitmap preview,Size display,Point at,int fallback){
            int top=at.Y-fallback/2,bottom=top+fallback;
            if(preview!=null && display.Width>0 && display.Height>0){
                double xRatio=preview.Width/(double)display.Width;
                double yRatio=preview.Height/(double)display.Height;
                int cx=(int)(at.X*xRatio),cy=(int)(at.Y*yRatio);
                int max=Math.Min(96,Math.Max(15,(int)(fallback*yRatio*1.8)));
                int lo=Math.Max(0,cy-max),hi=Math.Min(preview.Height,cy+max+1);
                int left=Math.Max(0,cx-max),right=Math.Min(preview.Width,cx+max);
                if(hi>lo && right>left){
                    int best=-1,distance=int.MaxValue;
                    var ink=new bool[hi-lo];
                    for(int y=lo;y<hi;y++){
                        int min=255,peak=0,variation=0,previous=0;
                        for(int x=left;x<right;x+=Math.Max(1,(right-left)/52)){
                            var color=preview.GetPixel(x,y);
                            int value=(color.R+color.G*2+color.B)/4;
                            min=Math.Min(min,value);peak=Math.Max(peak,value);
                            if(x!=left && Math.Abs(value-previous)>35)variation++;
                            previous=value;
                        }
                        if(peak-min>55 && variation>=3){
                            ink[y-lo]=true;
                            if(Math.Abs(cy-y)<distance){best=y-lo;distance=Math.Abs(cy-y);}
                        }
                    }
                    if(best>=0 && distance<max/3){
                        int a=best,b=best;
                        while(a>0 && (ink[a-1] || (a>1 && ink[a-2])))a--;
                        while(b+1<ink.Length && (ink[b+1] || (b+2<ink.Length && ink[b+2])))b++;
                        if(b-a>=4 && b-a<max*1.6){
                            int space=Math.Max(1,(b-a)/8);
                            top=(int)Math.Floor((a+lo-space)/yRatio);
                            bottom=(int)Math.Ceiling((b+lo+space+1)/yRatio);
                        }
                    }
                }
            }
            return Rectangle.Intersect(new Rectangle(Point.Empty,display),Rectangle.FromLTRB(0,top,display.Width,bottom));
        }

        void SelectTo(Point at)
        {
            var area=Rectangle.FromLTRB(Math.Min(at.X,selectionStart.X),Math.Min(at.Y,selectionStart.Y),
                Math.Max(at.X,selectionStart.X)+1,Math.Max(at.Y,selectionStart.Y)+1);
            sourceSelection=Rectangle.Empty;
            if(pickedLine!=null){
                var start=PixelAt(selectionStart);var end=PixelAt(at);
                int dy=Math.Abs(end.Y-start.Y);
                if(area.Width<2 && area.Height<2)area=Rectangle.Empty;
                else if(dy<=Math.Max(3,pickedLine.Bounds.Height*3/4)){
                    lastTextX=end.X;
                    sourceSelection=pickedLine.Span(start.X,end.X);
                    area=ToSource(sourceSelection,page.Size,image.Size);
                    area.Offset(pad,pad);
                }
            }
            else if(mode!=PinMode.Highlighter && area.Height<=Math.Max(P(5),textBand.Height/2)){
                area.Y=pad+textBand.Y;area.Height=textBand.Height;
            }
            area.Intersect(new Rectangle(new Point(pad,pad),image.Size));
            if(area==selected)return;
            selected=area;
            if(!HasSelection){if(highlight!=null)highlight.Hide();return;}
            if(highlight==null)highlight=new PinHighlight(Shelf){Owner=this,TopMost=TopMost};
            area.Offset(Location);
            highlight.ShowArea(area,mode==PinMode.Highlighter);
        }
        internal static Rectangle ToSource(Rectangle box,Size display,Size source){
            var result=Rectangle.FromLTRB(
                (int)Math.Floor(box.Left*(double)source.Width/display.Width),
                (int)Math.Floor(box.Top*(double)source.Height/display.Height),
                (int)Math.Ceiling(box.Right*(double)source.Width/display.Width),
                (int)Math.Ceiling(box.Bottom*(double)source.Height/display.Height));
            return Rectangle.Intersect(result,new Rectangle(Point.Empty,source));
        }
        Rectangle SelectionOnSource(){
            if(!sourceSelection.IsEmpty)return sourceSelection;
            var rect=selected;rect.Offset(-pad,-pad);
            return ToSource(rect,image.Size,page.Size);
        }
        void MarkSelected(string kind){
            if(HasSelection)Change(Shelf.Inks.Create(kind,SelectionOnSource()));
        }
        internal void UndoStamp(){if(page.HasStamps)Change(null);}
        void Change(PinStamp stamp,bool replaceLast=false){
            var anchor=selected;
            if(!replaceLast){EndInline();CancelProbe();}
            try{
                if(stamp!=null && stamp.Kind!="text"){
                    editingStamp=stamp;selected=anchor;sourceSelection=stamp.Area;
                }
                page.Stamp(stamp,replaceLast);
                if(editingStamp==null){
                    wordMap=null;
                    if(view!=null){view.Dispose();view=null;}
                }
                dirty=true;
                Shelf.StampChanged(page);
                Draw();
                if(editingStamp==null)HideTools();else ShowTools();
                AppLog.Write(stamp==null?"钉图 · 撤销标记":"钉图 · 直接标记");
            }catch(Exception ex){
                AppLog.Fault("钉图 · 直接标记",ex);
                Program.Error("无法更新钉图，请重试。");
            }
        }
        async void CopySelected(){
            if(!HasSelection || copying!=null || picking)return;
            var source=page;
            var region=SelectionOnSource();
            if(region.Width<1 || region.Height<1)return;
            var request=new CancellationTokenSource();
            copying=request;
            try{
                ShowTools();if(tools!=null)tools.Open();
                AppLog.Stage("钉图划选文字","开始识别",-1,region.Width,region.Height);
                string text=null;
                var line=pickedLine;
                if(line!=null && !sourceSelection.IsEmpty){
                    // A two-character crop can be ambiguous. Prefer the line
                    // context even when the user clicked faster than hover OCR.
                    if(probing!=null && lineRequest!=null)await lineRequest;
                    if(copying!=request || IsDisposed || page!=source)return;
                    if(!line.Checked)await (lineRequest=CheckLine(line));
                    if(copying!=request || IsDisposed || page!=source)return;
                    text=line.Within(line.Span(PixelAt(selectionStart).X,lastTextX));
                }
                if(string.IsNullOrWhiteSpace(text))text=await Task.Run(delegate{
                    request.Token.ThrowIfCancellationRequested();
                    using(var part=source.ReadArea(region))return OcrWorker.Recognize(part,request.Token);
                });
                if(IsDisposed || copying!=request || page!=source || Shelf.Capturing || !Shelf.Active)return;
                if(String.IsNullOrWhiteSpace(text)){
                    tools.Status("ocr","未发现文字");return;
                }
                Program.CopyText(text);
                AppLog.Write("钉图 · 已复制文字");
                tools.Status("ocr","已复制");
            } catch(Exception ex){
                if(!IsDisposed && copying==request && !request.IsCancellationRequested){
                    AppLog.Fault("钉图 · 划选文字",ex);
                    if(tools!=null)tools.Status("ocr","请重试");
                }
            } finally {
                if(copying==request)copying=null;
                request.Dispose();
            }
        }
        void TypeAt(Point at,Point screen){
            var current=page;
            int size=Math.Min(96,Math.Max(8,(int)Math.Round(P(18)/ScaleFactor)));
            var area=Rectangle.FromLTRB(at.X,at.Y,page.Size.Width,page.Size.Height);
            using(var input=new PinTypeBox(screen,size,TopMost)){
                if(input.ShowDialog(this)==DialogResult.OK && !IsDisposed && page==current &&
                    !String.IsNullOrWhiteSpace(input.Value))
                    Change(new PinStamp{Kind="text",Area=area,Text=input.Value,Size=input.PixelSize,Color=input.Ink});
            }
        }
        sealed class PinHighlight : PinGlass
        {
            public PinHighlight(PinShelf shelf):base(shelf){}
            protected override CreateParams CreateParams{
                get{var p=base.CreateParams;p.ExStyle|=0x20;return p;}
            }
            internal void ShowArea(Rectangle bounds,bool marking){
                using(var canvas=new Bitmap(bounds.Width,bounds.Height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb)){
                    using(var g=Graphics.FromImage(canvas))g.Clear(marking?Shelf.Inks.HighlightColor:Color.FromArgb(76,SnapUi.Accent));
                    Display(canvas,bounds.Location,marking?Shelf.PinAlpha:(byte)255);
                }
            }
        }
    }
}
