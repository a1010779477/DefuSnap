using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class TestTransforms230
    {
        internal static void Check(bool value,string label)
        {
            if(!value)throw new InvalidOperationException("Image transform: "+label);
        }
        static void Click(TransformDialog dialog,string label)
        {
            foreach(Control button in dialog.Controls)if(button.Text==label && button.Enabled){
                button.GetType().GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(button,new object[]{EventArgs.Empty});
                return;
            }
            throw new InvalidOperationException("Missing transform button: "+label);
        }
        internal static ShotTransform Confirm(Bitmap output)
        {
            using(var dialog=new TransformDialog(output,true,true)){
                var original=output.Size;
                Click(dialog,"向左旋转 90°");Click(dialog,"垂直镜像");
                Check(output.Size==original,"preview never rotates the original");
                Click(dialog,"还原");
                var reset=dialog.Orientation;
                Check(reset.Identity,"reset");
                Click(dialog,"向右旋转 90°");Click(dialog,"水平镜像");
                Click(dialog,"完成并复制");
                Check(dialog.DialogResult==DialogResult.OK && !dialog.Pin,"confirm");
                return dialog.Orientation;
            }
        }
        public static void Run()
        {
            // Non-square, asymmetric pixels, including a transparent corner.
            using(var pixels=new Bitmap(7,4)){
                for(int x=0;x<pixels.Width;x++)for(int y=0;y<pixels.Height;y++)
                    if(x+y!=0)pixels.SetPixel(x,y,Color.FromArgb(255,17*x,29*y,x+y));
                for(int i=0;i<8;i++){
                    var t=new ShotTransform();t.Turn(i&3);
                    if(i>=4)t.Flip(false);
                    using(var image=(Bitmap)pixels.Clone()){
                        t.Apply(image);
                        Check(image.Size==(t.SwapsAxes?new Size(4,7):pixels.Size),"dimensions");
                        for(int x=0;x<pixels.Width;x++)for(int y=0;y<pixels.Height;y++){
                            PointF q=t.Map(new PointF(x-3,y-1.5f));
                            int dx=(int)(q.X+(image.Width-1)/2f),dy=(int)(q.Y+(image.Height-1)/2f);
                            Check(image.GetPixel(dx,dy).ToArgb()==pixels.GetPixel(x,y).ToArgb(),"pixel orientation "+i);
                        }
                        t.Apply(image,true);
                        Check(image.Size==pixels.Size && image.GetPixel(6,3)==pixels.GetPixel(6,3),"cancel save");
                    }
                }
                var a=new ShotTransform();a.Flip(true);
                Check(a.Map(new PointF(1,2))==new PointF(1,-2),"vertical");
                a.Turn(-1);a.Flip(false);a.Turn(1);
                Check(a.Identity,"successive operations");
                using(var dialog=new TransformDialog(pixels,false,false)){
                    Click(dialog,"向左旋转 90°");Click(dialog,"返回编辑");
                    Check(dialog.DialogResult==DialogResult.Cancel && pixels.Size==new Size(7,4),"back to editor");
                }
            }
            EditorForm.CheckTransformHistory();
        }
    }

    internal sealed partial class EditorForm
    {
        internal static void CheckTransformHistory()
        {
            var previous=lastCapture;
            try{
                using(var f=new EditorForm(new Bitmap(600,480))){
                    using(var g=Graphics.FromImage(f.source)){
                        g.Clear(Color.White);g.FillRectangle(Brushes.Blue,40,60,40,24);
                    }
                    f.selection=new Rectangle(30,40,400,260);
                    f.mode=Mode.Line;f.ink=Color.Red;f.stroke=8;
                    f.CommitVector(new[]{new Point(100,200),new Point(200,260)});
                    f.mode=Mode.Lens;f.lensZoom=1;f.lensShape=0;
                    var lens=f.NewVector(new[]{new Point(230,90),new Point(310,138)});
                    SetLensCenter(ref lens,new PointF(60,72));
                    TestTransforms230.Check(f.SampleMark(ref lens,1),"lens setup");
                    f.decals.Add(lens);
                    var output=f.FlattenSelection(true);
                    f.outputTransform=TestTransforms230.Confirm(output);
                    using(var layers=new MemoryStream())
                    using(var background=f.source.Clone(f.selection,f.source.PixelFormat)){
                        TestTransforms230.Check(f.BakeForHistory(background,f.selection),"retain layers");
                        f.TransformHistory(background);
                        using(var writer=new BinaryWriter(layers,System.Text.Encoding.UTF8,true))f.WriteLayers(writer,f.selection);
                        layers.Position=0;
                        using(var restored=new EditorForm((Bitmap)background.Clone())){
                            using(var reader=new BinaryReader(layers))restored.ReadLayers(reader);
                            var d=restored.decals[1];
                            TestTransforms230.Check(d.Guided && d.SampleCenter==new PointF(32,30) && d.Width==48 && d.Height==80 &&
                                d.Image.GetPixel(12,20).ToArgb()==Color.Blue.ToArgb(),"guided lens follows background");
                            TestTransforms230.Check(restored.decals[0].Mirrored && restored.DecalHit(new Point(166,80))==0 &&
                                restored.DecalHit(new Point(214,80))<0,"mirrored hit test");
                            using(var flat=restored.FlattenSelection())
                                TestTransforms230.Check(flat.GetPixel(166,80).G==0,"mirrored editable layer");
                        }
                    }
                    bool copied=false;
                    f.Confirmed+=delegate(Bitmap result){
                        using(result){
                            TestTransforms230.Check(result.Size==new Size(260,400) && result.Size==f.DesktopOrigin.Value.Size,"copy and pin dimensions");
                            TestTransforms230.Check(result.GetPixel(32,30).ToArgb()==Color.Blue.ToArgb() &&
                                result.GetPixel(166,80).G==0,"publish transformed pixels and annotations");
                            copied=true;
                        }
                    };
                    f.PublishFinished(output,false);
                    TestTransforms230.Check(copied && lastCapture.Rect==f.selection,"repeat the desktop selection, not the rotated bounds");
                }
            }finally{lastCapture=previous;}
        }
    }
}
