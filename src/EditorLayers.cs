using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        const int MaxLayers=8000, MaxLayerPoints=4000000;
        readonly List<Decal> historyLayers=new List<Decal>();

        // Flatten privacy covers, along with anything underneath that could be
        // revealed by moving a saved layer. Walk from top to bottom, then paint
        // permanent layers in their original order. Never serialize image data.
        bool BakeForHistory(Bitmap cropped,Rectangle crop)
        {
            historyLayers.Clear();
            var fixedLayers=new List<Decal>();
            using(Graphics g=Graphics.FromImage(cropped))
            using(Region cover=new Region()){
                cover.MakeEmpty();
                for(int i=decals.Count-1;i>=0;i--){
                    Decal d=decals[i];
                    var r=PlacedBounds(d);
                    if(!r.IntersectsWith(crop))continue;
                    bool bake=d.Permanent || !((RectangleF)crop).Contains(r) || !OutlineContains(r);
                    if(!bake && cover.IsVisible(r)) {
                        // Caption strings include characters hidden by cutouts.
                        if(d.IsText)bake=true;
                        else using(var intersection=ShapeRegion(d)){
                            intersection.Intersect(cover);bake=!intersection.IsEmpty(g);
                        }
                    }
                    if(bake){
                        // Include anti-aliased edge pixels. A hidden text string
                        // may never survive in a project behind a privacy cover.
                        r.Inflate(2,2);cover.Union(r);
                        fixedLayers.Add(d);
                    } else historyLayers.Add(d);
                }
                if(historyLayers.Count==0)return false;
                g.TranslateTransform(-crop.X,-crop.Y);
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                for(int i=fixedLayers.Count-1;i>=0;i--) RenderLayer(g,fixedLayers[i]);
                // Reopening a project must not need the watermark library or
                // apply today's capture settings a second time.
                g.PixelOffsetMode=PixelOffsetMode.Default;
                PaintWatermarks(g,crop);
            }
            MaskShape(cropped);
            historyLayers.Reverse();
            return true;
        }
        static void SaveText(BinaryWriter writer,string s)
        {
            byte[] bytes=Encoding.UTF8.GetBytes(s);
            writer.Write(bytes.Length);writer.Write(bytes);
        }
        static void StoreNodes(BinaryWriter writer,PointF[] nodes,ref int budget)
        {
            if(nodes.Length>budget)throw new InvalidDataException("标注节点过多。");
            budget-=nodes.Length;
            writer.Write(nodes.Length);
            foreach(var p in nodes){writer.Write(p.X);writer.Write(p.Y);}
        }
        void WriteLayers(BinaryWriter writer,Rectangle crop)
        {
            if(historyLayers.Count>MaxLayers)throw new InvalidDataException("标注数量过多。");
            writer.Write(historyLayers.Count);writer.Write(numberNext);
            int budget=MaxLayerPoints;
            foreach(var d in historyLayers){
                if(d.Permanent)throw new InvalidDataException();
                // Existing kind values stay unchanged. Bit 7 marks a locally reflected layer.
                writer.Write((byte)((int)(d.IsText?Mode.Text:d.Kind)|(d.Mirrored?128:0)));
                writer.Write(d.X-crop.X);writer.Write(d.Y-crop.Y);
                writer.Write(d.Size);writer.Write(d.Angle);writer.Write(d.Extent.Width);writer.Write(d.Extent.Height);
                if(d.IsText){
                    SaveText(writer,d.Caption);SaveText(writer,d.Look.Family);
                    writer.Write(d.Look.Pixels);writer.Write((int)d.Look.Style);
                    writer.Write(d.Look.Color.ToArgb());writer.Write(d.Look.Fill.ToArgb());writer.Write(d.Look.Outline.ToArgb());
                }else{
                    writer.Write(d.Tint.ToArgb());writer.Write(d.Line);writer.Write(d.Shape);writer.Write(d.Style);writer.Write(d.Value);
                    StoreNodes(writer,d.Nodes,ref budget);
                }
                writer.Write(d.Cuts==null?0:d.Cuts.Length);
                if(d.Cuts!=null)foreach(var cut in d.Cuts){StoreNodes(writer,cut.Nodes,ref budget);writer.Write(cut.Types);}
            }
            historyLayers.Clear();
        }
        static int TakeCount(BinaryReader r,int min,int max)
        {
            int n=r.ReadInt32();if(n<min || n>max)throw new InvalidDataException("图层参数超出范围。");return n;
        }
        static float ReadScalar(BinaryReader r,float min=-250000,float max=250000)
        {
            float f=r.ReadSingle();if(float.IsNaN(f) || f<min || f>max)throw new InvalidDataException("图层坐标无效。");return f;
        }
        static string ReadCaption(BinaryReader r,int maxBytes)
        {
            int n=TakeCount(r,1,maxBytes);var bytes=r.ReadBytes(n);
            if(bytes.Length!=n)throw new EndOfStreamException();
            return new UTF8Encoding(false,true).GetString(bytes);
        }
        static PointF[] ReadNodes(BinaryReader r,ref int budget)
        {
            int n=TakeCount(r,1,budget);
            if(n*8L>r.BaseStream.Length-r.BaseStream.Position)throw new EndOfStreamException();
            budget-=n;
            var nodes=new PointF[n];
            for(int i=0;i<n;i++)nodes[i]=new PointF(ReadScalar(r),ReadScalar(r));
            return nodes;
        }
        void ReadLayers(BinaryReader reader)
        {
            int n=TakeCount(reader,0,MaxLayers);
            numberNext=TakeCount(reader,1,9999);
            int budget=MaxLayerPoints;
            long lensBudget=96000000;
            for(int i=0;i<n;i++){
                int kind=reader.ReadByte();
                var d=new Decal{Kind=(Mode)(kind&127),Mirrored=(kind&128)!=0,X=ReadScalar(reader),Y=ReadScalar(reader),
                    Size=ReadScalar(reader,.01f),Angle=ReadScalar(reader,-720,720),
                    Extent=new SizeF(ReadScalar(reader,.01f),ReadScalar(reader,.01f)) };
                if(d.Kind==Mode.Text){
                    d.Caption=ReadCaption(reader,32768);
                    d.Look=new TextLook{Family=ReadCaption(reader,1024),Pixels=TakeCount(reader,MinTextPx,MaxTextPx),
                        Style=(FontStyle)TakeCount(reader,0,15),Color=Color.FromArgb(reader.ReadInt32()),
                        Fill=Color.FromArgb(reader.ReadInt32()),Outline=Color.FromArgb(reader.ReadInt32())};
                }else{
                    if(!(d.Kind>=Mode.Box && d.Kind<=Mode.Pen || d.Kind==Mode.Polyline || d.Kind==Mode.Number || d.Kind==Mode.Lens))
                        throw new InvalidDataException("未知标注。");
                    d.Tint=Color.FromArgb(reader.ReadInt32());d.Line=TakeCount(reader,1,64);
                    d.Shape=TakeCount(reader,0,2);d.Style=TakeCount(reader,0,6);d.Value=TakeCount(reader,0,9999);
                    d.Nodes=ReadNodes(reader,ref budget);
                    if(d.Kind==Mode.Number) {
                        if(d.Style>=numberStyles.Length || d.Value<1 || d.Size>240 || d.Nodes.Length!=1)throw new InvalidDataException();
                    }else if(d.Kind!=Mode.Pen && d.Nodes.Length<2)throw new InvalidDataException();
                    if(d.Kind==Mode.Lens){
                        if(d.Mirrored || d.Value>=lensLevels.Length || d.Shape>1 || d.Nodes.Length>3 || (d.Guided && d.Angle!=0))
                            throw new InvalidDataException();
                        lensBudget-=(long)Math.Ceiling(d.Width/lensLevels[d.Value])* (long)Math.Ceiling(d.Height/lensLevels[d.Value]);
                        if(lensBudget<0 || !SampleMark(ref d,decals.Count))throw new InvalidDataException("放大镜内容超出上限。");
                    }
                }
                int count=TakeCount(reader,0,20000);
                if(count>0){
                    d.Cuts=new Cutout[count];
                    for(int k=0;k<count;k++){
                        var p=ReadNodes(reader,ref budget);
                        var types=reader.ReadBytes(p.Length);
                        if(types.Length!=p.Length)throw new EndOfStreamException();
                        var cut=new Cutout(p,types);
                        using(var check=cut.Restore(d))if(check.PointCount==0)throw new InvalidDataException();
                        d.Cuts[k]=cut;
                    }
                }
                decals.Add(d);
            }
        }
    }
}
