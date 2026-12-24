using System;
using System.Drawing;
using System.Windows.Forms;

namespace DefuSnap
{
    // A small input panel next to the chosen point; the full editor is not
    // needed to put a quick note on a floating reference.
    internal sealed class PinTypeBox : SnapForm
    {
        readonly SnapUi u=new SnapUi(366,164);
        readonly TextBox text;
        readonly NumericUpDown size;
        readonly Button color;
        internal Color Ink {get{return color.BackColor;}}
        internal int PixelSize {get{return (int)size.Value;}}
        internal string Value {get{return text.Text;}}
        internal PinTypeBox(Point origin,int pixels,bool pinned)
        {
            Text="钉图加字";
            ShowInTaskbar=false;TopMost=pinned;
            MaximizeBox=MinimizeBox=false;
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.Manual;
            FormBorderStyle=FormBorderStyle.FixedToolWindow;
            ClientSize=u.R(0,0,366,145).Size;
            BackColor=SnapUi.Surface;DoubleBuffered=true;
            var work=Screen.FromPoint(origin).WorkingArea;
            var where=new Point(origin.X-u.P(12),origin.Y+u.P(17));
            if(where.Y+Height>work.Bottom)where.Y=origin.Y-Height-u.P(8);
            Location=new Point(Math.Max(work.Left,Math.Min(work.Right-Width,where.X)),
                Math.Max(work.Top,Math.Min(work.Bottom-Height,where.Y)));
            text=new TextBox{
                Bounds=u.R(12,12,342,75),Multiline=true,MaxLength=2048,Font=u.Normal,
                BorderStyle=BorderStyle.FixedSingle,AcceptsReturn=false,ScrollBars=ScrollBars.Vertical,
                AccessibleName="钉图文字，按回车添加，Shift 加回车换行"
            };
            text.KeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.KeyCode==Keys.Enter && !e.Shift){
                    e.Handled=e.SuppressKeyPress=true;
                    if(!String.IsNullOrWhiteSpace(Value))DialogResult=DialogResult.OK;
                }
            };
            size=new NumericUpDown{
                Font=u.Mid,Minimum=6,Maximum=512,Value=pixels,
                Bounds=u.R(53,105,66,27),AccessibleName="字号"
            };
            color=new Button{Bounds=u.R(130,103,32,28),BackColor=SnapUi.DangerTone.Day,
                FlatStyle=FlatStyle.Flat,AccessibleName="选择文字颜色",Cursor=Cursors.Hand};
            color.FlatAppearance.BorderColor=SnapUi.Line;
            color.Click+=delegate{
                using(var picker=new ColorDialog{FullOpen=true,Color=Ink}){
                    if(picker.ShowDialog(this)==DialogResult.OK)color.BackColor=picker.Color;
                }
            };
            Controls.Add(text);Controls.Add(size);Controls.Add(color);
            CancelButton=u.Button(this,"取消","","normal",u.R(197,99,70,36),delegate{DialogResult=DialogResult.Cancel;});
            var apply=u.Button(this,"添加","","primary",u.R(275,99,79,36),delegate{DialogResult=DialogResult.OK;});
            apply.Enabled=false;
            text.TextChanged+=delegate{apply.Enabled=!String.IsNullOrWhiteSpace(Value);};
            AcceptButton=apply;
        }
        protected override void OnShown(EventArgs e){base.OnShown(e);text.Focus();}
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            u.Text(e.Graphics,"字号",u.Mid,SnapUi.Ink,u.R(13,98,40,36));
        }
        protected override void Dispose(bool disposing){
            if(disposing)u.Dispose();base.Dispose(disposing);
        }
    }
}
