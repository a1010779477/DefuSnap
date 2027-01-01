using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class PinShelf
    {
        PinInkBook inks;
        internal PinInkBook Inks {
            get{return inks??(inks=new PinInkBook(Path.Combine(Program.DataFolder,"pin-ink.ini")));}
        }
    }

    internal sealed class PinInkBook
    {
        internal static readonly int[] Widths={1,2,3,5,8};
        internal static readonly Color[] Palette={
            Color.FromArgb(255,214,24),Color.FromArgb(255,134,36),Color.FromArgb(226,48,74),
            Color.FromArgb(28,179,118),Color.FromArgb(45,133,246),Color.FromArgb(150,88,225),
            Color.FromArgb(35,43,59),Color.White};
        readonly string path;
        readonly Dictionary<string,PinStamp> styles=new Dictionary<string,PinStamp>();
        internal PinInkBook(string file){
            path=file;
            foreach(string kind in new[]{"marker","wave","under","strike","highlight"}){
                var stamp=new PinStamp{Kind=kind,Size=kind=="marker"?5:2};
                stamp.Color=Palette[stamp.IsHighlighter?0:2];
                styles.Add(kind,stamp);
            }
            try{
                if(!File.Exists(file) || new FileInfo(file).Length>1024)return;
                foreach(var line in File.ReadAllLines(file)){
                    var parts=line.Split(',');
                    int argb,width;
                    if((parts.Length!=3 && parts.Length!=4) || !styles.ContainsKey(parts[0]) ||
                       !int.TryParse(parts[1],NumberStyles.Integer,CultureInfo.InvariantCulture,out argb) ||
                       !int.TryParse(parts[2],out width) || Array.IndexOf(Widths,width)<0)continue;
                    styles[parts[0]].Color=Color.FromArgb(255,Color.FromArgb(argb));
                    styles[parts[0]].Size=width;
                    int transparency;
                    if(parts.Length==4 && styles[parts[0]].IsHighlighter && int.TryParse(parts[3],out transparency) &&
                        transparency>=HighlighterInk.Min && transparency<=HighlighterInk.Max)
                        styles[parts[0]].Transparency=transparency;
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        internal Color HighlightColor {
            get{return HighlighterInk.Blend(styles["highlight"].Color,styles["highlight"].Transparency);}
        }
        internal PinStamp Create(string kind,Rectangle area){
            var style=styles[kind];
            return new PinStamp{Kind=kind,Area=area,Size=style.Size,Color=style.Color,Transparency=style.Transparency};
        }
        internal void Remember(PinStamp stamp){
            var style=styles[stamp.Kind];style.Size=stamp.Size;style.Color=stamp.Color;style.Transparency=stamp.Transparency;
            try{
                var lines=new List<string>();
                foreach(var s in styles.Values)
                    lines.Add(string.Format(CultureInfo.InvariantCulture,"{0},{1},{2}",s.Kind,s.Color.ToArgb(),s.Size)+
                        (s.IsHighlighter && s.Transparency!=HighlighterInk.Default?","+s.Transparency.ToString(CultureInfo.InvariantCulture):""));
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllLines(path+".new",lines);
                if(File.Exists(path))File.Replace(path+".new",path,null);
                else File.Move(path+".new",path);
            }catch(IOException){AppLog.Write("钉图 · 无法保存标记偏好");}
            catch(UnauthorizedAccessException){AppLog.Write("钉图 · 无法写入标记偏好");}
        }
    }

    internal sealed partial class PinWindow
    {
        PinStamp editingStamp;
        bool samplingColor;

        [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc,int x,int y);

        void BeginSample(){
            if(editingStamp==null || !Visible || !Shelf.Active || Shelf.Capturing)return;
            HideTools();
            Activate();
            samplingColor=true;Cursor=Cursors.Cross;Capture=true;
            if(!Capture)FinishSample(null);
        }
        void FinishSample(Point? location){
            samplingColor=false;Capture=false;Cursor=Cursors.Default;
            if(editingStamp==null || IsDisposed || !Visible || !Shelf.Active || Shelf.Capturing)return;
            if(location.HasValue){
                uint value=0xffffffff;
                var dc=Program.GetDC(IntPtr.Zero);
                if(dc!=IntPtr.Zero){
                    try{value=GetPixel(dc,location.Value.X,location.Value.Y);}
                    finally{Program.ReleaseDC(IntPtr.Zero,dc);}
                }
                if(value!=0xffffffff)Restyle(Color.FromArgb((int)(value&255),(int)(value>>8&255),(int)(value>>16&255)),editingStamp.Size);
            }
            ShowTools();
        }
        void Restyle(Color color,int width,int transparencyDelta=0){
            if(editingStamp==null)return;
            int next=Math.Max(HighlighterInk.Min,Math.Min(HighlighterInk.Max,editingStamp.Transparency+transparencyDelta));
            if(transparencyDelta!=0 && next==editingStamp.Transparency)return;
            var stamp=new PinStamp{Kind=editingStamp.Kind,Area=editingStamp.Area,Color=color,Size=width,Transparency=next};
            Change(stamp,true);
            Shelf.Inks.Remember(stamp);
        }
        internal static Point ToolPosition(Rectangle picture,Rectangle screen,Size bar,int gap,bool above){
            int x=above?picture.Left+(picture.Width-bar.Width)/2:picture.Right-bar.Width;
            int up=picture.Top-gap-bar.Height,down=picture.Bottom+gap;
            int y=above?up:down;
            if(y<screen.Top || y+bar.Height>screen.Bottom)y=above?down:up;
            if(y<screen.Top || y+bar.Height>screen.Bottom)
                y=picture.Top-screen.Top>screen.Bottom-picture.Bottom?screen.Top:screen.Bottom-bar.Height;
            return new Point(Math.Max(screen.Left,Math.Min(screen.Right-bar.Width,x)),Math.Max(screen.Top,y));
        }
    }
}
