using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class TestPins230
    {
        const BindingFlags Local=BindingFlags.Instance|BindingFlags.NonPublic;
        static int checks;
        static void Check(bool value,string message){
            if(!value)throw new InvalidOperationException("Pin 2.3: "+message);
            checks++;
        }
        static Control Field(PinSettingsForm form,string name){
            return (Control)typeof(PinSettingsForm).GetField(name,Local).GetValue(form);
        }
        static void Options(){
            const string old="1|0|19|1|0|pinEdit=113|1|114|0|73|0|0|1";
            var legacy=DesktopPinOptions.Parse(old.Split('|'));
            Check(!legacy.Border.Enabled && legacy.Border.Width==2,"existing profiles have no border");
            using(var dialog=new PinSettingsForm(null,0,0,100,options:legacy))
            using(var form=new SettingsForm(Keys.Control|Keys.Alt|Keys.F8,true,10,0,null,
                delegate{throw new Exception("unexpected save");},delegate{},delegate{},delegate{},false,0)){
                form.ConfigureMore(AppDomain.CurrentDomain.BaseDirectory,false,true,false,desktop:legacy);
                var enable=(CheckBox)Field(dialog,"border");
                var color=Field(dialog,"borderColor");
                var size=Field(dialog,"borderWidth");
                Check(!enable.Checked && !color.Enabled && !size.Enabled,"inactive controls");
                enable.Checked=true;
                Check(color.Enabled && size.Enabled,"enable border controls");
                color.GetType().GetProperty("Choice",Local).SetValue(color,Color.FromArgb(0x11,0x02,0x8d),null);
                size.GetType().GetProperty("Value",Local).SetValue(size,5,null);
                string saved=DesktopPinOptions.ApplyPinSettings(old,dialog);
                Check(saved.StartsWith(old+"|"),"retain prior pin and shortcut fields");
                var restored=DesktopPinOptions.Parse(saved.Split('|'));
                Check(!restored.Shadow && restored.Border.Enabled && restored.Border.Rgb==0x11028d &&
                    restored.Border.Width==5,"border without shadow survives reload");
                form.ReflectPinSettings(dialog);
                var copy=DesktopPinOptions.Parse(form.Extra.Split('|')).Border;
                Check(copy.Enabled && copy.Rgb==0x11028d && copy.Width==5,"parent settings preserve border");
                enable.Checked=false;
                var off=DesktopPinOptions.Parse(DesktopPinOptions.ApplyPinSettings(saved,dialog).Split('|'));
                using(var reopened=new PinSettingsForm(null,0,0,100,options:off)){
                    Check(!reopened.BorderOptions.Enabled && reopened.BorderOptions.Rgb==0x11028d &&
                        reopened.BorderOptions.Width==5,"switching off retains color and width");
                }
            }
            var invalid=DesktopPinOptions.Parse((old+"|1|-5|99").Split('|')).Border;
            Check(invalid.Rgb==PinBorder.DefaultRgb && invalid.Width==PinBorder.MaxWidth,"bound invalid data");
        }
        static void Display(){
            using(var source=new Bitmap(21,13)){
                using(var g=Graphics.FromImage(source))g.Clear(Color.Orange);
                foreach(bool shadow in new[]{false,true})
                foreach(int width in new[]{0,1,3,6}){
                    var border=new PinBorder(width!=0,0x17a245,width==0?5:width);
                    int pad=7+border.Padding;
                    using(var rendered=PinWindow.Render(source,source.Size,pad,shadow,border:border)){
                        var inner=new Rectangle(pad,pad,source.Width,source.Height);
                        var outer=Rectangle.Inflate(inner,width,width);
                        bool valid=true;
                        for(int y=0;y<rendered.Height;y++)for(int x=0;x<rendered.Width;x++){
                            Color pixel=rendered.GetPixel(x,y);
                            if(inner.Contains(x,y))valid&=pixel.ToArgb()==Color.Orange.ToArgb();
                            else if(outer.Contains(x,y))valid&=pixel.ToArgb()==border.Ink.ToArgb();
                            else valid&=shadow?pixel.A<=120:pixel.A==0;
                        }
                        Check(valid && (rendered.GetPixel(outer.X-1,outer.Y).A>0)==shadow,
                            "separate image, border and shadow "+width+" / "+shadow);
                    }
                }
            }
        }
        static void Rack(){
            using(var shelf=new PinShelf()){
                shelf.Suspended=true;
                shelf.RackEnabled=true;
                shelf.SetDefaults(true,true);
                shelf.Add(new Bitmap(40,30),plainText:"hanging");
                var hanging=shelf.Pages[0];
                shelf.RackEnabled=false;
                Check(shelf.Pages.Count==0 && !shelf.Floating(hanging) && hanging.PlainText==null,
                    "closing an all-rack shelf releases the images");
                shelf.RackEnabled=true;
                Check(shelf.Pages.Count==0,"reopening cannot resurrect old images");
            }
        }
        internal static int Run(){
            checks=0;Options();Display();Rack();return checks;
        }
    }
}
