using System;
using System.Collections.Generic;
using System.IO;

namespace DefuSnap
{
    // Store identities, not positions in the current window. A rectangular
    // screenshot, a freeform capture and an image editor show different subsets.
    internal sealed class ToolbarLayout
    {
        static readonly string[] editorDefaults={
            "Box","Oval","Arrow","Line","Dash","Polyline","Pen","Highlighter","Text","Number","Lens","Eraser","clearAll",
            "Mask","Long","ratio","Crop","Transform","watermark","ocr","Repair","pin","history","undo","redo","save","cancel","confirm"
        };
        static readonly string[] trayDefaults={"截图","延时截图","只识别文字","剪切板钉图","历史截图","设置","使用说明","图片功能","运行日志","关闭全部钉图"};
        readonly string[] defaults;
        internal bool IsTray {get{return defaults==trayDefaults;}}
        internal string Label(int index){return IsTray?KeyAt(index):EditorForm.ToolbarName(KeyAt(index));}
        readonly List<string> order=new List<string>();
        readonly HashSet<string> hidden=new HashSet<string>(StringComparer.Ordinal);
        internal bool TwoRows;
        internal int Split;

        internal ToolbarLayout(bool tray=false){defaults=tray?trayDefaults:editorDefaults;Reset();}
        internal ToolbarLayout(ToolbarLayout other){
            defaults=other.defaults;order.AddRange(other.order);hidden.UnionWith(other.hidden);
            TwoRows=other.TwoRows;Split=other.Split;
        }
        internal int Count {get{return order.Count;}}
        internal string KeyAt(int index){return order[index];}
        internal bool IsVisible(int index){return !IsHidden(order[index]);}
        internal bool IsHidden(string key){return hidden.Contains(key);}
        internal void Toggle(int index){
            if(!hidden.Add(order[index]))hidden.Remove(order[index]);
        }
        internal void Move(int from,int to){
            if(from==to || from<0 || from>=Count || to<0 || to>=Count)return;
            var key=order[from];order.RemoveAt(from);order.Insert(to,key);
        }
        internal void Reset(){order.Clear();order.AddRange(defaults);hidden.Clear();TwoRows=false;Split=(Count+1)/2;}
        internal void Drop(int from,int before,bool lower){
            if(IsTray || from<0 || from>=Count || before<0 || before>Count)return;
            string key=order[from];
            if(TwoRows){
                before=lower?Math.Max(Split,before):Math.Min(Split,before);
                if(from<Split)Split--;
                if(!lower)Split++;
            }
            hidden.Remove(key);
            Move(from,before>from?before-1:before);
        }
        internal bool DefaultOrder {get{
            for(int i=0;i<Count;i++)if(order[i]!=defaults[i])return false;
            return true;
        }}

        internal static ToolbarLayout Load(string file,bool tray=false){
            var result=new ToolbarLayout(tray);
            var defaults=result.defaults;
            try{
                if(!File.Exists(file) || new FileInfo(file).Length>4096)return result;
                var lines=File.ReadAllLines(file);
                result.order.Clear();
                foreach(var line in lines){
                    int split;
                    if(!tray && line.StartsWith("@rows=",StringComparison.Ordinal) &&
                        Int32.TryParse(line.Substring(6),out split) && split>=0 && split<=defaults.Length){
                        result.TwoRows=true;result.Split=split;continue;
                    }
                    bool hide=line.StartsWith("-",StringComparison.Ordinal);
                    string key=hide?line.Substring(1):line;
                    if(Array.IndexOf(defaults,key)<0 || result.order.Contains(key))continue;
                    result.order.Add(key);
                    if(hide)result.hidden.Add(key);
                }
                foreach(string key in defaults)if(!result.order.Contains(key)){
                    // Upgrade existing toolbars without moving the user's other tools.
                    if(key=="Highlighter" && result.order.Contains("Text")){
                        int at=result.order.IndexOf("Text");
                        result.order.Insert(at,key);
                        if(result.TwoRows && at<result.Split)result.Split++;
                    }
                    else if(key=="clearAll")result.order.Insert(result.order.IndexOf("Eraser")+1,key);
                    else if(key=="Transform")result.order.Insert(result.order.IndexOf("Crop")+1,key);
                    else if(key=="watermark")result.order.Insert(result.order.IndexOf("Transform")+1,key);
                    else if(key=="Repair")result.order.Insert(result.order.IndexOf("ocr")+1,key);
                    else result.order.Add(key);
                }
                return result;
            }catch(IOException){}catch(UnauthorizedAccessException){}
            return new ToolbarLayout(tray);
        }
        internal bool Save(string file){
            string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                var lines=new string[Count+(TwoRows && !IsTray?1:0)];
                for(int i=0;i<Count;i++)lines[i]=(IsVisible(i)?"":"-")+order[i];
                if(lines.Length>Count)lines[Count]="@rows="+Split;
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllLines(temp,lines);
                if(File.Exists(file))File.Replace(temp,file,null);
                else File.Move(temp,file);
                return true;
            }catch(IOException){}catch(UnauthorizedAccessException){}
            finally{try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
            return false;
        }
    }
}
