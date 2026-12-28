using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class OcrClipboard
    {
        internal static void Copy(string text,int attempts=4,int delay=30)
        {
            Clipboard.SetDataObject(Data(text),true,attempts,delay);
        }

        internal static DataObject Data(string text)
        {
            var data=new DataObject();
            data.SetText(text,TextDataFormat.UnicodeText);
            if(text.IndexOf('\t')<0)return data;

            string[] rows=text.Replace("\r\n","\n").Replace('\r','\n').Split('\n');
            int columns=rows[0].Split('\t').Length;
            if(columns<2)return data;
            var table=new StringBuilder("<table>");
            foreach(var row in rows){
                string[] cells=row.Split('\t');
                // Mixed paragraphs aren't a rectangle. Keep plain text intact.
                if(cells.Length!=columns)return data;
                table.Append("<tr>");
                foreach(var value in cells){
                    // Preserve leading zeroes and literal text in Excel.
                    table.Append("<td style=\"mso-number-format:'\\@';white-space:pre\">");
                    table.Append(WebUtility.HtmlEncode(value));
                    table.Append("</td>");
                }
                table.Append("</tr>");
            }
            table.Append("</table>");
            // .NET Framework marshals an HTML string through the system ANSI
            // code page. Supply the exact UTF-8 bytes used for CF_HTML offsets.
            byte[] html=Encoding.UTF8.GetBytes(Html(table.ToString())+"\0");
            data.SetData(DataFormats.Html,false,new MemoryStream(html,false));
            return data;
        }

        static string Html(string fragment)
        {
            const string header="Version:1.0\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
            const string before="<html><head><meta charset=\"utf-8\"></head><body><!--StartFragment-->";
            const string after="<!--EndFragment--></body></html>";
            // CF_HTML counts UTF-8 bytes, including the fixed-width header.
            int start=string.Format(CultureInfo.InvariantCulture,header,0,0,0,0).Length;
            int first=start+before.Length;
            int last=first+Encoding.UTF8.GetByteCount(fragment);
            return string.Format(CultureInfo.InvariantCulture,header,start,last+after.Length,first,last)+before+fragment+after;
        }
    }
}
