using System;
using System.Drawing;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        static readonly string[] stampPositions={"平铺","右下角","左下角","右上角","左上角","顶部居中","底部居中","居中"};
        static readonly Point[] stampAnchors={new Point(500,500),new Point(1000,1000),new Point(0,1000),
            new Point(1000,0),Point.Empty,new Point(500,0),new Point(500,1000),new Point(500,500)};

        int StampPosition(){
            if(customStyle.Spacing>=0)return 0;
            if(customStyle.Repeated)return -1;
            return Array.IndexOf(stampAnchors,new Point(customStyle.X,customStyle.Y),1);
        }
        void PlaceStamp(int index){
            var anchor=stampAnchors[index];
            customStyle.X=anchor.X;customStyle.Y=anchor.Y;
            customStyle.Columns=customStyle.Rows=1;
            customStyle.Spacing=index==0?(customStyle.Spacing<0?48:customStyle.Spacing):-1;
            if(index!=0)customStyle.Angle=0;
            else if(customStyle.Angle==0)customStyle.Angle=-45;
        }
        void WatermarkTools(){
            bool custom=customStyle.Enabled;
            string type=custom?(customStyle.UseImage?"图片":"文字"):"时间";
            int pos=StampPosition();
            secondary.Add(Tool("wmType",100,(custom && timeStyle.Enabled?"时间＋":"")+type+" ▾","选择水印类型"));
            secondary.Add(Tool("wmText",140,custom && !customStyle.UseImage && !String.IsNullOrWhiteSpace(customStyle.Text)?customStyle.Text:"输入文字","编辑文字水印"));
            if(custom){
                secondary.Add(Tool("wmPosition",96,(pos<0?"自定义":stampPositions[pos])+" ▾","平铺或单个水印的位置"));
                if(!customStyle.UseImage)secondary.Add(Tool("wmFont",125,FriendlyFont(CustomWatermark.Fonts[customStyle.Face])+" ▾","水印字体"));
            }
            secondary.Add(Tool("wmStyle",96,"调整样式","大小、颜色、不透明度和间距"));
            if(timeStyle.Enabled)secondary.Add(Tool("wmClock",96,"时间格式","设置时间格式和显示精度"));
            secondary.Add(Divider());
            if(ApplyToCollage==null)secondary.Add(Tool("wmAuto",112,timeStyle.Automatic?"自动水印 开":"自动水印 关","从下次截图起自动添加水印",timeStyle.Automatic));
            secondary.Add(Tool("wmRemove",78,"本次移除","仅移除这一次的水印"));
        }
        void CommitStamp(){
            ApplyStamp();
            if(SaveWatermark!=null && !SaveWatermark(timeStyle,customStyle))
                BadgeNote("未能保存水印设置，仅本次生效");
            LayoutTools();RefreshHover();Invalidate();
        }
        void WatermarkCommand(string key){
            var button=secondary.Find(b=>b.Key==key);
            if(button==null || !markTools)return;
            tipTimer.Stop();tip=hovered=null;
            if(key=="wmRemove"){ToggleWatermark();return;}
            if(key=="wmAuto"){timeStyle.Automatic=!timeStyle.Automatic;CommitStamp();return;}
            if(key=="wmStyle" || key=="wmText" || key=="wmClock"){
                EditStamp(key,button.R);return;
            }
            if(textPopup!=null)textPopup.Dispose();
            var menu=textPopup=new ContextMenuStrip{ShowImageMargin=false,ShowCheckMargin=true};
            LightMenu.Style(menu);
            string[] labels=key=="wmType"?new[]{"时间","文字","时间＋文字","图片","时间＋图片"}:
                key=="wmPosition"?stampPositions:CustomWatermark.Fonts;
            int current=key=="wmType"?(!customStyle.Enabled?0:(customStyle.UseImage?3:1)+(timeStyle.Enabled?1:0)):
                key=="wmPosition"?StampPosition():customStyle.Face;
            for(int i=0;i<labels.Length;i++){
                int index=i;
                var row=new ToolStripMenuItem(key=="wmFont"?FriendlyFont(labels[i]):labels[i]){Checked=i==current};
                row.Click+=delegate{
                    if(key=="wmPosition")PlaceStamp(index);
                    else if(key=="wmFont")customStyle.Face=index;
                    else{
                        if(index>=3 && String.IsNullOrEmpty(customStyle.ImageKey)){
                            BadgeNote("请先在「时间与水印 → 其他水印」导入图片");return;
                        }
                        if((index==1 || index==2) && String.IsNullOrWhiteSpace(customStyle.Text)){
                            menu.Close();EditStamp("wmText",button.R,index==2);return;
                        }
                        timeStyle.Enabled=index==0 || index==2 || index==4;
                        customStyle.Enabled=index!=0;
                        if(index!=0)customStyle.UseImage=index>=3;
                    }
                    CommitStamp();
                };
                menu.Items.Add(row);
            }
            ShowToolPopup(menu,button.R,6);
        }

        void EditStamp(string key,Rectangle button,bool? includeTime=null){
            var clock=timeStyle.Copy();var other=customStyle.Copy();
            var previousClock=captureWatermark;var previousMark=customMark;var previousImage=customImage;
            bool text=key=="wmText",date=key=="wmClock",custom=other.Enabled;
            if(text){
                timeStyle.Enabled=includeTime??(custom && clock.Enabled);
                customStyle.Enabled=true;customStyle.UseImage=false;
            }
            using(var u=new SnapUi(380,330))
            using(var f=new SnapForm{Text=text?"输入水印":date?"时间格式":"水印样式",ShowIcon=false,
                FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false,
                StartPosition=FormStartPosition.Manual,AutoScaleMode=AutoScaleMode.None,BackColor=SnapUi.Surface}){
                Action preview=delegate{ApplyStamp(false);Invalidate();};
                int y=12;
                Action<string,int,int,int,Action<int>> slider=delegate(string name,int min,int max,int value,Action<int> set){
                    f.Controls.Add(new Label{Text=name,Font=u.Mid,ForeColor=SnapUi.Ink,Bounds=u.R(14,y,70,34),TextAlign=ContentAlignment.MiddleLeft});
                    var label=new Label{Font=u.Mid,Text=value.ToString(),ForeColor=SnapUi.Dark,Bounds=u.R(318,y,44,34),TextAlign=ContentAlignment.MiddleRight};
                    var track=new SettingsForm.TransparencyTrack(u){AccessibleName=name,AutoSize=false,Minimum=min,Maximum=max,
                        Value=value,RightToLeft=RightToLeft.No,Bounds=u.R(86,y,230,34)};
                    track.ValueChanged+=delegate{label.Text=track.Value.ToString();set(track.Value);preview();};
                    f.Controls.Add(track);f.Controls.Add(label);y+=40;
                };
                TextBox entry=null;
                if(text){
                    entry=new TextBox{Text=customStyle.Text,AccessibleName="水印文字",MaxLength=CustomWatermark.MaxText,
                        ForeColor=SnapUi.Ink,BackColor=SnapUi.Surface,Font=u.Normal};
                    f.Controls.Add(entry);u.FrameInput(entry,u.R(14,y,352,38));y+=52;
                    entry.TextChanged+=delegate{customStyle.Text=entry.Text;preview();};
                    f.Shown+=delegate{entry.Focus();entry.SelectAll();};
                }else if(date){
                    var detail=new SnapChoice(u){AccessibleName="显示内容",Bounds=u.R(14,y,166,34)};
                    var style=new SnapChoice(u){AccessibleName="时间格式",Bounds=u.R(192,y,174,34)};
                    detail.Items.AddRange(TimeWatermark.Details);style.Items.AddRange(TimeWatermark.Styles);
                    detail.SelectedIndex=clock.Detail;style.SelectedIndex=clock.Style;
                    detail.SelectedIndexChanged+=delegate{timeStyle.Detail=detail.SelectedIndex;preview();};
                    style.SelectedIndexChanged+=delegate{timeStyle.Style=style.SelectedIndex;preview();};
                    f.Controls.Add(detail);f.Controls.Add(style);y+=52;
                }else{
                    if(custom){
                        slider("不透明度",0,100,100-other.Transparency,v=>customStyle.Transparency=100-v);
                        slider(other.Spacing<0?"大小 %":"大小 px",5,100,other.Scale,v=>customStyle.Scale=v);
                        if(other.Spacing>=0)slider("间距 px",0,300,other.Spacing,v=>customStyle.Spacing=v);
                        slider("角度 °",-180,180,other.Angle,v=>customStyle.Angle=v);
                    }else{
                        slider("字号 px",TimeWatermark.MinPixels,TimeWatermark.MaxPixels,clock.Pixels,v=>timeStyle.Pixels=v);
                        if(clock.Backplate)slider("底纹浓度",0,100,100-clock.Transparency,v=>timeStyle.Transparency=100-v);
                    }
                    if(!custom || !other.UseImage){
                        Action<Color> color=delegate(Color c){if(custom)customStyle.Ink=c;else timeStyle.TextColor=c;preview();};
                        for(int i=0;i<palette.Length;i++){
                            var c=palette[i];
                            var swatch=new Button{BackColor=c,FlatStyle=FlatStyle.Flat,Bounds=u.R(16+i*32,y+5,24,24),AccessibleName="颜色 "+c.Name};
                            swatch.FlatAppearance.BorderColor=SnapUi.Line;
                            swatch.Click+=delegate{color(c);};f.Controls.Add(swatch);
                        }
                        u.Button(f,"更多颜色","","normal",u.R(278,y,88,34),delegate{
                            using(var d=new ColorDialog{Color=custom?customStyle.Ink:timeStyle.TextColor,FullOpen=true})
                                if(d.ShowDialog(f)==DialogResult.OK)color(d.Color);
                        });
                        y+=46;
                    }
                }
                var ok=u.Button(f,"应用","","primary",u.R(274,y,92,36),delegate{f.DialogResult=DialogResult.OK;});
                f.AcceptButton=ok;
                f.CancelButton=u.Button(f,"取消","","normal",u.R(172,y,90,36),delegate{f.DialogResult=DialogResult.Cancel;});
                if(text){
                    ok.Enabled=!String.IsNullOrWhiteSpace(entry.Text);
                    entry.TextChanged+=delegate{ok.Enabled=!String.IsNullOrWhiteSpace(entry.Text);};
                }
                f.ClientSize=u.R(0,0,380,y+50).Size;
                var anchor=RectangleToScreen(button);
                var work=Screen.FromRectangle(anchor).WorkingArea;
                int py=anchor.Bottom+U(9);
                if(py+f.Height>work.Bottom)py=RectangleToScreen(Rectangle.Union(bar,pop)).Top-f.Height-U(9);
                f.Location=new Point(Bound(anchor.Left,work.Left,work.Right-f.Width),Bound(py,work.Top,work.Bottom-f.Height));
                if(f.ShowDialog(this)==DialogResult.OK){CommitStamp();return;}
                timeStyle=clock;customStyle=other;
                captureWatermark=previousClock;customMark=previousMark;customImage=previousImage;Invalidate();
            }
        }
    }
}
