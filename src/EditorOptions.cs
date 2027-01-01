using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        ButtonItem slider;
        int initialValue;
        Decal initialMark;
        int SliderMin {get{return mode==Mode.Highlighter?HighlighterInk.Min:mode==Mode.Mask?0:mode==Mode.Number?14:mode==Mode.Eraser?4:1;}}
        int SliderMax {get{return mode==Mode.Highlighter?HighlighterInk.Max:mode==Mode.Mask?50:mode==Mode.Number?240:mode==Mode.Eraser?180:32;}}
        int SliderValue {get{return mode==Mode.Highlighter?highlightTransparency:mode==Mode.Mask?maskRadius:mode==Mode.Number?numberSize:mode==Mode.Eraser?eraseSize:stroke;}}
        int SliderInset {get{return U(mode==Mode.Highlighter?60:mode==Mode.Mask?47:12);}}
        void SetSliderValue(int n)
        {
            if(mode==Mode.Number)numberSize=n;
            else if(mode==Mode.Highlighter)highlightTransparency=n;
            else if(mode==Mode.Mask)maskRadius=n;
            else if(mode==Mode.Eraser)eraseSize=n;
            else stroke=n;
            if(MarkSelected){
                var d=decals[active];
                if(d.Kind==Mode.Number)d.Size=n;
                else if(d.Kind==Mode.Mask || d.Kind==Mode.Highlighter)d.Value=n;
                else d.Line=n;
                decals[active]=d;
            }
        }
        void BeginSlider()
        {
            slider=buttons.Find(b=>b.Key=="uiSlider");if(slider==null)return;
            initialValue=SliderValue;
            if(MarkSelected)initialMark=decals[active];
            tipTimer.Stop();tip=null;drag=Drag.Slider;Capture=true;UpdateSlider();
        }
        void UpdateSlider()
        {
            int left=slider.R.X+SliderInset,right=slider.R.Right-U(54);
            double f=Bound(mouse.X-left,0,right-left)/(double)Math.Max(1,right-left);
            SetSliderValue(SliderMin+(int)Math.Round((SliderMax-SliderMin)*f));Invalidate();
        }
        void FinishSlider(bool commit)
        {
            if(!commit)SetSliderValue(initialValue);
            if(MarkSelected){
                if(!commit)decals[active]=initialMark;
                else if(!decals[active].Equals(initialMark)){
                    var prev=Snapshot();prev[active]=initialMark;Remember(new Change{Overlay=prev});
                }
            }
            if(commit && mode==Mode.Mask)SaveToolValue("Radius",maskRadius);
            else if(commit && mode==Mode.Highlighter)SaveToolValue("Transparency",highlightTransparency);
            else if(commit)SaveToolSize();
            slider=null;
        }
        void PaintSlider(Graphics g,Rectangle r,float hover)
        {
            if(mode==Mode.Highlighter)Label(g,"透明度",new Rectangle(r.X,r.Y,U(49),r.Height),dark,13);
            if(mode==Mode.Mask)Label(g,"圆角",new Rectangle(r.X,r.Y,U(36),r.Height),dark,13);
            float a=r.X+SliderInset,b=r.Right-U(54);
            float y=r.Top+r.Height*.5f;
            float x=a+(b-a)*(Bound(SliderValue,SliderMin,SliderMax)-SliderMin)/(SliderMax-SliderMin);
            using(var pen=new Pen(edge,Math.Max(2,U(5))){StartCap=LineCap.Round,EndCap=LineCap.Round}){
                g.DrawLine(pen,a,y,b,y);pen.Color=accent;g.DrawLine(pen,a,y,x,y);
            }
            float radius=Math.Max(3,dpi*(6+hover));
            if(hover>0)using(var glow=new SolidBrush(Color.FromArgb((int)(36*hover),accent))){
                float ring=radius+U(4);
                g.FillEllipse(glow,x-ring,y-ring,2*ring,2*ring);
            }
            g.FillEllipse(Brushes.White,x-radius,y-radius,radius*2,radius*2);
            using(var pen=new Pen(accent,Math.Max(1,U(2))))g.DrawEllipse(pen,x-radius,y-radius,radius*2,radius*2);
            Label(g,SliderValue+(mode==Mode.Mask || mode==Mode.Highlighter?"%":" px"),new Rectangle(r.Right-U(49),r.Y,U(47),r.Height),dark,12,true);
        }
        void AddPalette()
        {
            secondary.Add(Divider());
            for(int i=0;i<palette.Length;i++)
                secondary.Add(Tool("color"+i,29,"","",ink.ToArgb()==palette[i].ToArgb()));
            secondary.Add(Tool("more",33,"","自选颜色",Array.FindIndex(palette,c=>c.ToArgb()==ink.ToArgb())<0));
            secondary.Add(Tool("uiPick",64,"取色器","点选图片中的颜色"));
        }
        void LayerOptions()
        {
            if(!MarkSelected)return;
            secondary.Add(Divider());
            secondary.Add(Tool("duplicate",34,"","复制标注  Ctrl+D"));
            secondary.Add(Tool("remove",34,"","删除标注  Delete"));
            secondary.Add(Tool("place",56,"放好","放好后单击标记可继续编辑",true));
        }
        void ExtraTools()
        {
            if(mode==Mode.Eraser){
                string[] labels={"整笔","痕迹","矩形","圆形"};
                string[] help={"拖过即移除整个标记","仅擦除画笔经过的部分","擦除方框内的标记","擦除椭圆内的标记"};
                for(int i=0;i<labels.Length;i++)secondary.Add(Tool("uiErase"+i,65,labels[i],help[i],eraseType==i));
                if(eraseType<2){secondary.Add(Divider());secondary.Add(Tool("uiSlider",213,"","拖动调整橡皮擦直径"));}
                secondary.Add(Divider());
                secondary.Add(Tool("uiClearAll",34,"清","清除所有可编辑标注、马赛克、改字和贴画  Ctrl+Delete",false,decals.Count==0));
                return;
            }
            if(mode==Mode.Highlighter){
                secondary.Add(Tool("uiSlider",252,"","拖动调整荧光笔透明度，数值越大颜色越淡"));
            }else if(mode==Mode.Number){
                int n=MarkSelected?decals[active].Value:numberNext;
                secondary.Add(Tool("uiPrev",33,"−","减小序号"));
                secondary.Add(Tool("uiIndex",53,SequenceText(n,numberFormat),"当前序号",true));
                secondary.Add(Tool("uiNext",33,"+","增加序号"));
                secondary.Add(Tool("uiStyle",79,numberStyles[numberFormat]+" ▾","选择实心圆、空心圆、括号、数字或字母"));
                if(MarkSelected)secondary.Add(Tool("uiNumberNote",76,String.IsNullOrEmpty(decals[active].NumberNote)?"加说明":"改说明","也可以点序号右下角的 A 或双击序号"));
                secondary.Add(Divider());
                secondary.Add(Tool("uiSlider",184,"","拖动调整序号大小"));
            } else {
                if(mode==Mode.Arrow){
                    secondary.Add(Tool("uiArrow",110,arrowNames[arrowStyle]+" ▾","选样式，拖动箭身可弯曲，按住 Ctrl 拖动整支箭头"));
                    if(MarkSelected)secondary.Add(Tool("uiArrowLabel",66,String.IsNullOrEmpty(decals[active].ArrowLabel)?"加文字":"改文字",
                        "双击箭头也能编辑，Enter 换行，拖文字可移动箭头"));
                    secondary.Add(Divider());
                }
                if(mode==Mode.Lens){
                    secondary.Add(Tool("uiDirect",78,"原地放大","在框选位置直接放大",!guidedLens));
                    secondary.Add(Tool("uiGuided",84,"引导线放大","圈选原图，再拖动放大图到想放的位置",guidedLens));
                    secondary.Add(Divider());
                    secondary.Add(Tool("uiCircle",58,"圆形","椭圆放大区域",lensShape==1));
                    secondary.Add(Tool("uiSquare",58,"矩形","矩形放大区域",lensShape==0));
                    secondary.Add(Tool("uiZoom",70,lensLevels[lensZoom]+"× ▾","设置放大倍数"));
                    secondary.Add(Divider());
                }
                if(mode==Mode.Polyline && !MarkSelected){
                    secondary.Add(Tool("uiEnd",96,"结束折线","逐点单击，双击、回车或右键结束",false,bends.Count<2));
                    secondary.Add(Tool("uiBack",76,"退一步","撤回上一个折点",false,bends.Count==0));
                }
                secondary.Add(Tool("uiSlider",200,"","拖动调整粗细，自动记住上次设置"));
            }
            AddPalette();LayerOptions();
            if(mode==Mode.Lens || (mode==Mode.Arrow && MarkSelected)){
                int overflow=BarWidth(secondary)+2*U(9)-monitor.Width;
                if(overflow>0){
                    var slider=secondary.Find(b=>b.Key=="uiSlider");
                    slider.Width=Math.Max(116,slider.Width-(int)Math.Ceiling(overflow/dpi));
                }
            }
        }
        Rectangle openMenuButton;
        void ShowToolPopup(ContextMenuStrip menu,Rectangle button,int gap)
        {
            bool above=button.Top-monitor.Top>monitor.Bottom-button.Bottom;
            var anchor=new Point(button.Left,above?button.Top-U(gap):button.Bottom+U(gap));
            HoverTool(null);
            openMenuButton=button;
            Invalidate(button);
            menu.Closed+=delegate{openMenuButton=Rectangle.Empty;Invalidate(button);};
            menu.Show(this,anchor,above?ToolStripDropDownDirection.AboveRight:ToolStripDropDownDirection.BelowRight);
        }
        void OptionPopup(string key)
        {
            ButtonItem item=buttons.Find(b=>b.Key==key);if(item==null)return;
            if(textPopup!=null)textPopup.Dispose();
            var menu=textPopup=new ContextMenuStrip{ShowImageMargin=false,ShowCheckMargin=true};
            LightMenu.Style(menu);
            bool number=key=="uiStyle";
            int count=number?numberStyles.Length:lensLevels.Length;
            for(int i=0;i<count;i++){
                int index=i;
                var row=new ToolStripMenuItem(number?numberStyles[i]:lensLevels[i]+"×"){Checked=(number?numberFormat:lensZoom)==index};
                row.Click+=delegate{PickOption(number,index);};
                menu.Items.Add(row);
            }
            ShowToolPopup(menu,item.R,5);
        }
        void PickOption(bool number,int index)
        {
            if(MarkSelected){
                var d=decals[active];
                if(number)d.Style=index;
                else if(d.Guided)ChangeGuidedZoom(ref d,index);
                else {d.Value=index;if(!SampleMark(ref d,active))return;}
                ModifyMark(d);
            }
            if(number)numberFormat=index;else lensZoom=index;
            SaveToolValue(number?"Style":"Zoom",index);
            LayoutTools();Invalidate();
        }
        void ExtraOption(string key)
        {
            if(key=="uiClearAll"){ClearAllMarks();return;}
            if(key=="uiSlider"){BeginSlider();return;}
            if(key=="uiArrow"){ShowArrows();return;}
            if(key=="uiArrowLabel"){EditArrowLabel(active);return;}
            if(key=="uiNumberNote"){EditNumberNote();return;}
            if(key=="uiPick"){BeginSample("ink");return;}
            if(key=="uiPrev" || key=="uiNext"){StepNumber(key=="uiPrev"?-1:1);return;}
            if(key=="uiStyle" || key=="uiZoom"){OptionPopup(key);return;}
            if(key=="uiDirect" || key=="uiGuided")SetLensMode(key=="uiGuided");
            if(key=="uiEnd")CommitPolyline();
            if(key=="uiBack" && bends.Count>0)bends.RemoveAt(bends.Count-1);
            if(key.StartsWith("uiErase")){eraseType=int.Parse(key.Substring(7));SaveToolValue("Type",eraseType);}
            if(key=="uiCircle" || key=="uiSquare"){
                lensShape=key=="uiCircle"?1:0;
                SaveToolValue("Shape",lensShape);
                if(MarkSelected){var d=decals[active];d.Shape=lensShape;ModifyMark(d);}
            }
            LayoutTools();RefreshHover();Invalidate();
        }
    }
}
