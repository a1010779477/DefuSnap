using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        internal sealed partial class RepairDialog
        {
            void ShowHosted(Panel host)
            {
                TopLevel=false;FormBorderStyle=FormBorderStyle.None;
                host.Size=ClientSize;host.Controls.Add(this);
                Visible=true;CreateControl();
            }
            void WaitForRead()
            {
                var context=SynchronizationContext.Current;
                var timer=System.Diagnostics.Stopwatch.StartNew();
                while((template==null || recognizing!=null) && timer.ElapsedMilliseconds<5000){
                    Application.DoEvents();
                    SynchronizationContext.SetSynchronizationContext(context);
                    Thread.Sleep(5);
                }
                if(template==null || recognizing!=null)throw new TimeoutException("offline repair input");
            }
            internal void TestAutoRead(ref int checks)
            {
                using(var host=new Panel())
                using(var gate=new ManualResetEventSlim(false)){
                    int calls=0,worker=0;
                    string result="语文";
                    // Simulate a slow worker that may deliver a result even after cancellation.
                    recognize=delegate(Bitmap sample,CancellationToken cancel){
                        Interlocked.Increment(ref calls);
                        worker=Thread.CurrentThread.ManagedThreadId;
                        if(!gate.Wait(5000))throw new TimeoutException();
                        return result;
                    };
                    ShowHosted(host);
                    gate.Set();WaitForRead();
                    RequireEditor(calls==1 && worker!=Thread.CurrentThread.ManagedThreadId &&
                        field.Text=="语文" && field.SelectedText==field.Text && preview!=null && !read.Enabled,
                        "automatic background OCR fills and selects the original once",ref checks);
                    field.Clear();
                    gate.Reset();read.PerformClick();
                    RequireEditor(recognizing!=null && !read.Enabled,"manual retry while empty",ref checks);
                    field.Text="自己的文字";
                    gate.Set();WaitForRead();
                    RequireEditor(field.Text=="自己的文字" && apply.Enabled,"late result cannot replace direct input",ref checks);
                    field.Clear();
                    gate.Reset();read.PerformClick();
                    var composing=field.GetType().GetProperty("Composing");
                    composing.SetValue(field,true,null);
                    gate.Set();WaitForRead();
                    RequireEditor(field.TextLength==0 && read.Enabled,"preserve active IME composition: length="+
                        field.TextLength+" retry="+read.Enabled+" composing="+field.Composing+" calls="+calls,ref checks);
                    composing.SetValue(field,false,null);
                    gate.Reset();read.PerformClick();
                    erase.Checked=true;erase.Checked=false;
                    gate.Set();WaitForRead();
                    RequireEditor(field.TextLength==0 && read.Enabled,"erase invalidates earlier recognition",ref checks);
                    gate.Reset();read.PerformClick();
                    direction.SelectedIndex=2;
                    gate.Set();WaitForRead();
                    RequireEditor(field.TextLength==0 && read.Enabled,"discard old direction result",ref checks);
                    result="语\r\n 文";read.PerformClick();WaitForRead();
                    RequireEditor(field.SelectedText=="语文","manual retry respects vertical direction",ref checks);
                    field.Clear();
                    result="";read.PerformClick();WaitForRead();
                    RequireEditor(!String.IsNullOrEmpty(message) && read.Enabled && !apply.Enabled,
                        "empty result offers manual retry",ref checks);
                    field.Text="数学";
                    RequireEditor(apply.Enabled && preview!=null,"manual input after failed recognition",ref checks);
                    field.Clear();
                    gate.Reset();read.PerformClick();
                    var pending=recognizing;
                    Dispose();
                    gate.Set();WaitForRead();
                    RequireEditor(pending!=null && pending.IsCancellationRequested,"close cancels pending recognition",ref checks);
                }
            }
            internal Bitmap TestInput(ref int checks)
            {
                using(var host=new Panel()) {
                    bool called=false;
                    recognize=delegate{called=true;return "语文";};
                    field.Text="晚自习";
                    ShowHosted(host);
                    WaitForRead();
                    RequireEditor(!called && field.Text=="晚自习","typing before preparation skips automatic read",ref checks);
                    RequireEditor(Vertical==null && direction.Text.Contains(template.Vertical?"竖排":"横排") &&
                        spacing.SelectedIndex==MaxSpacing,"show detected direction with automatic spacing",ref checks);
                    RequireEditor(OriginalText(" 语 \r\n 文 \n 课 ",true)=="语文课" &&
                        OriginalText("First\r\nSecond",false)=="First Second","join OCR rows for the chosen direction",ref checks);
                    RequireEditor(apply.Enabled && !read.Enabled,"typing directly needs no OCR",ref checks);
                    RequireEditor(preview!=null && preview.Size==original.Size,"same-size preview",ref checks);
                    pixels.Text="560";Apply();
                    RequireEditor(DialogResult==DialogResult.None && TakeResult()==null,"invalid size cannot commit",ref checks);
                    pixels.Text="25";family.SelectedIndex=1;weight.SelectedIndex=2;
                    direction.SelectedIndex=2;spacing.SelectedIndex=MaxSpacing+2;
                    using(var expected=template.Render(field.Text,families[1],null,25,true,true,2))
                        RequireEditor(Vertical==true && preview!=null &&
                            System.Linq.Enumerable.SequenceEqual(Exporter.Png(expected),Exporter.Png(preview)),
                            "vertical layout and positive spacing reach preview",ref checks);
                    direction.SelectedIndex=1;spacing.SelectedIndex=MaxSpacing-1;
                    using(var expected=template.Render(field.Text,families[1],null,25,true,false,-1))
                        RequireEditor(Vertical==false && preview!=null &&
                            System.Linq.Enumerable.SequenceEqual(Exporter.Png(expected),Exporter.Png(preview)),
                            "horizontal layout and negative spacing reach preview",ref checks);
                    erase.Checked=true;
                    RequireEditor(preview!=null && !field.Enabled && !direction.Enabled && !spacing.Enabled &&
                        field.Text=="晚自习","erase retains draft",ref checks);
                    erase.Checked=false;ResetAppearance();
                    RequireEditor(Vertical==null && spacing.SelectedIndex==MaxSpacing && direction.Enabled &&
                        spacing.Enabled && preview!=null,"reset restores automatic layout",ref checks);
                    field.Text="数学";
                    Apply();
                    var result=TakeResult();
                    RequireEditor(result!=null && TakeResult()==null && DialogResult==DialogResult.OK,
                        "Enter commits the latest preview just once",ref checks);
                    return result;
                }
            }
        }

        internal static int TestRepair250()
        {
            int checks=0;
            var old=Toolbar;
            // Hosted dialogs have no outer Application.Run. Keep their async
            // continuations on the same STA thread as in the actual editor.
            var previous=SynchronizationContext.Current;
            var ui=new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(ui);
            try {
                Toolbar=new ToolbarLayout();
                using(var f=new EditorForm(new Bitmap(1280,760,PixelFormat.Format32bppArgb))) {
                    var box=new Rectangle(214,158,113,49);
                    var crop=new Rectangle(170,115,690,380);
                    f.selection=crop;
                    using(var g=Graphics.FromImage(f.source))
                    using(var font=new Font("Microsoft YaHei UI",28,FontStyle.Regular,GraphicsUnit.Pixel)){
                        g.Clear(Color.White);
                        g.DrawString("语文",font,Brushes.Black,box.X+8,box.Y+5);
                    }
                    f.LayoutTools();
                    var button=f.primary.Find(b=>b.Key=="Repair");
                    RequireEditor(button!=null && !button.Off && ToolbarName("Repair")=="离线改字","visible repair",ref checks);
                    f.OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,button.R.X+5,button.R.Y+5,0));
                    RequireEditor(f.mode==Mode.Repair && f.pop!=Rectangle.Empty,"enter repair mode",ref checks);
                    f.OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,box.Right,box.Bottom,0));
                    f.OnMouseMove(new MouseEventArgs(MouseButtons.Left,1,box.X,box.Y,0));
                    RequireEditor(f.drag==Drag.Mark && Rect(f.start,f.end)==box,"drag backwards",ref checks);
                    f.Back();f.OpenRepair(new Rectangle(box.Left,box.Top,1,1));
                    RequireEditor(f.undo.Count==0 && f.decals.Count==0 && f.status!=null,"cancel and tiny area safe",ref checks);
                    using(var sample=f.RepairSample(box))
                    using(var dialog=new RepairDialog(sample))dialog.TestAutoRead(ref checks);
                    using(var sample=f.RepairSample(box))
                    using(var dialog=new RepairDialog(sample)) {
                        var patch=dialog.TestInput(ref checks);
                        f.ApplyRepair(box,patch);
                        RequireEditor(f.decals.Count==1 && f.decals[0].Permanent && f.assets.Count==1,
                            "local repair stored as a permanent cover",ref checks);
                        using(var flat=f.FlattenSelection(true))
                        using(var next=f.RepairSample(box)){
                            int changed=0;
                            bool same=true;
                            for(int y=0;y<box.Height;y++)
                            for(int x=0;x<box.Width;x++){
                                int p=patch.GetPixel(x,y).ToArgb();
                                if(p!=sample.GetPixel(x,y).ToArgb())changed++;
                                if(p!=flat.GetPixel(x+box.X-crop.X,y+box.Y-crop.Y).ToArgb() ||
                                    p!=next.GetPixel(x,y).ToArgb())same=false;
                            }
                            RequireEditor(changed>60 && same,"preview, export and resampling align at odd dimensions",ref checks);
                        }
                        f.Undo(false);
                        RequireEditor(f.decals.Count==0 && f.redo.Count==1,"undo leaves source",ref checks);
                        f.Undo(true);
                        RequireEditor(f.decals.Count==1 && f.decals[0].Image==patch,"redo keeps assets",ref checks);
                        f.Choose(Mode.Line);
                        f.CommitVector(new[]{new Point(510,330),new Point(600,400)});
                        using(var bg=f.source.Clone(f.selection,f.source.PixelFormat)) {
                            RequireEditor(f.BakeForHistory(bg,f.selection) && f.historyLayers.Count==1 &&
                                f.historyLayers[0].Kind==Mode.Line,"repair baked, unrelated line remains editable",ref checks);
                            using(var expected=RepairBackground(f,box,patch))
                                RequireEditor(System.Linq.Enumerable.SequenceEqual(Exporter.Png(bg),Exporter.Png(expected)),
                                    "history contains replaced pixels",ref checks);
                        }
                    }
                    f.ClearAllMarks();
                    RequireEditor(f.decals.Count==0,"clear repair",ref checks);
                    f.Choose(Mode.Repair);
                    var hidden=new ToolbarLayout(Toolbar);
                    int index=0;while(hidden.KeyAt(index)!="Repair")index++;
                    hidden.Toggle(index);f.ApplyToolbar(hidden);
                    RequireEditor(f.mode==Mode.Select && !f.primary.Exists(b=>b.Key=="Repair"),"hide exits repair",ref checks);
                }
            } finally {
                Toolbar=old;
                SynchronizationContext.SetSynchronizationContext(previous);
                ui.Dispose();
            }
            return checks;
        }
        static Bitmap RepairBackground(EditorForm f,Rectangle box,Bitmap patch)
        {
            var crop=f.selection;
            var expected=f.source.Clone(crop,f.source.PixelFormat);
            using(var g=Graphics.FromImage(expected))g.DrawImageUnscaled(patch,box.X-crop.X,box.Y-crop.Y);
            return expected;
        }
    }
}
