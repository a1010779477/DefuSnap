using System;
using System.Drawing;
using System.Windows.Forms;

namespace DefuSnap
{
    // Keep the colour and width even while the border is switched off.
    internal sealed class PinBorder
    {
        internal const int DefaultRgb=0x087cff,DefaultWidth=2,MaxWidth=6;
        internal readonly bool Enabled;
        internal readonly int Rgb,Width;
        internal Color Ink {get{return Color.FromArgb(Rgb | unchecked((int)0xff000000));}}
        internal int Padding {get{return Enabled?Width:0;}}
        internal PinBorder(bool enabled=false,int rgb=DefaultRgb,int width=DefaultWidth){
            Enabled=enabled;
            Rgb=rgb>=0 && rgb<=0xffffff?rgb:DefaultRgb;
            Width=Math.Max(1,Math.Min(MaxWidth,width));
        }
        internal static PinBorder Parse(string[] fields){
            int rgb,width;
            return new PinBorder(fields.Length>13 && fields[13]=="1",
                fields.Length>14 && int.TryParse(fields[14],out rgb)?rgb:DefaultRgb,
                fields.Length>15 && int.TryParse(fields[15],out width)?width:DefaultWidth);
        }
        internal string Encode(){
            if(!Enabled && Rgb==DefaultRgb && Width==DefaultWidth)return "";
            return (Enabled?"|1|":"|0|")+Rgb+"|"+Width;
        }
    }

    // The first 7 fields of options.ini line 13 belong to earlier previews.
    // Keep their order so the pin position on the following line is unchanged.
    internal sealed class DesktopPinOptions
    {
        internal readonly Keys Key;
        internal readonly bool Enabled;
        internal readonly int Transparency;
        internal readonly bool Shadow,AddToHistory,HideDuringCapture;
        internal readonly PinBorder Border;
        internal DesktopPinOptions(Keys key=Keys.F3,bool enabled=true,int transparency=0,
                                   bool shadow=true,bool addToHistory=true,bool hideDuringCapture=false,PinBorder border=null){
            Key=Shortcuts.ValidClipboardKey(key)?key:Keys.F3;
            Enabled=enabled;
            Transparency=Math.Max(0,Math.Min(100,transparency));
            Shadow=shadow;AddToHistory=addToHistory;HideDuringCapture=hideDuringCapture;
            Border=border??new PinBorder();
        }
        internal static DesktopPinOptions Parse(string[] fields){
            int k,alpha;
            return new DesktopPinOptions(
                fields.Length>7 && int.TryParse(fields[7],out k)?(Keys)k:Keys.F3,
                fields.Length<=8 || fields[8]!="0",
                fields.Length>9 && int.TryParse(fields[9],out alpha)?alpha:0,
                fields.Length<=10 || fields[10]!="0",
                fields.Length<=11 || fields[11]!="0",
                fields.Length>12 && fields[12]=="1",PinBorder.Parse(fields));
        }
        internal string Encode(){
            return ((int)Key)+"|"+(Enabled?"1":"0")+"|"+Transparency+"|"+
                (Shadow?"1":"0")+"|"+(AddToHistory?"1":"0")+"|"+(HideDuringCapture?"1":"0")+Border.Encode();
        }
        // Merge only this dialog's changes. The parent may contain an unsaved
        // shortcut, opacity, history location or export-quality change.
        internal static string ApplyPinSettings(string extra,PinSettingsForm dialog){
            var fields=extra.Split('|');
            var old=Parse(fields);
            var next=new DesktopPinOptions(old.Key,old.Enabled,old.Transparency,
                dialog.ShowShadow,dialog.AddToHistory,dialog.HideDuringCapture,dialog.BorderOptions);
            Array.Resize(ref fields,7);
            fields[0]=dialog.PinTopmost?"1":"0";
            fields[1]=dialog.PinToRack?"1":"0";
            return string.Join("|",fields)+"|"+next.Encode();
        }
    }
}
