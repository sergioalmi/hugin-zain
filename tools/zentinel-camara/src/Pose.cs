// Deteccion de personas + esqueleto (YOLOv8-pose) con ONNX Runtime via su API en C (sin paquetes .NET).
// Indices de funciones de OrtApi sacados de onnxruntime_c_api.h (ORT_API_VERSION 32).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;

class Person
{
    public RectangleF Box;
    public float Score;
    public int Id;   // numero de seguimiento (lo pone PeopleTracker cuando las acciones estan activas; 0 = sin seguir)
    public PointF[] Kp = new PointF[17];
    public float[] KpScore = new float[17];
}

static class Pose
{
    // ---------------------------------------------------------------- ONNX Runtime (API C)
    // 24 = version minima comun entre el onnxruntime de CPU (1.32) y el de DirectML (1.24); los indices son iguales
    const uint ORT_API_VERSION = 24;
    const int I_SetExecutionMode = 13, I_DisableMemPattern = 17;
    const int I_GetErrorMessage = 2, I_CreateEnv = 3, I_CreateSession = 7, I_Run = 9, I_CreateSessionOptions = 10,
              I_SetGraphOpt = 23, I_SetIntraOpThreads = 24, I_GetInputName = 36, I_GetOutputName = 37,
              I_CreateTensorWithData = 49, I_GetTensorMutableData = 51, I_GetDimensionsCount = 61, I_GetDimensions = 62,
              I_GetTensorTypeAndShape = 65, I_CreateCpuMemoryInfo = 69, I_GetAllocator = 78,
              I_ReleaseStatus = 93, I_ReleaseValue = 96, I_ReleaseTypeShape = 99;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibrary(string path);
    [DllImport("onnxruntime.dll")] static extern IntPtr OrtGetApiBase();
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr mod, string name);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr AppendDmlFn(IntPtr opts, int device);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr OptsOnlyFn(IntPtr opts);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr GetApiFn(uint v);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr ErrMsgFn(IntPtr status);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void ReleaseFn(IntPtr p);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr CreateEnvFn(int level, [MarshalAs(UnmanagedType.LPStr)] string id, out IntPtr env);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr CreateOptsFn(out IntPtr opts);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr SetIntFn(IntPtr opts, int v);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr CreateSessionFn(IntPtr env, [MarshalAs(UnmanagedType.LPWStr)] string path, IntPtr opts, out IntPtr session);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr GetAllocFn(out IntPtr alloc);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr GetNameFn(IntPtr session, UIntPtr idx, IntPtr alloc, out IntPtr name);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr CpuInfoFn(int allocType, int memType, out IntPtr info);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr TensorFn(IntPtr info, IntPtr data, UIntPtr bytes, long[] shape, UIntPtr shapeLen, int type, out IntPtr value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr RunFn(IntPtr session, IntPtr runOpts, IntPtr[] inNames, IntPtr[] inputs, UIntPtr inLen, IntPtr[] outNames, UIntPtr outLen, IntPtr[] outputs);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr GetDataFn(IntPtr value, out IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr TypeShapeFn(IntPtr value, out IntPtr info);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr DimCountFn(IntPtr info, out UIntPtr n);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr DimsFn(IntPtr info, long[] dims, UIntPtr n);

    static IntPtr api, env, session, memInfo, inName, outName;
    static ErrMsgFn errMsg; static ReleaseFn releaseStatus, releaseValue, releaseTypeShape;
    static RunFn run; static TensorFn tensor; static GetDataFn getData; static TypeShapeFn typeShape; static DimCountFn dimCount; static DimsFn dims;

    public static bool Ready { get; private set; }
    // 4 hilos: medido con 1920x1080, tarda lo mismo que con 6 (43 ms frente a 42) y gasta un 25% menos de CPU;
    // con 8 va peor (52 ms). Las dos camaras se turnan, asi que sobran nucleos para el video y las caras.
    public static int Threads = 4;
    public static string ModelFile = "yolov8n-pose.onnx";
    // Grafica (DirectML) desactivada: en la Intel UHD 770 iba mas lenta (46 ms) que la CPU con 6 hilos (26 ms).
    // Para probar otra grafica: poner onnxruntime.dll (DirectML) y DirectML.dll en ia\dml y activar esto.
    public static bool UseGpu = false;
    public static string Device = "CPU";       // lo que se esta usando de verdad
    static readonly object runLock = new object();
    public static string Error = "";
    public const int Size = 640;

    static T Fn<T>(int index) where T : class
    {
        IntPtr p = Marshal.ReadIntPtr(api, index * IntPtr.Size);
        return Marshal.GetDelegateForFunctionPointer(p, typeof(T)) as T;
    }

    static void Check(IntPtr status)
    {
        if (status == IntPtr.Zero) return;
        string msg = Marshal.PtrToStringAnsi(errMsg(status));
        releaseStatus(status);
        throw new Exception(msg);
    }

    public static bool Init(string dir)
    {
        try
        {
            string model = Path.Combine(dir, ModelFile);
            if (!File.Exists(model)) { Error = "Falta ia\\" + ModelFile; return false; }
            string dml = Path.Combine(dir, "dml");
            bool gpuLib = UseGpu && File.Exists(Path.Combine(dml, "onnxruntime.dll")) && File.Exists(Path.Combine(dml, "DirectML.dll"));
            IntPtr ortMod;
            if (gpuLib)
            {
                LoadLibrary(Path.Combine(dml, "DirectML.dll"));
                ortMod = LoadLibrary(Path.Combine(dml, "onnxruntime.dll"));
            }
            else ortMod = LoadLibrary(Path.Combine(dir, "onnxruntime.dll"));
            if (ortMod == IntPtr.Zero) { Error = "No se pudo cargar onnxruntime.dll"; return false; }

            IntPtr baseP = OrtGetApiBase();
            var getApi = (GetApiFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(baseP, 0), typeof(GetApiFn));
            api = getApi(ORT_API_VERSION);
            if (api == IntPtr.Zero) { Error = "Versión de onnxruntime.dll incompatible"; return false; }

            errMsg = Fn<ErrMsgFn>(I_GetErrorMessage);
            releaseStatus = Fn<ReleaseFn>(I_ReleaseStatus);
            releaseValue = Fn<ReleaseFn>(I_ReleaseValue);
            releaseTypeShape = Fn<ReleaseFn>(I_ReleaseTypeShape);
            run = Fn<RunFn>(I_Run); tensor = Fn<TensorFn>(I_CreateTensorWithData); getData = Fn<GetDataFn>(I_GetTensorMutableData);
            typeShape = Fn<TypeShapeFn>(I_GetTensorTypeAndShape); dimCount = Fn<DimCountFn>(I_GetDimensionsCount); dims = Fn<DimsFn>(I_GetDimensions);

            Check(Fn<CreateEnvFn>(I_CreateEnv)(3 /*ERROR*/, "camaras", out env));
            IntPtr opts;
            Check(Fn<CreateOptsFn>(I_CreateSessionOptions)(out opts));
            Check(Fn<SetIntFn>(I_SetIntraOpThreads)(opts, Threads));
            Check(Fn<SetIntFn>(I_SetGraphOpt)(opts, 99 /*ORT_ENABLE_ALL*/));
            OrtNet.NoSpinning(api, opts);   // hilos dormidos entre calculos (ver Onnx.cs)
            Device = "CPU";
            if (gpuLib)
            {
                try
                {
                    IntPtr p = GetProcAddress(ortMod, "OrtSessionOptionsAppendExecutionProvider_DML");
                    if (p != IntPtr.Zero)
                    {
                        Check(Fn<OptsOnlyFn>(I_DisableMemPattern)(opts));
                        Check(Fn<SetIntFn>(I_SetExecutionMode)(opts, 0 /*secuencial*/));
                        Check(((AppendDmlFn)Marshal.GetDelegateForFunctionPointer(p, typeof(AppendDmlFn)))(opts, 0));
                        Device = "GPU";
                    }
                }
                catch { Device = "CPU"; }
            }
            try { Check(Fn<CreateSessionFn>(I_CreateSession)(env, model, opts, out session)); }
            catch
            {
                if (Device != "GPU") throw;
                // la grafica fallo al crear la sesion: repetir solo con CPU
                Device = "CPU";
                Check(Fn<CreateOptsFn>(I_CreateSessionOptions)(out opts));
                Check(Fn<SetIntFn>(I_SetIntraOpThreads)(opts, Threads));
                Check(Fn<SetIntFn>(I_SetGraphOpt)(opts, 99));
                OrtNet.NoSpinning(api, opts);
                Check(Fn<CreateSessionFn>(I_CreateSession)(env, model, opts, out session));
            }

            IntPtr alloc;
            Check(Fn<GetAllocFn>(I_GetAllocator)(out alloc));
            Check(Fn<GetNameFn>(I_GetInputName)(session, UIntPtr.Zero, alloc, out inName));
            Check(Fn<GetNameFn>(I_GetOutputName)(session, UIntPtr.Zero, alloc, out outName));
            Check(Fn<CpuInfoFn>(I_CreateCpuMemoryInfo)(1 /*arena*/, 0 /*default*/, out memInfo));
            Ready = true;
            return true;
        }
        catch (Exception ex) { Error = ex.Message; return false; }
    }

    // ---------------------------------------------------------------- inferencia
    // frame: BGR24 sin relleno (w*h*3). Devuelve personas en coordenadas del fotograma.
    public static List<Person> Detect(byte[] frame, int w, int h, float[] input, float minScore)
    {
        int ms; return Detect(frame, w, h, input, minScore, out ms);
    }

    // ms = tiempo de calculo de esta deteccion, sin contar la espera a que termine la otra camara
    public static List<Person> Detect(byte[] frame, int w, int h, float[] input, float minScore, out int ms)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        long waited = 0;
        ms = 0;
        var result = new List<Person>();
        if (!Ready) return result;

        // letterbox a 640x640, RGB, 0..1, NCHW
        float scale = Math.Min((float)Size / w, (float)Size / h);
        int nw = (int)Math.Round(w * scale), nh = (int)Math.Round(h * scale);
        int padX = (Size - nw) / 2, padY = (Size - nh) / 2;
        const int plane = Size * Size;
        const float pad = 114f / 255f;
        for (int i = 0; i < plane * 3; i++) input[i] = pad;
        float inv = 1f / 255f;
        for (int y = 0; y < nh; y++)
        {
            int sy = Math.Min(h - 1, (int)(y / scale));
            int srow = sy * w * 3;
            int drow = (y + padY) * Size + padX;
            for (int x = 0; x < nw; x++)
            {
                int s = srow + Math.Min(w - 1, (int)(x / scale)) * 3;
                int d = drow + x;
                input[d] = frame[s + 2] * inv;              // R
                input[plane + d] = frame[s + 1] * inv;      // G
                input[2 * plane + d] = frame[s] * inv;      // B
            }
        }

        IntPtr inVal = IntPtr.Zero; var outs = new IntPtr[1];
        var hIn = GCHandle.Alloc(input, GCHandleType.Pinned);
        try
        {
            Check(tensor(memInfo, hIn.AddrOfPinnedObject(), (UIntPtr)(input.Length * 4), new long[] { 1, 3, Size, Size }, (UIntPtr)4, 1 /*float*/, out inVal));
            // una inferencia cada vez: con 2 camaras a la vez los hilos se pisan y todo va mas lento
            long t0 = sw.ElapsedMilliseconds;
            lock (runLock)
            {
                waited = sw.ElapsedMilliseconds - t0;
                Check(run(session, IntPtr.Zero, new IntPtr[] { inName }, new IntPtr[] { inVal }, (UIntPtr)1, new IntPtr[] { outName }, (UIntPtr)1, outs));
            }

            IntPtr info;
            Check(typeShape(outs[0], out info));
            UIntPtr nd; Check(dimCount(info, out nd));
            var shape = new long[(int)nd];
            Check(dims(info, shape, nd));
            releaseTypeShape(info);
            if (shape.Length != 3 || shape[1] != 56) throw new Exception("Salida del modelo inesperada");
            int n = (int)shape[2];

            IntPtr data; Check(getData(outs[0], out data));
            var o = new float[56 * n];
            Marshal.Copy(data, o, 0, o.Length);

            var cands = new List<Person>();
            for (int i = 0; i < n; i++)
            {
                float sc = o[4 * n + i];
                if (sc < minScore) continue;
                float cx = o[i], cy = o[n + i], bw = o[2 * n + i], bh = o[3 * n + i];
                var p = new Person { Score = sc };
                p.Box = new RectangleF((cx - bw / 2 - padX) / scale, (cy - bh / 2 - padY) / scale, bw / scale, bh / scale);
                for (int k = 0; k < 17; k++)
                {
                    p.Kp[k] = new PointF((o[(5 + k * 3) * n + i] - padX) / scale, (o[(6 + k * 3) * n + i] - padY) / scale);
                    p.KpScore[k] = o[(7 + k * 3) * n + i];
                }
                cands.Add(p);
            }
            // NMS
            cands.Sort(delegate(Person a, Person b) { return b.Score.CompareTo(a.Score); });
            foreach (var c in cands)
            {
                bool keep = true;
                foreach (var r in result) if (IoU(c.Box, r.Box) > 0.5f) { keep = false; break; }
                if (keep) result.Add(c);
                if (result.Count >= 30) break;
            }
        }
        finally
        {
            if (inVal != IntPtr.Zero) releaseValue(inVal);
            if (outs[0] != IntPtr.Zero) releaseValue(outs[0]);
            hIn.Free();
        }
        ms = (int)(sw.ElapsedMilliseconds - waited);
        return result;
    }

    static float IoU(RectangleF a, RectangleF b)
    {
        var i = RectangleF.Intersect(a, b);
        if (i.IsEmpty) return 0;
        float inter = i.Width * i.Height;
        return inter / (a.Width * a.Height + b.Width * b.Height - inter);
    }

    // ---------------------------------------------------------------- dibujo
    static readonly int[,] Bones = {
        {5,6},{5,7},{7,9},{6,8},{8,10},{5,11},{6,12},{11,12},{11,13},{13,15},{12,14},{14,16},
        {0,1},{0,2},{1,3},{2,4},{3,5},{4,6} };

    // s = factor de escala de coordenadas del fotograma a la imagen de destino; outWidth = ancho de destino
    public static void Draw(Graphics g, List<Person> people, float s, int outWidth)
    {
        if (people == null || people.Count == 0) return;
        float k = Math.Max(1f, outWidth / 1280f);
        var scaled = new List<Person>();
        foreach (var p0 in people)
        {
            var q = new Person { Score = p0.Score, Id = p0.Id, KpScore = p0.KpScore,
                Box = new RectangleF(p0.Box.X * s, p0.Box.Y * s, p0.Box.Width * s, p0.Box.Height * s) };
            for (int j = 0; j < 17; j++) q.Kp[j] = new PointF(p0.Kp[j].X * s, p0.Kp[j].Y * s);
            scaled.Add(q);
        }
        people = scaled;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        // objetivo: recuadro fino cian con las escuadras de la marca en dos esquinas (halo oscuro para suelos claros),
        // placa "01 PERSONA 92%" encima y esqueleto blanco translucido
        using (var halo = new Pen(Color.FromArgb(90, 0, 0, 0), 3 * k))
        using (var box = new Pen(Color.FromArgb(130, Theme.Accent), 1f * k))
        using (var corner = new Pen(Theme.Accent, 2 * k))
        using (var bone = new Pen(Color.FromArgb(170, 255, 255, 255), 1.75f * k))
        using (var dot = new SolidBrush(Color.FromArgb(220, 255, 255, 255)))
        {
            bone.StartCap = bone.EndCap = LineCap.Round;
            foreach (var p in people)
            {
                float cl = Math.Max(14 * k, Math.Min(32 * k, Math.Min(p.Box.Width, p.Box.Height) * 0.2f));
                g.DrawRectangle(halo, p.Box.X, p.Box.Y, p.Box.Width, p.Box.Height);
                g.DrawRectangle(box, p.Box.X, p.Box.Y, p.Box.Width, p.Box.Height);
                Hud.Brackets(g, corner, p.Box, cl);
                Hud.Plate(g, p.Box.X, p.Box.Y - 3 * k, k, true, p.Id > 0 ? p.Id.ToString("00") : null, "Persona", Theme.Text,
                    (int)(p.Score * 100) + "%", Theme.AccentHi);
                for (int b = 0; b < Bones.GetLength(0); b++)
                {
                    int a = Bones[b, 0], c = Bones[b, 1];
                    if (p.KpScore[a] < 0.5f || p.KpScore[c] < 0.5f) continue;
                    g.DrawLine(bone, p.Kp[a], p.Kp[c]);
                }
                float r = 2.5f * k;
                for (int j = 0; j < 17; j++)
                    if (p.KpScore[j] >= 0.5f) g.FillEllipse(dot, p.Kp[j].X - r, p.Kp[j].Y - r, 2 * r, 2 * r);
            }
        }
    }
}
