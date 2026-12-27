using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        // Independent DFE1 fixture, including the legacy mask/lens fields of
        // pre-1.4 arrows. Do not generate the compatibility case with WriteLayers.
        static byte[] ArrowFixture(byte kind,int nodes,byte[] label=null,int pixels=20,bool caption=false)
        {
            using(var stream=new MemoryStream())
            using(var w=new BinaryWriter(stream)){
                w.Write(caption?2:1);w.Write(17);w.Write(kind);
                w.Write(150f);w.Write(80f);w.Write(120f);w.Write(15f);w.Write(120f);w.Write(24f);
                w.Write(Color.Navy.ToArgb());w.Write(4);w.Write(2);w.Write(5);w.Write(4);
                w.Write(nodes);
                for(int i=0;i<nodes;i++){w.Write(-60f+i*120f/(nodes-1));w.Write((i%2==0)?-12f:12f);}
                if(label!=null){
                    w.Write(label.Length);w.Write(label);
                    if(label.Length!=0){
                        w.Write(5);w.Write(Encoding.UTF8.GetBytes("Arial"));
                        w.Write(pixels);w.Write(1);
                        w.Write(Color.Black.ToArgb());w.Write(0);w.Write(Color.White.ToArgb());
                    }
                }
                w.Write(0);
                if(caption){
                    w.Write((byte)7);
                    w.Write(150f);w.Write(130f);w.Write(80f);w.Write(0f);w.Write(80f);w.Write(32f);
                    w.Write(6);w.Write(Encoding.UTF8.GetBytes("旧图"));
                    w.Write(5);w.Write(Encoding.UTF8.GetBytes("Arial"));
                    w.Write(18);w.Write(0);w.Write(Color.Red.ToArgb());w.Write(0);w.Write(0);w.Write(0);
                }
                w.Flush();return stream.ToArray();
            }
        }

        static void ReadArrowFixture(EditorForm form,byte[] bytes)
        {
            using(var archive=new EditArchive{Layers=new BinaryReader(new MemoryStream(bytes,false))})
                form.RestoreProject(archive);
        }
        static bool BadArrowFixture(byte[] bytes)
        {
            using(var form=new EditorForm(new Bitmap(360,200))){
                try{ReadArrowFixture(form,bytes);return false;}
                catch(InvalidDataException){return true;}
                catch(EndOfStreamException){return true;}
                catch(DecoderFallbackException){return true;}
            }
        }
        static void CheckArrowRecords(ref int count)
        {
            var legacy=ArrowFixture(0x83,2,caption:true);
            using(var form=new EditorForm(new Bitmap(360,200)))
            using(var stream=new MemoryStream()){
                ReadArrowFixture(form,legacy);
                var mark=form.decals[0];
                RequireEditor(mark.Kind==Mode.Arrow && mark.Mirrored && mark.ArrowLabel==null && !mark.IsText &&
                    ArrowStyle(mark)==0 && mark.Nodes[1]==new PointF(60,12),"legacy mirrored classic arrow",ref count);
                RequireEditor(form.decals[1].IsText && form.decals[1].Caption=="旧图","legacy plain caption",ref count);
                form.historyLayers.AddRange(form.decals);
                using(var w=new BinaryWriter(stream,Encoding.UTF8,true))form.WriteLayers(w,form.selection);
                RequireEditor(legacy.SequenceEqual(stream.ToArray()),"ordinary arrow and caption keep exact DFE1 encoding",ref count);
            }
            byte[] label=Encoding.UTF8.GetBytes(new string('字',512));
            using(var form=new EditorForm(new Bitmap(360,200))){
                ReadArrowFixture(form,ArrowFixture(0x43,256,label));
                RequireEditor(form.decals[0].Nodes.Length==256 && form.decals[0].ArrowLabel.Length==512,
                    "maximum path and multibyte label",ref count);
            }
            RequireEditor(BadArrowFixture(ArrowFixture(0x44,2,label)),"reject arrow extension on line",ref count);
            RequireEditor(BadArrowFixture(ArrowFixture(0x43,257,label)),"reject excessive arrow nodes",ref count);
            RequireEditor(BadArrowFixture(ArrowFixture(0x43,2,Encoding.UTF8.GetBytes(new string('a',513)))),
                "reject long ASCII label even inside byte budget",ref count);
            RequireEditor(BadArrowFixture(ArrowFixture(0x43,2,new byte[]{0xff})),"reject invalid label UTF-8",ref count);
            RequireEditor(BadArrowFixture(ArrowFixture(0x43,2,new byte[]{65,0,66})),"reject embedded NUL",ref count);
            RequireEditor(BadArrowFixture(ArrowFixture(0x43,2,label,513)),"reject invalid label size",ref count);
            var cut=ArrowFixture(0xc3,2,label);
            Array.Resize(ref cut,cut.Length-80);
            RequireEditor(BadArrowFixture(cut),"reject truncated label",ref count);
        }

        static void CheckArrowArchive(ref int count)
        {
            string file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"arrow-"+Guid.NewGuid().ToString("N")+".png");
            try{
                using(var form=new EditorForm(new Bitmap(900,640))){
                    using(var g=Graphics.FromImage(form.source))g.Clear(Color.White);
                    form.selection=new Rectangle(40,30,800,560);
                    form.mode=Mode.Arrow;form.arrowStyle=2;form.stroke=4;form.ink=Color.Navy;
                    var arrow=form.NewVector(new[]{new Point(190,215),new Point(310,140),new Point(490,240),new Point(620,185)});
                    arrow.ArrowLabel="第 1 步\r\nA → B";arrow.Angle=12;arrow.Mirrored=true;
                    arrow.Look=new TextLook{Family="Microsoft YaHei UI",Pixels=22,Style=FontStyle.Bold,
                        Color=Color.Navy,Fill=Color.Transparent,Outline=Color.White};
                    using(var path=new GraphicsPath()){
                        path.AddEllipse(230,200,12,15);
                        arrow.Cuts=new[]{new Cutout(path,arrow)};
                    }
                    form.decals.Add(arrow);
                    var bare=form.NewVector(new[]{new Point(220,350),new Point(380,315),new Point(590,370)});
                    form.decals.Add(bare);
                    var straight=form.NewVector(new[]{new Point(170,475),new Point(540,475)});
                    straight.ArrowLabel="直线";straight.Look=arrow.Look;
                    form.decals.Add(straight);
                    var text=new Decal{Caption="普通文字",X=675,Y=470,Look=arrow.Look};
                    form.MeasureCaption(ref text);form.decals.Add(text);
                    using(var flat=form.FlattenSelection()){
                        byte[] png=Exporter.Png(flat);File.WriteAllBytes(file,png);
                        form.SaveProject(file,png);
                        using(var archive=EditArchive.Load(file,flat.Size)){
                            RequireEditor(archive!=null,"saved PNG has an editable archive",ref count);
                            using(var reopened=new EditorForm(archive.Take())){
                                reopened.RestoreProject(archive);
                                RequireEditor(reopened.decals.Count==4 && reopened.active==-1,
                                    "read mixed annotated and ordinary layers",ref count);
                                var d=reopened.decals[0];
                                var crop=form.selection;
                                RequireEditor(d.Kind==Mode.Arrow && d.IsMark && !d.IsText && d.ArrowLabel==arrow.ArrowLabel &&
                                    d.Mirrored && d.Angle==arrow.Angle && d.Nodes.SequenceEqual(arrow.Nodes) &&
                                    d.X==arrow.X-crop.X && d.Y==arrow.Y-crop.Y &&
                                    d.Tint.ToArgb()==arrow.Tint.ToArgb() && d.Line==4 && ArrowStyle(d)==2,
                                    "label stays on a transformed editable path after cropping",ref count);
                                RequireEditor(d.Look.Family==arrow.Look.Family && d.Look.Pixels==22 && d.Look.Style==FontStyle.Bold &&
                                    d.Look.Color.ToArgb()==arrow.Look.Color.ToArgb() && d.Look.Fill.ToArgb()==arrow.Look.Fill.ToArgb() &&
                                    d.Look.Outline.ToArgb()==arrow.Look.Outline.ToArgb() && d.Cuts.Length==1 &&
                                    d.Cuts[0].Nodes.SequenceEqual(arrow.Cuts[0].Nodes),"label appearance and eraser cuts",ref count);
                                RequireEditor(reopened.decals[1].ArrowLabel==null && reopened.decals[1].Nodes.SequenceEqual(bare.Nodes) &&
                                    reopened.decals[2].ArrowLabel=="直线" && reopened.decals[2].Nodes.Length==2 &&
                                    reopened.decals[3].Caption==text.Caption,"unlabelled curve, labelled line and caption",ref count);
                                reopened.ApplyArrowLabel(0,"更改文字",d.Look);
                                RequireEditor(reopened.decals[0].ArrowLabel=="更改文字","edit restored arrow",ref count);
                                reopened.Undo(false);
                                RequireEditor(reopened.decals[0].ArrowLabel==arrow.ArrowLabel,"undo restored label edit",ref count);
                            }
                        }
                    }
                }
            }finally{
                File.Delete(EditArchive.FileFor(file));File.Delete(file);
            }
        }

        static void CheckArrowCover(ref int count)
        {
            using(var form=new EditorForm(new Bitmap(640,360)))
            using(var bg=new Bitmap(640,360)){
                form.mode=Mode.Arrow;form.stroke=4;form.ink=Color.Red;
                var d=form.NewVector(new[]{new Point(110,140),new Point(530,140)});
                d.ArrowLabel="遮挡内容";d.Look=new TextLook{Family="Microsoft YaHei UI",Pixels=24};
                using(var path=new GraphicsPath()){
                    path.AddRectangle(new Rectangle(240,90,160,100));
                    d.Cuts=new[]{new Cutout(path,d)};
                }
                form.decals.Add(d);
                form.mode=Mode.Mask;form.style=6;form.shape=0;
                form.decals.Add(form.NewVector(new[]{new Point(310,134),new Point(330,146)}));
                form.mode=Mode.Line;
                form.decals.Add(form.NewVector(new[]{new Point(90,300),new Point(550,300)}));
                RequireEditor(form.BakeForHistory(bg,form.selection) && form.historyLayers.Count==1 &&
                    form.historyLayers[0].Kind==Mode.Line,"do not store covered arrow text behind a cutout",ref count);
            }
        }
        internal static int TestArrowHistory250()
        {
            int count=0;
            CheckArrowRecords(ref count);
            CheckArrowArchive(ref count);
            CheckArrowCover(ref count);
            return count;
        }
    }
}
