using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace DefuSnap
{
    // Both free rectangles and text highlighting use transparency percentages.
    internal static class HighlighterInk
    {
        internal const int Default=60, Min=5, Max=95;
        internal static Color Blend(Color ink,int transparency){
            return Color.FromArgb(((100-transparency)*255+50)/100,ink);
        }
    }

    internal sealed partial class EditorForm
    {
        int stroke=4,lensZoom=1,lensShape=1;
        int maskRadius,highlightTransparency=HighlighterInk.Default;
        bool guidedLens;
        int numberNext=1,numberSize=42,numberFormat;
        static readonly string[] numberStyles={"实心圆","圆圈","(1)","a b c","A B C","1 2 3"};
        static readonly float[] lensLevels={1.5f,2,3,4,6,8};
        readonly List<Point> bends=new List<Point>();
        Color preferredInk=palette[0];
        TextLook preferredCaption;
        int preferredStroke=4;
        string drawingPath;
        readonly Dictionary<string,int> toolDefaults=new Dictionary<string,int>();
        string sampleTool;
        bool PickingColor { get{return sampleTool!=null;} }
        bool ExtraHover { get{return PickingColor || mode==Mode.Eraser || mode==Mode.Number || bends.Count>0;} }
        bool MarkSelected { get{return active>=0 && decals[active].IsMark;} }

        static string DrawingFile(){
            return Path.Combine(Program.DataFolder,"drawing.ini");
        }
        void LoadDrawingStyle(string path=null)
        {
            drawingPath=path??DrawingFile();
            toolDefaults.Clear();
            preferredInk=ink;preferredCaption=textLook;preferredStroke=stroke;
            numberSize=Math.Max(32,U(42));
            arrowStyle=preferredArrow=0;
            try{
                if(!File.Exists(drawingPath))return;
                string[] values=File.ReadAllLines(drawingPath);
                if(values.Length<5)return;
                int n;
                if(int.TryParse(values[0],out n))stroke=preferredStroke=Bound(n,1,32);
                if(int.TryParse(values[1],out n))ink=preferredInk=Color.FromArgb(n);
                if(int.TryParse(values[2],out n))preferredCaption.Color=Color.FromArgb(n);
                if(int.TryParse(values[3],out n))preferredCaption.Fill=Color.FromArgb(n);
                if(int.TryParse(values[4],out n))preferredCaption.Outline=Color.FromArgb(n);
                if(values.Length>5 && int.TryParse(values[5],out n) && n>=0 && n<arrowNames.Length)
                    arrowStyle=preferredArrow=n;
                for(int i=6;i<values.Length;i++){
                    int split=values[i].IndexOf('='),value;
                    if(split<1)continue;
                    string key=values[i].Substring(0,split),raw=values[i].Substring(split+1);
                    if(key=="Text.Family"){
                        if(raw.Length==0 || raw.Length>128 || raw.IndexOf('\0')>=0)continue;
                        try{using(var family=new FontFamily(raw))preferredCaption.Family=raw;}
                        catch(ArgumentException){} // Missing font on another computer.
                    }else if(int.TryParse(raw,out value))toolDefaults[key]=value;
                }
                preferredCaption.Pixels=Preference("Text.Size",preferredCaption.Pixels,MaxTextPx,MinTextPx);
                preferredCaption.Style=(FontStyle)Preference("Text.Style",0,15);
                textLook=preferredCaption;
                detailIndex=Preference("Capture.Zoom",1,DetailScales.Length-1);
                rounding=Preference("Capture.Radius",22,50);
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        // Lines 1–6 retain the legacy pen, text and arrow settings. Patch only
        // the edited field: another editor opened from history may have saved
        // a different tool while this one was open.
        void StoreDrawingStyle(string path=null,int header=-1,params string[] keys)
        {
            string name=path??drawingPath;
            if(name==null)return;
            string temp=null;
            try{
                string directory=Path.GetDirectoryName(name);
                Directory.CreateDirectory(directory);
                var defaults=new[]{
                    preferredStroke.ToString(),preferredInk.ToArgb().ToString(),preferredCaption.Color.ToArgb().ToString(),
                    preferredCaption.Fill.ToArgb().ToString(),preferredCaption.Outline.ToArgb().ToString(),preferredArrow.ToString()};
                var lines=File.Exists(name)?new List<string>(File.ReadAllLines(name)):new List<string>();
                while(lines.Count<defaults.Length)lines.Add(defaults[lines.Count]);
                for(int i=0;i<defaults.Length;i++){
                    int n;
                    if(i==header || !int.TryParse(lines[i],out n))lines[i]=defaults[i];
                }
                foreach(string key in keys){
                    string prefix=key+"=";
                    lines.RemoveAll(line=>line.StartsWith(prefix,StringComparison.Ordinal));
                    lines.Add(prefix+(key=="Text.Family"?preferredCaption.Family:toolDefaults[key].ToString()));
                }
                temp=Path.Combine(directory,Path.GetRandomFileName());
                File.WriteAllLines(temp,lines);
                if(File.Exists(name))File.Replace(temp,name,null);
                else File.Move(temp,name);
                temp=null;
            }catch(IOException){AppLog.Write("保存标注偏好失败");}catch(UnauthorizedAccessException){AppLog.Write("无法写入标注偏好");}
            finally{if(temp!=null)try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
        }
        int Preference(string key,int fallback,int max,int min=0)
        {
            int value;
            return toolDefaults.TryGetValue(key,out value) && value>=min && value<=max?value:fallback;
        }
        void SavePreference(string key,int value)
        {
            toolDefaults[key]=value;
            StoreDrawingStyle(null,-1,key);
        }
        void SaveToolValue(string field,int value){SavePreference(mode+"."+field,value);}
        // Changing one attribute of a restored caption must not adopt the
        // old caption's other attributes as defaults for newly typed text.
        void SaveCaptionStyle(TextLook look,string field)
        {
            switch(field){
                case "txtInk":preferredCaption.Color=look.Color;StoreDrawingStyle(header:2);break;
                case "txtFill":preferredCaption.Fill=look.Fill;StoreDrawingStyle(header:3);break;
                case "txtOutline":preferredCaption.Outline=look.Outline;StoreDrawingStyle(header:4);break;
                case "txtFamily":
                    preferredCaption.Family=look.Family;StoreDrawingStyle(null,-1,"Text.Family");break;
                case "txtFont":
                    preferredCaption.Family=look.Family;
                    toolDefaults["Text.Size"]=preferredCaption.Pixels=look.Pixels;
                    preferredCaption.Style=look.Style;toolDefaults["Text.Style"]=(int)look.Style;
                    StoreDrawingStyle(null,-1,"Text.Family","Text.Size","Text.Style");break;
                case "txtBold":
                    preferredCaption.Style=look.Style;SavePreference("Text.Style",(int)look.Style);break;
                default:
                    preferredCaption.Pixels=look.Pixels;SavePreference("Text.Size",look.Pixels);break;
            }
        }
        void SaveToolSize(){SaveToolValue("Size",mode==Mode.Mask?brushes[diameter]:SliderValue);}
        void RestoreToolStyle(Mode tool)
        {
            if(tool==Mode.Text){
                textLook=preferredCaption;
                return;
            }
            int color,size;
            ink=toolDefaults.TryGetValue(tool+".Ink",out color)?Color.FromArgb(color):preferredInk;
            toolDefaults.TryGetValue(tool+".Size",out size);
            if(tool==Mode.Number){
                numberSize=size>=14 && size<=240?size:Math.Max(32,U(42));
                numberFormat=Preference("Number.Style",0,numberStyles.Length-1);
            }
            else if(tool==Mode.Eraser){
                eraseSize=size>=4 && size<=180?size:32;
                eraseType=Preference("Eraser.Type",0,3);
            }
            else if(tool==Mode.Highlighter){
                ink=toolDefaults.ContainsKey("Highlighter.Ink") && ink.A==255?ink:palette[2];
                highlightTransparency=Preference("Highlighter.Transparency",HighlighterInk.Default,HighlighterInk.Max,HighlighterInk.Min);
            }
            else if(tool==Mode.Mask){
                int index=Array.IndexOf(brushes,size);diameter=index<0?1:index;
                shape=Preference("Mask.Shape",0,2);style=Preference("Mask.Style",0,6);
                // Old masks were solid black, independent of the annotation pen.
                ink=toolDefaults.ContainsKey("Mask.Ink") && ink.A==255?ink:Color.Black;
                maskRadius=Preference("Mask.Radius",0,50);
            }
            else stroke=size>=1 && size<=32?size:preferredStroke;
            if(tool==Mode.Arrow)arrowStyle=preferredArrow;
            if(tool==Mode.Lens){
                lensShape=Preference("Lens.Shape",1,1);
                lensZoom=Preference("Lens.Zoom",1,lensLevels.Length-1);
                guidedLens=Preference("Lens.Guided",0,1)==1;
            }
        }
        void BeginSample(string kind)
        {
            sampleTool=kind;tipTimer.Stop();tip=null;Invalidate();RefreshHover();
        }
        Color SampleColor(Point p)
        {
            Point a=Local(p);
            if(!whole.Contains(a) || !canvas.Contains(p))return Color.Empty;
            var original=source.GetPixel(a.X,a.Y);
            if(decals.Count==0 || !selection.Contains(a))return Color.FromArgb(255,original);
            using(var pixel=new Bitmap(1,1)){
                using(var g=Graphics.FromImage(pixel)){
                    g.Clear(original);g.TranslateTransform(-a.X,-a.Y);
                    foreach(var item in decals)if(PlacedBounds(item).Contains(a))RenderLayer(g,item);
                }
                return Color.FromArgb(255,pixel.GetPixel(0,0));
            }
        }
        void PreviewSample(Graphics g)
        {
            Color c=SampleColor(mouse);
            string hex=c.IsEmpty?"图像以外":String.Format("#{0:X2}{1:X2}{2:X2}",c.R,c.G,c.B);
            int w=U(196),h=U(66),x=mouse.X+U(24),y=mouse.Y+U(24);
            var bounds=PointerMonitor();
            if(x+w>bounds.Right)x=mouse.X-w-U(18);
            if(y+h>bounds.Bottom)y=mouse.Y-h-U(18);
            x=Bound(x,bounds.X,bounds.Right-w);y=PreviewTop(bounds,x,y,w,h,0);
            var preview=new Rectangle(x,y,w,h);
            pointerObstacles.Add(preview);
            FillRound(g,preview,U(9),SnapUi.InkTone.Day);
            FillRound(g,new Rectangle(x+U(10),y+U(10),U(46),U(46)),U(6),Color.White);
            FillRound(g,new Rectangle(x+U(12),y+U(12),U(42),U(42)),U(5),c);
            Label(g,hex,new Rectangle(x+U(62),y+U(6),U(126),U(27)),Color.White,16,true);
            Label(g,"点击取色 · Esc 取消",new Rectangle(x+U(60),y+U(32),U(130),U(26)),Color.White,12);
        }
        void ApplySample(string key,Color color)
        {
            if(key.StartsWith("txt")){
                TextLook next=textLook;
                if(key=="txtInk")next.Color=color;
                if(key=="txtFill")next.Fill=color;
                if(key=="txtOutline")next.Outline=color;
                SetLook(next,key);
            }else{
                ink=mode==Mode.Mask || mode==Mode.Highlighter?Color.FromArgb(255,color):color;
                SaveToolValue("Ink",ink.ToArgb());
                if(MarkSelected) {
                    Decal d=decals[active];d.Tint=ink;ModifyMark(d);
                }
            }
            LayoutTools();RefreshHover();Invalidate();
        }
        void LoadMarkStyle(Decal d)
        {
            ink=d.Tint;
            if(d.Kind==Mode.Mask){style=d.Style;shape=d.Shape;maskRadius=d.Value;diameter=Math.Max(0,Array.IndexOf(brushes,d.Line));}
            else if(d.Kind==Mode.Highlighter)highlightTransparency=d.Value;
            else if(d.Kind==Mode.Number){numberSize=Bound((int)Math.Round(d.Size),14,240);numberFormat=d.Style;}
            else if(d.Kind==Mode.Lens){lensShape=d.Shape;lensZoom=d.Value;stroke=d.Line;guidedLens=d.Guided;}
            else if(d.Kind==Mode.Arrow){arrowStyle=ArrowStyle(d);stroke=d.Line;}
            else stroke=d.Line;
        }
        void ModifyMark(Decal d)
        {
            if(!MarkSelected || decals[active].Equals(d))return;
            List<Decal> previous=Snapshot();
            decals[active]=d;
            Remember(new Change{Overlay=previous});
        }
        bool ExtraPointerDown(MouseEventArgs e)
        {
            if(drag!=Drag.None || input!=null)return false;
            if(PickingColor){
                string tool=sampleTool;
                if(e.Button==MouseButtons.Right){sampleTool=null;Invalidate();RefreshHover();return true;}
                Color col=SampleColor(mouse);
                if(!col.IsEmpty && e.Button==MouseButtons.Left){sampleTool=null;ApplySample(tool,col);}
                return true;
            }
            if(e.Button==MouseButtons.Right && bends.Count>0){CommitPolyline();LayoutTools();Invalidate();return true;}
            if(e.Button==MouseButtons.Left && mode==Mode.Number && MarkSelected && canvas.Contains(mouse) && !OverTool(mouse)){
                int button=NumberButtonAt(decals[active],mouse);
                if(button==0 || button==1){StepNumber(button==0?1:-1);return true;}
                if(button==3){RemoveNumber();return true;}
                if(button==4){EditNumberNote();return true;}
            }
            return false;
        }
        bool ExtraMarkDown(MouseEventArgs e)
        {
            // Inspecting an existing mark changes its controls, not the next mark.
            RestoreToolStyle(mode);
            if(mode==Mode.Number){
                Decal d=NewVector(new[]{start});
                d=ClampDecal(d);
                var prev=Snapshot();decals.Add(d);active=decals.Count-1;
                Remember(new Change{Overlay=prev});
                numberNext=Bound(numberNext+1,1,9999);
                AppLog.Write("添加序号");LayoutTools();RefreshHover();Invalidate();return true;
            }
            if(mode==Mode.Polyline){
                active=-1;
                if(bends.Count==0 || bends[bends.Count-1]!=start)bends.Add(start);
                if(e.Clicks>=2)CommitPolyline();
                LayoutTools();Invalidate();return true;
            }
            return false;
        }
        bool ExtraShortcut(Keys key)
        {
            if(PickingColor){
                if(key==Keys.Escape){sampleTool=null;RefreshHover();Invalidate();}
                return true;
            }
            if(selection.IsEmpty)return false;
            if(key==Shortcuts.ClearAllKey){ClearAllMarks();return true;}
            if(bends.Count>0){
                if(key==Keys.Escape)bends.Clear();
                else if(key==Keys.Enter)CommitPolyline();
                else if(key==Keys.Back || key==(Keys.Control|Keys.Z))bends.RemoveAt(bends.Count-1);
                else return false;
                LayoutTools();Invalidate();return true;
            }
            if(key==Keys.J)Choose(Mode.Number);
            else if(key==Keys.X)Choose(Mode.Eraser);
            else if(key==Keys.B)Choose(Mode.Polyline);
            else if(key==Keys.G)Choose(Mode.Lens);
            else return false;
            return true;
        }
        void CommitPolyline()
        {
            if(bends.Count>=2 && mode==Mode.Polyline)CommitVector(bends.ToArray());
            bends.Clear();
        }
        void PaintBends(Graphics g)
        {
            var pts=new List<Point>(bends);
            if(!OverTool(mouse))pts.Add(Clamp(Local(mouse),selection));
            if(pts.Count>1)RenderLayer(g,NewVector(pts.ToArray()));
            float radius=Math.Max(3,U(4))/scale;
            foreach(var pt in bends){
                g.FillEllipse(Brushes.White,pt.X-radius,pt.Y-radius,2*radius,2*radius);
                using(var p=new Pen(ink,Math.Max(1,U(2))/scale))g.DrawEllipse(p,pt.X-radius,pt.Y-radius,2*radius,2*radius);
            }
        }
        static string SequenceText(int n,int format)
        {
            if(format==2)return "("+n+")";
            if(format==3 || format==4){
                string label="";
                for(int value=n;value>0;value/=26){value--;label=(char)((format==3?'a':'A')+value%26)+label;}
                return label;
            }
            return n.ToString();
        }
        static void PaintNumber(Graphics g,Decal d)
        {
            float r=d.Size*.5f;
            Color color=d.Tint;
            string value=SequenceText(d.Value,d.Style);
            if(d.Style==0) {
                using(var b=new SolidBrush(color))g.FillEllipse(b,-r,-r,d.Size,d.Size);
                color=(color.R*299+color.G*587+color.B*114)>163000 ? annotationInk:Color.White;
            }else if(d.Style==1){
                float w=Math.Max(1,d.Size*.055f);
                using(var p=new Pen(color,w))g.DrawEllipse(p,-r+w/2,-r+w/2,d.Size-w,d.Size-w);
            }
            using(var b=new SolidBrush(color))
            using(var font=new Font("Segoe UI",d.Size*(value.Length>2?1.22f/value.Length:.66f),FontStyle.Bold,GraphicsUnit.Pixel))
            using(var fmt=new StringFormat(StringFormat.GenericTypographic){Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center}){
                g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAlias;
                g.DrawString(value,font,b,new PointF(0,-d.Size*.025f),fmt);
            }
        }
        void StepNumber(int delta)
        {
            if(MarkSelected){
                var d=decals[active];d.Value=Bound(d.Value+delta,1,9999);
                ModifyMark(d);numberNext=Bound(d.Value+1,1,9999);
            }else numberNext=Bound(numberNext+delta,1,9999);
            LayoutTools();Invalidate();
        }
    }
}
