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
        // Independent DFE1 bytes. The old number record ends directly with
        // its cut count. An extended number carries a side and one UTF-8 line.
        static byte[] NumberFixture(byte kind,byte side=0,byte[] note=null,int nodes=1)
        {
            using(var stream=new MemoryStream())
            using(var writer=new BinaryWriter(stream)){
                writer.Write(1);writer.Write(8);writer.Write(kind);
                writer.Write(300f);writer.Write(120f);writer.Write(44f);writer.Write(0f);writer.Write(44f);writer.Write(44f);
                writer.Write(Color.Crimson.ToArgb());writer.Write(4);writer.Write(0);writer.Write(1);writer.Write(7);
                writer.Write(nodes);
                for(int i=0;i<nodes;i++){writer.Write(0f);writer.Write(0f);}
                if(note!=null){writer.Write(side);writer.Write(note.Length);writer.Write(note);}
                writer.Write(0);writer.Flush();return stream.ToArray();
            }
        }
        static void ReadNumberFixture(EditorForm form,byte[] bytes)
        {
            using(var archive=new EditArchive{Layers=new BinaryReader(new MemoryStream(bytes,false))})
                form.RestoreProject(archive);
        }
        static bool BadNumberFixture(byte[] bytes)
        {
            using(var form=new EditorForm(new Bitmap(640,240))){
                try{ReadNumberFixture(form,bytes);return false;}
                catch(InvalidDataException){return true;}
                catch(EndOfStreamException){return true;}
                catch(DecoderFallbackException){return true;}
            }
        }
        static void NumberRecords(ref int count)
        {
            var legacy=NumberFixture(0x0d);
            var full=NumberFixture(0xcd,1,Encoding.UTF8.GetBytes(new string('字',512)));
            foreach(var bytes in new[]{legacy,full}){
                using(var form=new EditorForm(new Bitmap(640,240)))
                using(var stream=new MemoryStream()){
                    ReadNumberFixture(form,bytes);
                    var d=form.decals[0];
                    RequireEditor(d.Kind==Mode.Number && d.Value==7 && d.Style==1 && !d.IsText && d.IsMark &&
                        (bytes==legacy?d.NumberNote==null && !d.NumberNoteLeft:
                        d.Mirrored && d.NumberNoteLeft && d.NumberNote.Length==512),"legacy or maximum number note",ref count);
                    if(bytes==legacy){d.NumberNote="";d.NumberNoteLeft=true;}
                    form.historyLayers.Add(d);
                    using(var writer=new BinaryWriter(stream,Encoding.UTF8,true))form.WriteLayers(writer,form.selection);
                    RequireEditor(bytes.SequenceEqual(stream.ToArray()),"DFE1 number bytes and cleared note",ref count);
                }
            }
            foreach(string value in new[]{"","  ","A\nB","A\rB","A\0B","A\u2028B",new string('a',513),new string('字',513)})
                RequireEditor(BadNumberFixture(NumberFixture(0x4d,0,Encoding.UTF8.GetBytes(value))),
                    "reject invalid or oversized number note",ref count);
            var note=Encoding.UTF8.GetBytes("一步");
            RequireEditor(BadNumberFixture(NumberFixture(0x4d,2,note)),"reject unknown note side",ref count);
            RequireEditor(BadNumberFixture(NumberFixture(0x4d,0,new byte[]{0xff})),"reject invalid UTF-8 note",ref count);
            RequireEditor(BadNumberFixture(NumberFixture(0x4d,0,note,2)),"number still has exactly one center",ref count);
            var cut=NumberFixture(0x4d,0,note);
            Array.Resize(ref cut,cut.Length-5);
            RequireEditor(BadNumberFixture(cut),"reject truncated number note",ref count);
        }
        static void NumberArchive(ref int count)
        {
            string file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"number-"+Guid.NewGuid().ToString("N")+".png");
            try{
                using(var form=new EditorForm(new Bitmap(940,600))){
                    using(var g=Graphics.FromImage(form.source))g.Clear(Color.White);
                    var crop=new Rectangle(40,30,860,540);
                    form.selection=crop;form.mode=Mode.Number;form.stroke=3;form.ink=Color.Crimson;
                    form.numberSize=44;form.numberNext=7;
                    var right=form.NewVector(new[]{new Point(220,150)});
                    right.NumberNote="令 f(x) > 0";
                    form.decals.Add(right);
                    form.numberNext=8;form.numberFormat=1;
                    var left=form.NewVector(new[]{new Point(700,305)});
                    left.NumberNote="画出图像";left.NumberNoteLeft=true;
                    form.decals.Add(left);
                    form.numberNext=9;form.mode=Mode.Arrow;
                    var arrow=form.NewVector(new[]{new Point(230,460),new Point(600,460)});
                    arrow.ArrowLabel="箭头\r\n说明";
                    arrow.Look=new TextLook{Family="Microsoft YaHei UI",Pixels=20,Color=Color.Navy};
                    form.decals.Add(arrow);
                    using(var flat=form.FlattenSelection()){
                        var png=Exporter.Png(flat);File.WriteAllBytes(file,png);
                        form.SaveProject(file,png);
                        using(var archive=EditArchive.Load(file,flat.Size)){
                            RequireEditor(archive!=null,"number note project exists",ref count);
                            using(var reopened=new EditorForm(archive.Take())){
                                reopened.RestoreProject(archive);
                                RequireEditor(reopened.decals.Count==3 && reopened.numberNext==9 &&
                                    reopened.decals[2].ArrowLabel==arrow.ArrowLabel &&
                                    reopened.decals[2].NumberNote==null,"mixed number and arrow extensions",ref count);
                                for(int i=0;i<2;i++){
                                    var d=reopened.decals[i];
                                    var old=form.decals[i];
                                    RequireEditor(d.Kind==Mode.Number && d.IsMark && !d.IsText && d.ArrowLabel==null &&
                                        d.NumberNote==old.NumberNote && d.NumberNoteLeft==(i==1) &&
                                        d.X==old.X-crop.X && d.Y==old.Y-crop.Y && d.Size==old.Size &&
                                        d.Tint.ToArgb()==old.Tint.ToArgb() && d.Value==old.Value && d.Style==old.Style,
                                        "preserve number appearance and side after crop "+i,ref count);
                                    // Probe inside the text, away from the badge and its underline.
                                    float textX=d.X+(i==1?-2:2)*d.Size;
                                    RequireEditor(PlacedBounds(d).Contains(textX,d.Y),"note expands placed bounds "+i,ref count);
                                    using(var region=ShapeRegion(d))
                                        RequireEditor(region.IsVisible(textX,d.Y),"note participates in hit region "+i,ref count);
                                }
                                var edit=reopened.decals[0];edit.NumberNote="重新写说明";
                                reopened.active=0;reopened.ModifyMark(edit);
                                RequireEditor(reopened.decals[0].NumberNote==edit.NumberNote,"edit restored number",ref count);
                                reopened.Undo(false);
                                RequireEditor(reopened.decals[0].NumberNote==right.NumberNote,"undo restored number edit",ref count);
                            }
                        }
                    }
                }
            }finally{File.Delete(EditArchive.FileFor(file));File.Delete(file);}
        }
        static void CoveredNumberNote(ref int count)
        {
            using(var form=new EditorForm(new Bitmap(800,360)))
            using(var bg=new Bitmap(800,360)){
                form.mode=Mode.Number;form.numberSize=44;form.stroke=4;form.ink=Color.Red;
                var badge=form.NewVector(new[]{new Point(145,150)});
                badge.NumberNote="只遮住说明文字";
                // Cover only a hole in the note, entirely outside the badge.
                // Testing the remaining visible shape alone could leak its text.
                using(var hole=new GraphicsPath()){
                    hole.AddRectangle(new Rectangle(195,125,40,50));
                    badge.Cuts=new[]{new Cutout(hole,badge)};
                }
                form.decals.Add(badge);
                form.mode=Mode.Mask;form.style=6;form.shape=0;
                form.decals.Add(form.NewVector(new[]{new Point(210,145),new Point(220,155)}));
                form.mode=Mode.Line;
                form.decals.Add(form.NewVector(new[]{new Point(90,300),new Point(550,300)}));
                RequireEditor(form.BakeForHistory(bg,form.selection) && form.historyLayers.Count==1 &&
                    form.historyLayers[0].Kind==Mode.Line,"bake number text behind a privacy cover outside the badge",ref count);
            }
        }
        internal static int TestNumberHistory250()
        {
            int count=0;
            NumberRecords(ref count);
            NumberArchive(ref count);
            CoveredNumberNote(ref count);
            return count;
        }
    }
}
