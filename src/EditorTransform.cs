using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Windows.Forms;

namespace DefuSnap
{
    // Rotate first, then reflect in the displayed horizontal direction, as in RotateFlipType.
    // Keep the eight possible orientations exact even after many preview operations.
    internal struct ShotTransform
    {
        internal int Turns;
        internal bool Mirrored;
        internal bool Identity {get{return Turns==0 && !Mirrored;}}
        internal bool SwapsAxes {get{return (Turns&1)!=0;}}
        internal void Turn(int steps){Turns=(Turns+(Mirrored?-steps:steps))&3;}
        internal void Flip(bool vertical){if(vertical)Turn(2);Mirrored=!Mirrored;}
        internal PointF Map(PointF p)
        {
            for(int i=0;i<Turns;i++)p=new PointF(-p.Y,p.X);
            if(Mirrored)p.X=-p.X;
            return p;
        }
        internal void Apply(Bitmap image,bool inverse=false)
        {
            if(Identity)return;
            int steps=inverse && !Mirrored?(-Turns)&3:Turns;
            image.RotateFlip((RotateFlipType)(steps+(Mirrored?4:0)));
        }

        // Start with the largest centered rectangle with no exposed corners. In source space
        // its projected sides must fit c*W+s*H <= w and s*W+c*H <= h.
        internal Size Crop(Size source,decimal degrees)
        {
            int w=SwapsAxes?source.Height:source.Width,h=SwapsAxes?source.Width:source.Height;
            if(degrees==0)return new Size(w,h);
            if(Math.Abs(degrees)>45)throw new ArgumentOutOfRangeException("degrees");
            double radians=(double)Math.Abs(degrees)*Math.PI/180,c=Math.Cos(radians),s=Math.Sin(radians);
            double width,height;
            if(2*s*c*Math.Max(w,h)>=Math.Min(w,h) || degrees==45 || degrees==-45){
                // Only the short side constrains the optimum for long images
                // and near a diagonal. Avoid dividing by cos(90°).
                width=w>=h?h/(2*s):w/(2*c);
                height=w>=h?h/(2*c):w/(2*s);
            }else{
                width=(w*c-h*s)/(c*c-s*s);
                height=(h*c-w*s)/(c*c-s*s);
            }
            return new Size(CropSide(w,width),CropSide(h,height));
        }
        static int CropSide(int source,double limit)
        {
            int length=Math.Max(1,(int)limit);
            // Match the source's pixel grid at the center. An extra half-pixel
            // shift can blur every thin stem of small text at e.g. 0.1°.
            // Keep the last pixel on very small crops where it matters more.
            if(length>=32 && (length&1)!=(source&1))length--;
            return length;
        }

