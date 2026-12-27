using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        void EditArrowLabel(int index)
        {
            if(index<0 || index>=decals.Count || decals[index].Kind!=Mode.Arrow)return;
            var arrow=decals[index];
            tipTimer.Stop();tip=hovered=null;Invalidate();
            using(var dialog=new ArrowLabelDialog(arrow,textLook)){
                dialog.TopMost=TopMost;
                if(!ShowEditorDialog(dialog,mouse) || IsDisposed || consumed)return;
                ApplyArrowLabel(index,dialog.Value,dialog.Look);
            }
        }

        void ApplyArrowLabel(int index,string value,TextLook look)
        {
            if(index<0 || index>=decals.Count)return;
            var d=decals[index];
            if(d.Kind!=Mode.Arrow || !d.IsMark)return;
            if(string.IsNullOrWhiteSpace(value))value=null;
            if(value==d.ArrowLabel && (value==null || (look.Family==d.Look.Family &&
                look.Pixels==d.Look.Pixels && look.Style==d.Look.Style)))return;
            d.ArrowLabel=value;
            d.Look=value==null?default(TextLook):look;
            active=index;
            ModifyMark(d);
            LayoutTools();RefreshHover();Invalidate();
        }

        // DrawVector and the vector hit test already apply VectorScale. Keep both
        // the gap and the glyphs in the original, unscaled arrow coordinates.
        static GraphicsPath ArrowLabelPath(Decal d,bool area,out float outline)
        {
            outline=0;
            var path=new GraphicsPath(FillMode.Winding);
            if(string.IsNullOrWhiteSpace(d.ArrowLabel) || d.Nodes==null || d.Nodes.Length<2)return path;
            try {
                var look=d.Look;
                if(string.IsNullOrEmpty(look.Family))look.Family="Microsoft YaHei UI";
                if(look.Pixels<=0)look.Pixels=20;
                // Build at one em size for stable bounds even with small lettering.
                const float em=64;
                using(var font=CaptionFont(look,em))
                using(var family=font.FontFamily)
                using(var fmt=CaptionFormat()){
                    fmt.Alignment=StringAlignment.Center;
                    path.AddString(d.ArrowLabel,family,(int)font.Style,em,PointF.Empty,fmt);
                }
                if(path.PointCount==0)return path;
                float angle,length;
                var center=ArrowMidpoint(d,out angle,out length);
                var box=path.GetBounds();
                box.Inflate(em*.22f,em*.15f);
                float radius=Math.Min(Distance(center,d.Nodes[0]),Distance(center,d.Nodes[d.Nodes.Length-1]));
                float head=ArrowHeadReach(d,DoubleTip(ArrowStyle(d))?length*.5f:length);
                float margin=Math.Min(radius*.65f,head+Math.Max(6,d.Line*.65f));
                float room=2*Math.Max(1,radius-margin);
                float factor=Math.Min(look.Pixels/em,room/box.Width);
                outline=em*.14f*factor;
                if(area){
                    path.Reset();
                    path.AddRectangle(box);
                }
                // Undo reflection on the letters, then keep their final baseline
                // readable even when the entire annotation has been turned over.
                float world=(d.Angle+(d.Mirrored?-angle:angle))%360;
                if(world<0)world+=360;
                if(world>90 && world<=270)angle+=180;
                using(var m=new Matrix()){
                    m.Translate(center.X,center.Y);
                    m.Rotate(angle);
                    m.Scale(d.Mirrored && !area?-factor:factor,factor);
                    m.Translate(-box.X-box.Width*.5f,-box.Y-box.Height*.5f);
                    path.Transform(m);
                }
                return path;
            } catch {path.Dispose();throw;}
        }

        static GraphicsPath ArrowLabelArea(Decal d)
        {
            float width;
            return ArrowLabelPath(d,true,out width);
        }

        static void DrawArrowLabel(Graphics g,Decal d)
        {
            float width;
            using(var path=ArrowLabelPath(d,false,out width)){
                if(path.PointCount==0)return;
                using(var pen=new Pen(Color.White,width){LineJoin=LineJoin.Round})
                using(var brush=new SolidBrush(d.Tint)){
                    g.DrawPath(pen,path);
                    g.FillPath(brush,path);
                }
            }
        }

        sealed class ArrowLabelDialog : SnapForm
        {
            readonly SnapUi u=new SnapUi(500,408);
            readonly CaptionBox field;
            readonly SnapChoice family;
            readonly TextBox size;
            readonly CheckBox bold;
            readonly SnapButton apply;
            readonly List<string> fonts=new List<string>();
            readonly Color tint;
            readonly bool existing;
            internal string Value {get{return field.Text;}}
            internal TextLook Look {get;private set;}

            internal ArrowLabelDialog(Decal arrow,TextLook defaults)
            {
                existing=!string.IsNullOrWhiteSpace(arrow.ArrowLabel);
                tint=arrow.Tint;
                Look=existing?arrow.Look:defaults;
                Text="箭头文字 · 一得截图工具";
                AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.FixedDialog;
                StartPosition=FormStartPosition.Manual;MinimizeBox=MaximizeBox=ShowInTaskbar=false;
                BackColor=SnapUi.Surface;DoubleBuffered=true;ClientSize=u.R(0,0,500,408).Size;
                field=new CaptionBox{AccessibleName="箭头文字",TabIndex=0,Multiline=true,AcceptsReturn=true,
                    MaxLength=MaxStoredArrowLabel,Text=arrow.ArrowLabel??"",ScrollBars=ScrollBars.Both,WordWrap=false,
                    BorderStyle=BorderStyle.None,Font=u.Normal,BackColor=SnapUi.Surface,ForeColor=SnapUi.Ink,
                    Bounds=u.R(33,119,434,80)};
                Controls.Add(field);
                family=new SnapChoice(u){AccessibleName="字体",Width=u.P(199),Left=u.P(61)};
                AddFont(String.IsNullOrEmpty(Look.Family)?"Microsoft YaHei UI":Look.Family);
                foreach(string name in new[]{"Microsoft YaHei UI","SimSun","KaiTi","SimHei","FangSong",
                    "DengXian","Arial","Segoe UI","Times New Roman","Consolas"})AddFont(name);
                foreach(var face in FontFamily.Families)
                    using(face)if(!face.Name.StartsWith("@") && face.IsStyleAvailable(FontStyle.Regular))AddFont(face.Name);
                family.SelectedIndex=0;Controls.Add(family);family.Top=u.P(76)-family.Height/2;
                size=new TextBox{AccessibleName="字号（像素）",Text=Look.Pixels.ToString(),MaxLength=3,
                    Font=u.Mid,ForeColor=SnapUi.Ink,BackColor=SnapUi.Surface,
                    TextAlign=HorizontalAlignment.Center,ImeMode=ImeMode.Disable};
                Controls.Add(size);u.FrameInput(size,u.R(317,58,70,36));
                bold=new CheckBox{Text="加粗",Bounds=u.R(413,60,65,32),Font=u.Mid,ForeColor=SnapUi.Ink,
                    Checked=(Look.Style&FontStyle.Bold)!=0};
                Controls.Add(bold);
                CancelButton=u.Button(this,"取消","","normal",u.R(274,348,92,38),delegate{DialogResult=DialogResult.Cancel;});
                apply=u.Button(this,"确定","","primary",u.R(376,348,102,38),Apply);
                field.TextChanged+=delegate{RefreshLabel();};
                field.GotFocus+=delegate{Invalidate();};
                field.LostFocus+=delegate{Invalidate();};
                family.SelectedIndexChanged+=delegate{RefreshLabel();};
                size.TextChanged+=delegate{RefreshLabel();};
                bold.CheckedChanged+=delegate{RefreshLabel();};
                RefreshLabel();
            }

            void AddFont(string name)
            {
                string label=FriendlyFont(name);
                if(family.Items.Contains(label))return;
                fonts.Add(name);family.Items.Add(label);
            }
            void RefreshLabel()
            {
                int pixels;
                bool empty=string.IsNullOrWhiteSpace(Value);
                bool valid=int.TryParse(size.Text,out pixels) && pixels>=MinTextPx && pixels<=MaxTextPx;
                var look=Look;
                if(valid)look.Pixels=pixels;
                look.Family=fonts[family.SelectedIndex];
                look.Style=bold.Checked?look.Style|FontStyle.Bold:look.Style&~FontStyle.Bold;
                look.Color=tint;look.Fill=Color.Transparent;look.Outline=Color.White;
                Look=look;
                apply.Text=existing && empty?"移除文字":"确定";
                apply.Enabled=empty?existing:valid;
                Invalidate();
            }
            void Apply()
            {
                if(apply.Enabled && !field.Composing)DialogResult=DialogResult.OK;
            }
            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);field.Focus();field.SelectAll();
            }
            protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
            {
                if(keyData==(Keys.Control|Keys.Enter)){Apply();return true;}
                if(field.Focused && !field.Composing && keyData==(Keys.Control|Keys.A)){field.SelectAll();return true;}
                if(field.Composing && keyData==Keys.Escape)return false;
                return base.ProcessCmdKey(ref msg,keyData);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
                u.Text(g,"箭头文字",u.Title,SnapUi.Ink,u.R(22,12,160,36));
                u.Text(g,"Enter 换行    Ctrl + Enter 确定",u.Mid,SnapUi.Muted,u.R(182,15,296,30),ContentAlignment.MiddleRight);
                u.Text(g,"字体",u.Mid,SnapUi.Muted,u.R(22,58,38,36));
                u.Text(g,"字号",u.Mid,SnapUi.Muted,u.R(278,58,38,36));
                u.Box(g,u.R(22,108,456,102),8,SnapUi.Surface,field.Focused?SnapUi.Accent:SnapUi.Line);
                var frame=u.R(22,223,456,81);
                u.Box(g,frame,8,SnapUi.Background,SnapUi.Line);
                bool invalid=!apply.Enabled && !string.IsNullOrWhiteSpace(Value);
                if(!invalid)DrawExample(g,frame);
                u.Text(g,invalid?"字号请填 6 到 512 像素。":"文字过长时自动缩小。清空后确定可移除文字。",
                    u.Mid,invalid?SnapUi.Danger:SnapUi.Muted,u.R(22,308,456,30));
            }
            void DrawExample(Graphics g,Rectangle frame)
            {
                var d=new Decal{Kind=Mode.Arrow,Line=3,Tint=tint,ArrowLabel=Value,Look=Look,Size=418,
                    Extent=new SizeF(418,1),Nodes=new[]{new PointF(-209,0),new PointF(209,0)}};
                float zoom=u.Scale;
                using(var area=ArrowLabelArea(d))
                    if(area.PointCount>0)zoom=Math.Min(zoom,(frame.Height-u.P(10))/area.GetBounds().Height);
                var state=g.Save();
                g.TranslateTransform(frame.X+frame.Width*.5f,frame.Y+frame.Height*.5f);
                g.ScaleTransform(zoom,zoom);
                using(var pen=MarkPen(d,tint))
                using(var brush=new SolidBrush(tint))DrawArrow(g,d,pen,brush);
                g.Restore(state);
            }
            protected override void Dispose(bool disposing)
            {
                base.Dispose(disposing);if(disposing)u.Dispose();
            }
        }
    }
}
