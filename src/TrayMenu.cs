using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class SnapContext
    {
        ToolbarLayout trayLayout;
        ToolStripMenuItem timed,textOnly,clearPins,customize;
        static string TrayPath {get{return Path.Combine(Program.DataFolder,"tray.ini");}}

        void CustomizeTray(){
            if(Busy || showingDialog || exiting)return;
            menu.Close();
            Modal(new ToolbarDialog(new ToolbarLayout(trayLayout),delegate(ToolbarLayout next){
                if(!next.Save(TrayPath))return false;
                trayLayout=next;
                BuildTray();UpdateLabel();
                return true;
            }));
        }
        void BuildTray(){
            menu.SuspendLayout();
            try{
                while(menu.Items.Count>0)menu.Items[0].Dispose();
                var commands=new Dictionary<string,ToolStripMenuItem>();
                commands["截图"]=snap=new ToolStripMenuItem("截图",null,delegate{Capture();});
                commands["延时截图"]=timed=new ToolStripMenuItem("延时截图",null,delegate{
                    if(countdown!=null)countdown.End(false);else StartCountdown();
                });
                commands["只识别文字"]=textOnly=new ToolStripMenuItem("只识别文字",null,delegate{BallCommand("ocr");});
                commands["剪切板钉图"]=clipboardPin=new ToolStripMenuItem("剪切板钉图",null,delegate{PinClipboard();});
                commands["历史截图"]=new ToolStripMenuItem("历史截图",null,delegate{if(!Busy)History();});
                commands["设置"]=new ToolStripMenuItem("设置",null,delegate{ShowSettings();});
                commands["使用说明"]=new ToolStripMenuItem("使用说明",null,delegate{if(!Busy)Help();});
                commands["图片功能"]=new ToolStripMenuItem("图片功能",null,delegate{if(!Busy)Pictures(null);});
                commands["运行日志"]=new ToolStripMenuItem("运行日志",null,delegate{if(!Busy)Modal(new LogForm());});
                commands["关闭全部钉图"]=clearPins=new ToolStripMenuItem("关闭全部钉图",null,delegate{pins.Clear();});
                for(int i=0;i<trayLayout.Count;i++){
                    var item=commands[trayLayout.KeyAt(i)];
                    item.Available=trayLayout.IsVisible(i);
                    menu.Items.Add(item);
                }
                menu.Items.Add(new ToolStripSeparator());
                customize=new ToolStripMenuItem("自定义托盘菜单",null,delegate{CustomizeTray();});
                menu.Items.Add(customize);
                menu.Items.Add("退出一得截图工具",null,delegate{ExitThread();});
            }finally{menu.ResumeLayout(true);}
        }
        void RefreshTray(){
            bool ready=!Busy && !showingDialog,any=false;
            timed.Text=countdown==null?"延时截图  "+quick.Seconds+" 秒":"取消延时截图";
            for(int i=0;i<trayLayout.Count;i++){
                var item=menu.Items[i];
                item.Enabled=ready;
                item.Available=trayLayout.IsVisible(i) && (item!=clearPins || (pinsEnabled && pins.Pages.Count>0));
                any|=item.Available;
            }
            menu.Items[trayLayout.Count].Available=any;
            customize.Enabled=ready;
            if(countdown!=null)timed.Enabled=true;
            clipboardPin.Enabled=pinsEnabled && ready;
        }
    }
}
