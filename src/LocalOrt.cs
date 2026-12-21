using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace DefuSnap
{
    // CPU-only ONNX Runtime. Offsets are the stable OrtApi v20 C ABI,
    // including the status and release functions. No Python or network service.
    internal sealed class LocalOrt : IDisposable
    {
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern IntPtr LoadLibraryEx(string file,IntPtr reserved,uint flags);
        [DllImport("kernel32.dll",ExactSpelling=true)]
        static extern IntPtr GetProcAddress(IntPtr module,string name);
        // ORT_API_CALL is __stdcall on Windows, including every function table
        // entry. On 32-bit Windows the callee, not the caller, pops the stack.
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate IntPtr GetBase();
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate IntPtr GetApi(uint version);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate IntPtr CreateEnv(int level,string name,out IntPtr env);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate IntPtr Status(IntPtr p);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate void Free(IntPtr p);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate IntPtr Create(out IntPtr p);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate IntPtr Option(IntPtr p,int val);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate IntPtr Open(IntPtr env,[MarshalAs(UnmanagedType.LPWStr)]string path,IntPtr options,out IntPtr session);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate IntPtr Memory(int allocator,int memoryType,out IntPtr info);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate IntPtr Tensor(IntPtr mem,IntPtr data,UIntPtr size,long[] dims,UIntPtr rank,int type,out IntPtr tensor);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate IntPtr Pointer(IntPtr value,out IntPtr ptr);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate IntPtr Eval(IntPtr session,IntPtr options,ref IntPtr inputName,ref IntPtr input,UIntPtr inputCount,ref IntPtr outputName,UIntPtr outputCount,out IntPtr result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate IntPtr Count(IntPtr info,out UIntPtr size);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate IntPtr Shape(IntPtr info,[Out]long[] dims,UIntPtr rank);
        static IntPtr module;
        readonly IntPtr api;
        IntPtr env,detector,reader,memory,x,y;
        readonly Tensor create;
        readonly Eval run;
        readonly Pointer getInfo,getData;
        readonly Count getRank;
        readonly Shape getDims;
        readonly Free freeValue, freeShape;

        T Fn<T>(int index) where T:class
        {
            return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(api,index*IntPtr.Size),typeof(T));
        }
        void Check(IntPtr err)
        {
            if (err==IntPtr.Zero) return;
            string message;
            try {message=Marshal.PtrToStringAnsi(Fn<Status>(2)(err));}
            finally {Fn<Free>(93)(err);}
            throw new InvalidDataException("本地文字识别出错。\r\n"+message);
        }
        readonly string modelFolder;
        internal LocalOrt(string folder)
        {
            OcrWorker.Stage(7);
            if (module==IntPtr.Zero)
                module=LoadLibraryEx(Path.Combine(folder,"onnxruntime.dll"),IntPtr.Zero,0x900);
            if (module==IntPtr.Zero) {
                int error=Marshal.GetLastWin32Error();
                string arch=Environment.Is64BitProcess?"x64":"x86";
                throw new Win32Exception(error,"无法加载本地文字识别组件（错误 "+error+"）。请检查 Microsoft Visual C++ v14 运行库（"+arch+"）。");
            }
            OcrWorker.Stage(8);
            IntPtr entry=GetProcAddress(module,"OrtGetApiBase");
            if(entry==IntPtr.Zero)throw new EntryPointNotFoundException("识别引擎缺少 OrtGetApiBase 接口，请重新获取安装包。");
            IntPtr table=((GetBase)Marshal.GetDelegateForFunctionPointer(entry,typeof(GetBase)))();
            if(table==IntPtr.Zero)throw new InvalidOperationException("本地识别引擎无法初始化。");
            api=((GetApi)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table),typeof(GetApi)))(20);
            if(api==IntPtr.Zero) throw new InvalidOperationException("本地识别引擎版本不匹配。");
            create=Fn<Tensor>(49);run=Fn<Eval>(9);getInfo=Fn<Pointer>(65);getData=Fn<Pointer>(51);
            getRank=Fn<Count>(61);getDims=Fn<Shape>(62);freeValue=Fn<Free>(96);freeShape=Fn<Free>(99);
            modelFolder=folder;
            try{
                Check(Fn<CreateEnv>(3)(3,"DefuSnap",out env));
                Check(Fn<Status>(6)(env));
                Check(Fn<Memory>(69)(1,0,out memory));
                x=Marshal.StringToHGlobalAnsi("x");y=Marshal.StringToHGlobalAnsi("fetch_name_0");
            }catch{Dispose();throw;}
        }
        // A short line and a segmented spreadsheet need only the reader. Build
        // the detection session lazily when the page-layout path actually runs.
        IntPtr OpenModel(string name)
        {
            IntPtr opt=IntPtr.Zero;
            try{
                Check(Fn<Create>(10)(out opt));
                int threads=Environment.Is64BitProcess?4:2;
                Check(Fn<Option>(24)(opt,Math.Min(threads, Math.Max(1,Environment.ProcessorCount/2))));
                Check(Fn<Option>(23)(opt,99));
                Check(Fn<Status>(17)(opt)); // variable input sizes
                Check(Fn<Status>(19)(opt));
                IntPtr session;
                Check(Fn<Open>(7)(env,Path.Combine(modelFolder,name),opt,out session));
                return session;
            }finally {if(opt!=IntPtr.Zero)Fn<Free>(100)(opt);}
        }
        // Read the output before releasing the OrtValue. Large CTC outputs stay native.
        internal unsafe delegate void Result(float* values,long[] dims);
        internal unsafe void Run(bool detect,float[] pixels,int width,int height,Result result)
        {
            long[] dims={1,3,height,width};
            if (pixels.Length!=3L*height*width) throw new ArgumentException("输入尺寸有误。");
            if(detect && detector==IntPtr.Zero){OcrWorker.Stage(9);detector=OpenModel("det.onnx");}
            if(!detect && reader==IntPtr.Zero){OcrWorker.Stage(10);reader=OpenModel("rec.onnx");}
            OcrWorker.Stage(detect?11:12);
            IntPtr input=IntPtr.Zero,output=IntPtr.Zero,info=IntPtr.Zero;
            try {
                fixed(float* data=pixels) {
                    Check(create(memory,(IntPtr)data,(UIntPtr)(pixels.Length*4),dims,(UIntPtr)4,1,out input));
                    Check(run(detect?detector:reader,IntPtr.Zero,ref x,ref input,(UIntPtr)1,ref y,(UIntPtr)1,out output));
                }
                Check(getInfo(output,out info));
                UIntPtr rank;Check(getRank(info,out rank));
                if(rank.ToUInt64()!=(detect?4ul:3ul))throw new InvalidDataException("识别结果格式有误。");
                long[] shape=new long[(int)rank.ToUInt32()]; Check(getDims(info,shape,rank));
                IntPtr p; Check(getData(output,out p)); result((float*)p,shape);
            }
            finally {
                if(info!=IntPtr.Zero)freeShape(info);
                if(output!=IntPtr.Zero)freeValue(output);
                if(input!=IntPtr.Zero)freeValue(input);
            }
        }
        public void Dispose()
        {
            if(x!=IntPtr.Zero){Marshal.FreeHGlobal(x);x=IntPtr.Zero;}
            if(y!=IntPtr.Zero){Marshal.FreeHGlobal(y);y=IntPtr.Zero;}
            if(reader!=IntPtr.Zero){Fn<Free>(95)(reader);reader=IntPtr.Zero;}
            if(detector!=IntPtr.Zero){Fn<Free>(95)(detector);detector=IntPtr.Zero;}
            if(memory!=IntPtr.Zero){Fn<Free>(94)(memory);memory=IntPtr.Zero;}
            if(env!=IntPtr.Zero){Fn<Free>(92)(env);env=IntPtr.Zero;}
        }
    }
}
