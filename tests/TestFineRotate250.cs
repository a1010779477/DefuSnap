using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class TestFineRotate250
    {
        static void Check(bool ok,string label,ref int count)
        {
            if(!ok)throw new InvalidOperationException("Straighten: "+label);
            count++;
        }
        static void Click(TransformDialog dialog,string text)
        {
            foreach(Control c in dialog.Controls)if(c.Enabled && c.Text==text){
                c.GetType().GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(c,new object[]{EventArgs.Empty});
                return;
            }
            throw new InvalidOperationException("Missing transform button: "+text);
        }
        static TextBox Input(TransformDialog dialog)
        {
            foreach(Control c in dialog.Controls)if(c is TextBox)return (TextBox)c;
            throw new InvalidOperationException("Missing angle input");
        }
        static void Pointer(Control slider,string name,int x)
        {
            var e=new MouseEventArgs(MouseButtons.Left,1,x,slider.Height/2,0);
            slider.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(slider,new object[]{e});
        }
        static int Thumb(Control slider)
        {
            return (int)slider.GetType().GetProperty("Thumb",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(slider,null);
        }
        static void Slider(Bitmap image,ref int count)
        {
            float old=SnapUi.TestScale;
            try{
                foreach(float scale in new[]{.85f,1f,1.25f,1.5f,2f,2.5f}){
                    SnapUi.TestScale=scale;
                    using(var host=new Panel{Size=new Size(1800,1700)})
                    using(var dialog=new TransformDialog(image,true,true)){
                        dialog.TopLevel=false;dialog.FormBorderStyle=FormBorderStyle.None;
                        host.Controls.Add(dialog);host.CreateControl();dialog.Visible=true;dialog.CreateControl();
                        Control slider=null;
                        foreach(Control c in dialog.Controls)if(c.AccessibleRole==AccessibleRole.Slider)slider=c;
                        var box=Input(dialog);
                        Check(slider!=null && slider.Top>box.Bottom && slider.Bottom<((Control)dialog.AcceptButton).Top &&
                            dialog.ClientRectangle.Contains(slider.Bounds),"slider layout at "+scale,ref count);
                        int middle=slider.Width/2;
                        Check(Thumb(slider)==middle,"initial center",ref count);
                        box.Text="-12.3";
                        int left=Thumb(slider);
                        Check(left<middle && box.Text=="-12.3","text moves slider left",ref count);
                        Click(dialog,"水平镜像");
                        Check(Thumb(slider)==2*middle-left && box.Text=="12.3","mirror updates slider",ref count);
                        Click(dialog,"还原");
                        Check(Thumb(slider)==middle && box.Text=="0","reset centers slider",ref count);
                        Pointer(slider,"OnMouseDown",middle);
                        Pointer(slider,"OnMouseMove",-5);
                        Check(box.Text=="-45" && Thumb(slider)<middle,"left drag clamps and updates live",ref count);
                        Pointer(slider,"OnMouseMove",slider.Width+5);
                        Check(box.Text=="45" && Thumb(slider)>middle,"right drag clamps and updates live",ref count);
                        Pointer(slider,"OnMouseUp",middle);
                        Check(box.Text=="0" && !slider.Capture,"release at center",ref count);
                        box.Text="0.1";
                        int start=Thumb(slider);
                        Pointer(slider,"OnMouseDown",start);
                        Pointer(slider,"OnMouseUp",start);
                        Check(box.Text=="0.1","grabbing preserves typed precision",ref count);
                        box.Text="-";
                        Check(Thumb(slider)==start && !((Control)dialog.AcceptButton).Enabled,"incomplete text",ref count);
                        Pointer(slider,"OnMouseDown",0);
                        Pointer(slider,"OnMouseUp",0);
                        Check(box.Text=="-45" && ((Control)dialog.AcceptButton).Enabled,"slider corrects invalid text",ref count);
                        Click(dialog,"完成并复制");
                        using(var result=dialog.TakeStraightened())
                            Check(result!=null && result.Size==new ShotTransform().Crop(image.Size,-45),"slider controls output crop",ref count);
                    }
                }
            }finally{SnapUi.TestScale=old;}
        }
        internal static int Run()
        {
            int count=0;
            var transform=new ShotTransform();
            foreach(var size in new[]{new Size(401,300),new Size(300,401),new Size(181,181),
                new Size(49,971),new Size(1,27)}){
                using(var image=new Bitmap(size.Width,size.Height)){
                    using(var g=Graphics.FromImage(image))g.Clear(Color.RoyalBlue);
                    foreach(var angle in new[]{-.1m,1,3,-23.4m,44.9m,45,-45}){
                        using(var result=transform.Straighten(image,angle)){
                            int w=result.Width,h=result.Height;
                            double a=Math.Abs((double)angle)*Math.PI/180;
                            Check(w*Math.Cos(a)+h*Math.Sin(a)<=size.Width+1 &&
                                h*Math.Cos(a)+w*Math.Sin(a)<=size.Height+1,"all corners inside source",ref count);
                            foreach(var x in new[]{0,w-1})foreach(var y in new[]{0,h-1}){
                                Color p=result.GetPixel(x,y);
                                Check(p.A==255 && p.B>210 && p.R<100,"no blank corner "+size+" at "+angle,ref count);
                            }
                            if(size.Width==401 && angle==3)
                                Check(w>=385 && h>=278 && w<401 && h<300,"retain the usable image",ref count);
                        }
                    }
                }
            }
            // A one-pixel cross models small text strokes independently of
            // installed fonts. Keep the center sharp and antialias the slope.
            using(var chart=new Bitmap(700,140)){
                using(var g=Graphics.FromImage(chart)){
                    g.Clear(Color.White);
                    g.FillRectangle(Brushes.Black,0,70,700,1);
                    g.FillRectangle(Brushes.Black,350,0,1,140);
                }
                foreach(var angle in new[]{.1m,1m}){
                    using(var result=transform.Straighten(chart,angle)){
                        int x=result.Width/2,y=result.Height/2,blended=0;
                        Check(result.GetPixel(x,y-6).R<64 && result.GetPixel(x-6,y).R<64,
                            "sharp thin strokes near center at "+angle,ref count);
                        for(int column=10;column<result.Width-10;column++){
                            if(Math.Abs(column-x)<4)continue;
                            int darkest=255;
                            for(int row=y-9;row<=y+9;row++)
                                darkest=Math.Min(darkest,result.GetPixel(column,row).R);
                            if(darkest>15 && darkest<170)blended++;
                        }
                        Check(blended>result.Width/4,"smooth oblique edges at "+angle,ref count);
                    }
                }
            }
            using(var image=new Bitmap(400,256)){
                Slider(image,ref count);
                using(var g=Graphics.FromImage(image)){
                    g.FillRectangle(Brushes.White,0,76,400,104);
                    g.FillRectangle(Brushes.Red,304,124,12,8);
                    g.FillRectangle(Brushes.Blue,84,124,12,8);
                }
                using(var dialog=new TransformDialog(image,false,true)){
                    var input=Input(dialog);
                    foreach(string invalid in new[]{"-","46","-45.1","1.21","abc"}){
                        input.Text=invalid;
                        Check(!((Control)dialog.AcceptButton).Enabled,"reject "+invalid,ref count);
                    }
                    Click(dialog,"还原");
                    input.Text="-3";
                    Click(dialog,"向右旋转 90°");Click(dialog,"还原");
                    var reset=dialog.Orientation;
                    Check(input.Text=="0" && reset.Identity,"reset correction and orientation",ref count);
                    Click(dialog,"-1°");Click(dialog,"-0.1°");
                    Check(input.Text=="-1.1","negative fine steps",ref count);
                    Click(dialog,"返回编辑");
                    Check(dialog.DialogResult==DialogResult.Cancel && image.Size==new Size(400,256) &&
                        image.GetPixel(310,128).R==255 && dialog.TakeStraightened()==null,"cancel leaves source intact",ref count);
                }
                using(var dialog=new TransformDialog(image,true,true)){
                    var input=Input(dialog);
                    input.Text="+1.9";Click(dialog,"+1°");Click(dialog,"+0.1°");
                    Check(input.Text=="3","stepping avoids floating point drift",ref count);
                    foreach(Control c in dialog.Controls)if(c is CheckBox)((CheckBox)c).Checked=true;
                    Click(dialog,"钉图");
                    using(var result=dialog.TakeStraightened()){
                        Check(dialog.Pin && dialog.DialogResult==DialogResult.OK && result!=null,"pin corrected image",ref count);
                        int x=result.Width/2,y=result.Height/2;
                        Check(result.GetPixel(x+110,y+6).G<25 && result.GetPixel(x-110,y-6).B>230 &&
                            result.GetPixel(x-110,y-6).R<25,"positive angle turns clockwise",ref count);
                        Check(result.GetPixel(x,0).A==0 && result.GetPixel(x,y).ToArgb()==Color.White.ToArgb(),
                            "retain transparency and omit preview grid",ref count);
                        using(var preview=new Bitmap(result.Width+10,result.Height+10)){
                            using(var g=Graphics.FromImage(preview))transform.Draw(g,image,new Rectangle(new Point(5,5),result.Size),3);
                            Check(preview.GetPixel(1,1).A==0 && preview.GetPixel(x+115,y+11)==result.GetPixel(x+110,y+6),
                                "preview matches the exported crop",ref count);
                        }
                    }
                }
                using(var dialog=new TransformDialog(image,true,true)){
                    var input=Input(dialog);
                    input.Text="-3";Click(dialog,"向右旋转 90°");Click(dialog,"水平镜像");
                    Check(input.Text=="3","mirroring reverses displayed angle",ref count);
                    Click(dialog,"完成并复制");
                    using(var result=dialog.TakeStraightened()){
                        Check(!dialog.Pin && result.Height>result.Width && result.GetPixel(result.Width/2-6,result.Height/2+110).G<25 &&
                            result.GetPixel(result.Width/2-6,result.Height/2+110).R>230,"combined rotation and mirror",ref count);
                    }
                }
                Check(image.Size==new Size(400,256) && image.GetPixel(310,128).ToArgb()==Color.Red.ToArgb(),
                    "no repeated resampling of input",ref count);
            }
            return count+EditorForm.CheckStraightenedHistory();
        }
    }

    internal sealed partial class EditorForm
    {
        internal static int CheckStraightenedHistory()
        {
            int checks=0;
            using(var f=new EditorForm(new Bitmap(600,480))){
                f.selection=new Rectangle(80,60,400,260);
                f.mode=Mode.Line;f.ink=Color.Red;f.stroke=8;
                f.CommitVector(new[]{new Point(100,200),new Point(200,260)});
                var transform=f.outputTransform;
                var selection=f.selection;
                f.straightenedSize=transform.Crop(selection.Size,2);
                var origin=f.DesktopOrigin.Value;
                RequireEditor(origin.Size==f.straightenedSize && Math.Abs(origin.X+origin.Width/2-280)<=1 &&
                    Math.Abs(origin.Y+origin.Height/2-190)<=1,"center corrected pin",ref checks);
                // Simulate the history callback. No sidecar writer or layer export
                // may run, even if an editable mark intersected the cropped area.
                f.SaveProject(null,null);
                RequireEditor(f.selection==new Rectangle(80,60,400,260) && f.decals.Count==1,
                    "straightening does not change the original selection or marks",ref checks);
            }
            return checks;
        }
    }
}
