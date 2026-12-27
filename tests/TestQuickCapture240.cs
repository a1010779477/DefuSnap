using System;
using System.Drawing;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        internal static int TestQuickCapture240(){
            int count=0;
            var old=lastCapture;
            var lines=new string[21];
            RequireEditor(!SnapContext.ReadQuickCapture(new string[0]) &&
                !SnapContext.ReadQuickCapture(new string[20]),"quick capture off for fresh and older settings",ref count);
            foreach(var value in new[]{null,"0","1","invalid"}){
                lines[20]=value;
                RequireEditor(SnapContext.ReadQuickCapture(lines)==(value=="1"),"only explicit quick opt-in",ref count);
            }
            RequireEditor(SnapContext.CaptureAction(null,false,true)==null &&
                SnapContext.CaptureAction(null,true,false)==null,"menu capture and opt-out stay editable",ref count);
            foreach(var action in new[]{"ocr","pin","circle","free"})
                RequireEditor(SnapContext.CaptureAction(action,true,true)==action,"preserve "+action,ref count);
            try{
                lastCapture=null;
                var start=new MouseEventArgs(MouseButtons.Left,1,125,174,0);
                var end=new MouseEventArgs(MouseButtons.Left,1,425,334,0);
                var region=new Rectangle(125,174,300,160);
                foreach(bool enabled in new[]{false,true}){
                    using(var f=new EditorForm(new Bitmap(1100,700))){
                        f.selection=Rectangle.Empty;
                        f.protecting=true;
                        f.DirectAction=SnapContext.CaptureAction(null,true,enabled);
                        f.source.SetPixel(125,174,Color.Lime);
                        int copies=0;
                        bool exact=false;
                        f.Confirmed+=delegate(Bitmap result){
                            using(result)Program.WithImageData(result,Exporter.Png(result),delegate(DataObject data){
                                copies++;
                                exact=result.Size==region.Size && result.GetPixel(0,0).ToArgb()==Color.Lime.ToArgb() &&
                                    data.GetDataPresent("PNG",false) && data.GetDataPresent(DataFormats.Bitmap);
                            });
                        };
                        f.OnMouseDown(start);f.OnMouseUp(start);
                        RequireEditor(!f.consumed && f.selection==Rectangle.Empty && copies==0,"no empty capture",ref count);
                        f.OnMouseDown(start);f.OnMouseMove(end);f.Back();f.OnMouseUp(end);
                        RequireEditor(!f.consumed && copies==0 && f.selection==Rectangle.Empty,"cancel a drag without copying",ref count);
                        f.OnMouseDown(start);f.OnMouseMove(end);
                        RequireEditor(copies==0 && !f.consumed && f.selection==region,"wait for mouse release",ref count);
                        f.OnMouseUp(end);
                        if(!enabled){
                            RequireEditor(!f.consumed && copies==0 && f.selection==region,"normal selection remains editable",ref count);
                            continue;
                        }
                        f.CompleteDirect();
                        RequireEditor(copies==1 && exact && f.consumed,"release copies the selected pixels once",ref count);
                        RequireEditor(lastCapture!=null && lastCapture.Rect==region,"remember quick selection",ref count);
                    }
                }
                using(var f=new EditorForm(new Bitmap(1100,700))){
                    f.selection=Rectangle.Empty;
                    f.DirectAction="quick";
                    using(var g=Graphics.FromImage(f.source))g.Clear(Color.DarkBlue);
                    f.SetWatermarkPreset(new TimeWatermark{Enabled=true,Pixels=18,Detail=0,Transparency=0},new CustomWatermark(),new DateTime(2026,12,26));
                    bool fresh=false,stamped=false;
                    f.Confirmed+=delegate(Bitmap result){
                        using(result){
                            fresh=result.Size==region.Size && result.GetPixel(0,0).ToArgb()==Color.DarkBlue.ToArgb();
                            for(int x=150;x<result.Width && !stamped;x++)
                                for(int y=100;y<result.Height;y++)if(result.GetPixel(x,y).ToArgb()!=Color.DarkBlue.ToArgb()){stamped=true;break;}
                        }
                    };
                    f.RepeatCapture();
                    RequireEditor(fresh && f.consumed,"quick repeat copies new pixels",ref count);
                    RequireEditor(!stamped,"quick capture never activates a preset by itself",ref count);
                }
                foreach(var shape in new[]{Outline.Free,Outline.Polygon}){
                    using(var f=new EditorForm(new Bitmap(850,600))){
                        f.selection=Rectangle.Empty;f.DirectAction="quick";f.outline=shape;
                        bool full=false;
                        f.Confirmed+=delegate(Bitmap result){using(result)full=result.Size==new Size(850,600);};
                        var message=new Message();
                        RequireEditor(f.ProcessCmdKey(ref message,Keys.Control|Keys.A) && full && f.consumed,
                            "select all before drawing a quick outline",ref count);
                    }
                }
            }finally{lastCapture=old;}
            return count;
        }
    }
}