        // Use one transform and one resampling pass, always from the original.
        // Preview and export use the same crop even after 90° turns and flips.
        internal void Draw(Graphics g,Bitmap image,Rectangle target,decimal degrees)
        {
            var size=Crop(image.Size,degrees);
            var state=g.Save();
            try{
                g.SetClip(target,CombineMode.Intersect);
                g.TranslateTransform(target.Left+target.Width/2f,target.Top+target.Height/2f);
                g.ScaleTransform(target.Width/(float)size.Width,target.Height/(float)size.Height);
                g.RotateTransform((float)degrees);
                if(Mirrored)g.ScaleTransform(-1,1);
                g.RotateTransform(90*Turns);
                g.TranslateTransform(-image.Width/2f,-image.Height/2f);
                g.InterpolationMode=degrees==0 && size==target.Size?InterpolationMode.NearestNeighbor:InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode=PixelOffsetMode.Half;
                using(var edges=new ImageAttributes()){
                    edges.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(image,new Rectangle(Point.Empty,image.Size),0,0,image.Width,image.Height,GraphicsUnit.Pixel,edges);
                }
            }finally{g.Restore(state);}
        }
        internal Bitmap Straighten(Bitmap image,decimal degrees)
        {
            var size=Crop(image.Size,degrees);
            var result=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppArgb);
            try{
                using(var g=Graphics.FromImage(result)){
                    g.CompositingMode=CompositingMode.SourceCopy;
                    Draw(g,image,new Rectangle(Point.Empty,size),degrees);
                }
                return result;
            }catch{result.Dispose();throw;}
        }
    }

    internal sealed partial class EditorForm
    {
        ShotTransform outputTransform;
        Size straightenedSize;

        void OpenTransformMenu(Rectangle anchor)
        {
            if(selection.IsEmpty || consumed || fastBusy)return;
            CommitPolyline();
            tip=hovered=null;tipTimer.Stop();Invalidate();
            Bitmap image=null;
            bool done=false,pin=false;
            try{
                image=FlattenSelection(true);
                using(var dialog=new TransformDialog(image,PinEnabled,Lossless,ApplyToCollage!=null)){
                    var screen=Screen.FromRectangle(RectangleToScreen(anchor)).WorkingArea;
                    dialog.Location=new Point(screen.Left+(screen.Width-dialog.Width)/2,screen.Top+(screen.Height-dialog.Height)/2);
                    dialog.TopMost=TopMost;
                    if(dialog.ShowDialog(this)!=DialogResult.OK || IsDisposed || consumed)return;
                    outputTransform=dialog.Orientation;
                    var straightened=dialog.TakeStraightened();
                    if(straightened!=null){
                        image.Dispose();image=straightened;
                        straightenedSize=image.Size;
                    }
                    pin=dialog.Pin;
                    done=true;
                }
            }catch(Exception ex){
                AppLog.Fault("旋转与镜像",ex);
                SnapPrompt.Show(this,"无法生成预览，请尝试缩小选区。\r\n"+ex.Message,"一得截图工具");
            }finally{
                if(!done){
                    if(image!=null)image.Dispose();
                    if(!IsDisposed){Activate();RefreshHover();Invalidate();}
                }
            }
            if(done)PublishFinished(image,pin);
        }

        // BakeForHistory has already clipped the selected area and burned in privacy covers.
        // Transform only that safe background and the surviving editable copies.
        void TransformHistory(Bitmap background)
        {
            var t=outputTransform;
            t.Apply(background);
            for(int i=0;i<historyLayers.Count;i++){
                var d=historyLayers[i];
                var p=t.Map(new PointF(d.X-selection.X-selection.Width/2f,d.Y-selection.Y-selection.Height/2f));
                d.X=selection.X+background.Width/2f+p.X;
                d.Y=selection.Y+background.Height/2f+p.Y;
                if(d.Kind==Mode.Lens){
                    // Lenses resample the already transformed background. Transform their
                    // sampling geometry and cuts instead of rotating the sample twice.
                    if(t.SwapsAxes)d.Extent=new SizeF(d.Extent.Height,d.Extent.Width);
                    d.Nodes=Array.ConvertAll(d.Nodes,t.Map);
                    if(d.Cuts!=null)d.Cuts=Array.ConvertAll(d.Cuts,cut=>new Cutout(Array.ConvertAll(cut.Nodes,t.Map),cut.Types));
                }else{
                    d.Angle+=90*t.Turns;
                    d.Mirrored^=t.Mirrored;
                }
                d.Angle=((t.Mirrored?-d.Angle:d.Angle)%360+360)%360;
                historyLayers[i]=d;
            }
        }
    }

    internal sealed class TransformDialog : SnapForm
    {
        readonly SnapUi u=new SnapUi(680,642);
        readonly Bitmap image;
        readonly bool pinEnabled,lossless,collagePiece;
        readonly SnapButton reset,saveButton,pinButton,copyButton;
        readonly TextBox angle;
        readonly AngleSlider slider;
        readonly CheckBox grid;
        decimal degrees;
        bool valid=true;
        Bitmap straightened;
        internal ShotTransform Orientation;
        internal bool Pin {get;private set;}

        internal TransformDialog(Bitmap image,bool pinEnabled,bool lossless,bool collagePiece=false)
        {
            this.image=image;this.pinEnabled=pinEnabled;this.lossless=lossless;this.collagePiece=collagePiece;
            Text="旋转与镜像 · 一得截图工具";
            StartPosition=FormStartPosition.Manual;
            FormBorderStyle=FormBorderStyle.FixedDialog;
            AutoScaleMode=AutoScaleMode.None;
            MinimizeBox=MaximizeBox=ShowInTaskbar=false;
            BackColor=SnapUi.Surface;DoubleBuffered=true;
            ClientSize=u.R(0,0,680,642).Size;
            u.Button(this,"向左旋转 90°","","normal",u.R(22,406,134,38),delegate{Orientation.Turn(-1);RefreshPreview();});
            u.Button(this,"向右旋转 90°","","normal",u.R(166,406,134,38),delegate{Orientation.Turn(1);RefreshPreview();});
            u.Button(this,"水平镜像","","normal",u.R(310,406,116,38),delegate{Flip(false);});
            u.Button(this,"垂直镜像","","normal",u.R(436,406,116,38),delegate{Flip(true);});
            reset=u.Button(this,"还原","","normal",u.R(562,406,96,38),delegate{Orientation=new ShotTransform();SetAngle(0);});
            reset.Enabled=false;
            u.Button(this,"-1°","","normal",u.R(98,456,54,36),delegate{Step(-1);});
            u.Button(this,"-0.1°","","normal",u.R(160,456,70,36),delegate{Step(-.1m);});
            angle=new TextBox{Text="0",AccessibleName="微调角度（度）",MaxLength=10,Font=u.Strong,BorderStyle=BorderStyle.None,
                ForeColor=SnapUi.Ink,BackColor=SnapUi.Surface,TextAlign=HorizontalAlignment.Center};
            Controls.Add(angle);u.FrameInput(angle,u.R(238,456,82,36));
            angle.Enter+=delegate{angle.SelectAll();};
            angle.TextChanged+=delegate{
                decimal value;
                string text=angle.Text.Trim().Replace('−','-').Replace('－','-').Replace('＋','+').Replace('。','.').Replace(',','.');
                valid=decimal.TryParse(text,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture,out value) && Math.Abs(value)<=45 && decimal.Round(value,1)==value;
                if(valid)degrees=value;
                RefreshPreview();
            };
            u.Button(this,"+0.1°","","normal",u.R(328,456,70,36),delegate{Step(.1m);});
            u.Button(this,"+1°","","normal",u.R(406,456,54,36),delegate{Step(1);});
            slider=new AngleSlider(this){Bounds=u.R(68,498,544,36)};
            Controls.Add(slider);
            grid=new CheckBox{Text="辅助网格",Font=u.Mid,ForeColor=SnapUi.Ink,Bounds=u.R(352,14,104,32),Cursor=Cursors.Hand};
            grid.CheckedChanged+=delegate{Invalidate();};
            Controls.Add(grid);
            CancelButton=u.Button(this,"返回编辑","","normal",u.R(22,582,112,40),delegate{DialogResult=DialogResult.Cancel;});
            saveButton=u.Button(this,"另存为","","normal",u.R(pinEnabled?304:414,582,102,40),delegate{Complete(true,false);});
            if(pinEnabled)pinButton=u.Button(this,"钉图","","normal",u.R(416,582,100,40),delegate{Complete(false,true);});
            if(collagePiece)saveButton.Visible=false;
            AcceptButton=copyButton=u.Button(this,collagePiece?"应用到拼图":"完成并复制","","primary",u.R(526,582,132,40),delegate{Complete(false,false);});
        }
        // The preview, input and slider share one decimal angle. A partial
        // entry such as "-" keeps the thumb at the last valid position.
        sealed class AngleSlider : Control
        {
            readonly TransformDialog dialog;
            readonly SnapHover hover;
            int grabOffset;
            internal AngleSlider(TransformDialog dialog)
            {
                this.dialog=dialog;hover=new SnapHover(this);
                BackColor=SnapUi.Surface;Cursor=Cursors.Hand;DoubleBuffered=true;TabStop=true;
                AccessibleRole=AccessibleRole.Slider;AccessibleName="左右拖动微调角度";
            }
            int Radius {get{return Math.Max(1,Width/2-dialog.u.P(12));}}
            int Thumb {get{return Width/2+(int)Math.Round(dialog.degrees*Radius/45);}}
            void MoveTo(int x)
            {
                if(dialog.valid && x-grabOffset==Thumb)return;
                decimal value=Math.Round((x-grabOffset-Width/2)*45m/Radius,1);
                value=Math.Max(-45,Math.Min(45,value));
                if(!dialog.valid || dialog.degrees!=value)dialog.SetAngle(value);
            }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                if(e.Button!=MouseButtons.Left)return;
                Focus();Capture=true;
                grabOffset=e.X-Thumb;
                if(Math.Abs(grabOffset)>dialog.u.P(8)){grabOffset=0;MoveTo(e.X);}
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                if(Capture && e.Button==MouseButtons.Left)MoveTo(e.X);
            }
            protected override void OnMouseUp(MouseEventArgs e)
            {
                if(e.Button==MouseButtons.Left && Capture){MoveTo(e.X);Capture=false;}
            }
            protected override bool IsInputKey(Keys k)
            {return k==Keys.Left || k==Keys.Right || k==Keys.Up || k==Keys.Down || base.IsInputKey(k);}
            protected override void OnKeyDown(KeyEventArgs e)
            {
                if(e.KeyCode==Keys.Left || e.KeyCode==Keys.Down)dialog.Step(-.1m);
                if(e.KeyCode==Keys.Right || e.KeyCode==Keys.Up)dialog.Step(.1m);
            }
            protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
            protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
            protected override void OnPaint(PaintEventArgs e)
            {
                var u=dialog.u;
                using(var marker=new Pen(SnapUi.Muted,Math.Max(1,u.P(1))))
                    e.Graphics.DrawLine(marker,Width/2,Height/2-u.P(7),Width/2,Height/2+u.P(7));
                u.DrawSlider(e.Graphics,Width,Height/2,Thumb,u.P(12),hover.Value,Focused && ShowFocusCues);
            }
        }
        void Flip(bool vertical)
        {
            Orientation.Flip(vertical);
            // A mirror reverses the direction of the displayed correction.
            if(valid)SetAngle(-degrees);
            else{degrees=-degrees;RefreshPreview();}
        }
        void SetAngle(decimal value)
        {
            var text=value.ToString("0.#",CultureInfo.InvariantCulture);
            if(text==angle.Text)RefreshPreview();
            else angle.Text=text;
            angle.SelectAll();
        }
        void Step(decimal amount){SetAngle(Math.Max(-45,Math.Min(45,degrees+amount)));}
        void RefreshPreview()
        {
            reset.Enabled=!valid || degrees!=0 || !Orientation.Identity;
            saveButton.Enabled=copyButton.Enabled=valid;
            if(pinButton!=null)pinButton.Enabled=valid;
            angle.ForeColor=valid?SnapUi.Ink:SnapUi.Danger;
            slider.Invalidate();
            Invalidate();
        }
        internal Bitmap TakeStraightened()
        {
            var result=straightened;straightened=null;return result;
        }
        void Complete(bool save,bool pin)
        {
            if(!valid){angle.Focus();angle.SelectAll();return;}
            try{
                var transform=Orientation;
                if(degrees!=0){
                    straightened=transform.Straighten(image,degrees);
                    if(save && !Exporter.SaveAs(this,straightened,lossless)){
                        straightened.Dispose();straightened=null;return;
                    }
                }else{
                    transform.Apply(image);
                    if(save){
                        // A SaveFileDialog may repaint its owner. The bitmap already
                        // contains the chosen transform while this dialog is open.
                        Orientation=new ShotTransform();
                        bool saved=Exporter.SaveAs(this,image,lossless);
                        Orientation=transform;
                        if(!saved){
                            transform.Apply(image,true);
                            Invalidate();return;
                        }
                    }
                }
                Pin=pin;
                DialogResult=DialogResult.OK;
            }catch(Exception ex){
                AppLog.Fault("旋转与镜像",ex);
                SnapPrompt.Show(this,"无法变换图片，请尝试缩小选区。\r\n"+ex.Message,"一得截图工具");
                DialogResult=DialogResult.Cancel;
            }
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
        {
            if(angle.Focused){
                if(keyData==Keys.Up || keyData==Keys.Down){Step(keyData==Keys.Up ? .1m : -.1m);return true;}
                if(keyData==(Keys.Control|Keys.A)){angle.SelectAll();return true;}
                if(keyData==(Keys.Control|Keys.C) && angle.SelectionLength>0)return base.ProcessCmdKey(ref msg,keyData);
                if((keyData>=Keys.D0 && keyData<=Keys.D9) || (keyData>=Keys.NumPad0 && keyData<=Keys.Decimal)
                    || keyData==Keys.OemMinus || keyData==Keys.Oemplus || keyData==Keys.OemPeriod
                    || keyData==Keys.Oemcomma || keyData==Keys.Back || keyData==Keys.Delete)return base.ProcessCmdKey(ref msg,keyData);
            }
            if(keyData==Keys.Enter || keyData==(Keys.Control|Keys.C)){Complete(false,false);return true;}
            if(Shortcuts.Match(keyData,"save")){Complete(!collagePiece,false);return true;}
            if(pinEnabled && Shortcuts.Match(keyData,"stick")){Complete(false,true);return true;}
            return base.ProcessCmdKey(ref msg,keyData);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            var crop=Orientation.Crop(image.Size,degrees);
            int w=crop.Width,h=crop.Height;
            u.Text(g,"旋转与镜像",u.Title,SnapUi.Ink,u.R(22,12,224,36));
            var size=u.R(462,15,196,30);
            u.Box(g,size,8,SnapUi.Mint,Color.Empty);
            u.Text(g,w+" × "+h+" 像素",u.Strong,SnapUi.Dark,size,ContentAlignment.MiddleCenter);
            u.Box(g,u.R(22,60,636,330),10,SnapUi.Background,SnapUi.Line);
            var box=u.R(32,70,616,310);
            float factor=Math.Min(1f,Math.Min(box.Width/(float)w,box.Height/(float)h));
            int pw=Math.Max(1,(int)Math.Round(w*factor)),ph=Math.Max(1,(int)Math.Round(h*factor));
            var target=new Rectangle(box.X+(box.Width-pw)/2,box.Y+(box.Height-ph)/2,pw,ph);
            if(e.ClipRectangle.IntersectsWith(target)){
                Orientation.Draw(g,image,target,degrees);
                if(grid.Checked && pw>8 && ph>8){
                    using(var dark=new Pen(Color.FromArgb(85,Color.Black)))
                    using(var light=new Pen(Color.FromArgb(140,Color.White))){
                        for(int i=1;i<=3;i++){
                            int x=target.X+pw*i/4,y=target.Y+ph*i/4;
                            g.DrawLine(dark,x+1,target.Top,x+1,target.Bottom-1);
                            g.DrawLine(light,x,target.Top,x,target.Bottom-1);
                            g.DrawLine(dark,target.Left,y+1,target.Right-1,y+1);
                            g.DrawLine(light,target.Left,y,target.Right-1,y);
                        }
                    }
                }
            }
            u.Text(g,"微调角度",u.Strong,SnapUi.Ink,u.R(22,456,74,36));
            u.Text(g,"负值左转，正值右转（±45°）",u.Mid,SnapUi.Muted,u.R(468,456,190,36),ContentAlignment.MiddleRight);
            u.Text(g,"−45°",u.Mid,SnapUi.Muted,u.R(22,498,46,36));
            u.Text(g,"+45°",u.Mid,SnapUi.Muted,u.R(612,498,46,36),ContentAlignment.MiddleRight);
            string hint=!valid?"请输入 -45 到 45 之间的角度，最多保留一位小数。":
                degrees==0?"微调会自动裁去空白角。辅助网格仅供预览，返回编辑可放弃本次变换。":
                "已自动裁去空白角。微调后标注会合并到成图，无法在历史中单独编辑。";
            u.Text(g,hint,u.Mid,valid?SnapUi.Muted:SnapUi.Danger,u.R(22,538,636,30));
        }
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if(disposing){
                if(straightened!=null)straightened.Dispose();
                u.Dispose();
            }
        }
    }
}
