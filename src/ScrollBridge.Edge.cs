using System;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace DefuSnap
{
    internal sealed partial class ScrollBridge
    {
        // Custom scroll views often have no Win32 scrollbar. Read only the
        // scroll percentage of the nearest scrollable ancestor. Never move
        // focus, request text or block the preview on a slow provider.
        Task<bool> edgeQuery;
        int queryDirection=-1;
        int queryStart;
        internal void ResetEdge(){queryDirection=-1;}
        internal bool AccessibleEdge(int direction){
            if(root==IntPtr.Zero || disposed || denied)return false;
            if(edgeQuery!=null){
                if(!edgeQuery.IsCompleted)return false;
                bool valid=queryDirection==direction && unchecked(Environment.TickCount-queryStart)<2200;
                bool found=edgeQuery.Status==TaskStatus.RanToCompletion && edgeQuery.Result;
                edgeQuery=null;
                if(valid && found && !TargetCovered())return true;
            }
            var point=anchor;
            if(!SameWindow(WindowFromPoint(point)))return false;
            queryDirection=direction;queryStart=Environment.TickCount;
            edgeQuery=Task.Run(delegate{
                try{
                    if(disposed || !SameWindow(WindowFromPoint(point)))return false;
                    var item=AutomationElement.FromPoint(new System.Windows.Point(point.X,point.Y));
                    for(int i=0;i<16 && item!=null && !disposed;i++){
                        int handle=item.Current.NativeWindowHandle;
                        if(handle!=0 && !SameWindow(new IntPtr(handle)))break;
                        object value;
                        if(item.TryGetCurrentPattern(ScrollPattern.Pattern,out value)){
                            var state=((ScrollPattern)value).Current;
                            bool across=direction%2==1;
                            if(across?state.HorizontallyScrollable:state.VerticallyScrollable){
                                double percent=across?state.HorizontalScrollPercent:state.VerticalScrollPercent;
                                if(percent>=0 && percent<=100)
                                    return (direction<2?percent==100:percent==0) && SameWindow(WindowFromPoint(point));
                            }
                        }
                        if(handle!=0 && new IntPtr(handle)==root)break;
                        item=TreeWalker.RawViewWalker.GetParent(item);
                    }
                }catch(Exception){ /* A closed or unavailable provider proves nothing. */ }
                return false;
            });
            return false;
        }
    }
}
