using System;
using System.Collections.Generic;
using System.Drawing;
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
        int secondStart;
        int FooterHeight {get{return U(Toolbar.TwoRows?165:119);}}
        static ButtonItem Tool(string key,int width,string name,string help,bool lit=false,bool off=false)
        { return new ButtonItem { Key=key, Width=width, Label=name, Help=Shortcuts.Hint(help), Lit=lit, Off=off }; }
        static ButtonItem Divider() { return Tool("|",10,"",""); }
        void Choose(Mode next)
        {
            if(next==Mode.Repair && mode!=Mode.Repair)repairLasso=false;
            if(next!=Mode.Repair && mode==Mode.Repair)CancelRepairLineScan();
            markTools=false;
            CommitPolyline();
            if (next!=Mode.Sticker) active=-1;
            RestoreToolStyle(next);
            mode=next; LayoutTools(); RefreshHover(); Invalidate();
            if(mode==Mode.Repair)StartRepairLineScan();
        }
        void InvokeTool(string key)
        {
            if(key.StartsWith("wm")){WatermarkCommand(key);return;}
            if (key=="customize") { CustomizeToolbar(); return; }
            if (key=="clearAll") { ClearAllMarks(); return; }
            if (key=="ratio") { CommitPolyline(); ShowRatios(); return; }
            if (key.StartsWith("ui")) { ExtraOption(key); return; }
            if(key=="undo" && bends.Count>0){bends.RemoveAt(bends.Count-1);LayoutTools();Invalidate();return;}
            if (key.StartsWith("txt")) { TextCommand(key); return; }
            if (key=="ocr") { RecognizeSelection(); return; }
            if (key=="watermark") { ToggleWatermark(); return; }
            if (key=="Transform") { OpenTransformMenu(primary.Find(b=>b.Key==key).R); return; }
            if (key=="pin") { Finish(false,true); return; }
            if (key=="confirm") { Finish(false); return; }
            if (key=="save") { Finish(true); return; }
            if (key=="cancel") { Close(); return; }
            if (key=="undo" || key=="redo") { Undo(key=="redo"); return; }
            if (key=="pick") { PickSticker(); return; }
            if (key=="history") { tip=null; tipTimer.Stop(); if (HistoryRequested!=null) HistoryRequested(); LayoutTools(); Invalidate(); return; }
            if (key=="fit") Fit();
            else if (key=="repairRect" || key=="repairLasso") repairLasso=key=="repairLasso";
            else if (key=="one") Zoom(1,Point.Empty);
            else if (key=="in" || key=="out") Zoom(scale*(key=="in"?1.25f:.8f),Point.Empty);
            else if (key=="more") {
                using (ColorDialog d=new ColorDialog { FullOpen=true,Color=ink }) {
                    if (d.ShowDialog(this)==DialogResult.OK) ApplySample("ink",d.Color);
                }
            }
            else if (key.StartsWith("color")) ApplySample("ink",palette[int.Parse(key.Substring(5))]);
            else if(key.StartsWith("style") || key.StartsWith("shape") || key.StartsWith("diam")) {
                if(key.StartsWith("style")){style=int.Parse(key.Substring(5));SaveToolValue("Style",style);}
                if(key.StartsWith("shape")){shape=int.Parse(key.Substring(5));SaveToolValue("Shape",shape);}
                if(key.StartsWith("diam")){diameter=int.Parse(key.Substring(4));SaveToolSize();}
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
        internal static ToolbarLayout Toolbar=new ToolbarLayout();
        static string ToolbarPath { get{return System.IO.Path.Combine(Program.DataFolder,"toolbar.ini");} }
        internal static void LoadToolbar(){Toolbar=ToolbarLayout.Load(ToolbarPath);}

        bool ShowEditorDialog(Form dialog,Point anchor)
        {
            var work=Screen.FromPoint(PointToScreen(anchor)).WorkingArea;
            dialog.Location=new Point(work.Left+Math.Max(0,(work.Width-dialog.Width)/2),
                work.Top+Math.Max(0,(work.Height-dialog.Height)/2));
            return dialog.ShowDialog(this)==DialogResult.OK;
        }
        void CustomizeToolbar()
        {
            tipTimer.Stop();tip=null;Invalidate();
            var draft=new ToolbarLayout(Toolbar);
            using(var dialog=new ToolbarDialog(draft,delegate(ToolbarLayout next){
                if(!next.Save(ToolbarPath))return false;
                ApplyToolbar(next);return true;
            }))ShowEditorDialog(dialog,new Point(bar.Right-1,bar.Top));
        }

        void ApplyToolbar(ToolbarLayout draft)
        {
            bool exitTool=primary.Exists(b=>b.Key!="watermark" && b.Lit && draft.IsHidden(b.Key));
            bool resized=panoramic && draft.TwoRows!=Toolbar.TwoRows;
            Toolbar=draft;
            if(draft.IsHidden("watermark"))markTools=false;
            if(resized){
                bool fit=Math.Abs(scale-FitScale())<.00001f;
                canvas.Height=Math.Max(U(10),area.Height-FooterHeight-canvas.Top);
                if(fit)Fit();else ClampPan();
            }
            if(exitTool)Choose(Mode.Select);
            else {LayoutTools();RefreshHover();Invalidate();}
        }

        internal static string ToolbarName(string key){
            switch(key){
                case "Box":return "方框"; case "Oval":return "圆框"; case "Arrow":return "箭头";
                case "Line":return "直线"; case "Dash":return "虚线"; case "Polyline":return "多段折线";
                case "Pen":return "画笔"; case "Highlighter":return "荧光笔"; case "Text":return "文字"; case "Number":return "序号";
                case "Lens":return "局部放大"; case "Eraser":return "橡皮擦"; case "Mask":return "马赛克贴画";
                case "clearAll":return "一键清除";
                case "Long":return "长截图"; case "ratio":return "比例与形状"; case "Crop":return "裁剪";
                case "Transform":return "旋转与镜像";
                case "watermark":return "水印截图";
                case "Repair":return "离线改字";
                case "ocr":return "文字识别"; case "pin":return "钉图"; case "history":return "历史截图";
                case "undo":return "撤销"; case "redo":return "重做"; case "save":return "另存为";
                case "cancel":return "取消截图"; case "confirm":return "完成"; default:return key;
            }
        }

        ButtonItem MainTool(string key)
        {
            switch(key){
                case "Box": return Tool(key,34,"","方框  R    拖方点调宽高，拖小圆点调圆角",mode==Mode.Box);
                case "Oval": return Tool(key,34,"","圆框  E    拖动边角方点调宽高",mode==Mode.Oval);
                case "Arrow": return Tool(key,34,"","箭头  A",mode==Mode.Arrow);
                case "Line": return Tool(key,34,"","直线  L    按住 Shift 画水平或竖直线",mode==Mode.Line);
                case "Dash": return Tool(key,34,"","虚线  D",mode==Mode.Dash);
                case "Polyline": return Tool(key,34,"","多段折线  B    逐点单击，双击结束后可拖动折点",mode==Mode.Polyline);
                case "Pen": return Tool(key,34,"","画笔  P",mode==Mode.Pen);
                case "Highlighter": return Tool(key,34,"","荧光笔    拖动框选任意区域，可调整颜色和透明度",mode==Mode.Highlighter);
                case "Text": return Tool(key,34,"","文字  T    单击添加，双击文字重新编辑",mode==Mode.Text);
                case "Number": return Tool(key,34,"","逐个标序号  J",mode==Mode.Number);
                case "Lens": return Tool(key,34,"","局部放大  G    拖动圈出放大范围",mode==Mode.Lens);
                case "Eraser": return Tool(key,34,"","橡皮擦  X    可用整笔、痕迹、矩形和圆形擦除",mode==Mode.Eraser);
                case "clearAll": return Tool(key,34,"清","一键清除可编辑标注、马赛克、改字和贴画  Ctrl+Delete",false,decals.Count==0 && bends.Count<2);
                case "Mask": return Tool(key,34,"","马赛克与贴画  M",mode==Mode.Mask || mode==Mode.Sticker);
                case "Long": return !panoramic && !IsShaped?Tool(key,34,"","长截图 · 竖向、横向或全向",mode==Mode.Long):null;
                case "ratio": return !panoramic?Tool(key,36,"形","重复上次截图、坐标截图、固定比例、圆角矩形、正圆、椭圆、三角形、手绘套索和多边形"):null;
                case "Crop": return panoramic?Tool(key,34,"","裁剪图片  C",mode==Mode.Crop):null;
                case "Transform": return Tool(key,34,"","旋转与镜像 · 向左、向右旋转或水平、垂直镜像");
                case "watermark": return CanEditWatermark?Tool(key,36,"印",HasWatermark || markTools?"移除本张水印":"水印 · 快捷设置",HasWatermark):null;
                case "Repair": return Tool(key,36,"修","离线改字    框选或套索圈选原字后输入新内容",mode==Mode.Repair);
                case "ocr": return Tool(key,36,"","文字识别  O");
                case "pin": return PinEnabled?Tool(key,36,"","钉图  I"):null;
                case "history": return ApplyToCollage!=null?null:Tool(key,34,"","历史截图、二次编辑与拼图");
                case "undo": return Tool(key,34,"","撤销  Ctrl+Z",false,undo.Count==0 && bends.Count==0);
                case "redo": return Tool(key,34,"","重做  Ctrl+Y",false,redo.Count==0);
                case "save": return ApplyToCollage!=null?null:Tool(key,34,"",Lossless?"另存为无损 PNG 并复制  Ctrl+S":"另存为图片并复制  Ctrl+S");
                case "cancel": return Tool(key,34,"",ApplyToCollage!=null?"放弃本次编辑，返回拼图  Esc":"取消截图  Esc");
                case "confirm": return ApplyToCollage!=null?Tool(key,118,"应用到拼图","仅替换拼图中选中的这一张，保留原图  Enter"):
                    Tool(key,36,"",EditLabel=="钉图编辑"?"复制到剪贴板并更新钉图  Enter":SaveHistory?"复制到剪贴板并保存到历史  Enter":"仅复制到剪贴板  Enter");
                default:return null;
            }
        }

        void MainTools()
        {
            primary.Add(Tool("grip",18,"","拖动工具栏"));
            bool grouped=!Toolbar.TwoRows && Toolbar.DefaultOrder,divider=false;
            secondStart=-1;
            for(int i=0;i<Toolbar.Count;i++){
                if(Toolbar.TwoRows && i==Toolbar.Split)secondStart=primary.Count;
                string key=Toolbar.KeyAt(i);
                if(grouped && (key=="Mask" || key=="undo"))divider=primary.Count>1;
                if(!Toolbar.IsVisible(i))continue;
                var item=MainTool(key);
                if(item==null)continue;
                if(divider){primary.Add(Divider());divider=false;}
                primary.Add(item);
            }
            if(ApplyToCollage!=null && Toolbar.IsHidden("confirm"))primary.Add(MainTool("confirm"));
            if(Toolbar.TwoRows && secondStart<0)secondStart=primary.Count;
            primary.Add(Tool("customize",34,"","自定义工具栏 · 一行或两行、排序和隐藏"));
            // Keep the full set usable at the editor's minimum logical width.
            for(int width=33;width>=26 && PrimaryWidth()+2*U(9)>monitor.Width;width--)
                foreach(var button in primary)if(button.Width>width && button.Width<=36)button.Width=width;
        }
        int PrimaryWidth(){
            if(secondStart<0)return BarWidth(primary);
            int first=14,last=14;
            for(int i=0;i<primary.Count;i++)if(i<secondStart)first+=primary[i].Width;else last+=primary[i].Width;
            return U(Math.Max(first,last));
        }

        void LayoutTools()
        {
            if(mode==Mode.Repair || beforeRepairScale>0)SyncRepairView();
            ScheduleCodes();
            hovered=tip=null; tipTimer.Stop();
            if(buttonHover!=null)buttonHover.Reset();
            buttons.Clear(); primary.Clear(); secondary.Clear(); pop=Rectangle.Empty;
            if (selection.IsEmpty) { bar=Rectangle.Empty; return; }
            MainTools();
            if (markTools) WatermarkTools();
            else if (mode==Mode.Text) TextTools();
            else if ((mode>=Mode.Box && mode<=Mode.Pen) || mode==Mode.Number || mode==Mode.Eraser || mode==Mode.Lens || mode==Mode.Polyline || mode==Mode.Highlighter)
                ExtraTools();
            else if (mode==Mode.Repair) {
                secondary.Add(Tool("repairRect",70,"矩形","拖动框住原字，四周留一点背景",!repairLasso));
                secondary.Add(Tool("repairLasso",70,"套索","按住左键沿原字圈选，松手自动闭合，按 Esc 取消本次圈选",repairLasso));
                secondary.Add(Divider());
                string hint=repairLasso?"按住左键圈选，松手闭合":"框住原字，四周留一点背景";
                secondary.Add(Tool("repairHint",288,hint+"  ·  Ctrl+滚轮缩放","",false,true));
                secondary.Add(Divider());
                secondary.Add(Tool("place",76,"退出改字","返回选择状态  Esc"));
            }
            else if (mode==Mode.Long)
            {
                int axis=Preference("Long.Axis",0,2);
                secondary.Add(Tool("axis0",87,"竖向","上下滚动拼接",axis==0));
                secondary.Add(Tool("axis1",87,"横向","左右滚动拼接",axis==1));
                secondary.Add(Tool("axis2",87,"全向","上下左右分段拼接",axis==2));
            }
            else if (mode==Mode.Mask)
            {
                secondary.Add(Tool("shape0",65,"矩形","拖动框选长方形区域",shape==0));
                secondary.Add(Tool("shape1",65,"圆形","拖动框选椭圆区域，按住 Shift 画正圆",shape==1));
                secondary.Add(Tool("shape2",65,"涂抹","用画笔涂抹",shape==2));
                if (shape==2) for (int i=0;i<3;i++) secondary.Add(Tool("diam"+i,28,"","画笔直径 "+brushes[i]+" 像素",diameter==i));
                secondary.Add(Divider());
                string[] labels={"小格","大格","模糊","波点","晶体","砖纹","纯色"};
                for (int i=0;i<labels.Length;i++) secondary.Add(Tool("style"+i,style==6?37:51,labels[i],i==6?"用不透明纯色遮盖，默认黑色":labels[i]+"马赛克",style==i));
                if(style==6){
                    secondary.Add(Tool("more",34,"","点击色块自选遮盖颜色",true));
                    secondary.Add(Tool("uiPick",60,"取色器","点选图片中的颜色作为遮盖色"));
                    if(shape==0){
                        secondary.Add(Divider());
                        secondary.Add(Tool("uiSlider",184,"","拖动调整圆角半径，按矩形短边的 0–50% 计算"));
                    }
                }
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
            int w=PrimaryWidth(),rowHeight=U(46),h=secondStart<0?rowHeight:2*rowHeight,pad=U(9),gap=U(7);
            // Keep the repair controls stationary while zooming beneath them.
            Rectangle r=mode==Mode.Repair && !panoramic?selection:View(selection);
            int x=panoramic ? (area.Width-w)/2 : r.Right-w;
            int y=panoramic ? canvas.Bottom+U(7) : r.Bottom+pad;
            bool above=false;
            int both=h+rowHeight+gap;
            if (manualBar) { x=bar.X; y=bar.Y; }
            else if (!panoramic && y+both+pad>monitor.Bottom) {
                if (r.Top>=monitor.Y+both+2*pad) { y=r.Top-pad-h; above=true; }
                else if (y+h+pad>monitor.Bottom) {
                    y=Math.Min(monitor.Bottom-h-pad,r.Bottom-pad-h); above=true;
                }
            }
            x=Bound(x,monitor.Left+pad,monitor.Right-pad-w);
            y=Bound(y,monitor.Top+pad,monitor.Bottom-pad-h);
            bar=new Rectangle(x,y,w,h);
            if(secondStart<0)PlaceButtons(primary,bar);
            else{
                PlaceButtons(primary.GetRange(0,secondStart),new Rectangle(x,y,w,rowHeight));
                var last=primary.GetRange(secondStart,primary.Count-secondStart);
                PlaceButtons(last,new Rectangle(x+w-BarWidth(last),y+rowHeight,BarWidth(last),rowHeight));
            }
            if (secondary.Count!=0)
            {
                int left=x+w/2;
                foreach (ButtonItem b in primary) if (b.Lit && (b.Key=="watermark")==markTools) left=b.R.Left+b.R.Width/2;
                int sw=BarWidth(secondary);
                if (y+both+pad>monitor.Bottom) above=true;
                if (y-rowHeight-gap-pad<monitor.Top) above=false;
                pop=new Rectangle(Bound(left-sw/2,monitor.Left+pad,monitor.Right-pad-sw),above?y-rowHeight-gap:y+h+gap,sw,rowHeight);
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
                PlaceButtons(zoomTools,new Rectangle(area.Width-zw-U(16),U(4),zw,rowHeight));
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
