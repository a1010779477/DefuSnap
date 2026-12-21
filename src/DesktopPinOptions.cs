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
        internal DesktopPinOptions(Keys key=Keys.F3,bool enabled=true,int transparency=0){
            Key=Shortcuts.ValidClipboardKey(key)?key:Keys.F3;
            Enabled=enabled;
            Transparency=Math.Max(0,Math.Min(100,transparency));
        }
        internal static DesktopPinOptions Parse(string[] fields){
            int k,alpha;
            return new DesktopPinOptions(
                fields.Length>7 && int.TryParse(fields[7],out k)?(Keys)k:Keys.F3,
                fields.Length<=8 || fields[8]!="0",
                fields.Length>9 && int.TryParse(fields[9],out alpha)?alpha:0);
        }
        internal string Encode(){
            return ((int)Key)+"|"+(Enabled?"1":"0")+"|"+Transparency;
        }
    }
}
