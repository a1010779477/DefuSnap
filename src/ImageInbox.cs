using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace DefuSnap
{
    // Keep launch requests on the UI thread. WM_COPYDATA waits only for the
    // paths to be copied, never for decoding, a modal dialog or an edit.
    internal sealed class ImageInbox : NativeWindow, IDisposable
    {
        const int CopyData=0x004A, Protocol=0x44534631, ShellProtocol=0x44534632, DropProtocol=0x44534633, MaxChars=262144;
        static readonly IntPtr MessageOnly=new IntPtr(-3);
        static readonly string[] Extensions={".png",".jpg",".jpeg",".jpe",".jfif",".bmp",".gif",".tif",".tiff"};
        readonly Queue<List<string>> batches=new Queue<List<string>>();
        readonly HashSet<List<string>> drops=new HashSet<List<string>>();
        readonly System.Windows.Forms.Timer collect=new System.Windows.Forms.Timer{Interval=750};
        List<string> shellBatch;
        bool modal;
        internal bool Ready {get{return !modal && batches.Count!=0 && batches.Peek()!=shellBatch;}}
        internal string[] Take(){bool direct;return Take(out direct);}
        internal string[] Take(out bool direct)
        {
            var batch=batches.Dequeue();
            direct=drops.Remove(batch);
            return batch.ToArray();
        }
        internal bool Drop(string[] files)
        {
            var local=WindowImageDrop.Filter(files);
            return local.Length!=0 && Enqueue(local,false,true);
        }
        // Dropping onto the executable gives Windows a bare path list.
        // Keep explicit --edit and Explorer menus on the selection page.
        internal static bool IsDropLaunch(string[] args)
        {
            return args.Length>0 && !Array.Exists(args,a=>a=="--edit" || a=="--open-with" || a=="--tray");
        }
        static string Caption(string name){return name+".OpenImages.12CADBB3";}

        internal ImageInbox(string name,string[] initial,bool fromShell=false,bool direct=false)
        {
            CreateHandle(new CreateParams{Parent=MessageOnly,Caption=Caption(name)});
            collect.Tick+=delegate{collect.Stop();shellBatch=null;};
            if(initial!=null)Enqueue(initial,fromShell,direct);
            // Native file pickers are not included in Application.OpenForms.
            Application.EnterThreadModal+=EnterModal;
            Application.LeaveThreadModal+=LeaveModal;
        }
        void EnterModal(object sender,EventArgs args){modal=true;}
        void LeaveModal(object sender,EventArgs args){modal=false;}
        public void Dispose()
        {
            collect.Dispose();
            Application.EnterThreadModal-=EnterModal;
            Application.LeaveThreadModal-=LeaveModal;
            DestroyHandle();
        }

        // Explorer can start the registered command once per selected picture.
        // Hold the first batch in its queue position and wait for that burst to
        // stop. Explicit file paths and --edit always have their own batches.
        bool Enqueue(string[] files,bool fromShell,bool direct=false)
        {
            if(!fromShell || shellBatch==null){
                if(batches.Count>=64)return false;
                var batch=new List<string>(files);
                batches.Enqueue(batch);
                if(!fromShell){
                    if(direct)drops.Add(batch);
                    return true;
                }
                shellBatch=batch;
            }else{
                if(shellBatch.Count+files.Length>100)return false;
                shellBatch.AddRange(files);
            }
            collect.Stop();
            collect.Start();
            return true;
        }

        internal static bool ImagePath(string path)
        {
            // Only drive paths. Never pass device names, streams or UNC paths
            // from a window message to the image decoder.
            if(String.IsNullOrEmpty(path) || path.Length<4 || path[1]!=':' || path[2]!='\\' || path.IndexOf(':',2)>=0 ||
                path.IndexOfAny(Path.GetInvalidPathChars())>=0 || path.IndexOfAny(new[]{'*','?'})>=0)return false;
            string extension=Path.GetExtension(path);
            return Array.Exists(Extensions,e=>String.Equals(e,extension,StringComparison.OrdinalIgnoreCase));
        }

        internal static string[] Parse(string[] args,out bool fromShell)
        {
            bool edit=false;fromShell=false;
            var paths=new List<string>();
            int length=0;
            foreach(string arg in args){
                if(arg=="--tray")continue;
                if(!edit && paths.Count==0 && (arg=="--edit" || arg=="--open-with")){
                    edit=true;fromShell=arg=="--open-with";continue;
                }
                string file=null;
                try{if(!String.IsNullOrWhiteSpace(arg))file=Path.GetFullPath(arg);}
                catch(ArgumentException){}
                catch(NotSupportedException){}
                catch(PathTooLongException){}
                catch(System.Security.SecurityException){}
                if(file==null || !ImagePath(file))
                    throw new ArgumentException("请指定本机磁盘上的 PNG、JPG、BMP、GIF 或 TIFF 图片。路径中有空格时，请用双引号括起。");
                length+=file.Length+1;
                if(length>MaxChars)throw new ArgumentException("图片路径过多，请分批打开。");
                paths.Add(file);
            }
            if(edit && paths.Count==0)throw new ArgumentException("请指定一张或多张图片的路径。");
            return paths.Count==0?null:paths.ToArray();
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Packet {internal IntPtr Type;internal int Bytes;internal IntPtr Data;}
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
        [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
        [DllImport("user32.dll")]static extern bool AllowSetForegroundWindow(uint pid);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr SendMessageTimeout(
            IntPtr hwnd,int msg,IntPtr sender,ref Packet packet,uint flags,uint timeout,out IntPtr result);

        internal static bool Forward(string name,string[] files,bool fromShell=false,bool direct=false)
        {
            // A concurrent launch can find the mutex before the receiver exists.
            var wait=Stopwatch.StartNew();
            IntPtr window;
            while((window=FindWindowEx(MessageOnly,IntPtr.Zero,null,Caption(name)))==IntPtr.Zero){
                if(wait.ElapsedMilliseconds>=3000)return false;
                Thread.Sleep(40);
            }
            uint pid;
            if(GetWindowThreadProcessId(window,out pid)==0)return false;
            string data=String.Join("\0",files);
            var packet=new Packet{Type=new IntPtr(fromShell?ShellProtocol:direct?DropProtocol:Protocol),Bytes=data.Length*2,Data=Marshal.StringToHGlobalUni(data)};
            try{
                IntPtr result;
                if(SendMessageTimeout(window,CopyData,IntPtr.Zero,ref packet,0x0002,5000,out result)==IntPtr.Zero ||
                    result!=new IntPtr(1))return false;
                AllowSetForegroundWindow(pid);
                return true;
            }finally{Marshal.FreeHGlobal(packet.Data);}
        }

        protected override void WndProc(ref Message m)
        {
            if(m.Msg!=CopyData){base.WndProc(ref m);return;}
            m.Result=IntPtr.Zero;
            if(m.LParam==IntPtr.Zero)return;
            var packet=(Packet)Marshal.PtrToStructure(m.LParam,typeof(Packet));
            bool fromShell=packet.Type==new IntPtr(ShellProtocol);
            bool direct=packet.Type==new IntPtr(DropProtocol);
            if((!fromShell && !direct && packet.Type!=new IntPtr(Protocol)) || packet.Bytes<=0 || packet.Bytes>MaxChars*2 ||
                packet.Bytes%2!=0 || packet.Data==IntPtr.Zero)return;
            string[] paths=Marshal.PtrToStringUni(packet.Data,packet.Bytes/2).Split('\0');
            if(!Array.TrueForAll(paths,ImagePath) || !Enqueue(paths,fromShell,direct))return;
            m.Result=new IntPtr(1);
        }
    }

    internal sealed partial class SnapContext
    {
        bool loadingImage;
        async void OpenPendingImages(ImageInbox inbox)
        {
            if(exiting || Busy || showingDialog || menu.Visible || (settings!=null && settings.RecordingHotkey))return;
            bool direct;
            var files=inbox.Take(out direct);
            if(direct)files=WindowImageDrop.Filter(files);
            if(files.Length==0)return;
            if(files.Length>1){
                if(direct)OpenCollage(files,true);
                else ShowPictures(files,true);
                return;
            }
            loadingImage=true;
            try{
                SyncShelf();
                AppLog.Write("直接编辑图片");
                Bitmap image=await ImageImportForm.ReadForEdit(files[0]);
                if(!exiting)OpenPicture(image,null);
                else image.Dispose();
            }catch(Exception ex){
                AppLog.Fault("直接编辑图片",ex);
                if(!exiting)Program.Error(ex is InvalidDataException?ex.Message:"无法打开图片，请检查文件位置、图片格式或文件是否被占用。");
            }finally{
                loadingImage=false;
                if(!exiting)SyncShelf();
            }
        }
    }
}
