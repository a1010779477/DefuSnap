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
        const int ExtendedLayerFlag=0x40, MaxStoredArrowLabel=512, MaxArrowNodes=256, MaxStoredNumberNote=512;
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
                        if(d.IsText || !string.IsNullOrEmpty(d.ArrowLabel) || !string.IsNullOrWhiteSpace(d.NumberNote))bake=true;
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
        static void WriteLayerLook(BinaryWriter writer,TextLook look)
        {
            SaveText(writer,look.Family);
            writer.Write(look.Pixels);writer.Write((int)look.Style);
            writer.Write(look.Color.ToArgb());writer.Write(look.Fill.ToArgb());writer.Write(look.Outline.ToArgb());
        }
        static void CheckArrowLabel(string label)
        {
            if(label.Length>MaxStoredArrowLabel || label.IndexOf('\0')>=0)
                throw new InvalidDataException("箭头文字无效。");
        }
        static void CheckNumberNote(string note)
        {
            if(note.Length>MaxStoredNumberNote || string.IsNullOrWhiteSpace(note) ||
                note.IndexOfAny(new[]{'\0','\r','\n','\v','\f','\u0085','\u2028','\u2029'})>=0)
                throw new InvalidDataException("序号说明无效。");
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
                // Preserve the DFE1 bytes of every legacy layer. Bit 7 still
                // denotes mirroring. Bit 6 signals a kind-specific extension
                // after the nodes. Older readers fall back to the flat image.
                if(d.Kind==Mode.Arrow && (d.Nodes.Length<2 || d.Nodes.Length>MaxArrowNodes))
                    throw new InvalidDataException("箭头节点数量无效。");
                bool note=d.Kind==Mode.Number && !string.IsNullOrWhiteSpace(d.NumberNote);
                bool extended=note || (d.Kind==Mode.Arrow && (d.Nodes.Length>2 || !string.IsNullOrEmpty(d.ArrowLabel)));
                writer.Write((byte)((int)(d.IsText?Mode.Text:d.Kind)|(d.Mirrored?128:0)|(extended?ExtendedLayerFlag:0)));
                writer.Write(d.X-crop.X);writer.Write(d.Y-crop.Y);
                writer.Write(d.Size);writer.Write(d.Angle);writer.Write(d.Extent.Width);writer.Write(d.Extent.Height);
                if(d.IsText){
                    SaveText(writer,d.Caption);WriteLayerLook(writer,d.Look);
                }else{
                    writer.Write(d.Tint.ToArgb());writer.Write(d.Line);writer.Write(d.Shape);writer.Write(d.Style);writer.Write(d.Value);
                    StoreNodes(writer,d.Nodes,ref budget);
                    if(note){
                        CheckNumberNote(d.NumberNote);
                        writer.Write(d.NumberNoteLeft);
                        SaveText(writer,d.NumberNote);
                    }else if(extended){
                        if(string.IsNullOrEmpty(d.ArrowLabel))writer.Write(0);
                        else{
                            CheckArrowLabel(d.ArrowLabel);
                            SaveText(writer,d.ArrowLabel);
                            WriteLayerLook(writer,d.Look);
                        }
                    }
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
        static string ReadCaption(BinaryReader r,int maxBytes,bool optional=false)
        {
            int n=TakeCount(r,optional?0:1,maxBytes);
            if(n==0)return null;
            var bytes=r.ReadBytes(n);
            if(bytes.Length!=n)throw new EndOfStreamException();
            return new UTF8Encoding(false,true).GetString(bytes);
        }
        static TextLook ReadLayerLook(BinaryReader reader)
        {
            return new TextLook{Family=ReadCaption(reader,1024),Pixels=TakeCount(reader,MinTextPx,MaxTextPx),
                Style=(FontStyle)TakeCount(reader,0,15),Color=Color.FromArgb(reader.ReadInt32()),
                Fill=Color.FromArgb(reader.ReadInt32()),Outline=Color.FromArgb(reader.ReadInt32())};
        }
        static PointF[] ReadNodes(BinaryReader r,ref int budget,int max=MaxLayerPoints)
        {
            int n=TakeCount(r,1,Math.Min(max,budget));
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
                bool extended=(kind&ExtendedLayerFlag)!=0;
                var mode=(Mode)(kind&63);
                if(extended && mode!=Mode.Arrow && mode!=Mode.Number)throw new InvalidDataException("未知标注。");
                var d=new Decal{Kind=mode,Mirrored=(kind&128)!=0,X=ReadScalar(reader),Y=ReadScalar(reader),
                    Size=ReadScalar(reader,.01f),Angle=ReadScalar(reader,-720,720),
                    Extent=new SizeF(ReadScalar(reader,.01f),ReadScalar(reader,.01f)) };
                if(d.Kind==Mode.Text){
                    d.Caption=ReadCaption(reader,32768);
                    d.Look=ReadLayerLook(reader);
                }else{
                    if(!(d.Kind>=Mode.Box && d.Kind<=Mode.Pen || d.Kind==Mode.Polyline || d.Kind==Mode.Number || d.Kind==Mode.Lens || d.Kind==Mode.Highlighter))
                        throw new InvalidDataException("未知标注。");
                    d.Tint=Color.FromArgb(reader.ReadInt32());d.Line=TakeCount(reader,1,64);
                    d.Shape=TakeCount(reader,0,2);d.Style=TakeCount(reader,0,6);d.Value=TakeCount(reader,0,9999);
                    int nodeLimit=d.Kind==Mode.Number?1:d.Kind==Mode.Highlighter?2:d.Kind==Mode.Arrow?MaxArrowNodes:MaxLayerPoints;
                    d.Nodes=ReadNodes(reader,ref budget,nodeLimit);
                    if(d.Kind==Mode.Number) {
                        if(d.Style>=numberStyles.Length || d.Value<1 || d.Size>240)throw new InvalidDataException();
                    }else if(d.Kind!=Mode.Pen && d.Nodes.Length<2)throw new InvalidDataException();
                    if(d.Kind==Mode.Highlighter && (d.Shape!=0 || d.Style!=0 || d.Line!=1 ||
                        d.Value<HighlighterInk.Min || d.Value>HighlighterInk.Max || d.Tint.A!=255))throw new InvalidDataException();
                    if(extended && d.Kind==Mode.Number){
                        byte side=reader.ReadByte();
                        if(side>1)throw new InvalidDataException("序号说明位置无效。");
                        d.NumberNoteLeft=side==1;
                        d.NumberNote=ReadCaption(reader,3*MaxStoredNumberNote);
                        CheckNumberNote(d.NumberNote);
                    }else if(extended){
                        // Up to three UTF-8 bytes per UTF-16 code unit. Check
                        // the decoded length too (ASCII uses only one byte).
                        d.ArrowLabel=ReadCaption(reader,3*MaxStoredArrowLabel,d.Nodes.Length>2);
                        if(d.ArrowLabel!=null){
                            CheckArrowLabel(d.ArrowLabel);
                            d.Look=ReadLayerLook(reader);
                        }
                    }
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
