using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed class GuideForm : Form
    {
        readonly SnapUi u=new SnapUi(704,576);
        int page;
        readonly SnapButton[] tabs=new SnapButton[10];
        readonly string[] titles={"选区与菜单","标注与序号","文字与橡皮","长截图","全向拼接","打码与贴画","保存与历史","拼图与识字","页面钉","托盘与日志"};
        readonly string[][] content={
            new []{
                "单击选中或拖动框选",
                "默认按 Ctrl + Alt + S。鼠标指向窗口或其中一个区域，按 Tab 切换候选范围。单击锁定后会显示编辑栏，拖动可自行框选。主窗口和桌面钉图会保留在画面中。",
                "自由比例和固定比例",
                "开始框选前可在屏幕下方选比例，也可在选中后点工具栏「比例」。固定比例时拉边会同步调整另一边。框选、拉边或裁剪时，滚轮可切换边缘预览的放大倍数。",
                "延时截图与 Word 下拉菜单",
                "在主窗口的「延时设置」保存 1–10 秒。点「延时截图」直接倒计时，展开菜单后等画面定格。移动鼠标切换区域，单击选中或拖动框选。Word 字体列表建议用延时或 F8。"
            },
            new []{
                "在选区里绘制",
                "方框 R、圆框 E、箭头 A、实线 L、虚线 D、画笔 P。拖动滑块调整粗细，用取色器在图中点选颜色。下次截图会记住线宽和颜色。按住 Shift 可约束方向或形状。",
                "多段折线与局部放大",
                "按 B 依次单击拐点，双击或回车结束，退格键撤回一点。按 G 选择圆形或矩形，设定放大倍数，再框出想放大的内容。",
                "连续添加序号",
                "点「序」或按 J，逐个单击放置序号。用加减号调整编号，切换圆圈、括号、普通数字或大小写字母。还可以调整大小和颜色。"
            },
            new []{
                "输入与改字",
                "按 T，单击后输入，Shift + Enter 换行，Enter 放置。双击文字或选中后按 F2 修改。可改字体、字号、字色、填充和描边颜色。",
                "移动、旋转与复制",
                "单击选中标记，拖动移位，拉角点缩放，拖上方圆点旋转。Ctrl + D 复制，Delete 删除。点「放好」后仍可再次选中。",
                "擦除标记",
                "按 X 打开橡皮擦。整笔可以去掉一整条标记，痕迹只擦除经过的部分，也可以圈出矩形或圆形区域。Ctrl + Z 撤销，Ctrl + Y 重做。已合并进底图的内容无法擦掉。"
            },
            new []{
                "只框选会滚动的内容",
                "选区至少 64 × 64 像素，避开固定标题、滚动条、动画和视频。点「长截图」选竖向、横向或全向，等缩略图出现再滚动。点缩略图可放大预览。",
                "分步滚动，保留上下文",
                "可用滚轮、拖动滚动条或点「自动滚动」。手动拖动时尽量保留一半以上重复内容。表格中如果每行都很相似，建议把行号一起框进来。",
                "检查连接处",
                "没接上时，回滚到上一段再慢慢滚动，或从方向菜单手动微调。超大长图会提示等比缩放，显示预计成图尺寸。若已达上限，点「完成截图」可保留已拼好的部分。"
            },
            new []{
                "先定高度，再定宽度",
                "选择「全向」，先点「竖向」。手动滚到目标行，或用「竖向自动」滚到目标行再停。点「竖向完成」切换方向。横向也可以手动或自动，完成后点「横向完成」。",
                "用「全向自动」填补缺口",
                "橙色区域是尚未截到的内容。开始全向自动后，程序会在已定范围内往返滚动补齐。确认预览内容齐全后点「完成截图」。Ctrl + 滚轮缩放，按住空格拖动画面。",
                "截取 Excel 表格",
                "避开冻结的行列，保持工作表、缩放和窗口位置不变。程序会尝试按表格的滚动行列和显示坐标对齐。跨度过大时会尝试补接。也可在方向菜单关闭 Excel 定位。"
            },
            new []{
                "矩形、圆形与画笔",
                "按 M，选择遮挡形状和打码样式，再拖过需要遮挡的地方。圆形模式按住 Shift 可画正圆。敏感内容建议使用全黑遮盖，并在原大视图检查边缘。",
                "用贴画挡住头像",
                "点「马赛克」中的「贴画」，双击图案。拖动移位，拉角点缩放，拖动上方圆点旋转。用 Ctrl + D 快速复制。主页面「管理贴画」支持拖入 PNG。",
                "确认前检查遮挡效果",
                "打码和遮挡贴画在确认后永久合并，下面被遮住的标记和被裁掉一部分的标记也可能合并。编辑历史图片会生成一张新图，原记录独立保留，需要时请另行删除。"
            },
            new []{
                "裁剪和保存",
                "按 C 框出保留范围。Enter 或 Ctrl + C 确认复制，Ctrl + S 另存并复制，Esc 逐级返回。原画无损适合小字和公式，另两档在保持像素尺寸的同时尝试压缩文件。",
                "历史图片再编辑",
                "在「历史截图」选图点「编辑」。本版新建的文字、线条、序号等能再次修改。请保留图片同目录下的 .defu-edits 文件夹。旧图片和单独导出的成图没有可编辑图层。",
                "位置与批量保存",
                "默认保留 10 张，可设 1–100 张，超出后删除最早的记录。更改保存路径不会迁移原文件。勾选多张后点「批量保存」，可逐张命名或留空按时间命名。"
            },
            new []{
                "本机图片与拼图",
                "把图片拖入「图片功能」，也可以在历史中勾选多张进行拼图。横拼等高，竖拼等宽，自由拼图可拖动、缩放、旋转。在右侧为选中图片添加外边框，也可「应用到全部」。可裁剪画布，保存 PNG 或继续编辑。",
                "逐字选择",
                "点「文」或按 O，离线识别。可拖选多段，再次选取可取消。右键校对易混的字符，也可编辑全文。重要的数字、姓名和符号请对照原图核实。",
                "直接复制",
                "到「识别、存储与悬浮球」选择「直接复制」并保存。再点「文」，成功后自动复制文字并退出本次截图。按 Esc 可取消识别。"
            },
            new []{
                "原位钉在桌面",
                "点图钉或按 I，选区按原大小置顶显示。拖动移位，拉角点或滚动滚轮缩放。双击编辑，右键复制、另存、关闭或全部关闭。在历史中可批量钉图。",
                "可选的晾衣架",
                "在「页面钉设置」开启晾衣架，调整样式、晾绳高低和挂图大小，应用后在主页保存。右键桌面钉图可挂入晾衣架。鼠标移到主屏顶部中间展开。",
                "拖到文档或聊天窗口",
                "按住 Ctrl 拖出桌面钉图，晾衣架里的图片直接拖出。接收方式取决于目标程序。如果不支持拖放，右键复制再粘贴。关闭钉图不会删除历史记录。"
            },
            new []{
                "托盘与开机启动",
                "关闭主窗口后仍在托盘运行。左键单击托盘图标开始截图，右键可打开设置、历史或退出。开启自启动前，建议先把免安装版程序放在固定位置。",
                "桌面悬浮球",
                "在「识别、存储与悬浮球」开启后保存。移到球上展开 3 个快捷功能。点「…」选位置，再从 9 项中选择并保存。单击球立即截图，拖动移位，右键打开菜单。",
                "反馈问题",
                "主页面点「运行日志」，可看最近 5 次运行和 10 次崩溃或异常退出。闪退后重新打开程序，选择「全部日志」复制或导出 TXT，注明问题发生时间再反馈。日志不会自动上传。"
            }
        };
        public GuideForm(){
            Text="使用说明 · 德芙截图工具";
            FormBorderStyle=FormBorderStyle.FixedDialog;StartPosition=FormStartPosition.CenterScreen;
            AutoScaleMode=AutoScaleMode.None;ClientSize=new Size(u.P(704),u.P(576));
            MinimizeBox=MaximizeBox=false;DoubleBuffered=true;BackColor=SnapUi.Background;
            for(int i=0;i<tabs.Length;i++){
                int n=i;
                tabs[i]=u.Button(this,titles[i],"",i==0?"record":"normal",u.R(26+131*(i%5),70+43*(i/5),126,37),delegate{
                    page=n;for(int j=0;j<tabs.Length;j++)tabs[j].Highlight(j==page);Invalidate();
                });
            }
            CancelButton=u.Button(this,"关闭","","normal",u.R(578,20,98,36),delegate{Close();});
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            u.Text(g,"使用说明",u.Title,SnapUi.Ink,u.R(26,18,240,40));
            u.Box(g,u.R(26,166,651,384),12,Color.White,SnapUi.Line);
            for(int i=0;i<3;i++){
                int y=182+i*123;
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
