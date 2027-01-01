using System;
using System.IO;
using System.Windows.Forms;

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
            var dialog=new PinSettingsForm(pins,settings.PinStyle,settings.PinOffset,settings.PinPercent,
                settings.PinHints,settings.Rack,settings.PinTopmost,settings.PinToRack,desktopPins);
            dialog.Changed+=delegate{return ApplyPinSettings(dialog);};
            Modal(dialog);
        }
        bool ApplyPinSettings(PinSettingsForm dialog){
            // Only the pin dialog is committed. Other settings may have
            // unconfirmed changes, including a history-folder migration.
            string extra=DesktopPinOptions.ApplyPinSettings(committedExtra,dialog);
            var bindings=keys.Bindings;
            Keys pinKey=bindings.Pin,failed;
            if(!pinsEnabled && desktopPins.Enabled){
                pinKey=desktopPins.Key;
                string conflict=Shortcuts.ClipboardConflict(Shortcuts.Snapshot(),hotkey,pinKey);
                if(conflict==null && (pinKey==access.ActiveHistory || pinKey==access.ActiveRack || pinKey==access.ActiveOcr))
                    conflict="剪切板钉图与其他全局快捷键重复。";
                if(conflict!=null){Program.Error(conflict+"请先在「快捷键」中更改或关闭剪切板钉图快捷键。");return false;}
                if(!Shortcuts.Enabled)pinKey=Keys.None;
            }
            string temp=optionsFile+".tmp";
            try{
                if(!bindings.Change(bindings.Capture,pinKey,out failed,delegate{
                    File.WriteAllLines(temp,Options(hotkey,limit,Exporter.Quality,true,dialog.StyleIndex,dialog.TopOffset,
                        dialog.ScalePercent,dialog.ShowHints,dialog.RackEnabled,autoText,ballEnabled,store.Folder,extra,linkDrag:dialog.LinkDrag));
                    CommitSettings(temp);
                })){Program.Error(Conflict(failed,true));return false;}
            }catch(Exception ex){
                try{File.Delete(temp);}catch{}
                AppLog.Fault("保存钉图设置",ex);
                Program.Error("钉图设置未保存。"+ex.Message);
                return false;
            }
            committedExtra=extra;
            desktopPins=DesktopPinOptions.Parse(extra.Split('|'));
            pinsEnabled=true;
            pinTop=dialog.PinTopmost;pinToRack=dialog.PinToRack;
            pinStyle=dialog.StyleIndex;pinOffset=dialog.TopOffset;pinPercent=dialog.ScalePercent;
            pins.ApplyAppearance(desktopPins);
            pins.ShowHints=dialog.ShowHints;
            pins.LinkDrag=dialog.LinkDrag;
            pins.RackEnabled=dialog.RackEnabled;
            pins.EnableEmptyRack(pinsEnabled);
            pins.SetDefaults(pinTop,pinToRack);
            pins.SetLayout(pinOffset,pinPercent);
            pins.Style=pinStyle;
            settings.ReflectPinSettings(dialog);
            if(historyWindow!=null)historyWindow.PinsEnabled=pinsEnabled;
            UpdateLabel();
            AppLog.Write("钉图设置已保存并生效");
            return true;
        }
        void PickDelay(){
            if(exiting || showingDialog || Busy)return;
            menu.Close();
            var picker=new DelayPicker(quick.Seconds,quick.DelayHotkey,SettingsForm.FormatHotkey(hotkey));
            picker.Changed+=delegate{
                if(!quick.Save(picker.Seconds,picker.UseKey,quick.Slots)){
                    Program.Error("未能保存延时设置，请检查用户目录的写入权限。");return;
                }
                if(settings!=null)settings.ReflectDelay(quick.Seconds,quick.DelayHotkey);
                UpdateLabel();
                AppLog.Write("延时设置 "+quick.Seconds+" 秒"+(quick.DelayHotkey?" · 快捷键延时":""));
            };
            Modal(picker);
        }
        void StartCountdown(){StartCountdown(false);}
        void StartCountdown(bool fromHotkey){
            if(exiting || Busy)return;
            if(settings!=null)settings.FlushWatermark();
            menu.Close();
            captureSession=true;
            countdown=new CountdownBadge(quick.Seconds,take=>CountdownFinished(take,fromHotkey));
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
        void CountdownFinished(bool take,bool fromHotkey){
            countdown=null;
            if(exiting)return;
            if(!take){
                AppLog.Write("取消延时截图");SyncShelf();return;
            }
            menu.Close();
            try{ScrollBridge.DwmFlush();}catch{}
            CaptureFrame(fromHotkey);
        }
    }
}
