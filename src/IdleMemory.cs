using System;
using System.Threading;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DefuSnap
{
    internal static class IdleMemory
    {
        static int collecting;
        static long lastReturn;
        [DllImport("psapi.dll")]static extern bool EmptyWorkingSet(IntPtr process);
        internal static void AfterUse(bool background){
            ReleaseArrays();
            if(!background)return;
            // A one-shot hint after a transition to the tray, never a hard
            // working-set cap or an idle polling loop. Windows may page hot
            // code back in immediately. Avoid churning pages on repeated shots.
            long now=Stopwatch.GetTimestamp();
            long previous=Interlocked.Read(ref lastReturn);
            if(previous!=0 && now-previous<60L*Stopwatch.Frequency)return;
            try{
                using(var p=Process.GetCurrentProcess()){
                    if(p.WorkingSet64>48L*1024*1024 && EmptyWorkingSet(p.Handle))
                        Interlocked.Exchange(ref lastReturn,now);
                }
            }catch{ /* Optional hint only. */ }
        }
        // Run only once after a burst of bitmap encoding or tensor work.
        // Do not collect on a timer while the user is working or on each frame.
        internal static void ReleaseArrays(){
            if(GC.GetTotalMemory(false)<5*1024*1024 || Interlocked.Exchange(ref collecting,1)!=0)return;
            try{
                GC.Collect(GC.MaxGeneration,GCCollectionMode.Forced,true);
            }finally{Interlocked.Exchange(ref collecting,0);}
        }
    }
}
