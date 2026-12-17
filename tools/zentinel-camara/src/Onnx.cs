// Envoltorio generico de ONNX Runtime (API C) para modelos con varias salidas (caras).
// Mismos indices de OrtApi que Pose.cs (onnxruntime_c_api.h).
using System;
using System.IO;
using System.Runtime.InteropServices;

class OrtNet
{
    const uint ORT_API_VERSION = 24;
    const int I_GetErrorMessage = 2, I_CreateEnv = 3, I_CreateSession = 7, I_Run = 9, I_CreateSessionOptions = 10,
              I_SetGraphOpt = 23, I_SetIntraOpThreads = 24, I_GetInputCount = 30, I_GetOutputCount = 31,
              I_GetInputTypeInfo = 33, I_GetOutputTypeInfo = 34, I_GetInputName = 36, I_GetOutputName = 37,
              I_CreateTensorWithData = 49, I_GetTensorMutableData = 51, I_CastTypeInfoToTensorInfo = 55,
              I_GetDimensionsCount = 61, I_GetDimensions = 62, I_GetTensorTypeAndShape = 65, I_CreateCpuMemoryInfo = 69,
              I_GetAllocator = 78, I_ReleaseStatus = 93, I_ReleaseValue = 96, I_ReleaseTypeInfo = 98, I_ReleaseTypeShape = 99;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibrary(string path);
    [DllImport("onnxruntime.dll")] static extern IntPtr OrtGetApiBase();

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr GetApiFn(uint v);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr ErrMsgFn(IntPtr status);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void ReleaseFn(IntPtr p);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr CreateEnvFn(int level, [MarshalAs(UnmanagedType.LPStr)] string id, out IntPtr env);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr CreateOptsFn(out IntPtr opts);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr SetIntFn(IntPtr opts, int v);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr CreateSessionFn(IntPtr env, [MarshalAs(UnmanagedType.LPWStr)] string path, IntPtr opts, out IntPtr session);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr GetAllocFn(out IntPtr alloc);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr CountFn(IntPtr session, out UIntPtr n);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr GetNameFn(IntPtr session, UIntPtr idx, IntPtr alloc, out IntPtr name);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr TypeInfoFn(IntPtr session, UIntPtr idx, out IntPtr info);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr CastFn(IntPtr typeInfo, out IntPtr tensorInfo);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr CpuInfoFn(int allocType, int memType, out IntPtr info);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr TensorFn(IntPtr info, IntPtr data, UIntPtr bytes, long[] shape, UIntPtr shapeLen, int type, out IntPtr value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr RunFn(IntPtr session, IntPtr runOpts, IntPtr[] inNames, IntPtr[] inputs, UIntPtr inLen, IntPtr[] outNames, UIntPtr outLen, IntPtr[] outputs);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr GetDataFn(IntPtr value, out IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr TypeShapeFn(IntPtr value, out IntPtr info);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr DimCountFn(IntPtr info, out UIntPtr n);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr DimsFn(IntPtr info, long[] dims, UIntPtr n);

    static IntPtr api, env, memInfo, alloc;
    static ErrMsgFn errMsg; static ReleaseFn releaseStatus, releaseValue, releaseTypeShape, releaseTypeInfo;
    static RunFn run; static TensorFn tensor; static GetDataFn getData; static TypeShapeFn typeShape; static DimCountFn dimCount; static DimsFn dims;
    static readonly object initLock = new object();

    static T Fn<T>(int index) where T : class
    {
        return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(api, index * IntPtr.Size), typeof(T)) as T;
    }

    static void Check(IntPtr status)
    {
        if (status == IntPtr.Zero) return;
        string msg = Marshal.PtrToStringAnsi(errMsg(status));
        releaseStatus(status);
        throw new Exception(msg);
    }

    static void InitApi(string dir)
    {
        lock (initLock)
        {
            if (api != IntPtr.Zero) return;
            // si Pose.cs ya cargo onnxruntime.dll, LoadLibrary devuelve el mismo modulo
            if (LoadLibrary(Path.Combine(dir, "onnxruntime.dll")) == IntPtr.Zero) throw new Exception("No se pudo cargar onnxruntime.dll");
            IntPtr baseP = OrtGetApiBase();
            var getApi = (GetApiFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(baseP, 0), typeof(GetApiFn));
            IntPtr a = getApi(ORT_API_VERSION);
            if (a == IntPtr.Zero) throw new Exception("Versión de onnxruntime.dll incompatible");
            api = a;
            errMsg = Fn<ErrMsgFn>(I_GetErrorMessage);
            releaseStatus = Fn<ReleaseFn>(I_ReleaseStatus);
            releaseValue = Fn<ReleaseFn>(I_ReleaseValue);
            releaseTypeShape = Fn<ReleaseFn>(I_ReleaseTypeShape);
            releaseTypeInfo = Fn<ReleaseFn>(I_ReleaseTypeInfo);
            run = Fn<RunFn>(I_Run); tensor = Fn<TensorFn>(I_CreateTensorWithData); getData = Fn<GetDataFn>(I_GetTensorMutableData);
            typeShape = Fn<TypeShapeFn>(I_GetTensorTypeAndShape); dimCount = Fn<DimCountFn>(I_GetDimensionsCount); dims = Fn<DimsFn>(I_GetDimensions);
            // OrtEnv es unico por proceso: si ya existe (Pose) se reutiliza
            Check(Fn<CreateEnvFn>(I_CreateEnv)(3 /*ERROR*/, "camaras", out env));
            Check(Fn<GetAllocFn>(I_GetAllocator)(out alloc));
            Check(Fn<CpuInfoFn>(I_CreateCpuMemoryInfo)(1 /*arena*/, 0 /*default*/, out memInfo));
        }
    }

    // Los hilos de ONNX Runtime, por defecto, se quedan dando vueltas (al 100% de CPU) un rato despues de cada
    // calculo por si llega otro enseguida. Con varias redes y 10 calculos por segundo eso dejaba 5-9 nucleos
    // ocupados sin hacer nada y todo lo demas (video, caras, dron) iba a tirones. Con esto esperan dormidos.
    public static bool Spin = false;   // true solo para comparar en pruebas
    const int I_AddSessionConfigEntry = 130;
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr ConfigFn(IntPtr opts, [MarshalAs(UnmanagedType.LPStr)] string key, [MarshalAs(UnmanagedType.LPStr)] string value);
    public static void NoSpinning(IntPtr ortApi, IntPtr opts)
    {
        if (Spin) return;
        var f = (ConfigFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(ortApi, I_AddSessionConfigEntry * IntPtr.Size), typeof(ConfigFn));
        foreach (string key in new[] { "session.intra_op.allow_spinning", "session.inter_op.allow_spinning" })
        {
            IntPtr st = f(opts, key, "0");
            if (st != IntPtr.Zero) ((ReleaseFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(ortApi, I_ReleaseStatus * IntPtr.Size), typeof(ReleaseFn)))(st);
        }
    }

    static long[] Shape(IntPtr tensorInfo)
    {
        UIntPtr nd; Check(dimCount(tensorInfo, out nd));
        var s = new long[(int)nd];
        if (s.Length > 0) Check(dims(tensorInfo, s, nd));
        return s;
    }

    readonly IntPtr session;
    readonly IntPtr[] inNames, outNames;
    public readonly string[] InputNames, OutputNames;
    public readonly long[][] InputShapes, OutputShapes;   // -1 = dimension dinamica
    readonly object runLock = new object();

    public OrtNet(string iaDir, string modelFile, int threads)
    {
        InitApi(iaDir);
        string model = Path.Combine(iaDir, modelFile);
        if (!File.Exists(model)) throw new Exception("Falta ia\\" + modelFile);
        IntPtr opts;
        Check(Fn<CreateOptsFn>(I_CreateSessionOptions)(out opts));
        Check(Fn<SetIntFn>(I_SetIntraOpThreads)(opts, threads));
        Check(Fn<SetIntFn>(I_SetGraphOpt)(opts, 99 /*ORT_ENABLE_ALL*/));
        NoSpinning(api, opts);
        Check(Fn<CreateSessionFn>(I_CreateSession)(env, model, opts, out session));

        UIntPtr ni, no;
        Check(Fn<CountFn>(I_GetInputCount)(session, out ni));
        Check(Fn<CountFn>(I_GetOutputCount)(session, out no));
        inNames = new IntPtr[(int)ni]; outNames = new IntPtr[(int)no];
        InputNames = new string[inNames.Length]; OutputNames = new string[outNames.Length];
        InputShapes = new long[inNames.Length][]; OutputShapes = new long[outNames.Length][];
        var getIn = Fn<GetNameFn>(I_GetInputName); var getOut = Fn<GetNameFn>(I_GetOutputName);
        var tiIn = Fn<TypeInfoFn>(I_GetInputTypeInfo); var tiOut = Fn<TypeInfoFn>(I_GetOutputTypeInfo);
        var cast = Fn<CastFn>(I_CastTypeInfoToTensorInfo);
        for (int i = 0; i < inNames.Length; i++)
        {
            Check(getIn(session, (UIntPtr)i, alloc, out inNames[i]));
            InputNames[i] = Marshal.PtrToStringAnsi(inNames[i]);
            IntPtr ti, tsi; Check(tiIn(session, (UIntPtr)i, out ti));
            try { Check(cast(ti, out tsi)); InputShapes[i] = Shape(tsi); } finally { releaseTypeInfo(ti); }
        }
        for (int i = 0; i < outNames.Length; i++)
        {
            Check(getOut(session, (UIntPtr)i, alloc, out outNames[i]));
            OutputNames[i] = Marshal.PtrToStringAnsi(outNames[i]);
            IntPtr ti, tsi; Check(tiOut(session, (UIntPtr)i, out ti));
            try { Check(cast(ti, out tsi)); OutputShapes[i] = Shape(tsi); } finally { releaseTypeInfo(ti); }
        }
    }

    public int OutputIndex(string name) { return Array.IndexOf(OutputNames, name); }

    // una sola entrada float; devuelve todas las salidas (float) con su forma real
    public float[][] Run(float[] input, long[] shape, out long[][] shapes)
    {
        var outs = new IntPtr[outNames.Length];
        var result = new float[outNames.Length][];
        shapes = new long[outNames.Length][];
        IntPtr inVal = IntPtr.Zero;
        var h = GCHandle.Alloc(input, GCHandleType.Pinned);
        try
        {
            Check(tensor(memInfo, h.AddrOfPinnedObject(), (UIntPtr)(input.Length * 4), shape, (UIntPtr)shape.Length, 1 /*float*/, out inVal));
            lock (runLock)
                Check(run(session, IntPtr.Zero, new IntPtr[] { inNames[0] }, new IntPtr[] { inVal }, (UIntPtr)1, outNames, (UIntPtr)outNames.Length, outs));
            for (int i = 0; i < outs.Length; i++)
            {
                IntPtr info; Check(typeShape(outs[i], out info));
                long[] s;
                try { s = Shape(info); } finally { releaseTypeShape(info); }
                long n = 1; foreach (long d in s) n *= d;
                IntPtr data; Check(getData(outs[i], out data));
                var o = new float[n];
                if (n > 0) Marshal.Copy(data, o, 0, (int)n);
                result[i] = o; shapes[i] = s;
            }
        }
        finally
        {
            if (inVal != IntPtr.Zero) releaseValue(inVal);
            foreach (var o in outs) if (o != IntPtr.Zero) releaseValue(o);
            h.Free();
        }
        return result;
    }
}
