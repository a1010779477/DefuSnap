using System;
using System.Drawing;
using System.Windows.Forms;

namespace DefuSnap
{
    // The existing profiles store Keys as integers. Keep the Windows virtual key
    // in the low word, reserving one unused bit for a double tap.
    internal static class HotGesture
    {
        internal const Keys DoubleFlag=(Keys)0x1000000;
        internal const Keys Mods=Keys.Control|Keys.Shift|Keys.Alt;
        internal const int Interval=380;
        internal static Keys Normalize(Keys key){
            switch(key&Keys.KeyCode){
                case Keys.LControlKey:case Keys.RControlKey:return Keys.ControlKey;
                case Keys.LShiftKey:case Keys.RShiftKey:return Keys.ShiftKey;
                case Keys.LMenu:case Keys.RMenu:return Keys.Menu;
                default:return key&Keys.KeyCode;
            }
        }
        internal static Keys Modifier(Keys key){
            return key==Keys.ControlKey?Keys.Control:key==Keys.ShiftKey?Keys.Shift:key==Keys.Menu?Keys.Alt:Keys.None;
        }
        internal static Keys Twice(Keys key){return DoubleFlag|Normalize(key);}
        internal static bool Double(Keys key){return (key&DoubleFlag)!=0;}
        internal static bool Mouse(Keys value){
            var key=value&Keys.KeyCode;
            return key==Keys.LButton || key==Keys.RButton || key==Keys.MButton;
        }
        internal static bool Special(Keys value){return Double(value) || Mouse(value);}
        internal static bool Valid(Keys value){
            Keys key=value&Keys.KeyCode;
            if(Mouse(value))return (value&Mods)!=0 && (value&~(Keys.KeyCode|Mods))==0;
            return (int)key>6 && (int)key<255 && key!=Keys.LWin && key!=Keys.RWin &&
                key!=Keys.Escape && key!=Keys.Tab && value==Twice(key);
        }
        internal static bool Blocks(Keys global,Keys local){
            return global!=Keys.None && (global==local || (Double(local) && global==(local&Keys.KeyCode)));
        }
        internal static bool Overlap(Keys a,Keys b){return Blocks(a,b) || Blocks(b,a);}
        internal static Keys MouseKey(int message){
            switch(message){
                case 0x201:case 0x203:return Keys.LButton;
                case 0x204:case 0x206:return Keys.RButton;
                case 0x207:case 0x209:return Keys.MButton;
                default:return Keys.None;
            }
        }
        internal static bool KeyMessage(int message){
            return message==0x100 || message==0x101 || message==0x104 || message==0x105;
        }
        internal sealed class Click
        {
            Keys candidate;
            int start;
            Rectangle threshold;
            Point origin;
            internal bool Active {get{return candidate!=Keys.None;}}
            internal void Reset(){candidate=Keys.None;threshold=Rectangle.Empty;origin=Point.Empty;}
            internal void Press(Keys key,int time,Point at,Size drag){
                candidate=key;start=time;origin=at;
                threshold=new Rectangle(at.X-drag.Width/2,at.Y-drag.Height/2,drag.Width,drag.Height);
            }
            // An assigned left click must not take away Ctrl-drag. Wait for
            // release or start the original drag from its real press point.
            internal bool LocalPress(bool pin,Keys mods,MouseEventArgs e,int time){
                Reset();
                if(e.Button!=MouseButtons.Left || mods==0 || !Shortcuts.BoundIn(pin,mods|Keys.LButton))return false;
                Press(mods|Keys.LButton,time,e.Location,SystemInformation.DragSize);
                return true;
            }
            internal bool LocalMove(Point at,Action<MouseEventArgs> startDrag){
                if(!Active)return false;
                if(threshold.Contains(at))return true;
                Point down=origin;Reset();
                startDrag(new MouseEventArgs(MouseButtons.Left,1,down.X,down.Y,0));
                return false;
            }
            internal void LocalRelease(Form owner,Point at,Func<Keys,bool> run){
                var key=MoveOrRelease(2,Environment.TickCount,at);
                if(owner.Capture)owner.Capture=false;
                if(key!=Keys.None && Shortcuts.Enabled)run(key);
            }
            internal Keys MoveOrRelease(int flags,int time,Point at){
                if(!Active)return Keys.None;
                if(unchecked((uint)(time-start))>500 || !threshold.Contains(at)){Reset();return Keys.None;}
                if((flags&0x2a)==0)return Keys.None;
                Keys key=candidate;Reset();
                int release=(key&Keys.KeyCode)==Keys.LButton?2:(key&Keys.KeyCode)==Keys.RButton?8:32;
                return (flags&release)!=0?key:Keys.None;
            }
        }

        // Keep only the configured candidate and its times. A chord, a different
        // key or auto-repeat invalidates the pair. Dispatch on the second release.
        internal sealed class Taps
        {
            Keys held;
            int started,first;
            bool repeated;
            internal Keys Pending {get;private set;}
            internal void Reset(){held=Pending=Keys.None;repeated=false;}
            internal Keys Step(Keys key,bool down,Keys mods,int now,bool wanted){
                key=Normalize(key);
                if(down){
                    if(!wanted || (mods&Mods&~Modifier(key))!=0){Reset();return Keys.None;}
                    if(held==key){repeated=true;Pending=Keys.None;return Keys.None;}
                    if(held!=Keys.None || Pending!=key || unchecked((uint)(now-first))>Interval)Reset();
                    held=key;started=now;
                }else if(held==key && key!=Keys.None){
                    held=Keys.None;
                    if(repeated || unchecked((uint)(now-started))>Interval){Reset();return Keys.None;}
                    if(Pending==key){Reset();return Twice(key);}
                    Pending=key;first=started;
                }
                return Keys.None;
            }
        }
    }
}
