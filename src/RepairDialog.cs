using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        internal sealed partial class RepairDialog : SnapForm
        {
            readonly SnapUi u=new SnapUi(584,456);
            readonly Bitmap original;
            readonly Point[] contour;
            readonly string presetOriginal;
            readonly CaptionBox field;
            readonly ComboBox family,weight,direction,spacing;
            const int MaxSpacing=8;
            bool? Vertical {get{return direction.SelectedIndex==0?(bool?)null:direction.SelectedIndex==2;}}
            readonly TextBox pixels;
            readonly SnapButton apply,read,color;
            readonly CheckBox erase;
            static readonly string[] families={null,"Microsoft YaHei UI","SimSun","SimHei","KaiTi","FangSong",
                "DengXian","Segoe UI","Arial","Times New Roman","Consolas"};
            TextRepair.Template template;
            Bitmap preview;
            CancellationTokenSource recognizing;
#if TEST_LAYOUT
            // TestCore is not an OCR worker. Hosted layout checks must not launch it.
            Func<Bitmap,CancellationToken,string> recognize=delegate{return "";};
#else
            static readonly Func<Bitmap,CancellationToken,string> recognize=OcrWorker.RecognizeRepairLine;
#endif
            Color? ink;
            bool closed,resetting;
            int revision;
            string message;

            internal RepairDialog(Bitmap sample,Point[] polygon=null,string presetText=null)
            {
                original=sample;
                contour=polygon==null?null:(Point[])polygon.Clone();
                presetOriginal=string.IsNullOrWhiteSpace(presetText)?null:presetText.Trim();
                Text="离线改字 · 一得截图工具";
                AutoScaleMode=AutoScaleMode.None;
                FormBorderStyle=FormBorderStyle.FixedDialog;
                StartPosition=FormStartPosition.Manual;
                MinimizeBox=MaximizeBox=ShowInTaskbar=false;
                BackColor=SnapUi.Surface;DoubleBuffered=true;
                ClientSize=u.R(0,0,584,456).Size;

                field=new CaptionBox{Name="replacement",AccessibleName="新文字",MaxLength=160,
                    TabIndex=0,Font=u.Normal,ForeColor=SnapUi.Ink,BackColor=SnapUi.Surface};
                Controls.Add(field);u.FrameInput(field,u.R(82,246,374,40));
                read=u.Button(this,"识别原字","","normal",u.R(466,246,96,40),delegate{field.Focus();ReadOriginal();});
                string[] names=Array.ConvertAll(families,delegate(string name){return name==null?"自动字体":FriendlyFont(name);});
                family=Choice("字体",22,166,names);
                weight=Choice("粗细",198,110,new[]{"自动粗细","常规","加粗"});
                pixels=new TextBox{Name="pixels",AccessibleName="字号（像素），留空为自动",Font=u.Mid,
                    BackColor=SnapUi.Surface,ForeColor=SnapUi.Ink,MaxLength=3,ImeMode=ImeMode.Disable,
                    TextAlign=HorizontalAlignment.Center};
                Controls.Add(pixels);u.FrameInput(pixels,u.R(360,301,86,36));
                color=u.Button(this,"自动字色","","normal",u.R(456,301,106,36),PickInk);
                direction=Choice("文字方向",22,166,new[]{"自动方向","横排","竖排"},365);
                var gaps=new string[2*MaxSpacing+1];
                for(int i=-MaxSpacing;i<=MaxSpacing;i++)
                    gaps[i+MaxSpacing]=i==0?"自动字距":"字距 "+i.ToString("+0;-0")+" px";
                spacing=Choice("字距微调（像素）",198,110,gaps,365);
                spacing.SelectedIndex=MaxSpacing;
                u.Button(this,"恢复自动","","normal",u.R(22,396,106,38),ResetAppearance);
                erase=new CheckBox{Text="仅擦除",Font=u.Mid,ForeColor=SnapUi.Ink,Bounds=u.R(150,400,98,30)};
                Controls.Add(erase);
                CancelButton=u.Button(this,"取消","","normal",u.R(344,396,92,38),delegate{DialogResult=DialogResult.Cancel;});
                apply=u.Button(this,"应用替换","","primary",u.R(446,396,116,38),Apply);
                AcceptButton=apply;
                field.TextChanged+=delegate{InputChanged();};
                pixels.TextChanged+=delegate{Changed();};
                family.SelectedIndexChanged+=delegate{Changed();};
                weight.SelectedIndexChanged+=delegate{Changed();};
                direction.SelectedIndexChanged+=delegate{InputChanged();};
                spacing.SelectedIndexChanged+=delegate{Changed();};
                erase.CheckedChanged+=delegate{
                    field.Enabled=family.Enabled=weight.Enabled=pixels.Enabled=color.Enabled=
                        direction.Enabled=spacing.Enabled=!erase.Checked;
                    apply.Text=erase.Checked?"确认擦除":"应用替换";
                    InputChanged();
                };
                Changed();
            }

            ComboBox Choice(string label,int x,int width,string[] items,int center=319)
            {
                var c=new SnapChoice(u){AccessibleName=label,Width=u.P(width),Left=u.P(x),MaxDropDownItems=12};
                c.Items.AddRange(items);c.SelectedIndex=0;
                Controls.Add(c);c.Top=u.P(center)-c.Height/2;
                return c;
            }

            void PickInk()
            {
                using(var picker=new ColorDialog{Color=ink??(template==null?Color.Black:template.Ink),FullOpen=true}) {
                    if(picker.ShowDialog(this)!=DialogResult.OK)return;
                    ink=picker.Color;
                    color.Text="#"+(picker.Color.ToArgb()&0xffffff).ToString("X6");
                    Changed();
                }
            }
            void ResetAppearance()
            {
                resetting=true;
                try {
                    ink=null;color.Text="自动字色";family.SelectedIndex=weight.SelectedIndex=direction.SelectedIndex=0;
                    spacing.SelectedIndex=MaxSpacing;pixels.Clear();
                } finally {resetting=false;}
                Changed();
            }

            protected override async void OnShown(EventArgs e)
            {
                base.OnShown(e);
                if(closed || IsDisposed)return;
                field.Focus();
                try {
                    // Detach the worker's input. Closing the dialog immediately is safe.
                    var sample=(Bitmap)original.Clone();
                    var ready=await Task.Run(delegate{
                        using(sample)return new TextRepair.Template(sample,new Rectangle(Point.Empty,sample.Size),contour);
                    });
                    if(closed || IsDisposed){ready.Dispose();return;}
                    template=ready;
                    bool untouched=revision==0;
                    direction.Items[0]=template.Vertical?"自动方向 · 竖排":"自动方向 · 横排";
                    if(untouched && !string.IsNullOrEmpty(presetOriginal) && presetOriginal.Length<=field.MaxLength){
                        template.SetOriginalText(presetOriginal);
                        field.Text=presetOriginal;
                        field.SelectAll();
                        Changed();
                    } else {
                        Changed();
                        if(untouched)ReadOriginal();
                    }
                } catch(Exception ex) {
                    if(!closed){AppLog.Fault("改字背景",ex);message="无法处理背景，请取消后缩小框选范围。";Invalidate();}
                }
            }

            static string OriginalText(string result,bool vertical)
            {
                string text=(result??"").Trim();
                if(!vertical)return text.Replace("\r","").Replace("\n"," ");
                var lines=text.Split('\r','\n');
                for(int i=0;i<lines.Length;i++)lines[i]=lines[i].Trim();
                return string.Concat(lines);
            }

            void InputChanged()
            {
                revision++;
                if(recognizing!=null)recognizing.Cancel();
                Changed();
            }

            // An empty text box can still hold an uncommitted IME composition.
            bool MayFillOriginal {
                get{return !closed && DialogResult==DialogResult.None && !erase.Checked &&
                    !field.Composing && field.TextLength==0;}
            }
            async void ReadOriginal()
            {
                if(template==null || recognizing!=null || !MayFillOriginal)return;
                var cancel=recognizing=new CancellationTokenSource();
                int startRevision=revision;
                read.Enabled=false;read.Text="识别中…";message=null;Invalidate();
                try {
                    // Only the detached bitmap crosses threads. The original and the
                    // template may both be disposed as soon as the dialog closes.
                    bool? requested=Vertical;
                    bool vertical=requested??template.Vertical;
                    var sample=template.RecognitionSample(original,requested);
                    string result=await Task.Run(delegate{
                        using(sample)return recognize(sample,cancel.Token);
                    });
                    if(!MayFillOriginal || cancel.IsCancellationRequested || revision!=startRevision)return;
                    string value=OriginalText(result,vertical);
                    if(value.Length==0)message="没有识别到原字，请直接输入新文字。";
                    else if(value.Length>field.MaxLength)message="识别内容过长，请缩小范围或直接输入新文字。";
                    else {
                        template.SetOriginalText(value);
                        recognizing=null;
                        field.Text=value;field.SelectAll();
                    }
                } catch(OperationCanceledException){}
                catch(Exception ex) {
                    if(MayFillOriginal && revision==startRevision) {
                        AppLog.Fault("改字识别",ex);message="识别未完成，仍可直接输入新文字。";
                    }
                } finally {
                    recognizing=null;cancel.Dispose();
                    if(!closed){read.Text="识别原字";read.Enabled=field.TextLength==0 && !erase.Checked;Invalidate();}
                }
            }

            bool GetSize(out int size)
            {
                size=0;
                return erase.Checked || string.IsNullOrWhiteSpace(pixels.Text) ||
                    (int.TryParse(pixels.Text,out size) && size>=MinTextPx && size<=MaxTextPx);
            }
            void Changed()
            {
                if(closed || resetting)return;
                message=null;
                int size;
                if(!GetSize(out size))message="字号请填 6 到 512，留空自动匹配。";
                read.Enabled=template!=null && recognizing==null && field.TextLength==0 && !erase.Checked;
                apply.Enabled=template!=null && message==null && (erase.Checked || !string.IsNullOrWhiteSpace(field.Text));
                if(preview!=null){preview.Dispose();preview=null;}
                // The background is cached. Render just the new lettering and never
                // leave a stale preview on screen when Enter follows the last keystroke.
                if(!apply.Enabled){Invalidate();return;}
                try {
                    bool? bold=weight.SelectedIndex==0?(bool?)null:weight.SelectedIndex==2;
                    preview=template.Render(erase.Checked?"":field.Text,families[family.SelectedIndex],ink,size,bold,
                        Vertical,spacing.SelectedIndex-MaxSpacing,original);
                } catch(Exception ex) {
                    AppLog.Fault("改字预览",ex);
                    message="生成预览失败，请更换字体或缩小范围。";apply.Enabled=false;
                }
                Invalidate();
            }
            void Apply()
            {
                if(!apply.Enabled || field.Composing)return;
                if(preview!=null)DialogResult=DialogResult.OK;
            }
            internal Bitmap TakeResult()
            {
                if(DialogResult!=DialogResult.OK)return null;
                Bitmap result=preview;preview=null;return result;
            }

            // Both comparison panes share the original selection in source
            // pixels. Keep the overlay on the dialog surface, never the patch.
            void DrawContour(Graphics g,Rectangle target)
            {
                float unit=Math.Max(1f,u.Scale);
                using(var loop=new GraphicsPath(FillMode.Alternate))
                using(var m=new Matrix(target.Width/(float)original.Width,0,0,
                    target.Height/(float)original.Height,target.Left,target.Top)){
                    loop.AddPolygon(contour);
                    loop.Transform(m);
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    using(var outside=(GraphicsPath)loop.Clone())
                    using(var shade=new SolidBrush(Color.FromArgb(65,Color.Black))){
                        outside.AddRectangle(target);
                        g.FillPath(shade,outside);
                    }
                    using(var rim=new Pen(Color.FromArgb(225,Color.White),2.8f*unit){LineJoin=LineJoin.Round})
                    using(var edge=new Pen(SnapUi.Primary,1.35f*unit){LineJoin=LineJoin.Round}){
                        g.DrawPath(rim,loop);
                        g.DrawPath(edge,loop);
                    }
                }
            }

            void Picture(Graphics g,Bitmap image,bool before)
            {
                // A tall selection gets two full-height previews side by side.
                bool tall=original.Height>original.Width;
                int x=before || !tall?22:298,y=before || tall?58:150,hFrame=tall?174:82;
                u.Text(g,before?"原图":"预览",u.Strong,before?SnapUi.Muted:SnapUi.Dark,u.R(x,y,54,hFrame));
                var frame=u.R(x+60,y,tall?204:480,hFrame);
                u.Box(g,frame,8,SnapUi.Background,SnapUi.Line);
                bool lasso=contour!=null && contour.Length>=3;
                if(lasso && image==null)image=original;
                if(image==null) {
                    u.Text(g,template==null?"正在分析背景…":"输入新文字后在此预览",
                        u.Mid,SnapUi.Muted,frame,ContentAlignment.MiddleCenter);
                    return;
                }
                float zoom=Math.Min(4,Math.Min((frame.Width-u.P(12))/(float)image.Width,(frame.Height-u.P(12))/(float)image.Height));
                int w=Math.Max(1,(int)Math.Round(image.Width*zoom)),h=Math.Max(1,(int)Math.Round(image.Height*zoom));
                var target=new Rectangle(frame.X+(frame.Width-w)/2,frame.Y+(frame.Height-h)/2,w,h);
                var state=g.Save();
                try {
                    g.InterpolationMode=zoom<1?InterpolationMode.HighQualityBicubic:InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode=PixelOffsetMode.Half;
                    g.DrawImage(image,target,0,0,image.Width,image.Height,GraphicsUnit.Pixel);
                    if(lasso)DrawContour(g,target);
                } finally {g.Restore(state);}
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
                u.Text(g,"离线改字",u.Title,SnapUi.Ink,u.R(22,12,166,36));
                u.Text(g,"仅在本机处理    ·    "+original.Width+" × "+original.Height+" 像素",
                    u.Mid,SnapUi.Muted,u.R(192,16,370,30),ContentAlignment.MiddleRight);
                Picture(g,original,true);Picture(g,preview,false);
                u.Text(g,"新文字",u.Strong,SnapUi.Ink,u.R(22,246,58,40));
                u.Text(g,"字号",u.Mid,SnapUi.Muted,u.R(322,301,36,36));
                string hint=erase.Checked?"取消勾选可继续改字。":"字号留空自动匹配，过长会缩小。";
                if(contour!=null && preview==null)hint=template==null?"正在分析背景…":"输入新文字后预览圈内效果。";
                TextRenderer.DrawText(g,message??hint,
                    u.Mid,u.R(322,342,240,46),message==null?SnapUi.Muted:SnapUi.Danger,
                    TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.WordBreak|
                    TextFormatFlags.Right|TextFormatFlags.VerticalCenter|TextFormatFlags.PreserveGraphicsClipping);
            }
            protected override void Dispose(bool disposing)
            {
                if(disposing && !closed) {
                    closed=true;
                    if(recognizing!=null)recognizing.Cancel();
                    if(template!=null)template.Dispose();
                    if(preview!=null)preview.Dispose();
                    u.Dispose();
                }
                base.Dispose(disposing);
            }
        }
    }
}
