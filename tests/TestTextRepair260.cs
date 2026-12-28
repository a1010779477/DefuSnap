using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace DefuSnap
{
    internal static class TestTextRepair260
    {
        static void Check(bool value,string title,ref int n)
        {
            if(!value)throw new InvalidOperationException("Repair 260: "+title);
            n++;
        }

        static void Loop(ref int n)
        {
            var loop=new[]{new Point(0,0),new Point(134,0),new Point(134,24),
                new Point(89,24),new Point(89,73),new Point(0,73)};
            using(var a=new Bitmap(134,73))
            using(var b=new Bitmap(134,73)){
                foreach(var source in new[]{a,b})
                using(var g=Graphics.FromImage(source))
                using(var font=new Font("Microsoft YaHei UI",36,GraphicsUnit.Pixel)){
                    g.Clear(Color.FromArgb(38,120,225));
                    g.DrawString("原字",font,Brushes.White,5,10,StringFormat.GenericTypographic);
                    if(source==b)g.FillRectangle(Brushes.Red,90,25,44,48);
                }
                var area=new Rectangle(Point.Empty,a.Size);
                using(var ta=new TextRepair.Template(a,area,loop))
                using(var tb=new TextRepair.Template(b,area,loop))
                using(var sa=ta.RecognitionSample(a,null))
                using(var sb=tb.RecognitionSample(b,null)){
                    Check(ta.Ink==tb.Ink && ta.Ink.R>245 && sa.Size==sb.Size,"loop ignores distracting colour",ref n);
                    for(int y=0;y<sa.Height;y++)for(int x=0;x<sa.Width;x++)
                        if(sa.GetPixel(x,y)!=sb.GetPixel(x,y))throw new Exception("unselected pixel leaked into OCR");
                    n++;
                    tb.SetOriginalText("原字");
                    foreach(string text in new[]{"","新文字"}){
                        using(var patch=tb.Render(text,null,null,0,null,null,0,b)){
                            Check(patch.GetPixel(95,34)==b.GetPixel(95,34),"unchanged preview outside concavity",ref n);
                            using(var flat=(Bitmap)b.Clone()){
                                using(var g=Graphics.FromImage(flat))g.DrawImageUnscaled(patch,0,0);
                                int diff=0;
                                for(int y=0;y<b.Height;y++)for(int x=0;x<b.Width;x++){
                                    if(flat.GetPixel(x,y)==b.GetPixel(x,y))continue;
                                    if(x>=89 && y>=24)throw new Exception("lasso changed unselected pixels");
                                    diff++;
                                }
                                Check(diff>150,"selection edited",ref n);
                            }
                        }
                    }
                }
            }
        }

        static void Tilt(int degrees,ref int n)
        {
            var gold=Color.FromArgb(242,170,26);
            using(var b=new Bitmap(182,102)){
                using(var g=Graphics.FromImage(b))
                using(var f=new FontFamily("Microsoft YaHei UI"))
                using(var face=new SolidBrush(gold))
                using(var edge=new Pen(gold,2){LineJoin=LineJoin.Round})
                using(var path=new GraphicsPath(FillMode.Winding)){
                    g.Clear(Color.FromArgb(250,243,227));
                    g.FillRectangle(Brushes.OrangeRed,7,1,145,4);
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    path.AddString("今天",f,(int)FontStyle.Bold,73,Point.Empty,StringFormat.GenericTypographic);
                    var r=path.GetBounds();
                    g.TranslateTransform(91,51);g.RotateTransform(degrees);
                    g.TranslateTransform(-r.Left-r.Width/2,-r.Top-r.Height/2);
                    g.FillPath(face,path);g.DrawPath(edge,path);
                }
                using(var template=new TextRepair.Template(b,new Rectangle(Point.Empty,b.Size))){
                    Check(template.Ink.ToArgb()==gold.ToArgb(),"target ink wins over contrast stripe "+template.Ink,ref n);
                    template.SetOriginalText("今天");
                    using(var patch=template.Render("明天",null,null,0,null,null,0,b)){
                        int l=0,r=0,area=0,kept=0;
                        long yl=0,yr=0;
                        for(int y=0;y<b.Height;y++)for(int x=0;x<b.Width;x++){
                            var actual=patch.GetPixel(x,y);
                            if(y<5 && actual!=b.GetPixel(x,y))throw new Exception("rule damaged");
                            if(x>=99 && actual!=b.GetPixel(x,y))throw new Exception("second character modified");
                            if(actual.ToArgb()!=gold.ToArgb())continue;
                            if(x<90)area++;else kept++;
                            if(x>=28 && x<41){l++;yl+=y;}
                            if(x>=64 && x<76){r++;yr+=y;}
                        }
                        Check(kept>1200 && area>1600 && l>0 && r>0,"bold ink and unchanged suffix "+area+"/"+kept,ref n);
                        double delta=(double)yr/r-(double)yl/l;
                        Check(Math.Sign(degrees)*delta>1,"rotation preserved "+degrees+" / "+delta,ref n);
                    }
                }
            }
        }

        static Rectangle VisibleInk(Bitmap image,int start,int end)
        {
            int l=end,t=image.Height,r=start,b=0;
            for(int y=0;y<image.Height;y++)for(int x=start;x<end;x++){
                if(image.GetPixel(x,y).R>=128)continue;
                l=Math.Min(l,x);t=Math.Min(t,y);r=Math.Max(r,x+1);b=Math.Max(b,y+1);
            }
            return r>l?Rectangle.FromLTRB(l,t,r,b):Rectangle.Empty;
        }

        static void LevelText(int size,ref int n)
        {
            int mid=size+6;
            using(var image=new Bitmap(mid*2+1,size+13)){
                using(var g=Graphics.FromImage(image))
                using(var family=new FontFamily("Microsoft YaHei UI"))
                using(var path=new GraphicsPath()){
                    g.Clear(Color.FromArgb(244,244,244));
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    path.AddString("我无",family,(int)FontStyle.Regular,size,new PointF(6,1),StringFormat.GenericTypographic);
                    g.FillPath(Brushes.Black,path);
                }
                Rectangle a=VisibleInk(image,0,mid),b=VisibleInk(image,mid,image.Width);
                Rectangle original=Rectangle.Union(a,b);
                using(var template=new TextRepair.Template(image,new Rectangle(Point.Empty,image.Size))){
                    foreach(bool known in new[]{false,true}){
                        if(known)template.SetOriginalText("我无");
                        using(var patch=template.Render("哈哈",null,null,0,null,null,0,image)){
                            Rectangle left=VisibleInk(patch,0,mid),right=VisibleInk(patch,mid,image.Width);
                            Rectangle result=Rectangle.Union(left,right);
                            string detail=size+" known="+known+" "+original+" -> "+left+", "+right;
                            Check(Math.Abs(result.Top-original.Top)<=1 && Math.Abs(result.Bottom-original.Bottom)<=1 &&
                                Math.Abs(result.Height-original.Height)<=1,"line height "+detail,ref n);
                            Check(Math.Abs(left.Width-right.Width)<=1 && Math.Abs(left.Height-right.Height)<=1 &&
                                Math.Abs(result.Width-original.Width)<=2 && Math.Abs(right.X-left.X-size)<=1,
                                "shared character size and pitch "+detail,ref n);
                        }
                    }
                    using(var smaller=template.Render("哈哈",null,null,12,null))
                        Check(VisibleInk(smaller,0,image.Width).Height<original.Height-4,"manual size still wins",ref n);
                    using(var partial=template.Render("哈无",null,null,0,null,null,0,image)){
                        for(int y=0;y<image.Height;y++)for(int x=mid+1;x<image.Width;x++)
                            if(partial.GetPixel(x,y)!=image.GetPixel(x,y))throw new Exception("unchanged suffix moved");
                        n++;
                    }
                }
            }
        }

        static void SplitRadicals(ref int n)
        {
            // The dark centres of the first two characters can be regrouped
            // incorrectly as three. Their softer edges still form five cells.
            int[] starts={8,37,66,94,122},widths={26,26,25,25,25};
            using(var image=new Bitmap(155,42)){
                using(var g=Graphics.FromImage(image)){
                    g.Clear(Color.White);
                    for(int i=0;i<starts.Length;i++)
                        g.FillRectangle(Brushes.DimGray,starts[i],19,widths[i],1);
                    int[] cores={9,17,29,5,37,6,47,15,66,24,94,22,122,22};
                    for(int i=0;i<cores.Length;i+=2){
                        g.FillRectangle(Brushes.Black,cores[i],8,cores[i+1],1);
                        g.FillRectangle(Brushes.Black,cores[i],33,cores[i+1],1);
                        g.FillRectangle(Brushes.Black,cores[i],8,1,26);
                    }
                }
                using(var template=new TextRepair.Template(image,new Rectangle(Point.Empty,image.Size))){
                    foreach(bool known in new[]{false,true}){
                        if(known)template.SetOriginalText("你修下看看");
                        using(var result=template.Render("群主真牛逼",null,null,0,null,null,0,image)){
                            var line=VisibleInk(result,0,image.Width);
                            Check(Math.Abs(line.Left-8)<=1 && Math.Abs(line.Right-147)<=1 && Math.Abs(line.Height-26)<=1,
                                "five visible characters retain the row extent "+line,ref n);
                            int last=0;
                            for(int i=0;i<starts.Length;i++){
                                var r=VisibleInk(result,starts[i]-1,starts[i]+widths[i]+1);
                                Check(r.Left>last && Math.Abs(r.Left+r.Right-2*starts[i]-widths[i])<=2 &&
                                    r.Width>=23 && r.Height>=22,"character pitch "+i+" "+r,ref n);
                                last=r.Right;
                            }
                        }
                    }
                    using(var result=template.Render("你修新内容",null,null,0,null,null,0,image)){
                        for(int y=0;y<image.Height;y++)for(int x=0;x<64;x++)
                            if(result.GetPixel(x,y)!=image.GetPixel(x,y))throw new Exception("split radicals moved in unchanged prefix");
                        n++;
                    }
                }
            }
        }

        static void WideGap(ref int n)
        {
            using(var image=new Bitmap(224,46)){
                using(var g=Graphics.FromImage(image))
                using(var family=new FontFamily("Microsoft YaHei UI"))
                using(var path=new GraphicsPath()){
                    g.Clear(Color.White);
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    path.AddString("记录",family,0,28,new PointF(5,2),StringFormat.GenericTypographic);
                    path.AddString("你修下看看",family,0,28,new PointF(78,2),StringFormat.GenericTypographic);
                    g.FillPath(Brushes.Black,path);
                }
                using(var template=new TextRepair.Template(image,new Rectangle(Point.Empty,image.Size))){
                    template.SetOriginalText("记录  你修下看看");
                    using(var result=template.Render("记录  群主真牛逼",null,null,0,null,null,0,image)){
                        var row=VisibleInk(result,70,result.Width);
                        Check(Math.Abs(row.Left-79)<=2 && Math.Abs(row.Right-217)<=2,"preserve a measured gap "+row,ref n);
                        for(int y=0;y<image.Height;y++)for(int x=0;x<70;x++)
                            if(result.GetPixel(x,y)!=image.GetPixel(x,y))throw new Exception("changed prefix across a gap");
                        n++;
                    }
                }
            }
        }
        internal static int Run()
        {
            int n=0;
            foreach(int size in new[]{24,28,32})LevelText(size,ref n);
            SplitRadicals(ref n);WideGap(ref n);
            Loop(ref n);Tilt(-10,ref n);Tilt(10,ref n);
            return n;
        }
    }
}
