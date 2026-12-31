using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed class ContactForm : SnapForm
    {
        readonly bool group;
        readonly string Id,ActionText,subject,caption;
        const string Invitation="欢迎加入AI工具分享交流群，有任何想法可以在群内随时沟通，也可在群内了解到最新消息。";
        const string Note = "有软件修改建议可以联系作者，如果其他方面的合作请说明来意。";
        readonly SnapUi u = new SnapUi(606, 370);
        readonly Bitmap logo = Brand.DrawIcon(128);
        readonly SnapButton copy;
        readonly TextBox number;
        readonly Stream source;
        readonly Image card;
        readonly Timer reset = new Timer { Interval=2000 };

        public ContactForm(bool joinGroup=false)
        {
            group=joinGroup;
            subject=group?"群聊":"一得";
            caption=group?"群号（抖音）":"抖音号";
            ActionText="一键复制"+caption;
            Id=group?"621808125040":"152366112";
            Text = group?"加入群聊":"联系作者";
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ShowInTaskbar = MaximizeBox = MinimizeBox = false;
            BackColor = SnapUi.Surface;
            DoubleBuffered = true;
            ClientSize = u.R(0,0,606,370).Size;
            AccessibleDescription = (group?"群号（抖音）":"作者抖音号")+Id+"。"+(group?Invitation:Note);
            source=typeof(ContactForm).Assembly.GetManifestResourceStream(group?"Defu.Group.jpg":"Defu.Author.jpg");
            if(source!=null)card=Image.FromStream(source);
            copy=u.Button(this,ActionText,"copy","primary",u.R(334,281,244,46),CopyNumber);
            copy.AccessibleName=ActionText;
            AcceptButton=copy;
            reset.Tick+=delegate{reset.Stop();copy.Text=ActionText;};
            number=new TextBox {
                ReadOnly=true, Text=Id, BackColor=SnapUi.Surface, ForeColor=SnapUi.Ink,
                BorderStyle=BorderStyle.None, Font=u.Title, Width=u.P(215), Left=u.P(334),
                AccessibleName=group?"群号（抖音）":"作者抖音号", ShortcutsEnabled=true
            };
            number.Top=u.P(241)-number.Height/2;
            Controls.Add(number);
            if(card!=null){
                var code=new PictureBox{Bounds=u.R(20,20,280,308),Image=card,SizeMode=PictureBoxSizeMode.Zoom,
                    Cursor=Cursors.Hand,AccessibleName="放大"+subject+"的抖音码",AccessibleRole=AccessibleRole.PushButton};
                code.Click+=delegate{Enlarge();};
                Controls.Add(code);
            }
        }

        void Enlarge()
        {
            var work=Screen.FromControl(this).WorkingArea;
            double scale=Math.Min(1,Math.Min((work.Width-56.0)/card.Width,
                                             (work.Height-100.0)/card.Height));
            using(var preview=new SnapForm { BackColor=SnapUi.Surface }){
                preview.Text="抖音扫一扫 · 点击图片或按 Esc 返回";
                preview.AutoScaleMode=AutoScaleMode.None;
                preview.StartPosition=FormStartPosition.Manual;
                preview.FormBorderStyle=FormBorderStyle.FixedDialog;
                preview.MaximizeBox=preview.MinimizeBox=preview.ShowInTaskbar=false;
                preview.KeyPreview=true;
                preview.ClientSize=new Size((int)(card.Width*scale),(int)(card.Height*scale));
                preview.Location=new Point(work.Left+(work.Width-preview.Width)/2,
                                           work.Top+(work.Height-preview.Height)/2);
                var image=new PictureBox{Dock=DockStyle.Fill,Image=card,SizeMode=PictureBoxSizeMode.Zoom,
                    Cursor=Cursors.Hand,AccessibleName=subject+"的抖音码"};
                image.Click+=delegate{preview.Close();};
                preview.Controls.Add(image);
                preview.KeyDown+=delegate(object sender,KeyEventArgs e){
                    if(e.KeyCode==Keys.Escape){e.Handled=true;preview.Close();}
                };
                preview.ShowDialog(this);
            }
        }

        void CopyNumber()
        {
            reset.Stop();
            try {
                Clipboard.SetDataObject(Id,true,5,60);
                copy.Text=caption+"已复制";
                reset.Start();
            } catch (System.Runtime.InteropServices.ExternalException) {
                number.Focus();number.SelectAll();
                copy.Text="重试复制";
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys data)
        {
            if(data==Keys.Escape){Close();return true;}
            if(data==(Keys.Control|Keys.C) && (!number.Focused || number.SelectionLength==0)){
                CopyNumber();return true;
            }
            return base.ProcessCmdKey(ref msg,data);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            if(card!=null)
                u.Text(g,"抖音扫一扫  ·  点击图片放大",u.Small,SnapUi.Muted,u.R(20,333,280,24),ContentAlignment.MiddleCenter);
            else g.DrawImage(logo,u.R(103,120,106,106));
            g.DrawImage(logo,u.R(333,38,48,48));
            u.Text(g,group?"加入群聊":"一得",u.Title,SnapUi.Ink,u.R(394,34,180,30));
            u.Text(g,group?"抖音 · AI工具交流分享":"一得截图工具作者",u.Mid,SnapUi.Muted,u.R(395,64,182,25));
            var lines=(group?Invitation:Note).Split('，');
            for(int i=0;i<lines.Length;i++)
                u.Text(g,lines[i]+(i+1<lines.Length?"，":""),u.Normal,SnapUi.Ink,u.R(334,(group?96:108)+i*25,254,25));
            using(var line=new Pen(SnapUi.Line))g.DrawLine(line,u.P(334),u.P(180),u.P(578),u.P(180));
            u.Text(g,group?"群号（抖音）":"作者抖音号",u.Mid,SnapUi.Muted,u.R(334,195,228,24));
        }

        protected override void Dispose(bool disposing) {
            if(disposing && !IsDisposed){
                reset.Dispose();base.Dispose(true);
                if(card!=null)card.Dispose();
                if(source!=null)source.Dispose();
                logo.Dispose();u.Dispose();
            }else base.Dispose(disposing);
        }
    }
}
