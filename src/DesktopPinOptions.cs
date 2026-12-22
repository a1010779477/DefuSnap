using System;
using System.Windows.Forms;

namespace DefuSnap
{
    // The first 7 fields of options.ini line 13 belong to earlier previews.
    // Keep their order so the pin position on the following line is unchanged.
    internal sealed class DesktopPinOptions
    {
        internal readonly Keys Key;
        internal readonly bool Enabled;
        internal readonly int Transparency;
        internal readonly bool Shadow,AddToHistory,HideDuringCapture;
        internal DesktopPinOptions(Keys key=Keys.F3,bool enabled=true,int transparency=0,
                                   bool shadow=true,bool addToHistory=true,bool hideDuringCapture=false){
            Key=Shortcuts.ValidClipboardKey(key)?key:Keys.F3;
            Enabled=enabled;
            Transparency=Math.Max(0,Math.Min(100,transparency));
            Shadow=shadow;AddToHistory=addToHistory;HideDuringCapture=hideDuringCapture;
        }
        internal static DesktopPinOptions Parse(string[] fields){
            int k,alpha;
            return new DesktopPinOptions(
                fields.Length>7 && int.TryParse(fields[7],out k)?(Keys)k:Keys.F3,
                fields.Length<=8 || fields[8]!="0",
                fields.Length>9 && int.TryParse(fields[9],out alpha)?alpha:0,
                fields.Length<=10 || fields[10]!="0",
                fields.Length<=11 || fields[11]!="0",
                fields.Length>12 && fields[12]=="1");
        }
        internal string Encode(){
            return ((int)Key)+"|"+(Enabled?"1":"0")+"|"+Transparency+"|"+
                (Shadow?"1":"0")+"|"+(AddToHistory?"1":"0")+"|"+(HideDuringCapture?"1":"0");
        }
        // Merge only this dialog's changes. The parent may contain an unsaved
        // shortcut, opacity, history location or export-quality change.
        internal static string ApplyPinSettings(string extra,PinSettingsForm dialog){
            var fields=extra.Split('|');
            var old=Parse(fields);
            var next=new DesktopPinOptions(old.Key,old.Enabled,old.Transparency,
                dialog.ShowShadow,dialog.AddToHistory,dialog.HideDuringCapture);
            Array.Resize(ref fields,7);
            fields[0]=dialog.PinTopmost?"1":"0";
            fields[1]=dialog.PinToRack?"1":"0";
            return string.Join("|",fields)+"|"+next.Encode();
        }
    }
}
