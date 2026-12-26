using System;
using System.Drawing;
using System.Drawing.Drawing2D;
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
    }

    internal sealed partial class EditorForm
    {
        ShotTransform outputTransform;

        void OpenTransformMenu(Rectangle anchor)
        {
            if(selection.IsEmpty || consumed || fastBusy)return;
            CommitPolyline();
            tip=hovered=null;tipTimer.Stop();Invalidate();
            Bitmap image=null;
            bool done=false,pin=false;
            try{
                image=FlattenSelection(true);
                using(var dialog=new TransformDialog(image,PinEnabled,Lossless)){
                    var screen=Screen.FromRectangle(RectangleToScreen(anchor)).WorkingArea;
                    dialog.Location=new Point(screen.Left+(screen.Width-dialog.Width)/2,screen.Top+(screen.Height-dialog.Height)/2);
                    dialog.TopMost=TopMost;
                    if(dialog.ShowDialog(this)!=DialogResult.OK || IsDisposed || consumed)return;
                    outputTransform=dialog.Orientation;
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
        readonly SnapUi u=new SnapUi(680,550);
        readonly Bitmap image;
        readonly bool pinEnabled,lossless;
        readonly SnapButton reset;
        internal ShotTransform Orientation;
        internal bool Pin {get;private set;}

        internal TransformDialog(Bitmap image,bool pinEnabled,bool lossless)
        {
            this.image=image;this.pinEnabled=pinEnabled;this.lossless=lossless;
            Text="旋转与镜像 · 一得截图工具";
            StartPosition=FormStartPosition.Manual;
            FormBorderStyle=FormBorderStyle.FixedDialog;
            AutoScaleMode=AutoScaleMode.None;
            MinimizeBox=MaximizeBox=ShowInTaskbar=false;
            BackColor=SnapUi.Surface;DoubleBuffered=true;
            ClientSize=u.R(0,0,680,550).Size;
            u.Button(this,"向左旋转 90°","","normal",u.R(22,406,134,38),delegate{Orientation.Turn(-1);RefreshPreview();});
            u.Button(this,"向右旋转 90°","","normal",u.R(166,406,134,38),delegate{Orientation.Turn(1);RefreshPreview();});
            u.Button(this,"水平镜像","","normal",u.R(310,406,116,38),delegate{Orientation.Flip(false);RefreshPreview();});
            u.Button(this,"垂直镜像","","normal",u.R(436,406,116,38),delegate{Orientation.Flip(true);RefreshPreview();});
            reset=u.Button(this,"还原","","normal",u.R(562,406,96,38),delegate{Orientation=new ShotTransform();RefreshPreview();});
            reset.Enabled=false;
            CancelButton=u.Button(this,"返回编辑","","normal",u.R(22,490,112,40),delegate{DialogResult=DialogResult.Cancel;});
            u.Button(this,"另存为","","normal",u.R(pinEnabled?304:414,490,102,40),delegate{Complete(true,false);});
            if(pinEnabled)u.Button(this,"钉图","","normal",u.R(416,490,100,40),delegate{Complete(false,true);});
            AcceptButton=u.Button(this,"完成并复制","","primary",u.R(526,490,132,40),delegate{Complete(false,false);});
        }
        void RefreshPreview(){reset.Enabled=!Orientation.Identity;Invalidate();}
        void Complete(bool save,bool pin)
        {
            try{
                var transform=Orientation;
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
            if(keyData==Keys.Enter || keyData==(Keys.Control|Keys.C)){Complete(false,false);return true;}
            if(Shortcuts.Match(keyData,"save")){Complete(true,false);return true;}
            if(pinEnabled && Shortcuts.Match(keyData,"stick")){Complete(false,true);return true;}
            return base.ProcessCmdKey(ref msg,keyData);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            int w=Orientation.SwapsAxes?image.Height:image.Width,h=Orientation.SwapsAxes?image.Width:image.Height;
            u.Text(g,"旋转与镜像",u.Title,SnapUi.Ink,u.R(22,12,224,36));
            var size=u.R(462,15,196,30);
            u.Box(g,size,8,SnapUi.Mint,Color.Empty);
            u.Text(g,w+" × "+h+" 像素",u.Strong,SnapUi.Dark,size,ContentAlignment.MiddleCenter);
            u.Box(g,u.R(22,60,636,330),10,SnapUi.Background,SnapUi.Line);
            var box=u.R(32,70,616,310);
            float factor=Math.Min(1f,Math.Min(box.Width/(float)w,box.Height/(float)h));
            int pw=Math.Max(1,(int)Math.Round(image.Width*factor)),ph=Math.Max(1,(int)Math.Round(image.Height*factor));
            var state=g.Save();
            g.TranslateTransform(box.X+box.Width/2f,box.Y+box.Height/2f);
            if(Orientation.Mirrored)g.ScaleTransform(-1,1);
            g.RotateTransform(90*Orientation.Turns);
            g.InterpolationMode=factor<1?InterpolationMode.HighQualityBicubic:InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.DrawImage(image,new RectangleF(-pw/2f,-ph/2f,pw,ph),new RectangleF(0,0,image.Width,image.Height),GraphicsUnit.Pixel);
            g.Restore(state);
            u.Text(g,"标注和水印会一起变换。返回编辑可放弃本次变换。",u.Mid,SnapUi.Muted,u.R(22,450,636,28));
        }
        protected override void Dispose(bool disposing){base.Dispose(disposing);if(disposing)u.Dispose();}
    }
}
