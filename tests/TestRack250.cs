using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class TestRack250
    {
        const BindingFlags Local=BindingFlags.Instance|BindingFlags.NonPublic;
        static int checks;
        static void Check(bool ok,string name)
        {
            if(!ok)throw new InvalidOperationException("Rack drag: "+name);
            checks++;
        }
        static T Field<T>(object item,string name)
        {
            return (T)item.GetType().GetField(name,Local).GetValue(item);
        }
        static object Hit(PinStrip strip,string action)
        {
            foreach(object hit in Field<IList>(strip,"hits")){
                if(hit.GetType().GetField("Action").GetValue(hit).ToString()==action)return hit;
            }
            return null;
        }
        static RectangleF Target(PinStrip strip,string action)
        {
            object hit=Hit(strip,action);
            return hit==null?RectangleF.Empty:(RectangleF)hit.GetType().GetField("Rect").GetValue(hit);
        }
        static void Set(object target,string name,object value)
        {
            target.GetType().GetField(name,Local).SetValue(target,value);
        }
        static void Mouse(PinGlass window,string action,Point p)
        {
            window.GetType().GetMethod(action,Local).Invoke(window,new object[]{new MouseEventArgs(MouseButtons.Left,1,p.X,p.Y,0)});
        }
        // Seed a press without taking OS capture from the foreground app.
        static Point Press(PinStrip strip,string action)
        {
            var hit=Target(strip,action);
            float scale=Field<float>(strip,"S");
            var start=new Point((int)((hit.Left+hit.Width/2)*scale),(int)((hit.Top+hit.Height/2)*scale));
            Set(strip,"press",Hit(strip,action));Set(strip,"anchor",start);
            return start;
        }
        static void DragOut(PinStrip strip,Point landing)
        {
            var start=Press(strip,"Picture");
            Mouse(strip,"OnMouseMove",start);
            Check(Field<object>(strip,"badge")==null,"stationary click does not start a drag");
            var end=strip.PointToClient(landing);
            Mouse(strip,"OnMouseMove",end);
            Check(Field<object>(strip,"badge")!=null,"beyond drag threshold previews the transfer");
            Mouse(strip,"OnMouseUp",end);
            Check(Field<object>(strip,"badge")==null && Field<object>(strip,"press")==null,"release clears the drag preview");
        }
        static int Cards(PinStrip strip)
        {
            strip.Open(false);
            return Field<List<PinnedPage>>(strip,"cards").Count;
        }
        static void Settings()
        {
            using(var shelf=new PinShelf())
            using(var parent=new Panel())
            using(var dialog=new PinSettingsForm(shelf,2,40,125,false,false)){
                shelf.Suspended=true;
                dialog.TopLevel=false;
                parent.Controls.Add(dialog);
                dialog.Visible=true;
                int writes=0;
                bool allow=true;
                dialog.Changed+=delegate{
                    writes++;
                    if(!allow)return false;
                    shelf.LinkDrag=dialog.LinkDrag;
                    shelf.ShowHints=dialog.ShowHints;
                    shelf.RackEnabled=dialog.RackEnabled;
                    return true;
                };
                typeof(PinSettingsForm).GetMethod("OnShown",Local).Invoke(dialog,new object[]{EventArgs.Empty});
                var link=Field<CheckBox>(dialog,"link");
                var hints=Field<CheckBox>(dialog,"hints");
                var rack=Field<CheckBox>(dialog,"rack");
                Check(!link.Visible && writes==0,"no link control for a disabled rack");
                rack.Checked=true;
                Check(writes==1 && link.Visible && !link.Checked && link.Enabled && !hints.Checked && link.AccessibleName=="拖动钉图" &&
                    !link.Bounds.IntersectsWith(hints.Bounds),"empty rack settings work with hidden hints");
                link.Checked=true;
                var preview=Field<PinShelf>(shelf,"previewShelf");
                Check(writes==2 && shelf.LinkDrag && preview.LinkDrag && !preview.ShowHints && preview.Pages.Count>0,
                    "saved mode is mirrored by preview even without real pins");
                hints.Checked=true;
                Check(preview.ShowHints && preview.LinkDrag,"revealed hints honor saved mode");
                allow=false;
                link.Checked=false;
                Check(writes==4 && link.Checked && shelf.LinkDrag && preview.LinkDrag,"failed change rolls back once");
                Button reset=null;
                foreach(Control c in dialog.Controls)if(c.Text=="恢复默认")reset=(Button)c;
                reset.PerformClick();
                Check(writes==5 && link.Checked && rack.Checked && link.Visible && dialog.ScalePercent==125 &&
                    dialog.StyleIndex==2 && Field<PinShelf>(shelf,"previewShelf").LinkDrag,"failed reset restores prior preview");
                allow=true;
                reset.PerformClick();
                Check(writes==6 && !link.Checked && !shelf.LinkDrag && !rack.Checked && !link.Visible &&
                    Field<PinShelf>(shelf,"previewShelf")==null,"reset defaults to desktop files");
                shelf.LinkDrag=true;
                using(var next=new PinSettingsForm(shelf,0,0,100,true,true))
                    Check(next.LinkDrag,"dialog reads a change made on the real rack");
            }
        }
        static void Destination()
        {
            var file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"desktop-"+Guid.NewGuid().ToString("N")+".png");
            try{
                using(var sample=new Bitmap(20,16))sample.Save(file,System.Drawing.Imaging.ImageFormat.Png);
                using(var shelf=new PinShelf()){
                    shelf.RackEnabled=true;
                    shelf.SetDefaults(true,false);
                    shelf.Add(new Bitmap(31,17));
                    shelf.AddFiles(new[]{file,file});
                    var strip=Field<PinStrip>(shelf,"strip");
                    Check(shelf.Pages.Count==3 && Cards(strip)==0 && shelf.Pages.TrueForAll(p=>shelf.Floating(p) && p.DesktopOnly),
                        "desktop destination excludes both new images and history batches from the rack");
                    shelf.Toggle(shelf.Pages[0]);
                    Check(Cards(strip)==1 && !shelf.Floating(shelf.Pages[0]),"explicit hang only affects one desktop image");
                }
            }finally{if(File.Exists(file))File.Delete(file);}
        }
        static void Transfer()
        {
            var area=Screen.PrimaryScreen.WorkingArea;
            var centre=new Point(area.Left+area.Width/2,area.Top+area.Height/2);
            var screen=Screen.PrimaryScreen.Bounds;
            var edge=new Point(screen.Left+screen.Width/2,screen.Top);
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"rack-"+Guid.NewGuid().ToString("N"));
            string folder=Directory.CreateDirectory(Path.Combine(root,"desktop")).FullName;
            var store=new HistoryStore(Path.Combine(root,"history"));
            store.Configure("课件","{组名}_{序号}",true,false,false);
            var active=typeof(HistoryStore).GetField("current",BindingFlags.NonPublic|BindingFlags.Static);
            object prior=active.GetValue(null);
            store.MakeCurrent();
            try{
            using(var shelf=new PinShelf()){
                shelf.TestDesktop=folder;
                shelf.RackEnabled=true;
                shelf.SetDefaults(false,true);
                var source=new Bitmap(60,42);
                using(var g=Graphics.FromImage(source))g.Clear(Color.SeaGreen);
                shelf.Add(source,plainText:"original");
                var page=shelf.Pages[0];
                var strip=Field<PinStrip>(shelf,"strip");
                var windows=Field<Dictionary<int,PinWindow>>(shelf,"windows");
                Check(!shelf.LinkDrag && Cards(strip)==1 && !strip.Visible,"initial offscreen layout");
                var link=Target(strip,"Link");
                var hide=Target(strip,"HideHints");
                Check(!link.IsEmpty && !hide.IsEmpty && !link.IntersectsWith(hide) &&
                    link.Top>Target(strip,"Picture").Bottom,"switch below cards and separate from hide");
                Check(strip.AcceptsDrop(edge) && !strip.AcceptsDrop(screen.Location) && !strip.AcceptsDrop(centre),
                    "closed rack accepts only the central hot edge");
                shelf.DropOnDesktop(page,edge);
                Check(!shelf.Floating(page) && Directory.GetFiles(folder).Length==0,"drop back to edge cancels");
                Mouse(strip,"OnMouseUp",Press(strip,"Link"));
                Check(shelf.LinkDrag,"turn on");
                DragOut(strip,centre);
                Check(shelf.Pages.Count==1 && shelf.Floating(page) && Cards(strip)==0 &&
                    Directory.GetFiles(folder).Length==0,"moving last card leaves no duplicate");
                var desktop=windows[page.Id];
                var saved=desktop.ImageBounds;
                Check(!desktop.Visible && !page.OnTop && saved.Contains(centre) && area.Contains(saved),"landing location and pin preferences");
                shelf.TrackRackDrop(edge);
                Check(Field<bool>(strip,"accepting"),"drag reveals the target");
                shelf.TrackRackDrop(null);
                Check(!Field<bool>(strip,"accepting") && !shelf.DropOnRack(page,centre,saved),"move elsewhere stays on desktop");
                Set(desktop,"pressed",true);Set(desktop,"moving",true);Set(desktop,"origin",saved);
                Mouse(desktop,"OnMouseUp",desktop.PointToClient(edge));
                Check(desktop.IsDisposed && !shelf.Floating(page) &&
                    Cards(strip)==1 && page.LastBounds==saved,"drag back keeps the original scale and page");
                Mouse(strip,"OnMouseUp",Press(strip,"Link"));
                Check(!shelf.LinkDrag,"turn off");
                DragOut(strip,centre);
                string first=Path.Combine(folder,"课件_001.png");
                Check(shelf.Pages.Count==1 && page.PlainText=="original" && !shelf.Floating(page) &&
                    windows.Count==0 && Cards(strip)==1 && File.Exists(first),"desktop file, no duplicate pin and no lost card");
                page.Stamp(new PinStamp{Kind="marker",Area=new Rectangle(0,0,40,20),Color=Color.Yellow,Size=5});
                shelf.DropOnDesktop(page,area.Location);
                string second=Path.Combine(folder,"课件_001 (2).png");
                Check(File.Exists(second) && Directory.GetFiles(folder).Length==2 && store.Next("课件")==1 &&
                    store.List().Length==0 && page.HasStamps,"unique filename with no temp files or history side effects");
                using(var a=new Bitmap(first))
                using(var b=new Bitmap(second))
                using(var current=page.Read(Size.Empty)){
                    Check(a.Size==page.Size && b.Size==a.Size && a.GetPixel(10,10).ToArgb()==Color.SeaGreen.ToArgb(),
                        "previous desktop PNG not overwritten");
                    Check(a.GetPixel(10,10)!=b.GetPixel(10,10) && b.GetPixel(10,10)==current.GetPixel(10,10),
                        "full resolution annotations exported");
                }
                page.Stamp(null);
                shelf.ShowHints=false;
                Check(Cards(strip)==1 && Target(strip,"Link").IsEmpty,"no invisible switch when hints are hidden");
                shelf.Capturing=true;
                shelf.RequestDragLink();
                shelf.DropOnDesktop(page,centre);
                Check(!shelf.LinkDrag && shelf.Pages.Count==1 && Directory.GetFiles(folder).Length==2,"frozen during capture");
                shelf.Capturing=false;
                shelf.SetDefaults(false,false);
                shelf.Add(new Bitmap(60,42));
                var copy=shelf.Pages[0];
                Check(copy!=page && shelf.Floating(copy) && !shelf.DropOnRack(copy,edge,saved),"file mode never auto-hangs");
                shelf.Toggle(copy);
                Check(Cards(strip)==2 && !shelf.Floating(copy),"manual hang still available");
                shelf.Toggle(copy);
                var linked=windows[copy.Id];
                shelf.RequestDragLink();
                shelf.DropOnDesktop(copy,centre);
                Check(windows.Count==1 && windows[copy.Id]==linked && Cards(strip)==1,"linked thumbnail reuses its existing window");
                shelf.RackEnabled=false;
                Check(shelf.Pages.Count==1 && shelf.Floating(copy) && !shelf.DropOnRack(copy,edge,saved),
                    "closing rack preserves desktop copy and disables the target");
                using(var image=new Bitmap(first))
                    Check(image.GetPixel(10,10).ToArgb()==Color.SeaGreen.ToArgb(),"file survives disposal of the source");
            }
            }finally{active.SetValue(null,prior);}
        }
        internal static int Run()
        {
            checks=0;
            Check(!SnapContext.ReadRackLink(new string[0]) && !SnapContext.ReadRackLink(new string[21]),"profiles without a saved choice default off");
            var settings=new string[22];
            settings[21]="0";settings[20]="1";
            Check(!SnapContext.ReadRackLink(settings) && SnapContext.ReadQuickCapture(settings),"persist off independently of quick capture");
            settings[21]="1";settings[20]="0";
            Check(SnapContext.ReadRackLink(settings) && !SnapContext.ReadQuickCapture(settings),"persist on");
            bool previous=PinGlass.TestOffscreen;
            try{PinGlass.TestOffscreen=true;Transfer();Settings();Destination();}
            finally{PinGlass.TestOffscreen=previous;}
            return checks;
        }
    }
}
