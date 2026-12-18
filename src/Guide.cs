using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed class GuideForm : Form
    {
        readonly SnapUi u=new SnapUi(704,532);
        int page;
        readonly SnapButton[] tabs=new SnapButton[4];
        readonly string[] titles={"截图与标注","长截图","打码与贴画","保存与历史"};
        readonly string[][] content={
            new []{
                "按快捷键，拖出选区","初始快捷键是 Ctrl + Alt + S。也可以从设置或托盘菜单开始截图。拖动边框调整大小，拖动选区内部移动，Ctrl + A 选择整个画面。",
                "选择工具，直接在图上画","方框 R、圆框 E、箭头 A、实线 L、虚线 D、画笔 P、文字 T。使用下方色板选择颜色、粗细或字号。输入文字时 Shift + Enter 换行，Enter 落字。",
                "确认、撤销与裁剪","按 C 再拖出保留范围。Ctrl + Z 撤销，Ctrl + Y 重做。按 Enter 或 Ctrl + C 确认复制，Ctrl + S 另存并复制。Esc 逐级返回或退出。"
            },
            new []{
                "只框选会滚动的内容","选区至少 64 × 64 像素。避开固定标题、动画、滚动条和视频。点「长截图」选择竖向、横向或全向。等预览出现再慢慢滚动，每步最好保留一半以上的重叠。",
                "用滚轮、拖动滚动条或自动滚动","方向菜单能切换上下左右。横向时普通滚轮可横移。如果应用不响应，换一种横移方式或直接拖动页面滚动条。拖动状态文字移动浮窗，点缩略图放大预览。",
                "全向补齐，然后编辑","先向下，再切向右。橙色斜纹表示没截到的内容，点「自动补齐」或来回滚动覆盖。未对齐时往回滚一点。完成后可裁剪、标注，Ctrl + 滚轮缩放，按住空格拖动画面。"
            },
            new []{
                "矩形、圆形与画笔","按 M 打开马赛克。选中形状和样式，再拖过需要遮挡的地方。圆形模式按住 Shift 可画正圆。含敏感信息时建议用全黑遮盖，并在原大视图检查边缘。",
                "用贴画挡住头像","点「马赛克」中的「贴画」，双击喜欢的图案。拖动贴画移动，拉角点缩放，拖动上方圆点旋转。按 Ctrl + D 快速复制，Delete 删除，点「放好」完成调整。",
                "导入自己的 PNG","打开设置中的「管理贴画」导入本地 PNG。透明部分会露出下层图像。确认截图后标注和贴画都会合并到结果中，历史记录仅保留合并后的图片。"
            },
            new []{
                "三档均保留原始像素尺寸","原画无损用于公式和小字，清晰均衡适合日常分享，小巧易读优先减小文件。压缩档会比较 PNG 与 JPEG。粘贴到其他软件时，对方可能重新编码或缩放。",
                "管理历史截图","默认保留最近 10 张，可设为 1–100 张。超出后自动删除最早的记录。历史中可预览、复制、另存或清空。设置、历史与贴画保存在 %LOCALAPPDATA%\\DefuSnap。",
                "托盘与开机启动","关闭设置后仍在托盘运行，单击图标打开设置，右键可退出。建议先将程序放在固定位置，再开启开机自启。如果移动了程序，请在新位置重新设置自启。"
            }
        };
        public GuideForm(){
            Text="使用说明 · 德芙截图工具";
            FormBorderStyle=FormBorderStyle.FixedDialog;StartPosition=FormStartPosition.CenterScreen;
            AutoScaleMode=AutoScaleMode.None;ClientSize=new Size(u.P(704),u.P(532));
            MinimizeBox=MaximizeBox=false;DoubleBuffered=true;BackColor=SnapUi.Background;
            for(int i=0;i<4;i++){
                int n=i;
                tabs[i]=u.Button(this,titles[i],"",i==0?"record":"normal",u.R(26+165*i,74,156,39),delegate{
                    page=n;for(int j=0;j<4;j++)tabs[j].Highlight(j==page);Invalidate();
                });
            }
            CancelButton=u.Button(this,"关闭","","normal",u.R(578,20,98,36),delegate{Close();});
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            u.Text(g,"使用说明",u.Title,SnapUi.Ink,u.R(26,18,240,40));
            u.Box(g,u.R(26,130,651,378),12,Color.White,SnapUi.Line);
            for(int i=0;i<3;i++){
                int y=146+i*123;
                if(i>0)using(var pen=new Pen(SnapUi.Line))g.DrawLine(pen,u.P(48),u.P(y-9),u.P(654),u.P(y-9));
                u.Box(g,u.R(46,y+2,31,26),7,SnapUi.Mint,Color.Empty);
                u.Text(g,"0"+(i+1),u.Strong,SnapUi.Dark,u.R(46,y+2,31,26),ContentAlignment.MiddleCenter);
                u.Text(g,content[page][2*i],u.Strong,SnapUi.Ink,u.R(89,y,550,30));
                TextRenderer.DrawText(g,content[page][2*i+1],u.Normal,u.R(89,y+35,565,77),SnapUi.Muted,
                    TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding);
            }
        }
        protected override void Dispose(bool d){if(d)u.Dispose();base.Dispose(d);}
    }
}
