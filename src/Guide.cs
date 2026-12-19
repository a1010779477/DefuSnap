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
        readonly SnapButton[] tabs=new SnapButton[8];
        readonly string[] titles={"截图与标注","文字编辑","长截图","全向拼接","打码与贴画","保存与历史","拼图与识字","页面钉"};
        readonly string[][] content={
            new []{
                "按快捷键，拖出选区","默认 Ctrl + Alt + S。主窗口和已展开的挂图会留在画面中，可提前最小化或收起。框选、拉边或裁剪时，滚轮切换 10、20、30、50 倍。Ctrl + A 全屏。",
                "选择工具，直接在图上画","方框 R、圆框 E、箭头 A、实线 L、虚线 D、画笔 P、文字 T。可调整颜色和粗细。绘制时按住 Shift 可画正方形、正圆、水平线或竖直线。",
                "确认、撤销与裁剪","按 C 再拖出保留范围。Ctrl + Z 撤销，Ctrl + Y 重做。按 Enter 或 Ctrl + C 确认复制，Ctrl + S 另存并复制。Esc 逐级返回或退出。"
            },
            new []{
                "单击添加，双击改字","普通截图和长图都能添加文字。按 T，在选区内单击后输入。Shift + Enter 换行，Enter 放置。双击文字，或选中后点「编辑」或按 F2，即可修改。",
                "选字体、字号和底色","可选字体、加粗或调整字号。点数字可输入 6–512 像素的字号。「字色」和「填充」都能自选颜色。想去掉背景，请点「填充」再选「透明填充」。",
                "移动、缩放与旋转","拖动文字移动，拉四角缩放，拖上方圆点旋转。Ctrl + D 复制，Delete 删除。点「放好」后仍可重新选中。确认截图后，文字会合并进图片。"
            },
            new []{
                "只框选会滚动的内容","选区至少 64 × 64 像素，避开固定标题、滚动条和视频。点「长截图」选竖向、横向或全向。等缩略图出现再滚动，点缩略图可放大预览。",
                "滚轮分步，或直接拖动滚动条","可用普通滚轮、拖动页面滚动条或点「自动滚动」。点方向箭头可开关「滚轮分步接图」，横移时还可切换横移方式。手动拖动时尽量保留一半以上重叠内容。",
                "连接处没对齐怎么办","鼠标悬停时无需对齐。没接上时，继续滚动重试。也可在方向菜单选「手动微调拼接位置」，拖动当前帧让文字重合。方向键每次移动 1 像素，按住 Shift 每次移动 10 像素。"
            },
            new []{
                "先定高度，再定宽度","选「全向」后，先点「竖向」。手动滚到目标行，或用「竖向自动」滚到目标行再停。点「竖向完成」切到横向。手动横移后点「横向完成」，或用「横向自动」到目标列再停。",
                "点「全向自动」填补缺口","橙色区域是尚未截到的内容。点击「全向自动」后，程序会在已定范围内往返滚动补齐。点「完成截图」进入编辑，Ctrl + 滚轮缩放，按住空格拖动画面。",
                "在 Excel 中截图","尽量避开冻结的行列，保持工作表、缩放和窗口位置不变。工具优先按当前表格的滚动行列和显示坐标对齐，不读取单元格值或保存工作簿。也可在方向菜单关闭 Excel 定位。"
            },
            new []{
                "矩形、圆形与画笔","按 M 打开马赛克。选中形状和样式，再拖过需要遮挡的地方。圆形模式按住 Shift 可画正圆。含敏感信息时建议用全黑遮盖，并在原大视图检查边缘。",
                "用贴画挡住头像","点「马赛克」中的「贴画」，双击喜欢的图案。拖动贴画移动，拉角点缩放，拖动上方圆点旋转。按 Ctrl + D 快速复制，Delete 删除，点「放好」完成调整。",
                "导入图片和贴画","从主页面点「图片功能」，把电脑中的图片拖到虚线框，可编辑或勾选后拼图。「管理贴画」也支持多张拖入，建议使用透明 PNG。确认后文字、贴画合并进成图。"
            },
            new []{
                "三档均保留原始像素尺寸","原画无损用于公式和小字，清晰均衡适合日常分享，小巧易读优先减小文件。压缩档会比较 PNG 与 JPEG。粘贴到其他软件时，对方可能重新编码或缩放。",
                "管理历史截图","默认保留 10 张，可设 1–100 张，超出后自动删除最早的记录。勾选多张或全选，点「批量保存」选文件夹。按 Enter 逐张命名，留空按时间命名，同名自动加序号。",
                "托盘与开机启动","关闭设置后仍在托盘运行，单击图标打开设置，右键可退出。建议先将程序放在固定位置，再开启开机自启。如果移动了程序，请在新位置重新设置自启。"
            },
            new []{
                "历史图片再编辑","选中历史图片，点击「编辑」即可继续裁剪、标注和打码。按「完成」生成新记录，原图仍受历史保留张数限制。旧图中已经合并的文字和贴画不能单独移动。",
                "多图拼接","勾选两张以上图片，点「拼图」。可横排、竖排或自由排版，单图最小 5%。缩放始终依据原图。也可裁剪画布，直接保存无损 PNG，或继续编辑。",
                "识别并复制文字","点工具栏「文」或按 O，本机离线识别。可先划选第一段，再划选下一段。重复选取可取消。右键校对易混的字符，也可编辑全文。重要数字请对照原图核实。"
            },
            new []{
                "悬挂截图","点「页面钉设置」，调样式、晾绳高低与挂图大小，上方实时预览。应用后保存设置。截图时点击图钉或按 I，图片挂到主屏上方。历史多选后可批量钉图。",
                "展开和固定","鼠标移到主屏顶部中间即展开。单击图片编辑，点夹子固定为浮图。点「隐藏功能提示区」可收起下方说明，在「页面钉设置」中可重新开启。",
                "拖到文档或聊天窗口","按住图片拖到目标位置再松开。目标程序决定是插入图片还是作为文件接收。如果不支持拖放，右键复制再按 Ctrl + V。退出程序或关闭页面钉会清空挂图，历史不受影响。"
            }
        };
        public GuideForm(){
            Text="使用说明 · 德芙截图工具";
            FormBorderStyle=FormBorderStyle.FixedDialog;StartPosition=FormStartPosition.CenterScreen;
            AutoScaleMode=AutoScaleMode.None;ClientSize=new Size(u.P(704),u.P(532));
            MinimizeBox=MaximizeBox=false;DoubleBuffered=true;BackColor=SnapUi.Background;
            for(int i=0;i<tabs.Length;i++){
                int n=i;
                tabs[i]=u.Button(this,titles[i],"",i==0?"record":"normal",u.R(15+85*i,74,81,39),delegate{
                    page=n;for(int j=0;j<tabs.Length;j++)tabs[j].Highlight(j==page);Invalidate();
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
