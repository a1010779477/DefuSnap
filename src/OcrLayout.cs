using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;

namespace DefuSnap
{
    // Only the proofreading window asks the recognizer for character positions.
    // Offsets refer to the returned string, including skipped tabs and CRLFs.
    internal sealed class OcrLayout
    {
        internal struct Glyph
        {
            internal int Offset;
            internal RectangleF Box;
            internal bool Uncertain;
        }
        internal readonly List<Glyph> Glyphs=new List<Glyph>();
        // Offsets are non-negative UTF-16 string indices. Bit 30 is outside
        // the CLR string length limit. Avoid a second pipe write per glyph.
        const int ReviewFlag=1<<30;

        internal void Add(int start,string value,Rectangle box,List<float> centers,bool[] uncertain=null)
        {
            int[] offsets=StringInfo.ParseCombiningCharacters(value);
            float left=box.Left;
            // The network reports character peaks, not bounding rectangles.
            // Between two peaks use the midpoint. Punctuation refinement can
            // introduce a space, in which case divide just this run evenly.
            bool aligned=centers.Count==offsets.Length && centers.Count>0 &&
                centers[0]>=0 && centers[centers.Count-1]<=1;
            for(int i=0;i<offsets.Length;i++){
                float right=i==offsets.Length-1?box.Right:box.Left+box.Width*
                    (aligned?(centers[i]+centers[i+1])*.5f:(i+1f)/offsets.Length);
                Glyphs.Add(new Glyph{Offset=start+offsets[i],Box=RectangleF.FromLTRB(left,box.Top,right,box.Bottom),
                    Uncertain=uncertain!=null && uncertain[offsets[i]]});
                left=right;
            }
        }
        internal void Write(BinaryWriter writer)
        {
            writer.Write(Glyphs.Count);
            foreach(var glyph in Glyphs){
                writer.Write(glyph.Offset | (glyph.Uncertain?ReviewFlag:0));
                var b=glyph.Box;
                writer.Write(b.X);writer.Write(b.Y);writer.Write(b.Width);writer.Write(b.Height);
            }
        }
        internal void Read(BinaryReader reader,int length,Size size)
        {
            int count=reader.ReadInt32();
            if(count<0 || count>length)throw new InvalidDataException();
            int previous=-1;
            for(int i=0;i<count;i++){
                int encoded=reader.ReadInt32();
                int offset=encoded & ~ReviewFlag;
                var box=new RectangleF(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                if(offset<=previous || offset>=length || !(box.X>=0 && box.Y>=0 && box.Width>0 && box.Height>0 &&
                    box.Right<=size.Width+.01f && box.Bottom<=size.Height+.01f))throw new InvalidDataException();
                Glyphs.Add(new Glyph{Offset=offset,Box=box,Uncertain=(encoded & ReviewFlag)!=0});
                previous=offset;
            }
        }
    }
}
