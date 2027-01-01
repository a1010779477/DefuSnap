using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class TestTaskbarDrop280
    {
        static int checks;
        static void Check(bool pass,string why){
            if(!pass)throw new InvalidOperationException("Taskbar image drop: "+why);
            checks++;
        }
        static DragEventArgs Files(params string[] files){
            return new DragEventArgs(new DataObject(DataFormats.FileDrop,files),1,0,0,DragDropEffects.Copy,DragDropEffects.None);
        }
        static void Raise(Form window,string name,DragEventArgs e){
            window.GetType().GetMethod("OnDrag"+name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(window,new object[]{e});
        }
        internal static int Run(){
            checks=0;
            const string file=@"C:\test280\DefuSnap.exe";
            const string a=@"C:\图片\一.png",b=@"C:\图片\二.jpg",c=@"C:\图片\三.bmp";
            Check(TaskbarImageDrop.Matches("一得截图工具 · 2.8.0 正式版","",file),"own window");
            Check(TaskbarImageDrop.Matches("一得截图工具 2.8.0 正式版，1 个运行窗口","",file),"release shortcut");
            Check(TaskbarImageDrop.Matches("一得截图工具 (32 位) 2.8.0 正式版","",file),"32 bit shortcut");
            Check(!TaskbarImageDrop.Matches("一得截图工具","Appid: DefuSnap.exe",file),"no generic match");
            Check(!TaskbarImageDrop.Matches("一得截图工具 · 2.8.0 测试版","",file),"no other preview");
            Check(!TaskbarImageDrop.Matches("一得截图工具 · 2.8.0 正式版",@"Appid: C:\testPreview\DefuSnap.exe",file),"wrong executable");
            Check(TaskbarImageDrop.Matches("一得截图工具","Appid: "+file,file),"own full path");
            Check(TaskbarImageDrop.CloseTo(new Point(25,5),new Point(24,3)) &&
                !TaskbarImageDrop.CloseTo(new Point(25,5),new Point(62,5)),"invalidate stale hover");
            Check(ImageInbox.IsDropLaunch(new[]{a,b}) && !ImageInbox.IsDropLaunch(new[]{"--edit",a,b}) &&
                !ImageInbox.IsDropLaunch(new[]{"--open-with",a,b}),"drop vs explicit actions");
            Check(TaskbarImageDrop.Matches("一得截图工具 已固定","Appid: "+file,file),"tray-only pin path");
            Check(!TaskbarImageDrop.Matches("一得截图工具 已固定","",file),"never trust an unidentified pin");
            using(var monitor=new TaskbarImageDrop(delegate{})){
                var tray=new Rectangle(0,1704,2880,96);
                var bounds=new Rectangle(1929,1704,88,96);
                var target=new Point(1973,1752);
                var above=new Point(1973,1690);
                var bar=new IntPtr(9);
                Func<IntPtr,string,Rectangle> find=delegate(IntPtr hwnd,string path){return hwnd==bar?bounds:Rectangle.Empty;};
                Check(monitor.Hover(target,bar,tray,false,find).IsEmpty,"no drag from outside the taskbar");
                Check(monitor.Hover(new Point(120,60),IntPtr.Zero,Rectangle.Empty,false,find).IsEmpty,
                    "nothing away from the taskbar");
                Check(monitor.Hover(new Point(1973,1500),bar,tray,false,find).IsEmpty,"preload without covering desktop");
                var hit=Rectangle.Empty;
                for(int i=0;i<100 && hit.IsEmpty;i++){
                    System.Threading.Thread.Sleep(5);
                    hit=monitor.Hover(above,bar,tray,false,find);
                }
                Check(hit==bounds,"ready before entry even without activation or visible app window");
                Check(monitor.Hover(target,bar,tray,false,find)==bounds,"stationary tray pin works");
                Check(monitor.Hover(new Point(1928,1752),bar,tray,false,find).IsEmpty,"not left neighbor");
                Check(monitor.Hover(new Point(2017,1752),bar,tray,false,find).IsEmpty,"not right neighbor");
                Check(monitor.Hover(target,new IntPtr(10),tray,false,find).IsEmpty,"moving to another display invalidates old result");
                Check(!TaskbarImageDrop.Approaching(above,Rectangle.Empty,tray),"invalid button");
                Check(!TaskbarImageDrop.Approaching(target,bounds,new Rectangle(-1920,1032,1920,48)),"stale hit");
                using(var hint=new TaskbarImageDrop.DropHint(bounds,192,delegate{})){
                    Check(hint.Covers(above) && hint.Covers(target) && !hint.Receiving,"visible target precedes OLE confirmation");
                    Check(hint.Covers(new Point(1929,1704)) && hint.Covers(new Point(2016,1799)),"physical bounds at 200%");
                    Check(!hint.Covers(new Point(1928,1752)) && !hint.Covers(new Point(2017,1752)),"no neighboring button covered");
                }
            }
            ImageImportForm.ValidateSize(new Size(8000,8000));
            bool refused=false;
            try{ImageImportForm.ValidateSize(new Size(8000,8001));}
            catch(System.IO.InvalidDataException){refused=true;}
            Check(refused,"multi-drop keeps normal import limits");
            string key="TestDrop."+Guid.NewGuid().ToString("N");
            using(var inbox=new ImageInbox(key,new[]{b,a},false,true)){
                bool direct;
                Check(inbox.Ready && inbox.Take(out direct)[0]==b && direct,"cold drag opens collage without picker");
                Check(ImageInbox.Forward(key,new[]{a,b,c},false,true) && inbox.Take(out direct).Length==3 && direct,
                    "running drag opens collage without picker");
                Check(ImageInbox.Forward(key,new[]{a,b},false,false) && inbox.Take(out direct).Length==2 && !direct,
                    "explicit edit still opens pre-checked list");
                Check(!inbox.Drop(new[]{"no.txt"}) && !inbox.Ready,"ignore unrelated files");
                Point point=new Point(310,333);
                foreach(int dpi in new[]{96,144,192}){
                    using(var hint=new TaskbarImageDrop.DropHint(new Rectangle(point.X-20,point.Y-20,40,40),dpi,files=>inbox.Drop(files))){
                        Check(!hint.ShowInTaskbar && hint.AllowDrop && hint.Covers(point) &&
                            !hint.Covers(new Point(point.X+100,point.Y)),"narrow drop target");
                        var multi=Files(b,a,c,a);
                        Raise(hint,"Enter",multi);
                        Check(hint.Receiving && !inbox.Ready && multi.Effect==DragDropEffects.Copy,"hover doesn't open");
                        Raise(hint,"Drop",multi);
                        Check(inbox.Ready && String.Join("|",inbox.Take(out direct))==b+"|"+a+"|"+c && direct,
                            "multi-file target, one direct collage in original order");
                        var single=Files(a);
                        Raise(hint,"Enter",single);
                        Raise(hint,"Drop",single);
                        Check(inbox.Ready && inbox.Take(out direct).Length==1 && direct && !inbox.Ready,"one file to editor");
                        var other=Files(@"C:\notes.docx");
                        Raise(hint,"Enter",other);
                        Check(!hint.Receiving && other.Effect==DragDropEffects.None && !inbox.Ready,"non-image rejected");
                    }
                }
            }
            using(var main=new SettingsForm(Keys.F9,false,50,92,null,null,delegate{},delegate{},delegate{},true,0)){
                string[] batch=null;
                main.PicturesRequested+=files=>batch=files;
                var e=Files(a);
                Raise(main,"Enter",e);Raise(main,"Drop",e);
                Check(batch!=null && batch.Length==1 && batch[0]==a && e.Effect==DragDropEffects.Copy,"settings single");
                e=Files(b,a,c);Raise(main,"Enter",e);Raise(main,"Drop",e);
                Check(batch.Length==3 && batch[0]==b && batch[2]==c,"settings multiple");
            }
            Console.WriteLine("PASS 2.8 taskbar receiver, launch modes, main window: "+checks);
            return checks;
        }
    }
}
