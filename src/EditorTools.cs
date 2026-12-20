using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        sealed class ButtonItem
        {
            public string Key,Label,Help;
            public bool Off,Lit;
            public int Width;
            public Rectangle R;
        }
        readonly List<ButtonItem> buttons=new List<ButtonItem>();
        readonly List<ButtonItem> primary=new List<ButtonItem>(), secondary=new List<ButtonItem>();
        ButtonItem tip,hovered;
        Rectangle bar,pop;
        static ButtonItem Tool(string key,int width,string name,string help,bool lit=false,bool off=false)
        { return new ButtonItem { Key=key, Width=width, Label=name, Help=help, Lit=lit, Off=off }; }
        static ButtonItem Divider() { return Tool("|",10,"",""); }
        void Choose(Mode next)
        {
            CommitPolyline();
            if (next!=Mode.Sticker) active=-1;
            if(next==Mode.Text){textLook.Color=preferredText;textLook.Fill=preferredFill;textLook.Outline=preferredOutline;}
            else{ink=preferredInk;stroke=preferredStroke;}
            mode=next; LayoutTools(); RefreshHover(); Invalidate();
        }
        void InvokeTool(string key)
        {
            if (key=="ratio") { CommitPolyline(); ShowRatios(); return; }
            if (key.StartsWith("ui")) { ExtraOption(key); return; }
            if(key=="undo" && bends.Count>0){bends.RemoveAt(bends.Count-1);LayoutTools();Invalidate();return;}
            if (key.StartsWith("txt")) { TextCommand(key); return; }
            if (key=="ocr") { RecognizeSelection(); return; }
            if (key=="pin") { Finish(false,true); return; }
            if (key=="confirm") { Finish(false); return; }
            if (key=="save") { Finish(true); return; }
            if (key=="cancel") { Close(); return; }
            if (key=="undo" || key=="redo") { Undo(key=="redo"); return; }
            if (key=="pick") { PickSticker(); return; }
            if (key=="history") { tip=null; tipTimer.Stop(); if (HistoryRequested!=null) HistoryRequested(); return; }
            if (key=="fit") Fit();
            else if (key=="one") Zoom(1,Point.Empty);
            else if (key=="in" || key=="out") Zoom(scale*(key=="in"?1.25f:.8f),Point.Empty);
            else if (key=="more") {
                using (ColorDialog d=new ColorDialog { FullOpen=true,Color=ink }) {
                    if (d.ShowDialog(this)==DialogResult.OK) ApplySample("ink",d.Color);
                }
            }
            else if (key.StartsWith("color")) ApplySample("ink",palette[int.Parse(key.Substring(5))]);
            else if(key.StartsWith("style") || key.StartsWith("shape") || key.StartsWith("diam")) {
                if(key.StartsWith("style"))style=int.Parse(key.Substring(5));
                if(key.StartsWith("shape"))shape=int.Parse(key.Substring(5));
                if(key.StartsWith("diam"))diameter=int.Parse(key.Substring(4));
                if(MarkSelected && mode==Mode.Mask){
                    var d=decals[active];d.Style=style;
                    if(d.Shape!=2 && shape!=2)d.Shape=shape;
                    if(d.Shape==2)d.Line=brushes[diameter];
                    if(SampleMark(ref d,active))ModifyMark(d);
                }
            }
            else if (key.StartsWith("axis")) { BeginLong(int.Parse(key.Substring(4))); return; }
            else if (key=="place") { Choose(Mode.Select); return; }
            else if (key=="larger" || key=="smaller" || key=="duplicate" || key=="remove" || key=="rotateL" || key=="rotateR") {
                DecalCommand(key); return;
            }
            else {
                Mode next;
                if (Enum.TryParse<Mode>(key,out next)) { Choose(mode==next?Mode.Select:next); return; }
            }
            LayoutTools(); RefreshHover(); Invalidate();
        }
        int BarWidth(List<ButtonItem> row)
        { int n=14; foreach (ButtonItem b in row) n+=b.Width; return U(n); }
        void PlaceButtons(List<ButtonItem> row,Rectangle rect)
        {
            int n=7;
            foreach (ButtonItem b in row) {
                b.R=Rectangle.FromLTRB(rect.X+U(n+1),rect.Y+U(6),rect.X+U(n+b.Width-1),rect.Bottom-U(6));
                buttons.Add(b); n+=b.Width;
            }
        }
        void LayoutTools()
        {
            hovered=tip=null; tipTimer.Stop();
            buttons.Clear(); primary.Clear(); secondary.Clear(); pop=Rectangle.Empty;
            if (selection.IsEmpty) { bar=Rectangle.Empty; return; }
            primary.Add(Tool("grip",18,"","拖动工具栏"));
            primary.Add(Tool("Box",34,"","方框  R",mode==Mode.Box));
            primary.Add(Tool("Oval",34,"","圆框  E",mode==Mode.Oval));
            primary.Add(Tool("Arrow",34,"","箭头  A",mode==Mode.Arrow));
            primary.Add(Tool("Line",34,"","直线  L    按住 Shift 画水平或竖直线",mode==Mode.Line));
            primary.Add(Tool("Dash",34,"","虚线  D",mode==Mode.Dash));
            primary.Add(Tool("Polyline",34,"","多段折线  B    逐点单击，双击结束",mode==Mode.Polyline));
            primary.Add(Tool("Pen",34,"","画笔  P",mode==Mode.Pen));
            primary.Add(Tool("Text",34,"","文字  T    单击添加，双击文字重新编辑",mode==Mode.Text));
            primary.Add(Tool("Number",34,"","逐个标序号  J",mode==Mode.Number));
            primary.Add(Tool("Lens",34,"","局部放大  G    拖动圈出放大范围",mode==Mode.Lens));
            primary.Add(Tool("Eraser",34,"","橡皮擦  X    可用整笔、痕迹、矩形和圆形擦除",mode==Mode.Eraser));
            primary.Add(Divider());
            primary.Add(Tool("Mask",78,"马赛克","马赛克与贴画  M",mode==Mode.Mask || mode==Mode.Sticker));
            if (!panoramic) primary.Add(Tool("Long",78,"长截图","竖向、横向或全向长截图",mode==Mode.Long));
            if(!panoramic)primary.Add(Tool("ratio",56,"比例","使用固定比例选区"));
            primary.Add(Tool("Crop",34,"","在选区内拖动裁剪  C",mode==Mode.Crop));
            primary.Add(Tool("ocr",36,"","文字识别  O"));
            if(PinEnabled)primary.Add(Tool("pin",36,"","钉在桌面并保存历史  I"));
            primary.Add(Tool("history",34,"","历史截图、二次编辑与拼图"));
            primary.Add(Divider());
            primary.Add(Tool("undo",34,"","撤销  Ctrl+Z",false,undo.Count==0 && bends.Count==0));
            primary.Add(Tool("redo",34,"","重做  Ctrl+Y",false,redo.Count==0));
            primary.Add(Tool("save",34,"",Lossless?"另存为无损 PNG 并复制  Ctrl+S":"另存为图片并复制  Ctrl+S"));
            primary.Add(Tool("cancel",34,"","取消截图  Esc"));
            primary.Add(Tool("confirm",74,"完成","复制到剪贴板并保存到历史  Enter"));
            if (mode==Mode.Text) TextTools();
            else if ((mode>=Mode.Box && mode<=Mode.Pen) || mode==Mode.Number || mode==Mode.Eraser || mode==Mode.Lens || mode==Mode.Polyline)
                ExtraTools();
            else if (mode==Mode.Long)
            {
                secondary.Add(Tool("axis0",87,"竖向","上下滚动拼接"));
                secondary.Add(Tool("axis1",87,"横向","左右滚动拼接"));
                secondary.Add(Tool("axis2",87,"全向","上下左右分段拼接"));
            }
            else if (mode==Mode.Mask)
            {
                secondary.Add(Tool("shape0",65,"矩形","拖动框选长方形区域",shape==0));
                secondary.Add(Tool("shape1",65,"圆形","拖动框选椭圆区域，按住 Shift 画正圆",shape==1));
                secondary.Add(Tool("shape2",65,"涂抹","用画笔涂抹",shape==2));
                if (shape==2) for (int i=0;i<3;i++) secondary.Add(Tool("diam"+i,28,"","画笔直径 "+brushes[i]+" 像素",diameter==i));
                secondary.Add(Divider());
                string[] labels={"小格","大格","模糊","波点","晶体","砖纹","全黑"};
                for (int i=0;i<labels.Length;i++) secondary.Add(Tool("style"+i,51,labels[i],i==6?"使用纯黑完全遮盖":labels[i]+"马赛克",style==i));
                secondary.Add(Divider());
                secondary.Add(Tool("pick",74,"贴画","添加贴画，可移动、缩放、旋转或复制"));
                LayerOptions();
            }
            else if (mode==Mode.Sticker) {
                secondary.Add(Tool("pick",70,"贴画","继续添加贴画"));
                secondary.Add(Divider());
                secondary.Add(Tool("smaller",35,"","缩小"));
                secondary.Add(Tool("larger",35,"","放大"));
                secondary.Add(Tool("rotateL",68,"左旋","逆时针旋转 15°"));
                secondary.Add(Tool("rotateR",68,"右旋","顺时针旋转 15°"));
                secondary.Add(Divider());
                secondary.Add(Tool("duplicate",68,"复制","复制贴画  Ctrl+D"));
                secondary.Add(Tool("remove",68,"删除","删除贴画  Delete"));
                secondary.Add(Tool("place",61,"放好","单击贴画可再次编辑",true));
            }
            int w=BarWidth(primary),h=U(46),pad=U(9), gap=U(7);
            Rectangle r=View(selection);
            int x=panoramic ? (area.Width-w)/2 : r.Right-w;
            int y=panoramic ? canvas.Bottom+U(7) : r.Bottom+pad;
            bool above=false;
            int both=2*h+gap;
            if (manualBar) { x=bar.X; y=bar.Y; }
            else if (!panoramic && y+both+pad>monitor.Bottom) {
                if (r.Top>=monitor.Y+both+2*pad) { y=r.Top-pad-h; above=true; }
                else if (y+h+pad>monitor.Bottom) {
                    y=Math.Min(monitor.Bottom-h-pad,r.Bottom-pad-h); above=true;
                }
            }
            x=Bound(x,monitor.Left+pad,monitor.Right-pad-w);
            y=Bound(y,monitor.Top+pad,monitor.Bottom-pad-h);
            bar=new Rectangle(x,y,w,h); PlaceButtons(primary,bar);
            if (secondary.Count!=0)
            {
                int left=x+w/2;
                foreach (ButtonItem b in primary) if (b.Lit) left=b.R.Left+b.R.Width/2;
                int sw=BarWidth(secondary);
                if (y+both+pad>monitor.Bottom) above=true;
                if (y-h-gap-pad<monitor.Top) above=false;
                pop=new Rectangle(Bound(left-sw/2,monitor.Left+pad,monitor.Right-pad-sw),above?y-h-gap:y+h+gap,sw,h);
                PlaceButtons(secondary,pop);
            }
            if (panoramic) {
                List<ButtonItem> zoomTools=new List<ButtonItem>();
                zoomTools.Add(Tool("out",34,"","缩小视图"));
                zoomTools.Add(Tool("%",66,"","",false,true));
                zoomTools.Add(Tool("in",34,"","放大视图"));
                zoomTools.Add(Divider());
                zoomTools.Add(Tool("one",63,"原大","按实际像素查看",scale==1));
                zoomTools.Add(Tool("fit",64,"适应","显示整张图片",Math.Abs(scale-FitScale())<.001f));
                int zw=BarWidth(zoomTools);
                PlaceButtons(zoomTools,new Rectangle(area.Width-zw-U(16),U(4),zw,h));
            }
        }
        ButtonItem FindButton(Point p)
        {
            foreach (ButtonItem b in buttons) if (b.Key!="|" && b.R.Contains(p)) return b;
            return null;
        }
        bool OverTool(Point p) { return bar.Contains(p) || pop.Contains(p) || panoramic && p.Y<canvas.Top; }
    }
}
