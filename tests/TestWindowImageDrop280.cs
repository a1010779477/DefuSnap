using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class TestWindowImageDrop280
    {
        const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        static int checks;
        static void Check(bool pass,string message)
        {
            if(!pass)throw new InvalidOperationException("Window image drop: "+message);
            checks++;
        }
        static DragEventArgs Files(params string[] paths)
        {
            return new DragEventArgs(new DataObject(DataFormats.FileDrop,paths),1,0,0,
                DragDropEffects.Copy|DragDropEffects.Move,DragDropEffects.None);
        }
        static void Raise(Form target,string name,DragEventArgs e)
        {
            typeof(Control).GetMethod("On"+name,Private).Invoke(target,new object[]{e});
        }
        static void WaitFor(Func<bool> ready,string detail)
        {
            var clock=Stopwatch.StartNew();
            while(!ready() && clock.ElapsedMilliseconds<8000){Application.DoEvents();Thread.Sleep(5);}
            Check(ready(),detail);
        }
        static void Ordinary(Form form,string a,string b)
        {
            int calls=0;string[] opened=null;
            Action<string[]> receive=delegate(string[] files){opened=files;calls++;};
            WindowImageDrop.Attach(form,receive);
            WindowImageDrop.Attach(form,receive);
            Check(form.AllowDrop,"accept "+form.GetType().Name);
            var multi=Files(b,a,b);
            Raise(form,"DragEnter",multi);
            Check(calls==0 && multi.Effect==DragDropEffects.Copy,"hover never opens or moves files");
            Raise(form,"DragDrop",multi);
            Check(calls==1 && opened.Length==2 && opened[0]==b && opened[1]==a,"one ordered batch");
            Raise(form,"DragDrop",Files(a));
            Check(calls==2 && opened.Length==1 && opened[0]==a,"single image");
            var invalid=Files("notes.txt");
            Raise(form,"DragEnter",invalid);
            Raise(form,"DragDrop",invalid);
            Check(calls==2 && invalid.Effect==DragDropEffects.None,"ignore non-image drop");
        }
        static void Picker(string a,string b)
        {
            using(var picker=new ImageImportForm()){
                WindowImageDrop.Attach(picker,delegate{throw new InvalidOperationException("double import");});
                bool edited=false;
                picker.EditRequested+=delegate(Bitmap image){
                    using(image)edited=image.Width==63 && image.Height==49 && image.GetPixel(7,8).ToArgb()==Color.Red.ToArgb();
                };
                Raise(picker,"DragDrop",Files(a,a));
                WaitFor(()=>edited,"first single drop edits original pixels");
            }
            using(var picker=new ImageImportForm()){
                string[] paths=null;
                picker.CollageRequested+=delegate(string[] files){paths=files;};
                Raise(picker,"DragDrop",Files(b,"notes.txt",a));
                WaitFor(()=>paths!=null,"first multi drop goes straight to collage");
                Check(paths.Length==2 && paths[0]==b && paths[1]==a,"direct collage order");
            }
            using(var picker=new ImageImportForm()){
                int opened=0;
                picker.EditRequested+=delegate(Bitmap image){image.Dispose();opened++;};
                picker.CollageRequested+=delegate{opened++;};
                var type=typeof(ImageImportForm);
                var busy=type.GetField("busy",Private);
                type.GetMethod("Import",Private).Invoke(picker,new object[]{new[]{a}});
                WaitFor(()=>!(bool)busy.GetValue(picker),"browse completes");
                Raise(picker,"DragDrop",Files(b));
                WaitFor(()=>!(bool)busy.GetValue(picker),"append completes");
                Check(opened==0 && (int)type.GetField("selected",Private).GetValue(picker)==2,
                    "existing list appends without auto-opening");
            }
        }
        internal static void Run()
        {
            checks=0;
            var dir=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"拖入 窗口")).FullName;
            string a=Path.Combine(dir,"试题 1.png"),b=Path.Combine(dir,"二 & 三.BMP");
            using(var bitmap=new Bitmap(63,49)){
                bitmap.SetPixel(7,8,Color.Red);
                bitmap.Save(a,ImageFormat.Png);bitmap.Save(b,ImageFormat.Bmp);
            }
            string[] images=WindowImageDrop.Filter(new[]{null,"","relative.png",@"\\server\share\one.png",
                @"C:\photos\bad.png:stream.jpg",b,a,b.ToLowerInvariant(),Path.Combine(dir,".",Path.GetFileName(a))});
            Check(images.Length==2 && images[0]==b && images[1]==a,"local images only, canonical order and deduplication");
            var plain=new DragEventArgs(new DataObject(DataFormats.Text,a),1,0,0,DragDropEffects.Copy,DragDropEffects.None);
            var move=new DragEventArgs(Files(a).Data,1,0,0,DragDropEffects.Move,DragDropEffects.None);
            Check(WindowImageDrop.ReadFiles(plain).Length==0 && WindowImageDrop.ReadFiles(move).Length==0,
                "no implicit text conversion or destructive move");
            using(var editor=new EditorForm(new Bitmap(63,49),new Rectangle(0,0,1000,700),true)){
                WindowImageDrop.Attach(editor,delegate{});
                Check(!editor.AllowDrop,"ignore full-screen overlays");
                editor.MakeImageWindow();
                Ordinary(editor,a,b);
            }
            using(var history=new HistoryForm(new HistoryStore(Path.Combine(dir,"history")),null))Ordinary(history,a,b);
            using(var collage=new CollageForm(new[]{a,b}))Ordinary(collage,a,b);
            Picker(a,b);
            using(var exclusive=File.Open(a,FileMode.Open,FileAccess.Read,FileShare.None))
                Check(exclusive.Length>0 && File.Exists(b),"original files preserved and unlocked");
            Console.WriteLine("PASS 2.8 window image drop: "+checks);
        }
    }
}
