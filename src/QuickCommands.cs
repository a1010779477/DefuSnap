using System;

namespace DefuSnap
{
    internal sealed partial class SnapContext
    {
        readonly QuickPreferences quick;
        CountdownBadge countdown;

        bool SaveButtons(string[] slots){
            return quick.Save(quick.Seconds,quick.DelayHotkey,slots);
        }
        void BallCommand(string key){
            try{
                if(exiting || Busy || showingDialog)return;
                switch(key){
                    case "snap": Capture();break;
                    case "ocr":case "pin":case "round":case "circle":case "ellipse":case "triangle":case "free":case "polygon":
                        if(key=="pin" && !pinsEnabled){Program.Error("请先在设置中启用钉图。");ShowSettings();break;}
                        pendingCapture=key;Capture();break;
                    case "delay": StartCountdown();break;
                    case "history": History();break;
                    case "images": Pictures(null);break;
                    case "stickers": Modal(new StickerPicker(true));break;
                    case "pins": ShowSettings();PinPreferences();break;
                    case "logs": Modal(new LogForm());break;
                    case "settings": ShowSettings();break;
                    case "help": Help();break;
                }
            }finally{SyncShelf();}
        }
        void PinPreferences(){
            if(showingDialog || Busy || settings==null || exiting)return;
            var dialog=new PinSettingsForm(pins,settings.PinStyle,settings.PinOffset,settings.PinPercent,settings.PinHints,settings.Rack,settings.PinTopmost,settings.PinToRack);
            Modal(dialog,delegate{settings.Appearance(dialog.StyleIndex,dialog.TopOffset,dialog.ScalePercent,dialog.ShowHints,dialog.RackEnabled,dialog.PinTopmost,dialog.PinToRack);});
        }
        void PickDelay(){
            if(exiting || showingDialog || Busy)return;
            menu.Close();
            var picker=new DelayPicker(quick.Seconds,quick.DelayHotkey,SettingsForm.FormatHotkey(hotkey));
            Modal(picker,delegate{
                if(!quick.Save(picker.Seconds,picker.UseKey,quick.Slots)){
                    Program.Error("未能保存延时设置，请检查用户目录的写入权限。");return;
                }
                if(settings!=null)settings.ReflectDelay(quick.Seconds,quick.DelayHotkey);
                UpdateLabel();
                AppLog.Write("延时设置 "+quick.Seconds+" 秒"+(quick.DelayHotkey?" · 快捷键延时":""));
            });
        }
        void StartCountdown(){
            if(exiting || Busy)return;
            menu.Close();
            captureSession=true;
            countdown=new CountdownBadge(quick.Seconds,CountdownFinished);
            try{
                SyncShelf();
                AppLog.Write("延时截图 · "+quick.Seconds+" 秒");
                countdown.Show();
            }catch(Exception ex){
                if(countdown!=null)countdown.Dispose();
                countdown=null;SyncShelf();
                AppLog.Fault("启动倒计时",ex);Program.Error("倒计时未能启动，请重试。");
            }
        }
        void CountdownFinished(bool take){
            countdown=null;
            if(exiting)return;
            if(!take){
                AppLog.Write("取消延时截图");SyncShelf();return;
            }
            menu.Close();
            try{ScrollBridge.DwmFlush();}catch{}
            CaptureFrame();
        }
    }
}
