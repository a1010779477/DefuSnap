using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using System.Reflection;
using System.Collections.Generic;

namespace DefuSnap
{
    internal static class TestPinStack
    {
        static int checks;
        static void Check(bool ok,string name)
        {
            if(!ok)throw new InvalidOperationException("Pin stack: "+name);
            checks++;
        }

        static void TextAndInk()
        {
            // Exercise the same source-pixel hit tests with a reduced pin and
            // opposite contrast. No OCR process, screen capture or clipboard.
            foreach(bool dark in new[]{false,true})
            using(var b=new Bitmap(320,96)){
                using(var g=Graphics.FromImage(b))
                using(var font=new Font("Microsoft YaHei UI",22,GraphicsUnit.Pixel)){
                    g.Clear(dark?Color.FromArgb(32,32,32):Color.White);
                    g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    g.DrawString("图片文字识别",font,dark?Brushes.White:Brushes.Black,4,15);
                }
                var map=new PinWordMap(b,new Size(640,192));
                Check(map.At(new Point(42,150))==null && map.At(new Point(510,56))==null,"drag blank gap");
                var line=map.At(new Point(122,56));
                Check(line!=null && line.Bounds.Contains(122,56),"first hit detects text");
                int start=line.Bounds.Left+line.Bounds.Width*5/12,end=line.Bounds.Left+line.Bounds.Width*7/12;
                var before=line.Span(start,end);
                Check(before.Width<line.Bounds.Width*.6 && before.Width>0,"joined glyphs first drag");
                line.Recognized("图片文字识别");
                var few=line.Span(start,end);
                Check(line.Within(few)=="文字" && few==line.Span(end,start),"snap and reverse selection");
                Check(line.Within(line.Span(-99,999))=="图片文字识别","drag past bounds");
                Check(line.Within(Rectangle.Inflate(few,0,5))==null,"multi-row uses exact crop");
                line.Recognized("");
                Check(line.Empty,"dismiss false positive");
            }
            var screen=new Rectangle(-1440,-180,1440,864);
            var bar=new Size(470,46);
            foreach(bool above in new[]{true,false})
                foreach(var rect in new[]{new Rectangle(-3,-180,3,7),new Rectangle(-1440,675,12,8),
                    new Rectangle(-780,208,120,30),new Rectangle(-2700,-800,3500,1800)}){
                    var placed=new Rectangle(PinWindow.ToolPosition(rect,screen,bar,3,above),bar);
                    Check(screen.Contains(placed),"toolbar on monitor");
                    if(rect.Height<100)Check(!rect.IntersectsWith(placed),"toolbar avoids selection");
                }

            string file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"pin-"+Guid.NewGuid().ToString("N")+".ini");
            try{
                var styles=new PinInkBook(file);
                using(var b=new Bitmap(120,76))
                using(var page=new PinnedPage(14,b,"pin-source.png")){
                    page.RemapHistory(new Dictionary<string,string>{{"pin-source.png","moved.png"}});
                    int index=0;
                    foreach(string kind in new[]{"wave","under","strike","marker"}){
                        var area=new Rectangle(8,14,85,22);
                        var stamp=styles.Create(kind,area);
                        page.Stamp(stamp);
                        var tuned=styles.Create(kind,area);
                        tuned.Size=PinInkBook.Widths[index];tuned.Color=Color.FromArgb(3,15+index,230);
                        page.Stamp(tuned,true);
                        styles.Remember(tuned);
                        bool blue=false;
                        using(var section=page.ReadArea(area))
                            for(int y=0;y<section.Height;y++){
                                var c=section.GetPixel(30,y);
                                if(c.B>c.R+12)blue=true;
                            }
                        Check(blue && page.HistoryPath==null,"changed stroke visible "+kind);
                        page.Stamp(null);
                        Check(!page.HasStamps && page.HistoryPath=="moved.png","one undo per mark");
                        index++;
                    }
                }
                var loaded=new PinInkBook(file);
                int n=0;
                foreach(string kind in new[]{"wave","under","strike","marker"}){
                    var stamp=loaded.Create(kind,Rectangle.Empty);
                    Check(stamp.Size==PinInkBook.Widths[n] && stamp.Color.ToArgb()==Color.FromArgb(3,15+n,230).ToArgb(),
                        "remember width and color "+kind);
                    n++;
                }
            }finally{
                if(File.Exists(file))File.Delete(file);
                if(File.Exists(file+".new"))File.Delete(file+".new");
            }
        }

