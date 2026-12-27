using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using ZXing;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        static void WaitForDots(EditorForm f)
        {
            var context=SynchronizationContext.Current;
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            while(f.codes==null && elapsed.ElapsedMilliseconds<7000){
                Application.DoEvents();
                SynchronizationContext.SetSynchronizationContext(context);
                Thread.Sleep(10);
            }
            if(f.codes==null)throw new InvalidOperationException("no automatic code scan after selection "+f.selection+", pending="+(f.codeRequest!=null));
        }
        internal static int TestCodeDots250()
        {
            int count=0;
            var qr=new BarcodeWriter{Format=BarcodeFormat.QR_CODE,Options=new ZXing.QrCode.QrCodeEncodingOptions{
                Width=210,Height=210,Margin=4,CharacterSet="UTF-8"}};
            var bars=new BarcodeWriter{Format=BarcodeFormat.CODE_128,Options=new ZXing.Common.EncodingOptions{
                Width=360,Height=90,Margin=22,PureBarcode=true}};
            const string label="重复标签 001";
            const string value="00102345670123";
            using(var page=new Bitmap(1160,770)){
                using(var g=Graphics.FromImage(page))
                using(var a=qr.Write(label))
                using(var b=bars.Write(value)){
                    g.Clear(Color.White);
                    g.DrawImageUnscaled(a,90,50);g.DrawImageUnscaled(a,860,50);
                    g.DrawImageUnscaled(b,100,350);g.DrawImageUnscaled(b,610,350);
                    g.DrawImageUnscaled(b,100,520);b.RotateFlip(RotateFlipType.Rotate90FlipNone);
                    g.DrawImageUnscaled(b,490,200);
                }
                var hits=LocalCodeReader.Scan(page,CancellationToken.None);
                RequireEditor(hits.Count==6 && hits.FindAll(h=>h.Value==label).Count==2 &&
                    hits.FindAll(h=>h.Value==value).Count==4,"duplicate payloads keep distinct dots",ref count);
                foreach(var p in new[]{new Point(195,155),new Point(965,155),new Point(280,395),
                    new Point(790,395),new Point(280,565),new Point(535,380)})
                    RequireEditor(hits.Exists(h=>Math.Abs(h.Center.X-p.X)<10 && Math.Abs(h.Center.Y-p.Y)<10),
                        "dot center "+p,ref count);
                bool cancelled=false;
                try{LocalCodeReader.Scan(page,new CancellationToken(true));}
                catch(OperationCanceledException){cancelled=true;}
                RequireEditor(cancelled,"cancel obsolete work",ref count);

                // Host the editor offscreen. Let the real UI timer, async decode and click handler run.
                using(var panel=new Panel{Size=page.Size})
                using(var f=new EditorForm(new Bitmap(page),new Rectangle(Point.Empty,page.Size),false)){
                    f.TopLevel=false;panel.Controls.Add(f);panel.CreateControl();f.Visible=true;f.CreateControl();
                    f.monitor=f.canvas=f.area;f.dpi=f.scale=1;
                    f.selection=new Rectangle(42,30,1070,610);f.LayoutTools();
                    RequireEditor(f.codeDelay!=null && f.codeDelay.Enabled,"debounce on finished selection",ref count);
                    WaitForDots(f);
                    RequireEditor(f.codes.Count==6 && f.codeArea==f.selection,"all dots within crop",ref count);
                    var hit=f.CodeAt(new Point(195,155));
                    RequireEditor(hit!=null && hit.Value==label,"selection offset applied to hit",ref count);
                    foreach(int x in new[]{195,965})f.OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,x,155,0));
                    RequireEditor(f.codeCards.Count==2 && f.drag==Drag.None,"separate code cards, no move",ref count);
                    var bounds=f.canvas;
                    foreach(var popup in f.codeCards.Values)
                        RequireEditor(bounds.Contains(popup.Bounds),"popups inside canvas",ref count);
                    using(var flat=f.FlattenSelection(true)){
                        bool same=true;
                        for(int y=0;y<flat.Height && same;y+=4)for(int x=0;x<flat.Width;x+=4)
                            if(flat.GetPixel(x,y)!=page.GetPixel(x+42,y+30)){same=false;break;}
                        RequireEditor(same,"no dots or cards in output",ref count);
                    }
                    var msg=new Message();
                    f.ProcessCmdKey(ref msg,Keys.Escape);
                    RequireEditor(!f.IsDisposed && f.codeCards.Count==0 && f.codes.Count==6,"escape dismisses cards",ref count);
                    f.scale=1.5f;f.origin=new PointF(-12,-10);
                    RequireEditor(f.CodeAt(new Point(281,223))==hit,"zoom and pan keep dots attached",ref count);
                    f.scale=1;f.origin=PointF.Empty;
                    f.selection=new Rectangle(60,40,300,250);f.LayoutTools();
                    RequireEditor(f.CodeAt(new Point(965,155))==null && f.codes==null,"old dots removed immediately",ref count);
                    f.ScanCodes(null,EventArgs.Empty);
                    f.selection=new Rectangle(840,35,270,245);f.LayoutTools();
                    WaitForDots(f);
                    RequireEditor(f.codes.Count==1 && f.CodeAt(new Point(965,155))!=null &&
                        f.CodeAt(new Point(195,155))==null,"late scan never overrides new selection",ref count);
                    f.Choose(Mode.Box);
                    RequireEditor(f.CodeAt(new Point(965,155))==null && f.codeCards.Count==0,"no interference with marks",ref count);
                }
            }
            using(var page=new Bitmap(800,280))
            using(var g=Graphics.FromImage(page)){
                var writer=new BarcodeWriter{Format=BarcodeFormat.DATA_MATRIX,
                    Options=new ZXing.Common.EncodingOptions{Width=150,Height=150}};
                using(var tile=writer.Write("ABC123")){
                    g.Clear(Color.White);g.DrawImageUnscaled(tile,30,40);g.DrawImageUnscaled(tile,580,40);
                }
                var repeated=LocalCodeReader.Scan(page,CancellationToken.None);
                RequireEditor(repeated.Count==2 && repeated.TrueForAll(h=>h.Value=="ABC123"),
                    "separate identical matrix labels",ref count);
            }
            return count;
        }
    }
}
