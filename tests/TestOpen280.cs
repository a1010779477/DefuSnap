using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class TestOpen280
    {
        const BindingFlags Private=BindingFlags.Instance | BindingFlags.NonPublic;
        static int checks;
        static void Check(bool value,string detail)
        {
            if(!value)throw new InvalidOperationException("Open image: "+detail);
            checks++;
        }
        static void WaitFor(Func<bool> ready,string detail)
        {
            var watch=Stopwatch.StartNew();
            while(!ready() && watch.ElapsedMilliseconds<7000){Application.DoEvents();Thread.Sleep(5);}
            Check(ready(),detail);
        }
        static bool Rejects(params string[] args)
        {
            try{bool shell;ImageInbox.Parse(args,out shell);return false;}catch(ArgumentException){return true;}
        }
        // Exercise the same modal loop as a native OpenFileDialog, without
        // showing anything on the desktop or reading any user files.
        sealed class ModalProbe : CommonDialog
        {
            internal Action During;
            protected override bool RunDialog(IntPtr owner){During();return false;}
            public override void Reset(){}
        }
        static void Handoff(string[] initial,string[] next)
        {
            string name="TestOpen."+Guid.NewGuid().ToString("N");
            using(var inbox=new ImageInbox(name,initial))
            using(var other=new ImageInbox(name+".portable",null)){
                // Use a real message-only window and a different sender thread.
                using(var dialog=new ModalProbe()){
                    dialog.During=delegate{
                        var task=Task.Run(delegate{return ImageInbox.Forward(name,next);});
                        WaitFor(()=>task.IsCompleted,"timely message reply");
                        Check(task.Result && !inbox.Ready,"accept handoff but wait for the native dialog");
                    };
                    dialog.ShowDialog();
                }
                Check(inbox.Ready && !other.Ready,"separate instance channels");
                var first=inbox.Take();
                Check(first.Length==1 && first[0]==initial[0],"cold launch queued before forwarded paths");
                var received=inbox.Take();
                Check(!inbox.Ready && received.Length==2 && received[0]==next[0] && received[1]==next[1],
                    "ordered UTF-16 handoff while the first batch is pending");
                Check(!ImageInbox.Forward(name,new[]{@"\\server\share\picture.png"}) && !inbox.Ready,
                    "reject non-local paths in window data");
                Check(!ImageInbox.Forward(name,new[]{next[0],"--tray"}) && !inbox.Ready,
                    "a message can only deliver complete image batches");
            }
        }
        static void Explorer(string[] files)
        {
            string name="TestExplorer."+Guid.NewGuid().ToString("N");
            bool shell;
            string[] first=ImageInbox.Parse(new[]{"--open-with",files[0]},out shell);
            Check(shell && first.Length==1 && Rejects("--open-with") && Rejects("--edit","--open-with",files[0]),
                "dedicated shell switch, no mixed modes");
            using(var inbox=new ImageInbox(name,first,shell)){
                Check(!inbox.Ready,"wait for more files even at cold start");
                Check(ImageInbox.Forward(name,new[]{files[1]},true) && ImageInbox.Forward(name,new[]{files[2]},true),
                    "Explorer delivers two additional files separately");
                Check(ImageInbox.Forward(name,new[]{files[1]}) && ImageInbox.Forward(name,new[]{files[2]}) && !inbox.Ready,
                    "direct invocations do not join or overtake a shell batch");
                WaitFor(()=>inbox.Ready,"finish collecting Explorer selection");
                var received=inbox.Take();
                Check(String.Join("|",received)==String.Join("|",files),"three pictures form one cold-start batch");
                Check(inbox.Ready && inbox.Take().Length==1 && inbox.Ready && inbox.Take().Length==1 && !inbox.Ready,
                    "preserve independent direct invocations");
                Collage(received);
                foreach(string file in files)Check(ImageInbox.Forward(name,new[]{file},true),"existing instance receives one picture");
                WaitFor(()=>inbox.Ready,"collect pictures in an existing instance");
                Check(String.Join("|",inbox.Take())==String.Join("|",files) && !inbox.Ready,"hot start selection kept together");
                var all=ImageInbox.Parse(new[]{"--open-with",files[0],files[1],files[2]},out shell);
                Check(shell && ImageInbox.Forward(name,all,shell),"single Explorer command with all paths");
                WaitFor(()=>inbox.Ready,"finish complete selection");
                Check(inbox.Take().Length==3 && !inbox.Ready,"separate shell actions remain independent");
                Check(ImageInbox.Forward(name,first,true),"single image via Open With");
                WaitFor(()=>inbox.Ready,"single picture reaches the editor");
                Check(inbox.Take().Length==1 && !inbox.Ready,"single image still edits directly");
            }
        }
        static void Collage(string[] paths)
        {
            using(var picker=new ImageImportForm(paths)){
                Type type=typeof(ImageImportForm);
                var busy=type.GetField("busy",Private);
                var selected=type.GetField("selected",Private);
                var collage=(Control)type.GetField("collage",Private).GetValue(picker);
                string[] result=null;
                picker.CollageRequested+=delegate(string[] chosen){result=chosen;};
                string[] input=new string[paths.Length+1];
                paths.CopyTo(input,0);input[paths.Length]=paths[0];
                type.GetMethod("Import",Private).Invoke(picker,new object[]{input});
                WaitFor(()=>!(bool)busy.GetValue(picker),"finished loading previews");
                Check((int)selected.GetValue(picker)==paths.Length && collage.Enabled,"all selected, duplicates skipped");
                type.GetMethod("Combine",Private).Invoke(picker,null);
                Check(result!=null && String.Join("|",result)==String.Join("|",paths),"collage order");
            }
        }
        internal static int Run()
        {
            checks=0;
            bool shell;
            Check(ImageInbox.Parse(new string[0],out shell)==null && ImageInbox.Parse(new[]{"--tray"},out shell)==null,"normal launches");
            Check(Rejects("--edit") && Rejects("") && Rejects("notes.txt") && Rejects(@"C:\notes.txt:preview.png"),
                "invalid paths and empty edit command");
            Check(Rejects(@"\\host\album\one.jpg") && Rejects(@"\\.\pipe\one.png"),"reject remote and device paths");
            Check(ImageInbox.Parse(new[]{@".\相对 路径.JPG"},out shell)[0]==Path.GetFullPath(@".\相对 路径.JPG") && !shell,"sender resolves relative paths");
            foreach(var extension in new[]{"png","jpg","JPEG","jpe","jfif","bmp","gif","tif","tiff"})
                Check(ImageInbox.Parse(new[]{"--edit","test."+extension},out shell).Length==1 && !shell,"supported extension "+extension);
            string folder=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"打开 图片")).FullName;
            var first=Path.Combine(folder,"第一张 照片.png");
            var second=Path.Combine(folder,"二 & 三.BMP");
            var third=Path.Combine(folder,"第三张 试题.jpg");
            using(var bitmap=new Bitmap(62,48)){
                bitmap.SetPixel(3,4,Color.Red);
                bitmap.Save(first,ImageFormat.Png);
                bitmap.Save(second,ImageFormat.Bmp);
                bitmap.Save(third,ImageFormat.Jpeg);
            }
            var initial=ImageInbox.Parse(new[]{first},out shell);
            var next=ImageInbox.Parse(new[]{"--edit",second,first},out shell);
            Check(initial.Length==1 && initial[0]==first && next.Length==2 && next[0]==second && next[1]==first,
                "direct single and explicit multiple edit");
            Handoff(initial,next);
            Explorer(new[]{first,second,third});
            using(var image=ImageImportForm.ReadForEdit(initial[0]).GetAwaiter().GetResult())
            using(var exclusive=File.Open(first,FileMode.Open,FileAccess.Read,FileShare.None)){
                Check(image.Width==62 && image.Height==48 && image.GetPixel(3,4).ToArgb()==Color.Red.ToArgb(),
                    "full original data decoded without keeping a file lock");
            }
            Collage(next);
            Console.WriteLine("PASS 2.8 image launch, handoff, loading and collage: "+checks);
            return checks;
        }
    }
}