        static void PlainTextCards()
        {
            const string text="  原文 O0，A\tB\r\n第二行  ";
            using(var shelf=new PinShelf()){
                shelf.Suspended=true;
                shelf.RackEnabled=true;
                shelf.SetDefaults(true,true);
                shelf.Add(new Bitmap(192,80),plainText:text);
                var card=shelf.Pages[0];
                Check(shelf.Floating(card) && card.HistoryPath==null,"text card goes to desktop without history");
                Check(card.PlainText==text,"original text preserves whitespace and punctuation");
                using(var pixels=card.Read(Size.Empty))
                using(var copy=new PinnedPage(501,pixels))
                    Check(copy.PlainText==null,"image round trip carries no original text");
                card.Stamp(new PinStamp{Kind="marker",Area=new Rectangle(4,4,42,17)});
                Check(card.PlainText==null,"first mark removes original");
                card.Stamp(null);
                Check(!card.HasStamps && card.PlainText==null,"undo does not restore original");
                shelf.Add(new Bitmap(192,80),plainText:text);
                var old=shelf.Pages[0];
                shelf.Replace(old.Id,new Bitmap(192,80));
                Check(old.PlainText==null && shelf.Pages[0].PlainText==null,"edits replace same-size card without original");
                shelf.Add(new Bitmap(50,30),historyPath:"example.png",plainText:text);
                Check(shelf.Pages[0].PlainText==null,"history image cannot claim clipboard text");
                shelf.Add(new Bitmap(160,50),plainText:text);
                var closed=shelf.Pages[0];
                shelf.Remove(closed);
                Check(closed.PlainText==null,"closing card releases original");
            }
        }

        static void Transparency()
        {
            using(var shelf=new PinShelf()){
                shelf.Suspended=true;
                Check(shelf.PinTransparency==0 && shelf.PinAlpha==255,"desktop pins opaque by default");
                var photo=new Bitmap(90,48);
                photo.SetPixel(17,20,Color.MediumPurple);
                shelf.Add(photo);
                var first=shelf.Pages[0];
                shelf.PinTransparency=50;
                Check(shelf.PinAlpha==128,"half transparent");
                shelf.Add(new Bitmap(70,32),plainText:"test");
                var card=shelf.Pages[0];
                shelf.PinTransparency=120;
                Check(shelf.PinTransparency==100 && shelf.PinAlpha==0,"fully transparent upper bound");
                Check(shelf.Floating(first) && shelf.Floating(card) && card.PlainText=="test","retains photo and text card");
                using(var full=first.Read(Size.Empty))
                    Check(full.GetPixel(17,20).ToArgb()==Color.MediumPurple.ToArgb(),"opacity never changes image export");
                shelf.PinTransparency=-12;
                Check(shelf.PinTransparency==0 && shelf.PinAlpha==255,"restore opacity lower bound");
            }
        }

