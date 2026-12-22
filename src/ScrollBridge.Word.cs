using System;
using System.Drawing;
using System.Runtime.InteropServices;
using Microsoft.CSharp.RuntimeBinder;

namespace DefuSnap
{
    internal sealed partial class ScrollBridge
    {
        // Keep one step's measurements, never the document, selection or a
        // live COM reference. Pixel distances are signed along the step axis.
        [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
        IntPtr wordPane,wordForeground;
        Point wordPoint;
        Rectangle wordBounds;
        WordStep word;
        internal bool WordAttempted {get{return word!=null;}}
        internal bool WordMeasured {get{return word!=null && word.Measured;}}
        internal int WordUnits {get{return word==null?0:word.Units;}}
        internal int WordPixels {get{return WordMeasured?word.Pixels:0;}}
        internal Point WordDelta {get{return WordMeasured?word.Delta:Point.Empty;}}
        internal bool WordAtBoundary(bool horizontal,int sign){
#if TEST_LAYOUT
            if(testBridge)return word!=null && word.AtBoundary(horizontal,sign);
#endif
            return word!=null && word.AtBoundary(horizontal,sign) && SameWordPane();
        }
        void ResetWordStep(){
            word=null;wordPane=wordForeground=IntPtr.Zero;
        }
        static void Release(object value){
            if(value!=null && Marshal.IsComObject(value)){
                try{Marshal.ReleaseComObject(value);}catch(InvalidComObjectException){}
            }
        }
        bool SameWordPane(){
            Rectangle bounds;
            return !disposed && !denied && wordForeground!=IntPtr.Zero && GetForegroundWindow()==wordForeground &&
                SameWindow(wordPane) && WindowFromPoint(wordPoint)==wordPane && IsWindowEnabled(wordPane) &&
                !IsHungAppWindow(wordPane) && WindowClass(wordPane)=="_WwG" &&
                GetWindowRect(wordPane,out bounds) && bounds==wordBounds;
        }
        object WordWindow(){
            var dispatch=new Guid("00020400-0000-0000-C000-000000000046");
            object native;
            if(AccessibleObjectFromWindow(wordPane,0xfffffff0,ref dispatch,out native)==0)return native;
            Release(native);return null;
        }
        bool? TryWord(IntPtr hit,Point point,bool horizontal,int sign,bool fine){
            object native=null;
            try{
                wordPane=hit;wordPoint=point;wordForeground=GetForegroundWindow();
                if(!GetWindowRect(hit,out wordBounds))return false;
                native=WordWindow();
                if(native==null)return null;
                word=new WordStep();
                if(!SameWordPane())return false;
                int dpi=Environment.OSVersion.Version.Build>=14393?(int)GetDpiForWindow(hit):96;
                bool ok=word.Move(native,horizontal,sign,horizontal?area.Width:area.Height,dpi,fine,SameWordPane);
                if(!ok)LastFailure=SameWordPane()?"请扩大选区或缩小 Word 显示比例":"请回到原来的 Word 窗口";
                return ok;
            }catch(COMException){return false;}
            catch(InvalidComObjectException){return false;}
            catch(RuntimeBinderException){return false;}
            finally{Release(native);}
        }
        internal bool UndoWordStep(int originalSign){
            if(word==null || !word.CanUndo(originalSign) || !SameWordPane())return false;
            object native=null;
            try{
                native=WordWindow();
                return native!=null && word.Undo(native,originalSign,SameWordPane);
            }catch(COMException){return false;}
            catch(InvalidComObjectException){return false;}
            catch(RuntimeBinderException){return false;}
            finally{Release(native);}
        }
        internal static bool MoveWord(object native,bool horizontal,int sign,int span,int dpi){
            return new WordStep().Move(native,horizontal,sign,span,dpi,false,delegate{return true;});
        }
        internal sealed class WordStep
        {
            bool horizontal,byPercent,boundary,corrected;
            int sign,zoom,from,to;
            double arrow;
            Point? origin,after;
            internal int Units {get;private set;}
            internal bool Measured {get;private set;}
            internal int Pixels {get;private set;}
            internal Point Delta {get{return horizontal?new Point(Pixels,0):new Point(0,Pixels);}}
            internal bool AtBoundary(bool side,int direction){
                return boundary && Measured && Pixels==0 && side==horizontal && Math.Sign(direction)==sign;
            }
            static int Zoom(object native){
                dynamic window=native,view=null,level=null;
                try{view=window.View;level=view.Zoom;return (int)level.Percentage;}
                finally{Release((object)level);Release((object)view);}
            }
            // Percentages are rounded and refer to the whole document. A
            // scrollable view can stop far below 100%. Never use them as pixels.
            int Percent(object native){
                dynamic window=native;
                try{
                    int n=horizontal?(int)window.HorizontalPercentScrolled:(int)window.VerticalPercentScrolled;
                    return n>=0 && n<=100?n:-1;
                }catch(COMException){return -1;}
                catch(RuntimeBinderException){return -1;}
            }
            static Point? Anchor(object native){
                dynamic window=native,doc=null,range=null;
                try{
                    doc=window.Document;range=doc.Range(0,0);
                    int x,y,width,height;
                    window.GetPoint(out x,out y,out width,out height,range);
                    return new Point(x,y);
                }catch(COMException){return null;}
                catch(RuntimeBinderException){return null;}
                finally{Release((object)range);Release((object)doc);}
            }
            void Scroll(object native,int count){
                dynamic window=native;
                if(byPercent){
                    window.HorizontalPercentScrolled=Math.Max(0,Math.Min(100,from+count*sign));
                }else{
                    int amount=count*sign,forward=Math.Max(0,amount),back=Math.Max(0,-amount);
                    window.SmallScroll(horizontal?0:forward,horizontal?0:back,horizontal?forward:0,horizontal?back:0);
                }
            }
            bool Measure(object native,Func<bool> valid){
                Measured=false;Pixels=0;
                after=Anchor(native);to=Percent(native);
                if(Zoom(native)!=zoom || !valid())return false;
                if(!origin.HasValue || !after.HasValue)return true;
                long dx=(long)origin.Value.X-after.Value.X,dy=(long)origin.Value.Y-after.Value.Y;
                if((horizontal?dy:dx)!=0)return true;
                long distance=horizontal?dx:dy;
                if(distance*sign<0 || Math.Abs(distance)>60000)return true;
                if(from>=0 && to>=0 && ((to-from)*sign<0 || (to!=from && distance==0)))return true;
                Measured=true;Pixels=(int)distance;
                if(byPercent && to>=0)Units=Math.Max(1,Math.Abs(to-from));
                return true;
            }
            internal bool Move(object native,bool side,int direction,int span,int dpi,bool fine,Func<bool> valid){
                horizontal=side;sign=Math.Sign(direction);Units=Pixels=0;Measured=boundary=corrected=false;
                if(sign==0 || span<=0 || !valid())return false;
                zoom=Zoom(native);
                if(zoom<10 || zoom>500)return false;
                arrow=(horizontal?50:12)*Math.Max(96,dpi)*zoom/7200.0;
                from=Percent(native);
                byPercent=horizontal && from>=0 && (fine || arrow>span*.42);
                double unit=byPercent?arrow/8:arrow;
                if(unit>span*.65)return false;
                int count=fine?1:Math.Max(1,Math.Min(5,(int)(span*(byPercent?.32:.36)/unit)));
                origin=Anchor(native);
                if(!valid())return false;
                Units=count;
                Scroll(native,count);
                if(!Measure(native,valid))return false;
                if(!Measured || Pixels!=0 || from<0 || to!=from)return true;

                // A successful SmallScroll can be a no-op. Probe once using a
                // smaller step, switching horizontal methods where safe. Never
                // replay if focus, scale or either coordinate has changed.
                if(Anchor(native)!=origin || Percent(native)!=from || Zoom(native)!=zoom || !valid()){
                    Measured=false;return false;
                }
                int probe=1;
                if(horizontal){
                    if(byPercent && arrow<=span*.65)byPercent=false;
                    else{
                        if(byPercent && count==1 && 2*unit<=span*.65)probe=2;
                        byPercent=true;
                    }
                }
                Units=probe;
                Scroll(native,probe);
                if(!Measure(native,valid))return false;
                if(Measured && Pixels==0 && to==from){
                    Units=0;
                    boundary=sign>0 || from==0;
                }
                return true;
            }
            internal bool CanUndo(int direction){
                if(!Measured || corrected || Units<1 || Math.Sign(direction)!=sign || Pixels==0)return false;
                // A single horizontal arrow can still span several slider
                // points. Keep one point of the original movement, even left.
                if(horizontal && Units==1 && !byPercent)
                    return from>=0 && to>=0 && (to-from)*sign>1;
                if(Units<2)return false;
                // Do not reverse an arrow step clamped at the edge by its
                // nominal count. Percent steps can return to an absolute mark.
                return byPercent?to>=0 && (to-from)*sign>1:Math.Abs(Pixels)>=arrow*Units*.85;
            }
            internal bool Undo(object native,int direction,Func<bool> valid){
                if(!CanUndo(direction) || !valid() || Zoom(native)!=zoom || Anchor(native)!=after ||
                   Percent(native)!=to || !valid())return false;
                int previous=Math.Abs(Pixels);
                if(horizontal && Units==1)byPercent=true;
                int count=byPercent?1:1-Units;
                corrected=true;Measured=false;Pixels=0;Units=1;
                Scroll(native,count);
                if(!Measure(native,valid))return false;
                if(Measured && (Pixels==0 || Math.Abs(Pixels)>=previous)){Measured=false;Pixels=0;}
                return Measured;
            }
        }
    }
}
