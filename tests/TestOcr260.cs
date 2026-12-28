using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using System.Xml;
using COM=System.Runtime.InteropServices.ComTypes;

namespace DefuSnap
{
    // Exercise the actual form, hit-testing and clipboard payload without
    // opening a desktop window or touching the system clipboard.
    internal static class TestOcr260
    {
        const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        static int checks;
        static void Check(bool ok,string message){
            if(!ok)throw new InvalidOperationException("OCR: "+message);
            checks++;
        }
        static T Field<T>(object host,string name){
            return (T)host.GetType().GetField(name,Hidden).GetValue(host);
        }
        static object Call(object host,string name,params object[] args){
            return host.GetType().GetMethod(name,Hidden).Invoke(host,args);
        }
        static int Header(string html,string key){
            return int.Parse(html.Substring(html.IndexOf(key+":",StringComparison.Ordinal)+key.Length+1,10),CultureInfo.InvariantCulture);
        }
        [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr handle);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr handle);
        [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr handle);
        [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref COM.STGMEDIUM medium);
        // Read the OLE payload a native spreadsheet would receive. Managed
        // GetData() alone bypasses WinForms' conversion to the system code page.
        static byte[] NativeData(COM.IDataObject data,string format){
            var request=new COM.FORMATETC{
                cfFormat=unchecked((short)DataFormats.GetFormat(format).Id),
                dwAspect=COM.DVASPECT.DVASPECT_CONTENT,lindex=-1,tymed=COM.TYMED.TYMED_HGLOBAL
            };
            Check(data.QueryGetData(ref request)==0,"native format "+format);
            COM.STGMEDIUM medium;
            data.GetData(ref request,out medium);
            try{
                Check(medium.tymed==COM.TYMED.TYMED_HGLOBAL,"native storage "+format);
                var handle=medium.unionmember;
                IntPtr ptr=GlobalLock(handle);
                if(ptr==IntPtr.Zero)throw new InvalidOperationException("Lock "+format);
                try{
                    var bytes=new byte[checked((int)GlobalSize(handle).ToUInt64())];
                    Marshal.Copy(ptr,bytes,0,bytes.Length);
                    return bytes;
                }finally{GlobalUnlock(handle);}
            }finally{ReleaseStgMedium(ref medium);}
        }
        static void Spreadsheet(){
            string text="姓名\t科目\t编号\t成绩\t备注\r\n小王\t数学<&>\t001\t88\t\r\n\t\t\t\t\r\n小李\t\t002\t\t\U0001F4DD";
            DataObject data=OcrClipboard.Data(text);
            byte[] plain=NativeData(data,DataFormats.UnicodeText);
            Check(plain.Length>=(text.Length+1)*2 && Encoding.Unicode.GetString(plain,0,(text.Length+1)*2)==text+"\0",
                "Unicode TSV preserves leading zero, empty and trailing cells");
            byte[] bytes=NativeData(data,DataFormats.Html);
            var utf8=new UTF8Encoding(false,true);
            int length=Array.IndexOf(bytes,(byte)0);
            string html=utf8.GetString(bytes,0,length);
            int start=Header(html,"StartFragment"),end=Header(html,"EndFragment");
            string table=utf8.GetString(bytes,start,end-start);
            Check(Header(html,"EndHTML")==length && html.Substring(Header(html,"StartHTML")).StartsWith("<html>") &&
                table.StartsWith("<table>") && table.EndsWith("</table>"),"CF_HTML uses byte offsets");
            var xml=new XmlDocument{XmlResolver=null};
            xml.LoadXml(table);
            var rows=xml.SelectNodes("/table/tr");
            string[] expected=text.Split(new[]{"\r\n"},StringSplitOptions.None);
            Check(rows.Count==expected.Length,"spreadsheet rows including blank row");
            for(int y=0;y<rows.Count;y++){
                var cells=rows[y].SelectNodes("td");
                string[] values=expected[y].Split('\t');
                Check(cells.Count==values.Length,"spreadsheet column count");
                for(int x=0;x<cells.Count;x++)
                    Check(cells[x].InnerText==values[x],"spreadsheet cell "+y+","+x);
            }
            byte[] repeated=NativeData(data,DataFormats.Html);
            Check(Array.IndexOf(repeated,(byte)0)==length && utf8.GetString(repeated,0,length)==html,
                "repeated OLE request returns the same table");
            Check(!OcrClipboard.Data("甲\t乙\r\n正文").GetDataPresent(DataFormats.Html) &&
                !OcrClipboard.Data("普通文本").GetDataPresent(DataFormats.Html),"no table for paragraphs");
        }
        static void Drag(OcrPreview preview,int first,int last){
            typeof(OcrPreview).GetField("anchor",Hidden).SetValue(preview,first);
            typeof(OcrPreview).GetField("caret",Hidden).SetValue(preview,-1);
            Call(preview,"Choose",first);Call(preview,"Choose",last);
            typeof(OcrPreview).GetField("anchor",Hidden).SetValue(preview,-1);
        }
        static int Hit(OcrPreview preview,float x,float y){
            var origin=(PointF)typeof(SnapPreview).GetProperty("ImageOrigin",Hidden).GetValue(preview,null);
            var zoom=(float)typeof(SnapPreview).GetProperty("ScaleFactor",Hidden).GetValue(preview,null);
            return (int)Call(preview,"Hit",new Point((int)(origin.X+x*zoom),(int)(origin.Y+y*zoom)),false);
        }
        static void SourceSelection(){
            using(var image=new Bitmap(120,68))
            using(var form=new OcrForm(image)){
                var preview=Field<OcrPreview>(form,"preview");
                var grid=Field<OcrGrid>(form,"grid");
                var editor=Field<TextBox>(form,"editor");
                Check(preview.Width>form.ClientSize.Width*.4,"larger source pane");
                var layout=new OcrLayout();
                layout.Add(0,"甲乙",new Rectangle(5,5,32,16),new List<float>{.25f,.75f});
                layout.Add(3,"丙",new Rectangle(85,5,16,16),new List<float>{.5f});
                layout.Add(6,"丁戊",new Rectangle(5,40,32,16),new List<float>{.25f,.75f});
                grid.SetText("甲乙\t丙\r\n丁戊");
                preview.Bind(layout,grid.Model);
                Check(Hit(preview,12,12)==0 && Hit(preview,30,12)==1 && Hit(preview,89,12)==3 &&
                    Hit(preview,65,12)==-1 && Hit(preview,30,48)==5,"line and cell mapping, gaps remain draggable");
                preview.Zoom(1.75f,new Point(20,20));
                Check(Hit(preview,30,12)==1,"zoomed source hit");
                Drag(preview,4,1);
                Check(grid.Model.SelectedText()=="乙\t丙\r\n丁","reverse cross-line drag retains separators");
                Drag(preview,3,3);
                Check(grid.Model.SelectedText()=="丙","click replaces previous source selection");
                Call(form,"Edit",-1);
                Drag(preview,3,4);
                Check(editor.SelectedText=="丙\r\n丁","source selection in editable mode");
                editor.Text="新甲乙\t丙\r\n丁戊";
                Drag(preview,Hit(preview,30,48),Hit(preview,12,48));
                Check(editor.SelectedText=="丁戊","position after insertion");
                Call(form,"ShowGrid");
                Drag(preview,1,2);
                Check(grid.Model.SelectedText()=="甲乙","map retained after leaving editable mode");
                using(var canvas=new Bitmap(preview.Width,preview.Height))preview.DrawToBitmap(canvas,preview.ClientRectangle);
            }
        }
        static void ReviewMarks(){
            using(var image=new Bitmap(120,60))
            using(var form=new OcrForm(image)){
                var grid=Field<OcrGrid>(form,"grid");
                var editor=Field<TextBox>(form,"editor");
                var menu=Field<ContextMenuStrip>(grid,"menu");
                string value="II\t\U0001F4DD\r\nl1Oo0B8S5";
                var layout=new OcrLayout();
                foreach(int pos in new[]{0,1,7,12,14})
                    layout.Glyphs.Add(new OcrLayout.Glyph{Offset=pos,Uncertain=pos!=1});
                grid.SetText(value,layout);
                Check(grid.ReviewCount==4 && grid.NeedsReview(0) && !grid.NeedsReview(1) &&
                    grid.NeedsReview(4) && grid.NeedsReview(9) && grid.NeedsReview(11),
                    "only uncertain tiles, UTF-16 offsets after tab, supplementary character and CRLF");
                grid.Model.SelectAll(true);
                Check(grid.Model.SelectedText()==value && OcrClipboard.Data(grid.Model.Text).GetText()==value,
                    "markers are not part of selected or copied text");
                Call(grid,"SetHover",4);
                string hint=Field<string>(form,"hint");
                Check(hint.Contains("待核对") && hint.Contains("小写字母 l"),"uncertain glyph hint");
                Check((bool)Call(grid,"BuildCorrections",4) && menu.Items[0].Text.Contains("确认") &&
                    menu.Items[1].Text.Contains("数字 1") && menu.Items[2].Text.Contains("大写字母 I"),"I/l/1 menu");
                menu.Items[0].PerformClick();
                Check(grid.ReviewCount==3 && !grid.NeedsReview(4) && grid.Model.SelectedText()==value,
                    "confirm without changing text or selection");
                Check((bool)Call(grid,"BuildCorrections",9) && menu.Items[1].Text.Contains("数字 8"),"B/8 menu");
                menu.Items[1].PerformClick();
                Check(grid.ReviewCount==2 && !grid.NeedsReview(9) && grid.NeedsReview(11) &&
                    grid.Model.SelectedText()==value.Replace('B','8'),"one correction clears just one marker");
                Check((bool)Call(grid,"BuildCorrections",11) && menu.Items[1].Text.Contains("数字 5"),"S/5 menu");
                Check((bool)Call(grid,"BuildCorrections",8) && menu.Items[0].Text.Contains("大写字母 O") &&
                    menu.Items[1].Text.Contains("小写字母 o"),"ordinary 0/O/o menu without confirmation");
                Call(form,"Edit",-1);
                editor.Text="头\r\n"+editor.Text;
                editor.Text=editor.Text.Replace('S','5');
                editor.Text+="尾";
                Call(form,"ShowGrid");
                Check(grid.ReviewCount==1 && grid.NeedsReview(1) && grid.Model[1]=="I",
                    "multiple edits move unaffected markers and clear corrected ones");
                grid.SetText("II",new OcrLayout());
                Check(grid.ReviewCount==0,"fresh result resets pending markers");
                layout.Glyphs.RemoveRange(2,3);
                grid.SetText("II",layout);
                grid.TrackEdit("III",1);
                grid.SetText("III");
                Check(grid.NeedsReview(1) && !grid.NeedsReview(0),"inserted duplicate does not inherit marker");
                grid.TrackEdit("II",1);
                grid.SetText("II");
                Check(grid.ReviewCount==0,"deleting the marked duplicate clears its marker");
            }
        }
        static void ReviewPaint(){
            bool dark=AppTheme.Dark;
            float scale=SnapUi.TestScale;
            try{
                foreach(bool night in new[]{false,true}){
                    AppTheme.SetDark(night);
                    SnapUi.TestScale=night?2f:1f;
                    using(var ui=new SnapUi(820,510))
                    using(var grid=new OcrGrid(ui){Size=ui.R(0,0,150,75).Size})
                    using(var before=new Bitmap(grid.Width,grid.Height))
                    using(var after=new Bitmap(grid.Width,grid.Height)){
                        var layout=new OcrLayout();
                        layout.Glyphs.Add(new OcrLayout.Glyph{Offset=0,Uncertain=true});
                        foreach(bool selected in new[]{false,true}){
                            grid.SetText("11",new OcrLayout());
                            grid.Model.SelectAll(selected);
                            grid.DrawToBitmap(before,grid.ClientRectangle);
                            grid.SetText("11",layout);
                            grid.DrawToBitmap(after,grid.ClientRectangle);
                            int changed=0,other=0;
                            for(int y=0;y<before.Height;y++)for(int x=0;x<before.Width;x++)
                                if(before.GetPixel(x,y)!=after.GetPixel(x,y)){
                                    if(x>=ui.P(42) && x<ui.P(72))changed++;
                                    else other++;
                                }
                            Check(changed>0 && other==0,"only the uncertain tile changes, night="+night+" selected="+selected);
                        }
                    }
                }
            }finally{SnapUi.TestScale=scale;AppTheme.SetDark(dark);}
        }
        static void HistoryEntry(){
            string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ocr-history-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var store=new HistoryStore(folder);
            using(var history=new HistoryForm(store,null)){
                var ocr=Field<SnapButton>(history,"ocr");
                var edit=Field<SnapButton>(history,"edit");
                var pin=Field<SnapButton>(history,"pin");
                Check(ocr.Text=="文字识别" && !ocr.Enabled && edit.Right<ocr.Left && ocr.Right<pin.Left &&
                    ocr.Top==edit.Top,"history button next to edit, initially disabled");
                using(var bitmap=new Bitmap(80,42))
                using(var stream=new MemoryStream()){
                    bitmap.Save(stream,ImageFormat.Png);store.Add(stream.ToArray(),5);
                }
                history.RefreshStore(store,true);
                for(int i=0;i<200 && !ocr.Enabled;i++){
                    Call(history,"Pump");
                    System.Threading.Thread.Sleep(5);
                }
                Check(ocr.Enabled && edit.Enabled,"available after loading history image");
            }
        }
        internal static int Run(){
            checks=0;
            Spreadsheet();
            SourceSelection();
            ReviewMarks();
            ReviewPaint();
            HistoryEntry();
            return checks;
        }
    }
}
