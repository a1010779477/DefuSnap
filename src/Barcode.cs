using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class LocalCodeReader
    {
        // Both architectures carry the same managed decoder. Load it on first
        // use without installing a runtime, writing a DLL or calling a service.
        static readonly Lazy<Assembly> decoder=new Lazy<Assembly>(delegate{
            using(var stream=typeof(LocalCodeReader).Assembly.GetManifestResourceStream("Defu.zxing.dll"))
            using(var reader=new BinaryReader(stream))
                return Assembly.Load(reader.ReadBytes(checked((int)stream.Length)));
        });
        internal static void Register()
        {
            AppDomain.CurrentDomain.AssemblyResolve+=delegate(object sender,ResolveEventArgs args){
                return args.Name=="zxing, Version=0.16.11.0, Culture=neutral, PublicKeyToken=4e88037ac681fe60"
                    ?decoder.Value:null;
            };
        }

        internal static string Decode(Bitmap image)
        {
            var reader=new ZXing.BarcodeReader { AutoRotate=true };
            reader.Options.TryHarder=true;
            reader.Options.TryInverted=true;
            // Limit 1D false positives on ordinary text and preserve leading
            // zeros in EAN-13. Return the decoded string without URL handling.
            reader.Options.PossibleFormats=new[]{
                ZXing.BarcodeFormat.QR_CODE, ZXing.BarcodeFormat.DATA_MATRIX,
                ZXing.BarcodeFormat.CODE_128, ZXing.BarcodeFormat.CODE_39,
                ZXing.BarcodeFormat.CODE_93, ZXing.BarcodeFormat.ITF,
                ZXing.BarcodeFormat.EAN_13, ZXing.BarcodeFormat.EAN_8,
                ZXing.BarcodeFormat.UPC_E, ZXing.BarcodeFormat.CODABAR,
                ZXing.BarcodeFormat.PDF_417, ZXing.BarcodeFormat.AZTEC
            };
            var result=reader.Decode(image);
            return result==null?null:result.Text;
        }
    }

    internal sealed partial class EditorForm
    {
        async void ScanSelection()
        {
            if(selection.IsEmpty || consumed || fastBusy)return;
            tip=hovered=null;tipTimer.Stop();
            if((long)selection.Width*selection.Height>16000000){
                BadgeNote("选区过大，请只框选一个完整的码");return;
            }
            var cancel=fastToken=new CancellationTokenSource();
            fastBusy=true;BadgeNote("正在本机识别二维码或条形码…");
            try{
                string value;
                // The scanner sees the visible selection (including redactions)
                // before export-only watermarks, just like text recognition.
                using(var image=FlattenSelection())
                    value=await Task.Run(delegate{return LocalCodeReader.Decode(image);},cancel.Token);
                if(cancel.IsCancellationRequested || IsDisposed || disposing || fastToken!=cancel)return;
                fastBusy=false;status=null;Invalidate();
                if(string.IsNullOrEmpty(value) || value.IndexOf('\0')>=0){
                    BadgeNote("未识别到文本，请框全一个码并留白边");return;
                }
                using(var dialog=new CodeResultDialog(value,Program.CopyText)){
                    dialog.TopMost=TopMost;
                    ShowEditorDialog(dialog,mouse);
                }
                if(!IsDisposed){Activate();RefreshHover();Invalidate();}
            }catch(OperationCanceledException){}
            catch(Exception ex){
                if(!IsDisposed && !disposing && !cancel.IsCancellationRequested){
                    AppLog.Fault("本机识码",ex);
                    BadgeNote("识别失败，请重新框选清晰的码");
                }
            }finally{
                if(fastToken==cancel){fastToken=null;fastBusy=false;}
                cancel.Dispose();
            }
        }
    }

    internal sealed class CodeResultDialog : SnapForm
    {
        readonly SnapUi u=new SnapUi(506,276);
        string note="仅在本机识别，链接不会自动打开。";
        internal CodeResultDialog(string value,Action<string> copy)
        {
            Text="二维码与条形码 · 一得截图工具";
            AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.Manual;
            FormBorderStyle=FormBorderStyle.FixedDialog;
            ShowInTaskbar=MinimizeBox=MaximizeBox=false;
            ClientSize=u.R(0,0,506,276).Size;
            BackColor=SnapUi.Surface;
            Controls.Add(new TextBox {
                ReadOnly=true,Multiline=true,WordWrap=true,BorderStyle=BorderStyle.None,
                ScrollBars=ScrollBars.Vertical,Font=u.Normal,AccessibleName="识别内容",
                BackColor=SnapUi.Background,ForeColor=SnapUi.Ink,
                Text=value.Replace("\r\n","\n").Replace("\r","\n").Replace("\n","\r\n"),
                Bounds=u.R(32,66,442,105)
            });
            CancelButton=u.Button(this,"返回编辑","","normal",u.R(244,217,110,38),Close);
            AcceptButton=u.Button(this,"一键复制","copy","primary",u.R(364,217,122,38),delegate{
                try{copy(value);note="已复制到剪贴板";}
                catch(System.Runtime.InteropServices.ExternalException){note="剪贴板正忙，请再试一次。";}
                Invalidate();
            });
            ActiveControl=(Control)AcceptButton;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            u.Text(e.Graphics,"识别内容",u.Title,SnapUi.Ink,u.R(20,10,460,36));
            u.Box(e.Graphics,u.R(20,54,466,129),8,SnapUi.Background,SnapUi.Line);
            u.Text(e.Graphics,note,u.Mid,SnapUi.Dark,u.R(20,185,466,28));
        }
        protected override void Dispose(bool disposing){base.Dispose(disposing);if(disposing)u.Dispose();}
    }
}
