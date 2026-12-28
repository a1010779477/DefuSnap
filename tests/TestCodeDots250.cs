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
            var options=new string[23];
            RequireEditor(!SnapContext.ReadHoverCode(new string[22]) && !SnapContext.ReadHoverCode(options),
                "legacy settings and first install require click",ref count);
            options[22]="1";
            RequireEditor(SnapContext.ReadHoverCode(options),"hover opt-in survives restart",ref count);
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
                    f.OnMouseMove(new MouseEventArgs(MouseButtons.None,0,195,155,0));
                    RequireEditor(f.codeCards.Count==0,"hover remains opt-in",ref count);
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
                    f.HoverCode=true;
                    f.OnMouseMove(new MouseEventArgs(MouseButtons.None,0,195,155,0));
                    RequireEditor(f.codeCards.Count==1 && f.codeCards.ContainsKey(hit),"hover opens matching card",ref count);
                    var first=f.codeCards[hit];
                    f.OnMouseMove(new MouseEventArgs(MouseButtons.None,0,195,176,0));
                    RequireEditor(!first.IsDisposed && first.Visible,"crossing the gap to Copy keeps card",ref count);
                    f.OnMouseMove(new MouseEventArgs(MouseButtons.None,0,965,155,0));
                    RequireEditor(first.IsDisposed && f.codeCards.Count==1 && f.codeCards.ContainsKey(f.CodeAt(new Point(965,155))),
                        "hover switches duplicate labels by position",ref count);
                    f.ProcessCmdKey(ref msg,Keys.Escape);
                    f.OnMouseMove(new MouseEventArgs(MouseButtons.None,0,966,155,0));
                    RequireEditor(f.codeCards.Count==0,"dismissed hover card stays closed until reentry",ref count);
                    f.HoverCode=false;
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
            // One and two pixels per module, a tinted background and very little
            // contrast. The surrounding white page must not set the threshold.
            foreach(int size in new[]{33,50,66}){
                const string payload="concentrate on QR";
                var tiny=new BarcodeWriter{Format=BarcodeFormat.QR_CODE,Options=new ZXing.QrCode.QrCodeEncodingOptions{
                    Width=size,Height=size,Margin=0,CharacterSet="UTF-8"}};
                using(var page=new Bitmap(320,175)){
                    using(var g=Graphics.FromImage(page))
                    using(var tile=tiny.Write(payload)){
                        g.Clear(Color.White);
                        for(int y=0;y<size;y++)for(int x=0;x<size;x++){
                            int v=tile.GetPixel(x,y).R<128?168:186;
                            tile.SetPixel(x,y,Color.FromArgb(v,v,v));
                        }
                        g.DrawImageUnscaled(tile,123,43);
                    }
                    var hits=LocalCodeReader.Scan(page,CancellationToken.None);
                    RequireEditor(hits.Count==1 && hits[0].Value==payload &&
                        Math.Abs(hits[0].Center.X-123-size/2)<3 && Math.Abs(hits[0].Center.Y-43-size/2)<3,
                        "tiny low-contrast QR center "+size,ref count);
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
            // A few scan lines through adjacent glyphs can decode as a
            // check-digit-valid UPC-E. Repeated decoding must be spatial.
            var retail=new BarcodeWriter{Format=BarcodeFormat.UPC_E,Options=new ZXing.Common.EncodingOptions{
                Width=185,Height=50,Margin=16,PureBarcode=true}};
            using(var labelImage=retail.Write("19356761"))
            using(var page=new Bitmap(664,444))
            using(var font=new Font("Microsoft YaHei UI",27,GraphicsUnit.Pixel)){
                foreach(int height in new[]{0,1,3,4,35}){
                    using(var g=Graphics.FromImage(page)){
                        g.Clear(Color.White);
                        g.DrawString("物流服务",font,Brushes.Black,20,35);
                        g.DrawString("售后保障",font,Brushes.Black,20,250);
                        g.DrawString("常规软件一经购买永久使用权限，终身售后技术",font,Brushes.DimGray,8,310);
                        g.DrawString("支持，非标准制软件另议。",font,Brushes.DimGray,140,388);
                        if(height!=0)g.DrawImage(labelImage,new Rectangle(262,375,185,height),
                            new Rectangle(0,6,185,height),GraphicsUnit.Pixel);
                    }
                    for(int turn=0;turn<2;turn++){
                        var hits=LocalCodeReader.Scan(page,CancellationToken.None);
                        RequireEditor(height<5?hits.Count==0:hits.Count==1 &&
                            hits[0].Format=="UPC E" && hits[0].Value=="19356761",
                            "text and stripe validation "+height+" rotated "+turn,ref count);
                        page.RotateFlip(turn==0?RotateFlipType.Rotate90FlipNone:RotateFlipType.Rotate270FlipNone);
                    }
                }
            }
            return count;
        }
    }
}
