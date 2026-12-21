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
        static Bitmap Fixture(string[] rows,int width,int height,int size,bool lines,bool dark)
        {
            int count=rows[0].Split('|').Length;
            var sheet=new Bitmap(count*width+1,rows.Length*height+1,PixelFormat.Format32bppArgb);
            using(var g=Graphics.FromImage(sheet))
            using(var font=new Font("Microsoft YaHei UI",size,GraphicsUnit.Pixel))
            using(var pen=new Pen(dark?Color.FromArgb(79,79,79):Color.FromArgb(212,212,212)))
            using(var format=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap}){
                g.Clear(dark?Color.FromArgb(30,30,30):Color.White);
                g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                if(lines){
                    for(int i=0;i<=count;i++)g.DrawLine(pen,i*width,0,i*width,rows.Length*height);
                    for(int i=0;i<=rows.Length;i++)g.DrawLine(pen,0,i*height,count*width,i*height);
                }
                for(int y=0;y<rows.Length;y++){
                    string[] values=rows[y].Split('|');
                    for(int x=0;x<values.Length;x++)
                        g.DrawString(values[x],font,dark?Brushes.White:Brushes.Black,new RectangleF(x*width+3,y*height,width-6,height),format);
                }
            }
            return sheet;
        }
        static void Verify(string name,string[] rows,int width,int height,int font,bool lines=true,bool dark=false,int runs=1)
        {
            using(var image=Fixture(rows,width,height,font,lines,dark)){
                string expected=String.Join(Environment.NewLine,rows);
                var timer=Stopwatch.StartNew();
                for(int n=0;n<runs;n++){
                    string actual=TextEngine.Recognize(image,CancellationToken.None).Replace('\t','|');
                    if(actual!=expected)throw new InvalidOperationException(name+"\r\nExpected "+expected+"\r\nGot "+actual);
                }
                Console.WriteLine("{0,-19} {1,6:F1} ms  ({2} run(s))",name,timer.Elapsed.TotalMilliseconds/runs,runs);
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
                Verify("subjects",new[]{"物理|化学|语文|数学|英语|综合","105|78|127|108|124|198","89|97|114|120|132|215"},128,38,20);
                return 0;
            }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        }
    }
}