        internal static int Run()
        {
            checks=0;
            TextAndInk();
            PlainTextCards();
            Transparency();
            var monitor=new Rectangle(-1920,-180,1920,1080);
            var size=new Size(320,120);
            const string device=@"\\.\DISPLAY2";
            Check(!PinPosition.Default.IsSet,"initial state");
            Check(PinPosition.Default.Place(size,monitor)==new Rectangle(-320,-180,320,120),
                "default uses the monitor's top right");

            // Right edge zero is a valid desktop coordinate, not an unset sentinel.
            var zero=PinPosition.Remember(new Rectangle(-320,0,320,120),monitor,device);
            Check(zero.IsSet && zero.Place(size,monitor)==new Rectangle(-320,0,320,120),"zero anchor");
            var original=new Rectangle(-367,-118,320,120);
            var saved=PinPosition.Remember(original,monitor,device);
            Check(saved.IsSet && saved.Device==device,"remember monitor");
            Check(saved.Place(size,monitor)==original,"restore exact image bounds");
            var restored=PinPosition.Decode(saved.Encode());
            Check(restored.IsSet && restored.Device==device,"round trip");
            foreach(var pixels in new[]{new Size(1,1),size,new Size(705,230),new Size(4000,5000)}){
                var r=restored.Place(pixels,monitor);
                Check(r.Size==pixels,"no resizing "+pixels);
                Check(r.Right==original.Right && r.Top==original.Top,"shared top right "+pixels);
            }

            var moved=new Rectangle(180,42,1280,720);
            var adjusted=restored.Place(size,moved);
            Check(adjusted==new Rectangle(moved.Right-47-size.Width,moved.Top+62,size.Width,size.Height),
                "preserve margins when the monitor moves or changes resolution");
            var tiny=new Rectangle(-43,200,32,29);
            var clipped=restored.Place(size,tiny);
            Check(clipped.Size==size && tiny.Contains(clipped.Right-1,clipped.Top),
                "top right remains reachable when both margins exceed the screen");
            Check(restored.Place(size,monitor)==original,"temporary clamping preserves saved margins");
            foreach(string raw in new[]{null,"","broken","999999999999999999999,invalid",PinPosition.Default.Encode()}){
                var fallback=PinPosition.Decode(raw);
                Check(!fallback.IsSet && fallback.Place(size,moved)==PinPosition.Default.Place(size,moved),
                    "invalid or cleared settings reset to default");
            }
            // Keep the windows hidden. Exercise the real capture, replace and drag routes.
            using(var shelf=new PinShelf()){
                shelf.Suspended=true;
                var windows=(Dictionary<int,PinWindow>)typeof(PinShelf).GetField("windows",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(shelf);
                var work=Screen.PrimaryScreen.WorkingArea;
                var where=new Rectangle(work.Right-151,work.Top+63,111,47);
                shelf.Add(new Bitmap(where.Width,where.Height),where);
                var first=windows[shelf.Pages[0].Id];
                Check(first.ImageBounds==where,"disabled preserves source rectangle");
                shelf.RememberDrop(where,false);
                Check(!shelf.Landing.IsSet,"disabled ignores drags");
                shelf.StackPins=true;
                shelf.RememberDrop(where,false);
                var shifted=where;shifted.Offset(-47,22);
                shelf.RememberDrop(shifted,false);
                Check(shelf.Landing.OnDesktop(size).Right==where.Right,"later drags do not reset");
                shelf.Add(new Bitmap(179,69),new Rectangle(0,0,179,69));
                var second=windows[shelf.Pages[0].Id];
                Check(second.ImageBounds==new Rectangle(where.Right-179,where.Top,179,69),"second pins to exact corner");
                shelf.Add(new Bitmap(36,82),new Rectangle(10,10,36,82),null,false,true);
                var quick=windows[shelf.Pages[0].Id];
                Check(quick.ImageBounds==new Rectangle(where.Right-36,where.Top,36,82),"quick capture with different size");
                shelf.RememberDrop(shifted,true);
                shelf.Replace(shelf.Pages[0].Id,new Bitmap(36,82));
                Check(quick.ImageBounds.Right==where.Right && first.ImageBounds==where,"reset leaves previous pins and edits alone");
                shelf.Add(new Bitmap(72,46),new Rectangle(10,10,72,46));
                Check(windows[shelf.Pages[0].Id].ImageBounds==new Rectangle(shifted.Right-72,shifted.Top,72,46),"explicit reset only affects future pins");
                shelf.Landing=PinPosition.Remember(original,monitor,"disconnected-monitor-1234");
                var fallback=shelf.Landing.OnDesktop(size);
                Check(fallback==PinPosition.Default.Place(size,work) && shelf.Landing.IsSet,"monitor fallback without forgetting");
                shelf.StackPins=false;
                shelf.Add(new Bitmap(179,69),new Rectangle(work.Left,work.Top,179,69));
                Check(windows[shelf.Pages[0].Id].ImageBounds.Location==work.Location,"turn off restores original placement");
            }
            return checks;
        }
    }
}
