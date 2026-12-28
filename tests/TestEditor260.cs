using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        static void TestShapeButton260(EditorForm f,ref int checks)
        {
            bool wasDark=AppTheme.Dark;
            var shape=f.MainTool("ratio");
            var repair=f.MainTool("Repair");
            int side=f.U(36);
            shape.R=repair.R=new Rectangle(0,0,side,side);
            try{
                foreach(bool night in new[]{false,true}){
                    AppTheme.SetDark(night);
                    using(var strip=new Bitmap(side*3,side))
                    using(var g=Graphics.FromImage(strip)){
                        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                        f.PaintButton(g,shape);
                        g.TranslateTransform(side,0);
                        f.PaintButton(g,repair);
                        g.TranslateTransform(side,0);
                        using(var before=new StringFormat(StringFormat.GenericTypographic)){
                            DrawToolbarIcon(g,"ratio",dark,side*.5f,side*.5f,f.dpi);
                            using(var after=new StringFormat(StringFormat.GenericTypographic))
                                RequireEditor(before.Alignment==after.Alignment && before.LineAlignment==after.LineAlignment &&
                                    before.Trimming==after.Trimming && before.FormatFlags==after.FormatFlags,
                                    "shape preview keeps the default text format",ref checks);
                        }
                        bool same=true,matchingFrame=true,hasFrame=false,distinct=false;
                        for(int y=0;y<side;y++)for(int x=0;x<side;x++){
                            var pixel=strip.GetPixel(x,y);
                            bool match=pixel==strip.GetPixel(x+side,y);
                            same&=pixel==strip.GetPixel(x+2*side,y);
                            if(Math.Abs(x+.5-side*.5)>f.U(8) || Math.Abs(y+.5-side*.5)>f.U(8)){
                                matchingFrame&=match;
                                hasFrame|=pixel.A>0;
                            }else distinct|=!match;
                        }
                        RequireEditor(matchingFrame && hasFrame && distinct,
                            "shape button has same corners as repair "+f.dpi+" night="+night,ref checks);
                        RequireEditor(same,"shape button and preview match "+f.dpi+" night="+night,ref checks);
                    }
                }
            }finally{AppTheme.SetDark(wasDark);}
        }

        internal static int TestEditor260()
        {
            int checks=0;
            var old=Toolbar;
            string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"rows260.ini");
            try{
                var draft=new ToolbarLayout();
                RequireEditor(!draft.TwoRows,"single toolbar by default",ref checks);
                int split=draft.Split;
                draft.TwoRows=true;
                draft.Toggle(0);draft.Drop(0,draft.Count,true);
                draft.Drop(draft.Count-2,0,false);
                RequireEditor(draft.KeyAt(0)=="confirm" && draft.KeyAt(draft.Count-1)=="Box" &&
                    draft.Split==split && draft.IsVisible(draft.Count-1),"move hidden and visible tools between rows",ref checks);
                draft.Toggle(2);draft.Drop(3,draft.Split,true);
                RequireEditor(draft.Save(path),"store toolbar rows",ref checks);
                Toolbar=ToolbarLayout.Load(path);
                RequireEditor(Toolbar.TwoRows && Toolbar.Split==split-1 && Toolbar.KeyAt(0)=="confirm" &&
                    !Toolbar.IsVisible(2) && Toolbar.KeyAt(Toolbar.Count-1)=="Box","restore custom break and visibility",ref checks);
                foreach(bool image in new[]{false,true})
                using(var f=new EditorForm(new Bitmap(1120,780),image)){
                    f.Configure(true,image?"钉图编辑":"",false);
                    foreach(float d in new[]{.7f,1f,1.25f,1.75f,2.5f}){
                        f.dpi=d;
                        var bounds=new Rectangle(0,0,f.U(1010),f.U(640));
                        f.area=f.monitor=bounds;
                        f.canvas=Rectangle.FromLTRB(0,f.U(55),bounds.Width,bounds.Height-f.FooterHeight);
                        f.Choose(Mode.Pen);
                        var main=f.bar;var options=f.pop;
                        RequireEditor(bounds.Contains(main) && main.Height==2*f.U(46) &&
                            bounds.Contains(options) && !options.IntersectsWith(main) &&
                            f.primary.TrueForAll(b=>main.Contains(b.R)) && f.secondary.TrueForAll(b=>options.Contains(b.R)),
                            "main and option rows fit "+d+" "+image,ref checks);
                        RequireEditor(f.primary.Find(b=>b.Key=="confirm").R.Top<f.primary.Find(b=>b.Key=="Box").R.Top &&
                            f.primary.TrueForAll(b=>b.Key=="ratio"?b.Label=="形":
                                (b.Key!="confirm" && b.Key!="Mask" && b.Key!="Long") || b.Label==""),
                            "short labels and independent rows",ref checks);
                        if(!image)TestShapeButton260(f,ref checks);
                    }
                }
                var time=new DateTime(2026,12,28,10,31,0);
                var mark=new CustomWatermark{Enabled=true,Text="内部资料",Ink=Color.Red,Scale=24,Transparency=20};
                string style=null,other=null;
                using(var f=new EditorForm(new Bitmap(1050,640))){
                    f.SaveWatermark=delegate(TimeWatermark a,CustomWatermark b){style=a.Encode();other=b.Encode();return true;};
                    f.SetWatermarkPreset(new TimeWatermark(),mark,time);
                    f.InvokeTool("watermark");
                    RequireEditor(f.HasWatermark && f.secondary.Exists(b=>b.Key=="wmStyle") && !f.timeStyle.Automatic,
                        "manual preview provides quick settings",ref checks);
                    f.PlaceStamp(0);f.customStyle.Face=1;f.customStyle.Spacing=35;f.InvokeTool("wmAuto");
                    var strip=f.pop;var screen=f.monitor;
                    RequireEditor(f.customMark.Repeated && f.timeStyle.Automatic && f.StampPosition()==0 &&
                        !strip.IntersectsWith(f.bar) && screen.Contains(strip),"tiling with two toolbar rows",ref checks);
                    f.InvokeTool("wmRemove");
                    RequireEditor(!f.HasWatermark && !f.markTools && f.timeStyle.Automatic,"remove current only",ref checks);
                }
                foreach(string action in new string[]{null,"quick","pin","ocr"})
                using(var f=new EditorForm(new Bitmap(1050,640))){
                    f.DirectAction=action;
                    f.SetWatermarkPreset(TimeWatermark.Parse(style),CustomWatermark.Parse(other),time);
                    RequireEditor(f.HasWatermark==(action!="ocr") && f.customStyle.Face==1 && f.customStyle.Spacing==35 &&
                        f.customStyle.Text==mark.Text && f.markTools==(action==null),"remember watermark "+action,ref checks);
                    using(var clean=f.FlattenSelection())
                    using(var output=f.FlattenSelection(true))
                        RequireEditor(SamePatch(clean,Point.Empty,output,Point.Empty,clean.Size)==(action=="ocr"),
                            "exclude watermark from recognition "+action,ref checks);
                    f.PlaceStamp(1);
                    RequireEditor(f.StampPosition()==1 && !f.customStyle.Repeated && f.customStyle.Angle==0,"corner preset",ref checks);
                }
                foreach(int phase in new[]{0,1,2}){
                    var msg=new Message();
                    using(var f=new EditorForm(new Bitmap(1024,640))){
                        f.protecting=true;
                        if(phase==0)f.selection=Rectangle.Empty;
                        if(phase==1)f.drag=Drag.New;
                        RequireEditor(f.ProcessCmdKey(ref msg,Keys.Escape|Keys.Control|Keys.Alt) && f.IsDisposed && !f.consumed,
                            "escape before, during and after selection "+phase,ref checks);
                    }
                }
            }finally{Toolbar=old;File.Delete(path);}
            return checks;
        }
    }
}
