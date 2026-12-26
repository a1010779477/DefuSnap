using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace DefuSnap
{
    // Every form is a child with no desktop window. All documents are synthetic.
    internal static class TestLayout
    {
        const BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Instance;
        static readonly string root=AppDomain.CurrentDomain.BaseDirectory;
        static int pages;
        static readonly HashSet<string> issues=new HashSet<string>();
        static object Read(object owner,string name){return owner.GetType().GetField(name,Flags).GetValue(owner);}
        static void Call(object owner,string name,int arg){owner.GetType().GetMethod(name,Flags).Invoke(owner,new object[]{arg});}
        static string Id(Control c){return c.GetType().Name+" "+(String.IsNullOrEmpty(c.Text)?c.AccessibleName:c.Text);}
        static void Inspect(Control host,string name){
            if(!(host is Form || host is Panel))return;
            var visible=new List<Control>();
            foreach(Control child in host.Controls){
                if(!child.Visible || child.Width<=1 || child.Height<=1)continue;
                foreach(var other in visible){
                    Rectangle cross=Rectangle.Intersect(child.Bounds,other.Bounds);
                    if(cross.Width>1 && cross.Height>1)issues.Add(name+" "+SnapUi.TestScale+" overlaps "+Id(other)+" / "+Id(child)+" "+cross);
                }
                visible.Add(child);Inspect(child,name);
            }
        }
        static void InspectForm(Form f,string name){
            if(f.TopLevel){
                var expected=((SnapUi)Read(f,"u")).TestClientSize;
                f.TopLevel=false;
                f.FormBorderStyle=FormBorderStyle.None;
                var surface=new Panel{Size=new Size(expected.Width+100,expected.Height+100)};
                surface.Controls.Add(f);
                f.Disposed+=delegate{surface.Dispose();};
                f.MinimumSize=Size.Empty;
                f.ClientSize=expected;
                f.Visible=true;f.CreateControl();f.ClientSize=expected;
                if(f.ClientSize!=expected)issues.Add(name+" clipped to "+f.ClientSize+" expected "+expected);
            }
            f.PerformLayout();Inspect(f,name);pages++;
            if((SnapUi.TestScale==1 || SnapUi.TestScale==2) && Environment.GetEnvironmentVariable("YIDE_LAYOUT_PREVIEW")=="1"){
                if(SnapUi.TestScale==2 && (f is SettingsForm || f is GuideForm)){
                    // A Windows Form itself is capped at the test monitor's virtual size.
                    // Render real hosted panels separately at 200% for visual review.
                    foreach(Control c in f.Controls)if(c is Panel && c.Visible && c.Left>0){
                        using(var image=new Bitmap(c.Width,c.Height)){
                            c.DrawToBitmap(image,new Rectangle(Point.Empty,c.Size));
                            image.Save(Path.Combine(root,name+"-panel-"+c.Width+".png"),System.Drawing.Imaging.ImageFormat.Png);
                        }
                    }
                }
                if(SnapUi.TestScale!=1)return;
                using(var bitmap=new Bitmap(f.Width,f.Height)){
                    f.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));
                    bitmap.Save(Path.Combine(root,name+".png"),System.Drawing.Imaging.ImageFormat.Png);
                }
            }
        }
        static void Check(bool ok,string s){if(!ok)throw new InvalidOperationException(s);}
        static void CheckMenu(float scale){
            if(SystemInformation.HighContrast)return;
            using(var menu=new ContextMenuStrip()){
                LightMenu.Style(menu,true);
                var capture=new ToolStripMenuItem("截图"){ShortcutKeyDisplayString="Ctrl + Alt + F8"};
                menu.Items.Add(capture);
                var pin=new ToolStripMenuItem("剪切板钉图"){ShortcutKeyDisplayString="F3"};
                menu.Items.Add(pin);
                LightMenu.FitShortcuts(menu);
                var history=menu.Items.Add("历史截图");
                menu.Items.Add("设置");
                menu.CreateControl();menu.PerformLayout();
                menu.Size=menu.GetPreferredSize(Size.Empty);menu.PerformLayout();
                history.Select();
                int width=Math.Min(capture.Width,menu.ClientSize.Width);
                int labels=TextRenderer.MeasureText(capture.Text,menu.Font).Width+
                    TextRenderer.MeasureText(capture.ShortcutKeyDisplayString,menu.Font).Width;
                Check(width>=labels+72*scale,"menu label/shortcut spacing "+scale);
                Check(capture.Height>=menu.Font.Height+4*scale,"menu row height "+scale);
                using(var image=new Bitmap(menu.Width,menu.Height)){
                    menu.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));
                    int y=history.Bounds.Top+history.Height/2;
                    int x=menu.ClientSize.Width-(int)Math.Round(14*scale);
                    Check(image.GetPixel(x,y).ToArgb()==SnapUi.Hover.ToArgb(),"menu highlight clipped "+scale);
                }
                pin.ShortcutKeyDisplayString=SettingsForm.FormatHotkey(Keys.Control|Keys.Shift|Keys.Back);
                LightMenu.FitShortcuts(menu);
                menu.Size=menu.GetPreferredSize(Size.Empty);menu.PerformLayout();
                int combined=TextRenderer.MeasureText(pin.Text,pin.Font).Width+
                    TextRenderer.MeasureText(pin.ShortcutKeyDisplayString,pin.Font).Width;
                Check(Math.Min(pin.Width,menu.ClientSize.Width)>=combined+72*scale,"long clipboard shortcut "+scale);
                pin.ShortcutKeyDisplayString="F3";
                LightMenu.FitShortcuts(menu);
                menu.Size=menu.GetPreferredSize(Size.Empty);menu.PerformLayout();
                Check(Math.Min(pin.Width,menu.ClientSize.Width)==width,"reset menu width "+scale);
            }
        }
        internal static int Run(){
            pages=0;issues.Clear();
            try{
                string dir=Path.Combine(root,"layout-data");
                Directory.CreateDirectory(dir);
                var store=new HistoryStore(dir);
                var file=Path.Combine(root,"layout.png");
                using(var image=new Bitmap(80,82))image.Save(file,System.Drawing.Imaging.ImageFormat.Png);
                foreach(float scale in new[]{.85f,1f,1.25f,1.5f,1.75f,2f,2.5f}){
                    SnapUi.TestScale=scale;
                    CheckMenu(scale);
                    using(var settings=new SettingsForm(Keys.Alt|Keys.A,true,1000,0,null,delegate{return null;},delegate{},delegate{},delegate{},true,0)){
                        settings.ConfigureMore(dir,false,true,true,true,true,28,0,true);
                        settings.ReflectDelay(999,false);
                        for(int i=0;i<((Panel[])Read(settings,"pages")).Length;i++){
                            Call(settings,"ShowPage",i);InspectForm(settings,"settings-"+i);
                            if(i==5){
                                settings.ShowWatermarkTab(true);
                                InspectForm(settings,"watermark-text");
                                settings.ConfigureOtherWatermark(new CustomWatermark{UseImage=true});
                                InspectForm(settings,"watermark-image");
                            }
                            if(i!=1)continue;
                            var detect=(CheckBox)Read(settings,"detectToggle");
                            Check(detect.Visible && detect.Checked && detect.Parent.ClientRectangle.Contains(detect.Bounds),
                                "capture detection toggle visible "+scale);
                            int labels=0;
                            foreach(Control c in detect.Parent.Controls){
                                if(!(c is Label) || (c.Text!=detect.AccessibleName && c.Text!=detect.AccessibleDescription))continue;
                                Check(c.Visible && c.Parent.ClientRectangle.Contains(c.Bounds) &&
                                    TextRenderer.MeasureText(c.Text,c.Font).Width<=c.Width,"capture detection text fits "+scale);
                                labels++;
                            }
                            Check(labels==2,"capture detection title and help "+scale);
                        }
                    }
                    using(var dialog=new ToolbarDialog(new ToolbarLayout()))InspectForm(dialog,"toolbar");
                    using(var dialog=new ToolbarDialog(new ToolbarLayout(true)))InspectForm(dialog,"tray");
                    using(var dialog=new CodeResultDialog("https://example.org/path?a=12&b=34",delegate{}))InspectForm(dialog,"barcode");
                    using(var bitmap=new Bitmap(file))
                    using(var dialog=new TransformDialog(bitmap,true,true))InspectForm(dialog,"transform");
                    using(var stamp=new SettingsForm(new TimeWatermark{Enabled=true},new CustomWatermark{Text="仅供本次使用"},new DateTime(2026,12,25,16,30,10))){
                        InspectForm(stamp,"capture-time");
                        stamp.ShowWatermarkTab(true);
                        InspectForm(stamp,"capture-stamp");
                        stamp.ConfigureOtherWatermark(new CustomWatermark{UseImage=true});
                        InspectForm(stamp,"capture-picture");
                    }
                    foreach(int corner in new[]{0,6}){
                        var desktop=new Rectangle(-1920,-500,4480,1940);
                        using(var dialog=new CoordinateDialog(desktop,new Rectangle(-30,40,800,600),corner))
                            InspectForm(dialog,"coordinates-"+corner);
                    }
                    using(var picker=new DelayPicker(999,true,"Ctrl + Alt + F8")){
                        var field=(TextBox)Read(picker,"custom");
                        Check(field.Text=="999" && picker.Seconds==999,"999 second restoration");
                        field.Text="0";Check(picker.Seconds==0,"reject zero");
                        field.Text="1000";Check(picker.Seconds==0,"reject four digits");
                        field.Text="123";Check(picker.Seconds==123,"custom number");
                        Call(picker,"SelectTime",5);Check(picker.Seconds==5 && field.Text=="5","preset restores field");
                        field.Text="999";InspectForm(picker,"delay");
                        var check=(CheckBox)Read(picker,"useKey");
                        using(var sample=new Bitmap(check.Width,check.Height)){
                            foreach(bool value in new[]{false,true}){
                                check.Checked=value;
                                check.DrawToBitmap(sample,check.ClientRectangle);
                                Check(sample.GetPixel(sample.Width-2,2).ToArgb()==SnapUi.Background.ToArgb(),"delay checkbox background");
                            }
                        }
                    }
                    using(var contact=new ContactForm()){InspectForm(contact,"author");}
                    using(var group=new ContactForm(true)){
                        InspectForm(group,"group");Check(((TextBox)Read(group,"number")).Text=="621808125040" && Read(group,"card")!=null,"group resource");
                    }
                    using(var guide=new GuideForm()){
                        InspectForm(guide,"guide");
                        var topics=(System.Collections.IList)Read(guide,"topics");
                        Check(topics.Count>=16,"missing manual subjects");
                        for(int i=1;i<topics.Count;i++){Call(guide,"SelectTopic",i);InspectForm(guide,"guide-"+i);}
                        var search=(TextBox)Read(guide,"query");
                        search.Text="999";Check((int)Read(guide,"page")==1,"delay manual search");
                        search.Text="NoSuchCommand";Check((int)Read(guide,"page")==-1,"empty search");
                        search.Clear();Check((int)Read(guide,"page")==0,"reset manual");
                    }
                    using(var f=new PinSettingsForm(null,0,0,100,true,false))InspectForm(f,"pin");
                    using(var f=new PinSettingsForm(null,1,200,180,true,true))InspectForm(f,"rack");
                    using(var f=new HistoryRules(store,true))InspectForm(f,"rules-new");
                    using(var f=new HistoryRules(store,false))InspectForm(f,"rules");
                    using(var f=new HistoryRename(store,file))InspectForm(f,"rename");
                    using(var f=new HistoryCapacity(1000,1000))InspectForm(f,"capacity");
                    using(var f=new HistoryForm(store,delegate{return true;}){PinsEnabled=true})InspectForm(f,"history");
                    using(var f=new HistoryForm(store,delegate{return true;},true))InspectForm(f,"history-trim");
                    using(var f=new ImageImportForm())InspectForm(f,"import");
                    using(var f=new StickerPicker(true,Path.Combine(dir,"stickers")))InspectForm(f,"stickers");
                    using(var f=new BatchSaveForm(new List<BatchFile>{new BatchFile{Source=file}}))InspectForm(f,"batch");
                    using(var f=new CollageForm(new[]{file,file}))InspectForm(f,"collage");
                }
            }finally{SnapUi.TestScale=0;}
            Check(issues.Count==0,String.Join(Environment.NewLine,issues));
            Console.WriteLine("PASS layout: "+pages+" offscreen views, 85%-250%");
            return pages;
        }
        [STAThread] public static int Main(){
            Application.EnableVisualStyles();
            try{Run();return 0;}catch(Exception ex){Console.WriteLine(ex);return 1;}
        }
    }
}
