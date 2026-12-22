using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace DefuSnap
{
    // A synthetic Word window. Its percentage slider stops at 32%, and
    // an arrow moves 333 pixels except for the last, clipped step.
    internal static class TestWordPan
    {
        internal sealed class Window
        {
            public Window View {get{return this;}}
            public Window Zoom {get{return this;}}
            public Window Document {get{return this;}}
            public int Percentage {get;set;}
            internal int x,y,commands;
            internal bool ignoreFirst,failAfter,wrongAxis,zoomChanged,failPercent;
            internal Window(){Percentage=250;}
            public int HorizontalPercentScrolled {
                get{
                    if(failPercent)throw new COMException();
                    return (int)Math.Round(x/41.7);
                }
                set{if(Apply())x=Math.Min(1322,Math.Max(0,(int)Math.Round(value*41.7)));}
            }
            public int VerticalPercentScrolled {get{return y/100;}}
            bool Apply(){
                commands++;
                if(zoomChanged)Percentage++;
                return !(ignoreFirst && commands==1);
            }
            public void SmallScroll(int down,int up,int right,int left){
                if(!Apply())return;
                x=Math.Max(0,Math.Min(1322,x+(right-left)*333));
                y=Math.Max(0,Math.Min(752,y+(down-up)*80));
                if(wrongAxis)y++;
            }
            public object Range(int start,int end){
                if(start!=0 || end!=0)throw new InvalidOperationException("Expected a zero-length Word anchor");
                return this;
            }
            public void GetPoint(out int left,out int top,out int width,out int height,object range){
                if(commands>0 && failAfter)throw new COMException();
                left=700-x;top=611-y;width=0;height=174;
            }
        }
        static int checks;
        static void Check(bool ok,string detail){
            if(!ok)throw new InvalidOperationException("Word pan: "+detail);
            checks++;
        }
        static bool Valid(){return true;}
        internal static int Run(){
            checks=0;
            var step=new ScrollBridge.WordStep();
            var w=new Window();
            for(int n=1;n<=4;n++){
                int old=w.x;
                Check(step.Move(w,true,1,1100,192,false,Valid) && step.Measured && step.Units==1 &&
                    step.Delta==new Point(w.x-old,0) && w.x==Math.Min(1322,n*333) &&
                    !step.AtBoundary(true,1),"right with clipped final arrow "+n);
            }
            Check(step.Move(w,true,1,1100,192,false,Valid) && step.Pixels==0 && step.Units==0 &&
                step.AtBoundary(true,1) && !step.AtBoundary(false,1) && !step.AtBoundary(true,-1),"right edge at 32 percent");
            Check(step.Move(w,true,-1,1100,192,false,Valid) && step.Delta==new Point(-333,0) &&
                !step.AtBoundary(true,1),"reverse off edge");
            foreach(int sign in new[]{1,-1}){
                int start=sign>0?0:1322;
                w=new Window{x=start};
                Check(step.Move(w,true,sign,440,192,false,Valid) && step.Delta==new Point(w.x-start,0) &&
                    step.Measured && step.Units==3 && Math.Sign(step.Pixels)==sign,"percentage "+sign);
                int distance=Math.Abs(step.Pixels);
                Check(!step.Undo(w,-sign,Valid) && step.Undo(w,sign,Valid) && step.Delta==new Point(w.x-start,0) &&
                    Math.Abs(step.Pixels)<distance && step.Units==1 && !step.Undo(w,sign,Valid),"undo percentage "+sign);
                w=new Window{x=start,ignoreFirst=true};
                Check(step.Move(w,true,sign,1100,192,false,Valid) && w.commands==2 && Math.Sign(step.Pixels)==sign &&
                    !step.AtBoundary(true,sign),"ignored arrow retry "+sign);
                w=new Window{x=start,ignoreFirst=true};
                Check(step.Move(w,true,sign,440,192,true,Valid) && w.commands==2 && Math.Sign(step.Pixels)==sign &&
                    !step.AtBoundary(true,sign),"ignored small step retry "+sign);
                w=new Window{x=start};
                Check(step.Move(w,true,sign,1900,192,false,Valid) && step.Units==2 && step.Undo(w,sign,Valid) &&
                    step.Pixels==333*sign && w.x==start+333*sign,"undo horizontal arrows "+sign);
                w=new Window{x=start};
                Check(step.Move(w,true,sign,1100,192,false,Valid) && step.Units==1 && step.Undo(w,sign,Valid) &&
                    step.Delta==new Point(w.x-start,0) && Math.Sign(step.Pixels)==sign && Math.Abs(step.Pixels)<60 &&
                    !step.CanUndo(sign),"reduce single arrow to one percent "+sign);
            }
            w=new Window();
            Check(step.Move(w,true,-1,440,192,false,Valid) && step.AtBoundary(true,-1),"left edge");
            Check(step.Move(w,false,1,1200,192,false,Valid) && step.Delta==new Point(0,400) &&
                step.Undo(w,1,Valid) && step.Delta==new Point(0,80),"vertical undo");
            Check(step.Move(w,false,-1,1200,192,true,Valid) && step.Pixels==-80 && step.Units==1,"vertical fine");
            Check(step.Move(w,false,-1,1200,192,true,Valid) && step.AtBoundary(false,-1),"upper edge");
            w=new Window{x=1200};
            Check(step.Move(w,true,1,1900,192,false,Valid) && step.Pixels==122 &&
                !step.Undo(w,1,Valid) && w.x==1322,"no undo overshoot");
            w=new Window{failAfter=true};
            Check(step.Move(w,true,1,1100,192,false,Valid) && !step.Measured && step.Delta.IsEmpty &&
                !step.AtBoundary(true,1) && w.commands==1,"lost measurement does not replay");
            w=new Window{wrongAxis=true};
            Check(step.Move(w,true,1,1100,192,false,Valid) && !step.Measured &&
                w.commands==1 && !step.Undo(w,1,Valid),"mixed axes");
            w=new Window{zoomChanged=true};
            Check(!step.Move(w,true,1,1100,192,false,Valid) && !step.Measured && w.commands==1,"zoom change");
            w=new Window{ignoreFirst=true};
            Check(!step.Move(w,true,-1,1100,192,false,()=>w.commands==0) && w.commands==1 &&
                !step.AtBoundary(true,-1),"focus changed before retry");
            w=new Window{failPercent=true};
            Check(step.Move(w,true,-1,1100,192,false,Valid) && !step.AtBoundary(true,-1),"unknown native scroll position");
            w=new Window();
            Check(step.Move(w,true,1,440,192,false,Valid) && !step.Undo(w,1,()=>false),"focus changed before undo");
            w.x+=2;
            Check(!step.Undo(w,1,Valid) && w.commands==1,"manual movement before undo");
            return checks;
        }
    }
}
