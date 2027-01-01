using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class WindowImageDrop
    {
        static readonly string[] Empty=new string[0];

        // Shell drags contain absolute file names. Preserve the first occurrence
        // and don't open or decode the files while the pointer is still moving.
        internal static string[] Filter(string[] files)
        {
            if(files==null || files.Length==0)return Empty;
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var images=new List<string>();
            foreach(var file in files){
                if(!ImageInbox.ImagePath(file))continue;
                try{
                    string path=Path.GetFullPath(file);
                    if(ImageInbox.ImagePath(path) && seen.Add(path))images.Add(path);
                }catch(ArgumentException){}
                catch(NotSupportedException){}
                catch(PathTooLongException){}
                catch(System.Security.SecurityException){}
            }
            return images.ToArray();
        }

        internal static string[] ReadFiles(DragEventArgs e)
        {
            if(e==null || e.Data==null || (e.AllowedEffect&DragDropEffects.Copy)==0)return Empty;
            try{
                if(e.Data.GetDataPresent(DataFormats.FileDrop,false))
                    return Filter(e.Data.GetData(DataFormats.FileDrop,false) as string[]);
            }catch(ExternalException){}
            catch(InvalidOperationException){}
            catch(ArgumentException){}
            return Empty;
        }

        internal static void AttachOpenForms(Action<string[]> open)
        {
            foreach(Form window in Application.OpenForms)
                if(window is SnapForm)Attach(window,open);
        }

        internal static void Attach(Form window,Action<string[]> open)
        {
            // Existing targets keep their own behavior, including child targets
            // such as the custom watermark preview. No static list holds forms.
            if(window==null || open==null || window.IsDisposed || window.Disposing ||
                window.InvokeRequired || window.AllowDrop)return;
            // Screen capture overlays and confirmation prompts are not targets.
            // Windowed photo editors have a standard resizable border.
            if(window is SnapForm && (window.FormBorderStyle==FormBorderStyle.None ||
                window is SnapPrompt.Prompt))return;
            window.AllowDrop=true;
            window.DragEnter+=delegate(object sender,DragEventArgs e){
                e.Effect=ReadFiles(e).Length>0?DragDropEffects.Copy:DragDropEffects.None;
            };
            window.DragDrop+=delegate(object sender,DragEventArgs e){
                string[] files=ReadFiles(e);
                e.Effect=files.Length>0?DragDropEffects.Copy:DragDropEffects.None;
                if(files.Length>0)open(files);
            };
        }
    }
}
