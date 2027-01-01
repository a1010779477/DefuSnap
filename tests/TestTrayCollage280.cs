using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DefuSnap
{
    // Run the real form lifetimes on a private, non-input desktop. The only
    // simulated step is Explorer supplying a FileDrop IDataObject to the hint.
    internal static class TestTrayCollage280
    {
        const BindingFlags Private=BindingFlags.NonPublic | BindingFlags.Instance;
        const uint DesktopAccess=0x0001 | 0x0002 | 0x0040 | 0x0080; // no SWITCHDESKTOP
        [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern IntPtr CreateDesktop(string name,IntPtr device,IntPtr mode,uint flags,uint access,IntPtr security);
        [DllImport("user32.dll",SetLastError=true)] static extern bool SetThreadDesktop(IntPtr desktop);
        [DllImport("user32.dll",SetLastError=true)] static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window,uint command);
        static int checks;

        static void Check(bool ok,string detail){
            if(!ok)throw new InvalidOperationException("Tray collage: "+detail);
            checks++;
        }
        static T Field<T>(CollageForm window,string name){
            return (T)typeof(CollageForm).GetField(name,Private).GetValue(window);
        }
        static async Task Until(Func<bool> done,string detail){
            var timer=Stopwatch.StartNew();
            while(!done() && timer.ElapsedMilliseconds<8000)await Task.Delay(15);
            Check(done(),detail);
        }
        static void Drop(TaskbarImageDrop.DropHint hint,string[] files){
            var e=new DragEventArgs(new DataObject(DataFormats.FileDrop,files),1,320,340,
                DragDropEffects.Copy | DragDropEffects.Move,DragDropEffects.None);
            hint.GetType().GetMethod("OnDragEnter",Private).Invoke(hint,new object[]{e});
            Check(e.Effect==DragDropEffects.Copy && hint.Receiving,"received multiple files");
            hint.GetType().GetMethod("OnDragDrop",Private).Invoke(hint,new object[]{e});
            Check(e.Effect==DragDropEffects.Copy,"drop accepts copy only");
        }
        static async Task Exercise(){
            var colors=new[]{Color.Firebrick,Color.LimeGreen,Color.MediumBlue};
            var folder=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"托盘多图")).FullName;
            var samples=new string[3];
            for(int i=0;i<3;i++){
                samples[i]=Path.Combine(folder,"示例 "+i+".png");
                using(var bmp=new Bitmap(144,96)){
                    using(var g=Graphics.FromImage(bmp))g.Clear(colors[i]);
                    bmp.Save(samples[i],ImageFormat.Png);
                }
            }
            TaskbarImageDrop.DropHint hint=null;
            int calls=0;
            bool retired=false,queued=false;
            using(var inbox=new ImageInbox("TrayTest."+Guid.NewGuid().ToString("N"),null))
            using(var monitor=new TaskbarImageDrop(delegate(string[] files){
                calls++;
                retired=hint!=null && hint.IsDisposed;
                queued=inbox.Drop(files);
            })){
                for(int n=0;n<4;n++){
                    string[] selected={samples[n%3],samples[(n+1)%3],samples[(n+2)%3]};
                    if(n==1)selected=new[]{samples[2],samples[0]};
                    retired=queued=false;
                    hint=monitor.ShowTarget(new Rectangle(310,330,40,40),96);
                    Check(hint.Visible && hint.IsHandleCreated,"real hint window");
                    Drop(hint,selected);
                    Check(calls==n && !inbox.Ready,"no nested launch in OLE callback");
                    await Until(()=>calls>n,"handoff on next message loop");
                    Check(retired && queued && inbox.Ready,"hint disposed before enqueue");
                    bool direct;
                    var paths=inbox.Take(out direct);
                    Check(direct && paths.Length==selected.Length && String.Join("|",paths)==String.Join("|",selected),"one ordered direct batch");
                    using(var form=new CollageForm(paths)){
                        bool drawn=false,closed=false;
                        Bitmap result=null;
                        var preview=Field<Control>(form,"preview");
                        preview.Paint+=delegate{if(Field<CollageSheet>(form,"sheet")!=null)drawn=true;};
                        form.FormClosed+=delegate{
                            closed=true;
                            if(form.DialogResult==DialogResult.OK)result=form.TakeResult();
                        };
                        try{
                            form.ShowDropped();
                            await Until(()=>closed || (drawn && !Field<bool>(form,"busy")),"preview painted after load");
                            await Task.Delay(500); // let transient window cleanup and activation finish
                            Check(!closed && !form.IsDisposed && form.Visible && form.IsHandleCreated,"independent form stays visible");
                            Check(!form.Modal && form.Owner==null && GetWindow(form.Handle,4)==IntPtr.Zero &&
                                form.ShowInTaskbar,"no short-lived owner");
                            var sheet=Field<CollageSheet>(form,"sheet");
                            var layout=Field<CollageLayout>(form,"layout");
                            Check(drawn && layout!=null && sheet!=null && sheet.Pieces.Count==selected.Length,"all pieces rendered");
                            for(int i=0;i<selected.Length;i++)Check(sheet.Pieces[i].Image.File==selected[i],"piece order "+i);
                            if(n==3)typeof(CollageForm).GetMethod("Complete",Private).Invoke(form,null);
                            else form.Close();
                            await Until(()=>closed && form.IsDisposed,"window closed");
                            Check(calls==n+1 && !inbox.Ready,"no extra drop when the window closes");
                            if(n!=3)Check(result==null,"cancel does not publish");
                            else{
                                Check(result!=null && result.Size==layout.Output,"next step receives the bitmap at FormClosed");
                                for(int i=0;i<3;i++){
                                    int x=sheet.Horizontal?result.Width*(2*i+1)/6:result.Width/2;
                                    int y=sheet.Horizontal?result.Height/2:result.Height*(2*i+1)/6;
                                    Check(result.GetPixel(x,y).ToArgb()==colors[i].ToArgb(),"rendered pixel "+i);
                                }
                            }
                        }finally{if(result!=null)result.Dispose();}
                    }
                }
            }
        }
        // Go through the actual tray context as well. The test process owns
        // a fresh portable profile, and never registers global hotkeys.
        static async Task ThroughApplication(){
            string root=AppDomain.CurrentDomain.BaseDirectory;
            Check(StoragePaths.Current.Portable &&
                String.Equals(Path.GetFullPath(Program.DataFolder),Path.Combine(root,"Data"),StringComparison.OrdinalIgnoreCase),
                "isolated portable test profile");
            Shortcuts.Enabled=false;
            var files=new string[3];
            for(int i=0;i<files.Length;i++){
                files[i]=Path.Combine(root,"托盘多图","大图 "+i+".png");
                using(var bmp=new Bitmap(1312,1448)){
                    using(var g=Graphics.FromImage(bmp))g.Clear(new[]{Color.Orange,Color.Teal,Color.Navy}[i]);
                    bmp.Save(files[i],ImageFormat.Png);
                }
            }
            var type=typeof(SnapContext);
            using(var wake=new EventWaitHandle(false,EventResetMode.AutoReset))
            using(var inbox=new ImageInbox("TrayAppTest."+Guid.NewGuid().ToString("N"),null))
            using(var context=new SnapContext(wake,true,inbox)){
                var monitor=(TaskbarImageDrop)type.GetField("taskbarDrop",Private).GetValue(context);
                Func<CollageForm> current=()=>(CollageForm)type.GetField("droppedCollage",Private).GetValue(context);
                Func<EditorForm> editor=()=>(EditorForm)type.GetField("editor",Private).GetValue(context);
                Check(type.GetField("settings",Private).GetValue(context)==null,"no main window");
                for(int n=0;n<2;n++){
                    var hint=monitor.ShowTarget(new Rectangle(310,330,40,40),96);
                    Drop(hint,n==0 ? new[]{files[0],files[1]}:files);
                    await Until(()=>current()!=null && !Field<bool>(current(),"busy"),"context routed the multi-drop into a ready window");
                    var form=current();
                    await Task.Delay(550);
                    Check(hint.IsDisposed && current()==form && !form.IsDisposed && form.Visible && form.Owner==null,
                        "context keeps a live unowned window after the receiving timer runs");
                    Check(Field<CollageSheet>(form,"sheet").Pieces.Count==n+2,"context keeps every piece");
                    if(n==0){
                        form.Close();
                        await Until(()=>current()==null,"dismissal releases the busy state");
                        Check(editor()==null,"cancel does not publish");
                    }else{
                        typeof(CollageForm).GetMethod("Complete",Private).Invoke(form,null);
                        await Until(()=>current()==null && editor()!=null && editor().Visible,"collage passed to actual editor");
                        Check(!editor().IsDisposed && form.IsDisposed,"collage window released after transfer");
                        editor().Close();
                        await Until(()=>editor()==null,"editor releases its result");
                    }
                }
                Check(!inbox.Ready && !(bool)type.GetField("showingDialog",Private).GetValue(context),"ready for a new drop");
            }
        }
        internal static int Run(){
            checks=0;
            Exception failure=null;
            IntPtr desktop=IntPtr.Zero;
            var worker=new Thread(new ThreadStart(delegate{
                try{
                    desktop=CreateDesktop("DefuTrayTest"+Guid.NewGuid().ToString("N"),IntPtr.Zero,IntPtr.Zero,
                        0,DesktopAccess,IntPtr.Zero);
                    if(desktop==IntPtr.Zero || !SetThreadDesktop(desktop))
                        throw new Win32Exception(Marshal.GetLastWin32Error(),"Cannot isolate the tray test desktop");
                    using(var context=new ApplicationContext())
                    using(var start=new System.Windows.Forms.Timer{Interval=10}){
                        start.Tick+=async delegate{
                            start.Stop();
                            try{await Exercise();await ThroughApplication();}
                            catch(Exception ex){failure=ex;}
                            finally{context.ExitThread();}
                        };
                        start.Start();
                        Application.Run(context);
                    }
                }catch(Exception ex){failure=ex;}
            }));
            worker.SetApartmentState(ApartmentState.STA);
            worker.IsBackground=true;
            worker.Start();
            if(!worker.Join(45000))throw new TimeoutException("Tray collage message loop stalled");
            // CLR Join may return while native window teardown on that
            // thread is finishing. Don't race CloseDesktop against it.
            if(desktop!=IntPtr.Zero){
                var timeout=Stopwatch.StartNew();
                while(!CloseDesktop(desktop)){
                    int error=Marshal.GetLastWin32Error();
                    if(timeout.ElapsedMilliseconds>=2000){
                        if(failure==null)throw new Win32Exception(error,"Close private test desktop (Win32 "+error+")");
                        break;
                    }
                    Thread.Sleep(20);
                }
            }
            if(failure!=null)throw new InvalidOperationException("Tray collage test failed",failure);
            Console.WriteLine("PASS 2.8 tray-only collage, four window batches and two application batches: "+checks);
            return checks;
        }
    }
}
