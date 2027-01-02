using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace DefuSnap
{
    // The same executable serves a single parent on its two inherited pipes.
    // Only the selected bitmap crosses the pipe. No file, socket or clipboard.
    internal static class OcrWorker
    {
        internal const string Switch="--local-ocr-pipe";
        const int IdleMs=180000;
        const int MaxPixels=64000000;
        static readonly object Gate=new object();
        static readonly Stopwatch clock=new Stopwatch();
        static readonly Timer idle=new Timer(Release,null,Timeout.Infinite,Timeout.Infinite);
        static Process worker;
        static BinaryReader reader;
        static BinaryWriter writer;

        static void Stop(){
            var child=worker;
            worker=null;reader=null;writer=null;
            if(child==null)return;
            try{child.StandardInput.Close();}catch{}
            try{child.StandardOutput.Close();}catch{}
            child.Dispose();
        }
        static void Release(object state){
            lock(Gate){
                if(worker==null)return;
                long remaining=IdleMs-clock.ElapsedMilliseconds;
                if(remaining>0){idle.Change((int)remaining,Timeout.Infinite);return;}
                Stop();
            }
            IdleMemory.ReleaseArrays();
        }
        static void Start(){
            if(worker!=null && !worker.HasExited)return;
            Stop();
            var info=new ProcessStartInfo(typeof(OcrWorker).Assembly.Location,Switch){
                CreateNoWindow=true,UseShellExecute=false,
                RedirectStandardInput=true,RedirectStandardOutput=true
            };
            worker=Process.Start(info);
            writer=new BinaryWriter(worker.StandardInput.BaseStream,Encoding.UTF8,true);
            reader=new BinaryReader(worker.StandardOutput.BaseStream,Encoding.UTF8,true);
        }

        // Result frames begin with 1 (success) or 0 (safe error details).
        // Other bytes are bounded, fixed stage IDs. If the native engine exits
        // abruptly, the parent still has the last phase it entered.
        [ThreadStatic] static BinaryWriter progress;
        [ThreadStatic] static int seen,lastStage;
        [ThreadStatic] static long heartbeat;
        internal static void Stage(int id){
            if(progress==null || id<2 || id>=OcrTrace.Names.Length)return;
            long now=Stopwatch.GetTimestamp();
            int flag=1<<id;
            // A table can call Decode hundreds of times. No per-cell IPC.
            bool sameModel=(id==6 && lastStage==12) || (id==5 && lastStage==11);
            if((seen&flag)!=0 && (id==lastStage || sameModel) && now-heartbeat<Stopwatch.Frequency*3)return;
            seen|=flag;
            lastStage=id;
            heartbeat=now;
            progress.Write((byte)id);
            progress.Flush();
        }
        static void Terminate(Process child){
            try{if(!child.HasExited)child.Kill();}catch{}
        }

        internal static string Recognize(Bitmap image,CancellationToken token){
            return RecognizeWithLayout(image,token,null);
        }
        internal static string RecognizeRepairLine(Bitmap image,CancellationToken token){
            return RecognizeWithLayout(image,token,null,true);
        }
        internal static string RecognizeWithLayout(Bitmap image,CancellationToken token,OcrLayout layout,bool repairLine=false){
            token.ThrowIfCancellationRequested();
            if(image==null)throw new ArgumentNullException("image");
            var trace=new OcrTrace(image.Size);
            lock(Gate){
                token.ThrowIfCancellationRequested();
                trace.Begin(worker!=null && !worker.HasExited);
                bool local=(long)image.Width*image.Height>MaxPixels || image.Width>65535 || image.Height>65535;
                try{
                    if(!local)Start();
                }catch(Exception ex){
                    // Only use the in-process fallback for startup restrictions.
                    // Never retry a crashed native library in the host process.
                    Stop();AppLog.Fault("启动独立识别组件，改用进程内识别",ex);
                    local=true;
                }
                if(local){
                    try {
                        string text=TextEngine.Recognize(image,token,layout,repairLine);
                        trace.Finish("进程内完成",null,null);
                        return text;
                    }catch(Exception ex){
                        trace.Finish(token.IsCancellationRequested?"进程内已取消":"进程内失败",null,null);
                        token.ThrowIfCancellationRequested();
                        throw new InvalidOperationException("本地识别未完成。请重试或导出运行日志。",ex);
                    }
                }
                Process child=worker;
                trace.Child(child);
                bool timedOut=false,reported=false;
                int nativeCode=0;
                string detail=null;
                try{
                    // Only a stalled request times out. The 5 s idle timer is
                    // armed separately, after a complete result has arrived.
                    using(var limit=new CancellationTokenSource(OcrTrace.StallMs))
                    using(token.Register(delegate{Terminate(child);}))
                    using(limit.Token.Register(delegate{Volatile.Write(ref timedOut,true);Terminate(child);})){
                        writer.Write(image.Width);writer.Write(image.Height);
                        writer.Write((byte)(layout!=null?1:repairLine?2:0));
                        Transfer(writer.BaseStream,image,true);
                        writer.Flush();
                        for(;;){
                            byte code=reader.ReadByte();
                            if(code>=2){
                                if(code>=OcrTrace.Names.Length)throw new InvalidDataException();
                                trace.Step(code);
                                limit.CancelAfter(OcrTrace.StallMs);
                                continue;
                            }
                            if(code==0){
                                nativeCode=reader.ReadInt32();
                                detail=reader.ReadString();
                                reported=true;
                                throw new InvalidDataException();
                            }
                            string value=reader.ReadString();
                            if(layout!=null)layout.Read(reader,value.Length,image.Size);
                            token.ThrowIfCancellationRequested();
                            trace.Finish("完成",null,null);
                            clock.Restart();idle.Change(IdleMs,Timeout.Infinite);
                            return value;
                        }
                    }
                }catch(Exception ex){
                    bool aborted=token.IsCancellationRequested;
                    int? exit=null;
                    try {
                        child.StandardInput.Close();
                        if(child.WaitForExit(aborted?70:600))exit=child.ExitCode;
                        else Terminate(child);
                    }catch{}
                    Stop();
                    if(aborted){
                        trace.Finish("已取消",exit,null);
                        token.ThrowIfCancellationRequested();
                    }
                    trace.Finish(timedOut?"无进度超时":reported?"组件报告异常":"通信中断",exit,detail);
                    throw new InvalidOperationException(trace.Hint(exit,nativeCode,timedOut,reported),ex);
                }
            }
        }

        // A single scan line or strip, even for a very long screenshot. Convert
        // both orientations and opaque RGB bitmaps to straight ARGB at the edge.
        static void Transfer(Stream pipe,Bitmap image,bool send){
            int row=checked(image.Width*4);
            int rows=Math.Max(1,65536/row);
            byte[] buffer=new byte[rows*row];
            var rect=new Rectangle(Point.Empty,image.Size);
            var bits=image.LockBits(rect,send?ImageLockMode.ReadOnly:ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            try{
                for(int y=0;y<image.Height;){
                    int n=bits.Stride==row?Math.Min(rows,image.Height-y):1;
                    int size=n*row;
                    var ptr=IntPtr.Add(bits.Scan0,y*bits.Stride);
                    if(send){
                        Marshal.Copy(ptr,buffer,0,size);pipe.Write(buffer,0,size);
                    }else{
                        for(int pos=0;pos<size;){
                            int count=pipe.Read(buffer,pos,size-pos);
                            if(count<=0)throw new EndOfStreamException();
                            pos+=count;
                        }
                        Marshal.Copy(buffer,0,ptr,size);
                    }
                    y+=n;
                }
            }finally{image.UnlockBits(bits);}
        }

        internal static void Serve(){
            try{
                if(!Console.IsInputRedirected || !Console.IsOutputRedirected){Environment.ExitCode=10;return;}
                using(var input=new BinaryReader(Console.OpenStandardInput()))
                using(var output=new BinaryWriter(Console.OpenStandardOutput())){
                    for(;;){
                        int width;
                        try{width=input.ReadInt32();}
                        catch(EndOfStreamException){return;} // Ordinary idle shutdown.
                        bool sending=false;
                        try{
                            int height=input.ReadInt32();
                            if(width<=0 || height<=0 || width>65535 || height>65535 || (long)width*height>MaxPixels)
                                throw new InvalidDataException();
                            byte mode=input.ReadByte();
                            if(mode>2)throw new InvalidDataException();
                            var layout=mode==1?new OcrLayout():null;
                            seen=0;progress=output;
                            Stage(2);
                            using(var picture=new Bitmap(width,height,PixelFormat.Format32bppArgb)){
                                Transfer(input.BaseStream,picture,false);
                                string result=TextEngine.Recognize(picture,CancellationToken.None,layout,mode==2);
                                Stage(13);
                                sending=true;
                                output.Write((byte)1);output.Write(result);
                                if(layout!=null)layout.Write(output);
                                output.Flush();
                            }
                        }catch(Exception ex){
                            Environment.ExitCode=11;
                            if(!sending){
                                var native=ex as System.ComponentModel.Win32Exception;
                                output.Write((byte)0);
                                output.Write(native==null?0:native.NativeErrorCode);
                                // The diagnostic omits message, arguments and file locations.
                                output.Write(AppLog.Cause(ex));output.Flush();
                            }
                            return;
                        }finally{progress=null;}
                    }
                }
            }catch(IOException){Environment.ExitCode=12;}
            catch(Exception){Environment.ExitCode=13;}
        }
    }
}
