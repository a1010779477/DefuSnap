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
        const int IdleMs=5000;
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

        internal static string Recognize(Bitmap image,CancellationToken token){
            token.ThrowIfCancellationRequested();
            if((long)image.Width*image.Height>MaxPixels)return TextEngine.Recognize(image,token);
            lock(Gate){
                token.ThrowIfCancellationRequested();
                try{Start();}
                catch(Exception ex){
                    // Restricted desktops may disallow child processes.
                    Stop();AppLog.Fault("启动独立识别组件，改用进程内识别",ex);
                    return TextEngine.Recognize(image,token);
                }
                Process child=worker;
                try{
                    using(token.Register(delegate{
                        try{if(!child.HasExited)child.Kill();}catch{}
                    })){
                        writer.Write(image.Width);writer.Write(image.Height);
                        Transfer(writer.BaseStream,image,true);
                        writer.Flush();
                        bool success=reader.ReadBoolean();
                        string value=reader.ReadString();
                        token.ThrowIfCancellationRequested();
                        if(!success)throw new InvalidDataException(value);
                        clock.Restart();idle.Change(IdleMs,Timeout.Infinite);
                        return value;
                    }
                }catch{
                    Stop();token.ThrowIfCancellationRequested();throw;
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
                if(!Console.IsInputRedirected || !Console.IsOutputRedirected)return;
                using(var input=new BinaryReader(Console.OpenStandardInput()))
                using(var output=new BinaryWriter(Console.OpenStandardOutput())){
                    for(;;){
                        int width=input.ReadInt32(),height=input.ReadInt32();
                        if(width<=0 || height<=0 || width>65535 || height>65535 || (long)width*height>MaxPixels)return;
                        using(var picture=new Bitmap(width,height,PixelFormat.Format32bppArgb)){
                            Transfer(input.BaseStream,picture,false);
                            string result;
                            try{result=TextEngine.Recognize(picture,CancellationToken.None);}
                            catch(Exception ex){output.Write(false);output.Write(ex.Message);output.Flush();return;}
                            output.Write(true);output.Write(result);output.Flush();
                        }
                    }
                }
            }catch(IOException){ /* Parent closed or cancelled the request. */ }
            catch(Exception){ /* The parent detects a broken pipe and logs the failure. */ }
        }
    }
}
