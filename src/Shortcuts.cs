using System;
using System.Collections.Generic;
using System.Windows.Forms;
namespace DefuSnap {
    // Global keys must also avoid the local editor and pin bindings.
    internal static class Shortcuts {
        internal sealed class Binding {
            internal readonly string Id,Label;
            internal readonly Keys Original;
            internal bool Pin {get{return Id.StartsWith("pin",StringComparison.Ordinal);}}
            internal Binding(string id,string label,Keys original){Id=id;Label=label;Original=original;}
        }
        internal const Keys ClearAllKey=Keys.Control|Keys.Delete;
        internal static readonly Binding[] All={
            new Binding("box","方框",Keys.R),new Binding("oval","圆框",Keys.E),
            new Binding("arrow","箭头",Keys.A),new Binding("line","直线",Keys.L),
            new Binding("dash","虚线",Keys.D),new Binding("poly","多段折线",Keys.B),
            new Binding("pen","画笔",Keys.P),new Binding("text","文字",Keys.T),
            new Binding("number","连续序号",Keys.J),new Binding("lens","局部放大",Keys.G),
            new Binding("eraser","橡皮擦",Keys.X),new Binding("clearAll","一键清除",ClearAllKey),
            new Binding("mask","马赛克与贴画",Keys.M),
            new Binding("crop","图片裁剪",Keys.C),new Binding("ocr","文字识别",Keys.O),
            new Binding("stick","钉图",Keys.I),new Binding("dup","复制标注",Keys.Control|Keys.D),
            new Binding("edit","编辑文字",Keys.F2),new Binding("undo","撤销",Keys.Control|Keys.Z),
            new Binding("redo","重做",Keys.Control|Keys.Y),new Binding("save","另存为",Keys.Control|Keys.S),
            new Binding("pinEdit","编辑钉图",Keys.F2),new Binding("pinCopy","复制钉图",Keys.Control|Keys.C),
            new Binding("pinClose","关闭钉图",Keys.Escape),new Binding("pinText","添加文字",Keys.T),
            new Binding("pinOcr","选取文字",Keys.O),new Binding("pinTop","切换置顶",Keys.I)
        };
        internal static bool DoubleClickEdit;
        internal static bool Enabled=true;
        internal static bool HasGestures,EditorDouble;
        static Dictionary<string,Keys> active=Defaults();
        internal static Dictionary<string,Keys> Defaults(){
            var d=new Dictionary<string,Keys>();foreach(var b in All)d.Add(b.Id,b.Original);return d;
        }
        internal static Dictionary<string,Keys> Snapshot(){return new Dictionary<string,Keys>(active);}
        internal static bool Match(Keys data,string id){Keys value;return Enabled&&active.TryGetValue(id,out value)&&value!=Keys.None&&data==value;}
        // Retry every requested binding when resuming. During ordinary edits,
        // an unchanged key still busy in another program must not block a save.
        internal static Keys RequestedGlobal(bool enable,Keys wanted,Keys previous,Keys live){
            if(!enable || (Enabled && wanted==previous && live==Keys.None))return Keys.None;
            return wanted;
        }
        internal static bool IsModifier(Keys k){
            return k==Keys.ControlKey || k==Keys.Menu || k==Keys.ShiftKey || k==Keys.LWin || k==Keys.RWin ||
                k==Keys.LControlKey || k==Keys.RControlKey || k==Keys.LMenu || k==Keys.RMenu || k==Keys.LShiftKey || k==Keys.RShiftKey;
        }
        internal static bool Valid(Keys data){
            Keys k=data&Keys.KeyCode;
            if(HotGesture.Special(data))return HotGesture.Valid(data);
            return ((int)data&~0x7ffff)==0 && (int)k>6 && (int)k<255 && !IsModifier(k) &&
                data!=Keys.Tab && data!=(Keys.Shift|Keys.Tab)
                && data!=(Keys.Alt|Keys.F4) && data!=(Keys.Alt|Keys.Tab) && data!=(Keys.Control|Keys.Escape);
        }
        internal static bool ValidClipboardKey(Keys data){
            Keys k=data&Keys.KeyCode;
            if(!Valid(data) || data==(Keys.Control|Keys.C) || data==(Keys.Control|Keys.V) ||
                data==(Keys.Control|Keys.X) || data==(Keys.Control|Keys.A))return false;
            // Don't steal ordinary typing, including Shift + letters, from other windows.
            return HotGesture.Special(data) || (k>=Keys.F1 && k<=Keys.F24) || k==Keys.PrintScreen ||
                (k>=Keys.BrowserBack && k<=Keys.LaunchApplication2) ||
                (data&(Keys.Control|Keys.Alt))!=0;
        }
        internal static string ClipboardConflict(Dictionary<string,Keys> map,Keys global,Keys pin){
            if(pin==Keys.None)return null;
            if(!ValidClipboardKey(pin))return "剪切板钉图请用双按、功能键或组合键，避开复制、粘贴等常用按键。";
            if(HotGesture.Overlap(pin,global))return "剪切板钉图与全局截图键冲突，请在「快捷键」中更改或关闭剪切板钉图。";
            foreach(var b in All)if(HotGesture.Blocks(pin,map[b.Id]))
                return "剪切板钉图与「"+b.Label+"」重复，请在「快捷键」中更改。";
            return null;
        }
        internal static string AccessConflict(Dictionary<string,Keys> map,Keys global,Keys pin,Keys history,Keys rack,Keys ocr=Keys.None){
            var used=new List<Keys>();
            foreach(var key in new[]{history,rack,ocr}){
                if(key==Keys.None)continue;
                string action=key==history?"历史截图":key==rack?"晾衣架":"只识别文字";
                if(!ValidClipboardKey(key))return action+"请用双按、功能键或组合键，避开复制、粘贴等常用按键。";
                if(HotGesture.Overlap(key,global) || HotGesture.Overlap(key,pin) || used.Exists(previous=>HotGesture.Overlap(previous,key)))
                    return action+"与其他全局快捷键冲突，请更改按键或关闭开关。";
                used.Add(key);
                foreach(var b in All)if(HotGesture.Blocks(key,map[b.Id]))return action+"与「"+b.Label+"」重复，请更改按键。";
            }
            return null;
        }
        internal static string Validate(Dictionary<string,Keys> map,Keys global,Keys pin=Keys.None,Keys history=Keys.None,Keys rack=Keys.None,Keys ocr=Keys.None){
            if(!Valid(global) || global==Keys.Escape || global==Keys.Enter || global==Keys.Space || global==Keys.Back || global==Keys.Delete)
                return "请给截图选择其他按键，可用双按或按住 Ctrl 点击鼠标。";
            string conflict=ClipboardConflict(map,global,pin)??AccessConflict(map,global,pin,history,rack,ocr);
            if(conflict!=null)return conflict;
            foreach(var b in All){
                Keys data=map[b.Id];
                if(data==Keys.None && b.Id=="clearAll")continue;
                if(!Valid(data))return b.Label+" 的按键不可用。";
                if(HotGesture.Blocks(global,data))return "全局截图键与「"+b.Label+"」冲突，请更改其中一个。";
                var plain=data&~HotGesture.DoubleFlag;
                if(!b.Pin && (plain==Keys.Space || plain==Keys.Enter || plain==Keys.Escape || plain==Keys.Delete || plain==Keys.Back ||
                    data==(Keys.Control|Keys.A) || data==(Keys.Control|Keys.C) || data==(Keys.Control|Keys.Shift|Keys.Z)))
                    return "「"+b.Label+"」与选区或编辑器保留键重复。";
                foreach(var other in All){
                    if(other==b)break;
                    if(other.Pin==b.Pin && map[other.Id]==data)return "「"+other.Label+"」与「"+b.Label+"」按键重复。";
                }
            }
            return null;
        }
        internal static string Encode(Dictionary<string,Keys> map,bool? enabled=null){
            var entries=new List<string>();
            foreach(var b in All)entries.Add(b.Id+"="+(int)map[b.Id]);
            if(!(enabled??Enabled))entries.Add("enabled=0");
            return string.Join(",",entries.ToArray());
        }
        internal static void Load(string raw,bool edit,Keys capture=Keys.None,Keys pin=Keys.None){
            var d=Defaults();DoubleClickEdit=edit;Enabled=true;
            if(!string.IsNullOrEmpty(raw))foreach(string entry in raw.Split(',')){
                if(entry=="enabled=0"){Enabled=false;continue;}
                var pair=entry.Split('=');int k;
                if(pair.Length!=2 || !d.ContainsKey(pair[0]) || !int.TryParse(pair[1],out k))continue;
                if(Valid((Keys)k) || (k==0 && pair[0]=="clearAll"))d[pair[0]]=(Keys)k;
            }
            // Older profiles may already use Ctrl+Delete. Keep those bindings
            // intact and leave the new action available from the eraser menu.
            var clear=d["clearAll"];
            if(clear==capture || clear==pin || Array.Exists(All,b=>!b.Pin && b.Id!="clearAll" && d[b.Id]==clear))
                d["clearAll"]=Keys.None;
            active=d;
            HasGestures=EditorDouble=false;
            if(Enabled)foreach(var b in All)if(HotGesture.Special(active[b.Id])){
                HasGestures=true;
                if(!b.Pin && HotGesture.Double(active[b.Id]))EditorDouble=true;
            }
        }
        internal static Keys Actual(Keys original){
            foreach(var b in All)if(!b.Pin&&b.Original==original)return Enabled?active[b.Id]:Keys.None;return original;
        }
        internal static bool BoundIn(bool pin,Keys data){
            if(!Enabled || data==Keys.None)return false;
            foreach(var b in All)if(b.Pin==pin && active[b.Id]==data)return true;
            return false;
        }
        internal static bool Translate(ref Keys pressed){
            bool displaced=!Enabled && pressed==(Keys.Control|Keys.Shift|Keys.Z);
            foreach(var b in All)if(!b.Pin){
                if(Enabled && active[b.Id]==pressed){pressed=b.Original;return false;}
                if(b.Original==pressed)displaced=true;
            }
            return displaced;
        }
        internal static string Hint(string s){
            if(string.IsNullOrEmpty(s))return s;
            foreach(var b in All)if(!b.Pin && (!Enabled || active[b.Id]!=b.Original)){
                var name=SettingsForm.FormatHotkey(b.Original).Replace(" ","");
                if(s.EndsWith(" "+name,StringComparison.Ordinal)){
                    string label=s.Substring(0,s.Length-name.Length);
                    return Enabled?label+SettingsForm.FormatHotkey(active[b.Id]):label.TrimEnd();
                }
                if(!Enabled && s.Contains("  "+name+"    "))return s.Replace("  "+name+"    ","  ");
            }
            return s;
        }
    }
    internal sealed partial class EditorForm {
        bool RemapEditorKey(ref Keys data){return Shortcuts.Translate(ref data);}
        List<Keys> ScopedCaptureKeys(Keys[] defaults){
            var result=new List<Keys>();
            foreach(Keys original in defaults){
                var key=Shortcuts.Actual(original);
                if(key!=Keys.None && !result.Contains(key))result.Add(key);
            }
            foreach(var b in Shortcuts.All)if(!b.Pin){
                Keys k=Shortcuts.Actual(b.Original);if(k!=Keys.None && !result.Contains(k))result.Add(k);
            }
            return result;
        }
    }
}
