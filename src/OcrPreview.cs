using System;
using System.Drawing;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed class OcrPreview : SnapPreview
    {
        OcrSelection words;
        RectangleF[] boxes;
        int anchor=-1,caret=-1,textStart=-1,textEnd;
        public event Action<int,int> Pick;

        internal OcrPreview(SnapUi ui):base(ui,false,"文字识别预览"){}

        internal void Bind(OcrLayout layout,OcrSelection model)
        {
            words=model;
            boxes=new RectangleF[model.Count];
            int index=0;
            foreach(var glyph in layout.Glyphs){
                while(index<model.Count && model.Position(index)<glyph.Offset)index++;
                if(index<model.Count && model.Position(index)==glyph.Offset)boxes[index]=glyph.Box;
            }
            Invalidate();
        }

        // Keep unchanged characters mapped after a correction. Characters
        // inserted by hand don't have pixels of their own in the source.
        internal void Sync(OcrSelection model)
        {
            if(words==null)return;
            if(model.Count!=words.Count){
                var adjusted=new RectangleF[model.Count];
                int front=0,back=0,limit=Math.Min(model.Count,words.Count);
                while(front<limit && model[front]==words[front])front++;
                while(back<limit-front && model[model.Count-back-1]==words[words.Count-back-1])back++;
                Array.Copy(boxes,adjusted,front);
                Array.Copy(boxes,words.Count-back,adjusted,model.Count-back,back);
                boxes=adjusted;
            }
            words=model;
            textStart=-1;
            Invalidate();
        }
        internal void SelectText(TextBox editor)
        {
            if(words==null)return;
            if(words.Text!=editor.Text)Sync(new OcrSelection(editor.Text));
            textStart=editor.SelectionStart;
            textEnd=textStart+editor.SelectionLength;
            Invalidate();
        }
        int Hit(Point point,bool nearest)
        {
            if(words==null || ScaleFactor<=0)return -1;
            var origin=ImageOrigin;
            float x=(point.X-origin.X)/ScaleFactor,y=(point.Y-origin.Y)/ScaleFactor;
            int index=-1;
            float best=float.MaxValue;
            for(int i=0;i<boxes.Length;i++){
                var box=boxes[i];
                if(box.IsEmpty)continue;
                if(box.Contains(x,y))return i;
                if(!nearest)continue;
                float dx=Math.Max(0,Math.Max(box.Left-x,x-box.Right));
                float dy=Math.Max(0,Math.Max(box.Top-y,y-box.Bottom));
                float score=dx*dx+dy*dy*4;
                if(score<best){best=score;index=i;}
            }
            return index;
        }
        void Choose(int index)
        {
            if(index<0 || caret==index || anchor<0 || anchor>=words.Count)return;
            caret=index;
            if(Pick==null)return;
            if(textStart<0)Pick(anchor,index);
            else{
                int first=Math.Min(anchor,index),last=Math.Max(anchor,index);
                int start=words.Position(first);
                Pick(start,words.Position(last)+words[last].Length-start);
            }
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if(e.Button==MouseButtons.Left && (ModifierKeys&Keys.Control)==0){
                int index=Hit(e.Location,false);
                if(index>=0){
                    Focus();Capture=true;
                    anchor=index;caret=-1;
                    Choose(index);
                    return;
                }
            }
            base.OnMouseDown(e);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if(anchor>=0){Choose(Hit(e.Location,true));return;}
            base.OnMouseMove(e);
            if(e.Button==MouseButtons.None)
                Cursor=(ModifierKeys&Keys.Control)==0 && Hit(e.Location,false)>=0 ? Cursors.IBeam :
                    (ImageOrigin.X<0 || ImageOrigin.Y<0?Cursors.Hand:Cursors.Default);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if(anchor>=0 && e.Button==MouseButtons.Left){
                Choose(Hit(e.Location,true));anchor=-1;
            }
            base.OnMouseUp(e);
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if(!Capture)anchor=-1;
            base.OnMouseCaptureChanged(e);
        }
        protected override void OnDoubleClick(EventArgs e)
        {
            if(anchor<0)base.OnDoubleClick(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if(words==null || (textStart<0?words.SelectedCount==0:textStart==textEnd))return;
            var origin=ImageOrigin;
            using(var brush=new SolidBrush(Color.FromArgb(92,SnapUi.Accent))){
                for(int i=0;i<boxes.Length;i++){
                    var box=boxes[i];
                    if(box.IsEmpty)continue;
                    if(textStart<0?!words.Selected(i):words.Position(i)<textStart || words.Position(i)>=textEnd)continue;
                    e.Graphics.FillRectangle(brush,origin.X+box.X*ScaleFactor,origin.Y+box.Y*ScaleFactor,
                        box.Width*ScaleFactor,box.Height*ScaleFactor);
                }
            }
        }
    }
}
