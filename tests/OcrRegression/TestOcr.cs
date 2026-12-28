using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Threading;
namespace DefuSnap
{
    // Diagnostic reports are unnecessary for this in-process test. The native
    // sessions and network weights are the same ones shipped with the app.
    static class OcrWorker {internal static void Stage(int stage){}}
    static class ModelBundle {internal static string Prepare(){return AppDomain.CurrentDomain.BaseDirectory;}}

    static class OcrRegression
    {
        static Bitmap Fixture(string[] rows,int width,int height,int size,bool lines,bool dark,int gridLevel,bool shaded=false)
        {
            int count=rows[0].Split('|').Length;
            var sheet=new Bitmap(count*width+1,rows.Length*height+1+(shaded?8:0),PixelFormat.Format32bppArgb);
            using(var g=Graphics.FromImage(sheet))
            using(var font=new Font("Microsoft YaHei UI",size,GraphicsUnit.Pixel))
            using(var pen=new Pen(dark?Color.FromArgb(79,79,79):Color.FromArgb(gridLevel,gridLevel,gridLevel)))
            using(var format=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap}){
                g.Clear(dark?Color.FromArgb(30,30,30):Color.White);
                g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                if(shaded){
                    // Slight variations in a scaled blue selection. No single
                    // shade occupies a third of the background.
                    for(int y=0;y<height;y++){
                        int v=y%7;
                        using(var stripe=new Pen(Color.FromArgb(74+v,126+v,179+v)))
                            g.DrawLine(stripe,0,y,sheet.Width-1,y);
                    }
                }
                if(lines){
                    for(int i=0;i<=count;i++)g.DrawLine(pen,i*width,0,i*width,rows.Length*height);
                    for(int i=0;i<=rows.Length;i++)g.DrawLine(pen,0,i*height,count*width,i*height);
                }
                for(int y=0;y<rows.Length;y++){
                    string[] values=rows[y].Split('|');
                    for(int x=0;x<values.Length;x++){
                        format.Alignment=shaded && y>0 && x>=2?StringAlignment.Far:StringAlignment.Center;
                        g.DrawString(values[x],font,dark || shaded && y==0?Brushes.White:Brushes.Black,new RectangleF(x*width+3,y*height,width-6,height),format);
                    }
                }
                if(shaded){
                    // Simulate the alternating light and dark edge of a
                    // repeated glyph in one column, away from the real rule.
                    for(int y=height;y<rows.Length*height;y++)
                        if(y%height!=0)sheet.SetPixel(2*width+12+y%2,y,Color.FromArgb(237,237,237));
                }
            }
            return sheet;
        }
        static void Verify(string name,string[] rows,int width,int height,int font,bool lines=true,bool dark=false,int runs=1,int gridLevel=212,bool shaded=false)
        {
            using(var image=Fixture(rows,width,height,font,lines,dark,gridLevel,shaded)){
                string expected=String.Join(Environment.NewLine,rows);
                var timer=Stopwatch.StartNew();
                for(int n=0;n<runs;n++){
                    var layout=n==0?new OcrLayout():null;
                    string actual=TextEngine.Recognize(image,CancellationToken.None,layout).Replace('\t','|');
                    if(actual!=expected)throw new InvalidOperationException(name+"\r\nExpected "+expected+"\r\nGot "+actual);
                    if(layout!=null){
                        int k=0;
                        for(int i=0;i<expected.Length;i++){
                            if("|\r\n".IndexOf(expected[i])>=0)continue;
                            var glyph=layout.Glyphs[k++];
                            var before=expected.Substring(0,i);
                            int row=before.Split('\n').Length-1;
                            int column=before.Substring(before.LastIndexOf('\n')+1).Split('|').Length-1;
                            if(glyph.Offset!=i || glyph.Box.Width<=0 || !new RectangleF(column*width,row*height,width,height)
                                .Contains(glyph.Box.X+glyph.Box.Width/2,glyph.Box.Y+glyph.Box.Height/2))
                                throw new InvalidOperationException(name+" wrong source cell at "+i);
                        }
                        if(k!=layout.Glyphs.Count)throw new InvalidOperationException(name+" incorrect glyph count");
                    }
                }
                Console.WriteLine("{0,-19} {1,6:F1} ms  ({2} run(s))",name,timer.Elapsed.TotalMilliseconds/runs,runs);
            }
        }
        static void Symbols(string face,string value,bool expectReview=false)
        {
            using(var font=new Font(face,32,GraphicsUnit.Pixel))
            using(var format=StringFormat.GenericTypographic){
                SizeF size;
                using(var measure=new Bitmap(1,1))
                using(var g=Graphics.FromImage(measure)){
                    g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                    size=g.MeasureString(value,font,PointF.Empty,format);
                }
                using(var b=new Bitmap((int)Math.Ceiling(size.Width)+32,(int)Math.Ceiling(size.Height)+24)){
                    using(var g=Graphics.FromImage(b)){
                        g.Clear(Color.White);
                        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                        g.DrawString(value,font,Brushes.Black,new PointF(16,12),format);
                    }
                    var layout=new OcrLayout();
                    var actual=TextEngine.Recognize(b,CancellationToken.None,layout);
                    var direct=TextEngine.Recognize(b,CancellationToken.None);
                    if(actual!=value || direct!=actual || layout.Glyphs.Count!=value.Length)
                        throw new InvalidOperationException(face+" expected "+value+" got "+actual+" / "+direct);
                    for(int i=0;i<value.Length;i++){
                        var mark=layout.Glyphs[i];
                        if(mark.Offset!=i || mark.Box.Width<=0 || mark.Box.X<0 || mark.Box.Right>b.Width+.01 ||
                           (expectReview && !mark.Uncertain))
                            throw new InvalidOperationException("Glyph position or review flag "+face+" "+value);
                    }
                    Console.WriteLine("symbols {0} {1} OK",face,value);
                }
            }
        }
        static int Main()
        {
            try{
                Console.WriteLine("OCR "+(Environment.Is64BitProcess?"x64":"x86")+" / synthetic pixels in memory");
                var single=new[]{"启动测试"};
                var marks=new[]{"姓名|一月|二月|三月","小明|98|90|76","小红|100|85|96","小李|87|97|100"};
                var mixed=new[]{"一|二|三|四|五|六","A|B|C|D|E|F","1|2|3|4|5|6"};
                Verify("first line",single,116,35,21,false);
                Verify("repeat",single,116,35,21,false,false,5);
                Verify("one row",new[]{"甲|乙|丙|丁|戊|己"},94,26,14);
                Verify("mixed 3 x 6",mixed,94,26,14);
                Verify("regular 4 x 4",marks,94,26,14);
                Verify("dark",marks,94,26,14,true,true);
                Verify("hidden grid",marks,94,26,14,false);
                Verify("empty cell",new[]{"6|0|8|2|3||4|5"},82,23,13);
                Verify("faint Excel grid",new[]{"|一月||三月","小明|||76","|||","小李|87||"},94,26,14,true,false,1,243);
                Verify("subjects",new[]{"物理|化学|语文|数学|英语|综合","105|78|127|108|124|198","89|97|114|120|132|215"},128,38,20);
                Verify("shaded amounts",new[]{"项目|编号|金额|占比|区域","文具|001|1356.24|25.5%|东区",
                    "||||","图书|002|3962.98|74.5%|西区","合计||5319.22||"},116,32,18,shaded:true);
                var classes=new string[16];
                classes[0]="姓名|班级|语文|数学";
                for(int i=1;i<classes.Length;i++)
                    classes[i]=(char)('A'+i-1)+"|高二(3)班|"+(80+i)+"|"+(i%2);
                Verify("repeated labels",classes,114,30,17,shaded:true);
                Symbols("Segoe UI","I",true);
                Symbols("Segoe UI","I1lI1l");
                Symbols("Calibri","Il1 l1I 1Il");
                Symbols("Consolas","A1IlO0B8S5");
                Symbols("Arial","AB11080");
                Symbols("Arial","0000");
                Symbols("Consolas","school");
                using(var line=Fixture(new[]{"更多应用"},168,44,36,false,false,0))
                using(var magnified=new Bitmap(line,1176,308)) {
                    foreach(var sample in new[]{line,magnified}){
                        string text=TextEngine.Recognize(sample,CancellationToken.None,null,true);
                        if(text!="更多应用")throw new InvalidOperationException("Repair line "+sample.Width+" read "+text);
                        Console.WriteLine("repair line {0} px  OK",sample.Width);
                    }
                }
                return 0;
            }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        }
    }
}
