using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        // All measurements are in the number's local coordinates. Lay out
        // glyphs at the reference size first, even for long, enlarged notes.
        const float NoteDiameter=31f,NoteEm=19.5f;
        static float NumberNotePixels(Decal d)
        {
            return d.Size*NoteEm/NoteDiameter;
        }

        static float NoteOutline(Decal d)
        {
            return Math.Max(1.5f,d.Size*3.5f/NoteDiameter);
        }

        static GraphicsPath NoteGlyphs(Decal d,out RectangleF box)
        {
            box=RectangleF.Empty;
            var glyphs=new GraphicsPath();
            if(String.IsNullOrWhiteSpace(d.NumberNote) || d.Size<=0)return glyphs;
            try {
                string text=d.NumberNote.Replace('\r',' ').Replace('\n',' ').Replace('\t',' ');
                using(var font=new Font("Microsoft YaHei UI",NoteEm,FontStyle.Bold,GraphicsUnit.Pixel))
                using(var family=font.FontFamily)
                using(var format=CaptionFormat())
                    glyphs.AddString(text,family,(int)FontStyle.Bold,NoteEm,PointF.Empty,format);
                if(glyphs.PointCount==0)return glyphs;
                var ink=glyphs.GetBounds();
                float unit=d.Size/NoteDiameter;
                float left=(d.NumberNoteLeft?-24.5f-ink.Width:24.5f)*unit;
                float top=-ink.Height*unit*.5f;
                using(var transform=new Matrix(unit,0,0,unit,left-ink.Left*unit,top-ink.Top*unit))
                    glyphs.Transform(transform);
                float height=Math.Max(NumberNotePixels(d),ink.Height*unit);
                box=new RectangleF(left,-height*.5f,ink.Width*unit,height);
                box.Inflate(NoteOutline(d)*.5f,NoteOutline(d)*.5f);
                return glyphs;
            } catch { glyphs.Dispose();throw; }
        }

        static RectangleF NumberNoteTextBox(Decal d)
        {
            RectangleF box;
            using(var glyphs=NoteGlyphs(d,out box))return box;
        }

        static PointF[] NoteLeader(Decal d,RectangleF box)
        {
            float unit=d.Size/NoteDiameter,side=d.NumberNoteLeft?-unit:unit;
            float end=d.NumberNoteLeft?box.Left:box.Right;
            return new[]{new PointF(13*side,13*unit),new PointF(18*side,18*unit),
                new PointF(end+4*side,18*unit)};
        }

        static Pen NoteLinePen(Decal d)
        {
            return new Pen(d.Tint,Math.Max(1,d.Size*2/NoteDiameter)){
                StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
        }

        static GraphicsPath NumberNoteArea(Decal d)
        {
            var box=NumberNoteTextBox(d);
            var area=new GraphicsPath(FillMode.Winding);
            if(box.IsEmpty)return area;
            using(var pen=NoteLinePen(d)){
                area.AddLines(NoteLeader(d,box));
                area.Widen(pen);
            }
            // Keep spaces and counters inside letters selectable as well.
            area.AddRectangle(box);
            return area;
        }

        static void DrawNumberNote(Graphics g,Decal d)
        {
            if(String.IsNullOrWhiteSpace(d.NumberNote))return;
            RectangleF box;
            using(var glyphs=NoteGlyphs(d,out box)){
                if(box.IsEmpty)return;
                using(var line=NoteLinePen(d))g.DrawLines(line,NoteLeader(d,box));
                Color c=d.Tint;
                bool light=299*c.R+587*c.G+114*c.B>180000;
                var outline=Color.FromArgb(c.A,light?Color.FromArgb(31,39,47):Color.White);
                using(var pen=new Pen(outline,NoteOutline(d)){LineJoin=LineJoin.Round})
                using(var brush=new SolidBrush(c)){
                    g.DrawPath(pen,glyphs);
                    g.FillPath(brush,glyphs);
                }
            }
        }
    }
}
