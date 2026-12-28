using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        System.Windows.Forms.Timer codeDelay;
        CancellationTokenSource codeRequest;
        Rectangle codeArea;
        List<LocalCodeReader.Hit> codes;
        internal bool HoverCode;
        LocalCodeReader.Hit lastCode;
        readonly Dictionary<LocalCodeReader.Hit,CodeResultDialog> codeCards=new Dictionary<LocalCodeReader.Hit,CodeResultDialog>();

        bool CodeMode {
            get {return mode==Mode.Select && drag==Drag.None && input==null && !PickingColor &&
                !ratios && !profileMenu && !fastBusy && !consumed && !disposing &&
                String.IsNullOrEmpty(DirectAction) && !selection.IsEmpty;}
        }
        void CloseCodeCards()
        {
            if(codeCards.Count==0)return;
            foreach(var card in new List<CodeResultDialog>(codeCards.Values))card.Dispose();
            codeCards.Clear();
            Invalidate();
        }
        void ResetCodes()
        {
            CloseCodeCards();
            if(codeDelay!=null)codeDelay.Stop();
            if(codeRequest!=null){codeRequest.Cancel();codeRequest=null;}
            lastCode=null;codes=null;codeArea=Rectangle.Empty;
        }
        void ScheduleCodes()
        {
            if(disposing)return;
            if(codeArea!=selection || mode!=Mode.Select)ResetCodes();
            if(mode!=Mode.Select || drag!=Drag.None || !String.IsNullOrEmpty(DirectAction) || consumed ||
               !IsHandleCreated || !Visible || codes!=null || codeRequest!=null ||
               selection.Width<14 || selection.Height<14 || (long)selection.Width*selection.Height>16000000)return;
            codeArea=selection;
            if(codeDelay==null){
                codeDelay=new System.Windows.Forms.Timer{Interval=200};
                codeDelay.Tick+=ScanCodes;
            }
            codeDelay.Stop();codeDelay.Start();
        }
        async void ScanCodes(object sender,EventArgs args)
        {
            codeDelay.Stop();
            if(mode!=Mode.Select || drag!=Drag.None || codeArea!=selection || !Visible || consumed || disposing)return;
            var request=codeRequest=new CancellationTokenSource();
            try{
                // Snapshot only the visible, masked pixels. The worker never reads
                // editor controls or a bitmap that might be changed/disposed by a drag.
                var image=FlattenSelection();
                var found=await Task.Run(delegate{
                    using(image)return LocalCodeReader.Scan(image,request.Token);
                });
                if(request!=codeRequest || mode!=Mode.Select || consumed || codeArea!=selection || IsDisposed)return;
                codes=found;
                RefreshHover();Invalidate();
            }catch(OperationCanceledException){}
            catch(Exception ex){
                if(!disposing && !request.IsCancellationRequested)AppLog.Fault("本机识码",ex);
            }finally{
                if(request==codeRequest)codeRequest=null;
                request.Dispose();
            }
        }
        Rectangle CodeDot(LocalCodeReader.Hit code)
        {
            int radius=Math.Max(6,U(10));
            int x=(int)Math.Round(origin.X+(codeArea.X+code.Center.X)*scale);
            int y=(int)Math.Round(origin.Y+(codeArea.Y+code.Center.Y)*scale);
            return new Rectangle(x-radius,y-radius,radius*2,radius*2);
        }
        LocalCodeReader.Hit CodeAt(Point p)
        {
            if(codes==null || codeArea!=selection || !CodeMode || OverTool(p) || !canvas.Contains(p))return null;
            foreach(var code in codes)if(Expanded(CodeDot(code),U(2)).Contains(p))return code;
            return null;
        }
        void PaintCodeDots(Graphics g)
        {
            if(codes==null || codes.Count==0 || !CodeMode || codeArea!=selection)return;
            var state=g.Save();
            g.SetClip(canvas,CombineMode.Intersect);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var shadow=new SolidBrush(Color.FromArgb(85,0,32,75)))
            using(var blue=new SolidBrush(Color.FromArgb(0,127,255)))
            using(var edgePen=new Pen(Color.White,Math.Max(1,1.6f*dpi))){
                foreach(var code in codes){
                    Rectangle dot=CodeDot(code);
                    if(!canvas.IntersectsWith(dot))continue;
                    pointerObstacles.Add(dot);
                    g.FillEllipse(shadow,Expanded(dot,Math.Max(1,U(2))));
                    g.FillEllipse(blue,dot);g.DrawEllipse(edgePen,dot);
                }
            }
            foreach(var card in codeCards.Values)pointerObstacles.Add(card.Bounds);
            g.Restore(state);
        }
        Point CodeCardLocation(Rectangle dot,Size size)
        {
            var bounds=Rectangle.Intersect(canvas,monitor);
            if(!bounds.Contains(dot.Location))bounds=canvas;
            int gap=U(10),w=size.Width,h=size.Height;
            var best=Point.Empty;
            int low=Int32.MaxValue;
            foreach(int y in new[]{dot.Bottom+gap,dot.Top-gap-h,dot.Top-h/2})
                foreach(int x in new[]{dot.Left-w/2,dot.Right+gap,dot.Left-w-gap}){
                    var box=new Rectangle(Bound(x,bounds.Left,bounds.Right-w),Bound(y,bounds.Top,bounds.Bottom-h),w,h);
                    int cost=box.IntersectsWith(bar) || box.IntersectsWith(pop)?1000:0;
                    foreach(var item in codes)if(box.IntersectsWith(CodeDot(item)))cost+=100;
                    foreach(var card in codeCards.Values)if(box.IntersectsWith(card.Bounds))cost+=10;
                    if(cost<low){low=cost;best=box.Location;}
                    if(cost==0)return best;
                }
            return best;
        }
        bool HoverCodeAt(Point p)
        {
            var code=CodeAt(p);
            if(HoverCode && code!=lastCode){
                lastCode=code;
                // Leave the card visible across the gap to its Copy button. A
                // dismissed card stays closed until the pointer re-enters.
                if(code!=null && !codeCards.ContainsKey(code)){
                    CloseCodeCards();
                    ShowCodeCard(code);
                }
            }
            return code!=null;
        }
        bool CodePointer(MouseEventArgs e)
        {
            var code=e.Button==MouseButtons.Left?CodeAt(e.Location):null;
            if(code==null){
                if(codeCards.Count==0)return false;
                CloseCodeCards();
                return !OverTool(e.Location) && e.Button!=MouseButtons.Middle;
            }
            EnableEditing();
            CodeResultDialog card;
            if(codeCards.TryGetValue(code,out card)){card.Dispose();return true;}
            ShowCodeCard(code);
            return true;
        }
        void ShowCodeCard(LocalCodeReader.Hit code)
        {
            var card=new CodeResultDialog(code.Value,Program.CopyText,code.Format){TopLevel=false};
            card.Location=CodeCardLocation(CodeDot(code),card.Size);
            codeCards.Add(code,card);
            card.Disposed+=delegate{codeCards.Remove(code);if(!disposing)Invalidate();};
            Controls.Add(card);card.Show();card.BringToFront();
            Invalidate();
        }
    }

    internal sealed class CodeResultDialog : SnapForm
    {
        readonly SnapUi u=new SnapUi(270,150);
        string note;
        internal CodeResultDialog(string value,Action<string> copy,string format="QR CODE")
        {
            Text=note=format;
            AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.Manual;
            FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=MinimizeBox=MaximizeBox=false;
            ClientSize=u.R(0,0,270,150).Size;
            BackColor=SnapUi.Surface;
            Controls.Add(new TextBox {
                ReadOnly=true,Multiline=true,WordWrap=true,BorderStyle=BorderStyle.None,
                ScrollBars=value.Length<=22 && value.IndexOfAny(new[]{'\r','\n'})<0?ScrollBars.None:ScrollBars.Vertical,
                Font=u.Normal,AccessibleName="识别内容",
                BackColor=SnapUi.Background,ForeColor=SnapUi.Ink,
                Text=value.Replace("\r\n","\n").Replace("\r","\n").Replace("\n","\r\n"),
                Bounds=u.R(16,43,238,46)
            });
            CancelButton=u.Button(this,"×","","normal",u.R(232,5,28,26),Close);
            ((Control)CancelButton).AccessibleName="关闭识别结果";
            AcceptButton=u.Button(this,"复制文本","copy","primary",u.R(10,106,250,34),delegate{
                try{copy(value);note="已复制到剪贴板";}
                catch(System.Runtime.InteropServices.ExternalException){note="剪贴板正忙，请再试一次";}
                Invalidate();
            });
            ActiveControl=(Control)AcceptButton;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            u.Text(e.Graphics,note,u.Strong,SnapUi.Ink,u.R(12,4,215,28));
            u.Box(e.Graphics,u.R(10,36,250,61),6,SnapUi.Background,SnapUi.Line);
            using(var pen=new Pen(SnapUi.Line))e.Graphics.DrawRectangle(pen,0,0,Width-1,Height-1);
        }
        protected override void Dispose(bool disposing){base.Dispose(disposing);if(disposing)u.Dispose();}
    }
}
