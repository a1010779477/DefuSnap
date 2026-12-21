using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        bool InkIs(Color expected){return ink.ToArgb()==expected.ToArgb();}

        static EditorForm ToolEditor(string path)
        {
            var form=new EditorForm(new Bitmap(1280,940));
            form.textLook=new TextLook{Family="Arial",Pixels=24,Color=Color.Red,Fill=Color.Transparent};
            form.LoadDrawingStyle(path);
            return form;
        }
        internal static int TestToolPreferences()
        {
            int count=0;
            string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"tools-"+Guid.NewGuid().ToString("N")+".ini");
            var tools=new[]{Mode.Box,Mode.Oval,Mode.Arrow,Mode.Line,Mode.Dash,Mode.Polyline,Mode.Pen,Mode.Number,Mode.Lens};
            var samples=new[]{new Point(100,70),new Point(300,220)};
            var wheel=new MouseEventArgs(MouseButtons.None,0,100,70,120);
            try{
                File.WriteAllLines(path,new[]{"7","-65536","-16777216","0","-1"});
                using(var form=ToolEditor(path)){
                    foreach(var tool in tools){
                        form.Choose(tool);
                        RequireEditor(form.InkIs(Color.Red) && form.SliderValue==(tool==Mode.Number?42:7),"inherit old pen "+tool,ref count);
                    }
                    form.Choose(Mode.Arrow);form.PickArrowStyle(7);
                }
                using(var form=ToolEditor(path)){
                    for(int i=0;i<tools.Length;i++){
                        form.Choose(tools[i]);
                        form.SetSliderValue(tools[i]==Mode.Number?66:i+1);form.FinishSlider(true);
                        form.ApplySample("ink",Color.FromArgb(255,112+i,130,40));
                    }
                    form.Choose(Mode.Text);
                    form.ApplySample("txtInk",Color.DarkSlateBlue);
                    form.ApplySample("txtFill",Color.FromArgb(78,100,100,250));
                    form.ApplySample("txtOutline",Color.DarkGreen);
                    form.Choose(Mode.Eraser);form.WheelLayer(wheel,Keys.None);
                    form.Choose(Mode.Mask);form.InvokeTool("shape2");form.InvokeTool("diam2");
                }
                using(var form=ToolEditor(path)){
                    for(int i=tools.Length-1;i>=0;i--){
                        form.Choose(tools[i]);
                        var mark=form.NewVector(samples);
                        RequireEditor(mark.Tint.ToArgb()==Color.FromArgb(255,112+i,130,40).ToArgb(),"independent color "+tools[i],ref count);
                        RequireEditor(tools[i]==Mode.Number?mark.Size==66:mark.Line==i+1,"independent size "+tools[i],ref count);
                        if(tools[i]==Mode.Arrow)RequireEditor(ArrowStyle(mark)==7,"preserve arrow style",ref count);
                    }
                    form.Choose(Mode.Text);
                    var look=form.textLook;
                    RequireEditor(look.Color.ToArgb()==Color.DarkSlateBlue.ToArgb() && look.Fill.ToArgb()==Color.FromArgb(78,100,100,250).ToArgb()
                        && look.Outline.ToArgb()==Color.DarkGreen.ToArgb(),"independent text colors",ref count);
                    form.Choose(Mode.Mask);RequireEditor(form.diameter==2,"mask diameter",ref count);
                    form.Choose(Mode.Eraser);RequireEditor(form.SliderValue==36,"eraser size",ref count);
                    form.Choose(Mode.Pen);form.WheelLayer(wheel,Keys.None);
                    form.Choose(Mode.Number);form.WheelLayer(wheel,Keys.None);
                    form.Choose(Mode.Line);
                    form.initialValue=form.SliderValue;form.SetSliderValue(31);form.FinishSlider(false);
                    var old=form.NewVector(samples);old.Line=19;old.Tint=Color.Orange;
                    form.decals.Add(old);form.active=0;form.LoadMarkStyle(old);
                    form.ApplySample("ink",Color.Purple);
                    form.ExtraMarkDown(new MouseEventArgs(MouseButtons.Left,1,400,300,0));
                    RequireEditor(form.SliderValue==4 && form.InkIs(Color.Purple),"do not inherit an old mark's width",ref count);
                }
                using(var form=ToolEditor(path))
                using(var nested=ToolEditor(path)){
                    form.Choose(Mode.Pen);RequireEditor(form.SliderValue==8,"wheel pen",ref count);
                    form.Choose(Mode.Number);RequireEditor(form.SliderValue==71,"wheel number",ref count);
                    form.Choose(Mode.Line);RequireEditor(form.SliderValue==4 && form.InkIs(Color.Purple),"cancel pending width",ref count);
                    var stale=form.NewVector(samples);stale.Tint=Color.Teal;stale.Line=17;
                    form.decals.Add(stale);form.active=0;form.LoadMarkStyle(stale);
                    form.ClearAllMarks();
                    RequireEditor(form.decals.Count==0 && form.SliderValue==4 && form.InkIs(Color.Purple),"restore line defaults on clear",ref count);
                    nested.Choose(Mode.Oval);nested.ApplySample("ink",Color.Gold);
                    form.Choose(Mode.Oval);form.SetSliderValue(29);form.FinishSlider(true);
                }
                File.AppendAllLines(path,new[]{"Dash.Size=9999","Box.Ink=bad","OtherTool.Size=40"});
                using(var form=ToolEditor(path)){
                    form.Choose(Mode.Oval);
                    RequireEditor(form.SliderValue==29 && form.InkIs(Color.Gold),"nested editor does not overwrite unrelated changes",ref count);
                    form.Choose(Mode.Dash);
                    RequireEditor(form.SliderValue==7 && form.InkIs(Color.FromArgb(255,116,130,40)),"invalid size isolated",ref count);
                    form.Choose(Mode.Box);form.InvokeTool("color3");
                }
                var lines=File.ReadAllLines(path);
                RequireEditor(lines[0]=="7" && lines[1]=="-65536" && lines[5]=="7" && Array.IndexOf(lines,"OtherTool.Size=40")>=0,"preserve legacy and unknown rows",ref count);
                lines[1]="bad";File.WriteAllLines(path,lines);
                using(var form=ToolEditor(path)){
                    form.Choose(Mode.Box);
                    RequireEditor(form.InkIs(palette[3]) && form.SliderValue==1,"palette changes only the tool color",ref count);
                    form.Choose(Mode.Arrow);
                    RequireEditor(form.arrowStyle==7 && form.SliderValue==3,"malformed legacy color isolated",ref count);
                    form.Choose(Mode.Number);
                    var number=form.NewVector(samples);
                    form.decalStart=number;number.Size=89;form.decals.Add(number);form.active=0;
                    form.CommitDecal();
                }
                using(var form=ToolEditor(path)){
                    form.Choose(Mode.Number);
                    RequireEditor(form.SliderValue==89,"remember drag-resized number",ref count);
                }
            }finally{File.Delete(path);File.Delete(path+".new");}
            return count;
        }
    }
}
