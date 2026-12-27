using System;
using System.Drawing;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        // Keep a native edit control at the text position for the IME, paste,
        // keyboard navigation and undo. Between compositions the editor draws
        // the outlined text over the screenshot, with no opaque input panel.
        sealed class NumberBox : CaptionBox
        {
            internal Action CompositionChanged;
            protected override void WndProc(ref Message m)
            {
                bool before=Composing;
                base.WndProc(ref m);
                if(before!=Composing && !IsDisposed && CompositionChanged!=null)CompositionChanged();
            }
        }
        bool EditingNumberNote {get{return input is NumberBox;}}
        Decal numberDraft;
        RectangleF numberTextBox;
        float noteCaret,noteSelection;

        void EditNumberNote()
        {
            if(input!=null || !MarkSelected || decals[active].Kind!=Mode.Number)return;
            EnableEditing();
            numberDraft=decals[active];
            int px=Bound((int)Math.Round(NumberNotePixels(numberDraft)*scale),Math.Max(12,U(12)),U(70));
            var box=new NumberBox{
                AccessibleName="序号说明",AutoSize=false,BorderStyle=BorderStyle.None,
                Font=new Font("Microsoft YaHei UI",px,FontStyle.Bold,GraphicsUnit.Pixel),
                ForeColor=numberDraft.Tint,BackColor=numberDraft.Tint.GetBrightness()>.6f?Color.Black:Color.White,
                MaxLength=MaxStoredNumberNote,Text=numberDraft.NumberNote??"",Multiline=false
            };
            input=box;
            box.Region=new Region(Rectangle.Empty);
            box.CompositionChanged=delegate{
                if(input!=box)return;
                box.Region=box.Composing?null:new Region(Rectangle.Empty);
                LayoutNumberInput();
            };
            box.TextChanged+=delegate{if(input==box)LayoutNumberInput();};
            box.KeyUp+=delegate{if(input==box)LayoutNumberInput();};
            box.KeyDown+=delegate(object sender,KeyEventArgs e){
                if(input==box && !box.Composing && e.KeyCode==Keys.Enter){
                    e.SuppressKeyPress=true;EndNumberNote(true);
                }
            };
            box.LostFocus+=delegate{
                if(input!=box || disposing || !IsHandleCreated)return;
                BeginInvoke((Action)delegate{
                    if(!disposing && input==box && !box.Focused && !box.Composing)EndNumberNote(true,false);
                });
            };
            Controls.Add(box);
            box.SelectAll();
            LayoutNumberInput();
            box.Focus();
            tipTimer.Stop();tip=hovered=null;
            Invalidate();
        }

        static string SingleNumberLine(string text)
        {
            string line=text.Replace("\r\n"," ").Replace('\r',' ').Replace('\n',' ').Replace('\t',' ')
                .Replace('\v',' ').Replace('\f',' ').Replace('\u0085',' ').Replace('\u2028',' ').Replace('\u2029',' ').Replace("\0","");
            if(line.Length>MaxStoredNumberNote)line=line.Substring(0,MaxStoredNumberNote);
            if(line.Length>0 && Char.IsHighSurrogate(line[line.Length-1]))line=line.Substring(0,line.Length-1);
            return line;
        }

        PointF NumberScreenPoint(float x,float y)
        {
            var d=numberDraft;
            var delta=d.Offset(d.Mirrored?-x:x,y);
            var c=DecalCenter(d);
            return new PointF(c.X+scale*delta.X,c.Y+scale*delta.Y);
        }

        void LayoutNumberInput()
        {
            var d=decals[active];
            string line=SingleNumberLine(input.Text);
            bool empty=String.IsNullOrWhiteSpace(line);
            d.NumberNote=empty?"字":line;
            var bounds=NumberNoteTextBox(d);
            // At the right edge, use the left side if it has more space.
            bool reversed=d.Mirrored!=(Math.Cos(d.Angle*Math.PI/180)<0);
            float availableRight=selection.Right-d.X,availableLeft=d.X-selection.Left;
            bool left=d.NumberNoteLeft!=reversed;
            float reach=Math.Max(-bounds.Left,bounds.Right)+d.Size*.2f;
            if((left?availableLeft:availableRight)<reach && (left?availableRight:availableLeft)>(left?availableLeft:availableRight)){
                d.NumberNoteLeft=!d.NumberNoteLeft;
                bounds=NumberNoteTextBox(d);
            }
            d.NumberNote=empty?null:line;
            numberDraft=d;
            numberTextBox=bounds;
            int start=Math.Min(line.Length,input.SelectionStart);
            int end=Math.Min(line.Length,start+input.SelectionLength);
            noteCaret=NumberCaretX(line,start);
            noteSelection=NumberCaretX(line,end);
            var anchor=NumberScreenPoint(bounds.Left,0);
            int width=Math.Min(canvas.Width,Math.Max(U(110),(int)Math.Ceiling(bounds.Width*scale)+U(60)));
            int height=input.Font.Height+U(3);
            input.Bounds=new Rectangle(Bound((int)anchor.X,canvas.Left,canvas.Right-width),
                Bound((int)anchor.Y-height/2,canvas.Top,canvas.Bottom-height),width,height);
            Invalidate();
        }

        float NumberCaretX(string line,int at)
        {
            if(at<=0)return numberTextBox.Left;
            if(at>=line.Length)return numberTextBox.Right;
            const TextFormatFlags flags=TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine;
            int all=TextRenderer.MeasureText(line,input.Font,Size.Empty,flags).Width;
            int part=TextRenderer.MeasureText(line.Substring(0,at),input.Font,Size.Empty,flags).Width;
            return numberTextBox.Left+numberTextBox.Width*part/Math.Max(1,all);
        }

        void PaintNumberCaret(Graphics g)
        {
            var d=numberDraft;
            var state=g.Save();
            g.TranslateTransform(d.X,d.Y);g.RotateTransform(d.Angle);
            if(d.Mirrored)g.ScaleTransform(-1,1);
            var box=numberTextBox;
            if(String.IsNullOrEmpty(d.NumberNote)){
                using(var pen=NoteLinePen(d))g.DrawLines(pen,NoteLeader(d,box));
            }
            if(!input.Composing){
                if(noteSelection>noteCaret){
                    using(var fill=new SolidBrush(Color.FromArgb(82,accent)))
                        g.FillRectangle(fill,noteCaret,box.Y,noteSelection-noteCaret,box.Height);
                }else{
                    using(var edge=new Pen(Color.FromArgb(170,Color.Black),3/scale))
                    using(var cursor=new Pen(Color.White,1/scale)){
                        g.DrawLine(edge,noteCaret,box.Top,noteCaret,box.Bottom);
                        g.DrawLine(cursor,noteCaret,box.Top,noteCaret,box.Bottom);
                    }
                }
            }
            g.Restore(state);
        }

        bool OverNumberText(Point point)
        {
            var rel=RelativeToDecal(numberDraft,point);
            return numberTextBox.Contains(rel.X/scale,rel.Y/scale);
        }

        bool NumberInputClick()
        {
            if(input.Composing){
                Focus();
                if(input.Composing){input.Focus();return true;}
            }
            if(!OverTool(mouse) && OverNumberText(mouse)){
                float x=RelativeToDecal(numberDraft,mouse).X/scale;
                string line=SingleNumberLine(input.Text);
                int low=0,high=line.Length;
                while(low<high){
                    int mid=(low+high)/2;
                    if(x<(NumberCaretX(line,mid)+NumberCaretX(line,mid+1))*.5f)high=mid;
                    else low=mid+1;
                }
                if(low<line.Length && Char.IsLowSurrogate(line[low]))low++;
                input.Focus();input.Select(low,0);LayoutNumberInput();
                return true;
            }
            bool inCanvas=!OverTool(mouse) && canvas.Contains(mouse) && View(selection).Contains(mouse);
            EndNumberNote(true);
            // The same click can place the next badge. Do not hit buttons
            // that were hidden during typing.
            if(inCanvas)active=-1;
            return false;
        }

        void EndNumberNote(bool apply,bool refocus=true)
        {
            var done=(NumberBox)input;
            if(apply)LayoutNumberInput();
            input=null;
            Controls.Remove(done);done.Font.Dispose();done.Dispose();
            if(apply){
                if(numberDraft.NumberNote==null)numberDraft.NumberNoteLeft=false;
                ModifyMark(numberDraft);
            }
            numberDraft=default(Decal);
            if(refocus)Focus();
            LayoutTools();RefreshHover();Invalidate();
        }
    }
}
