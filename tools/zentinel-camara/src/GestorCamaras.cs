// Gestor de Camaras - visor ligero para camaras Hikvision/HiWatch.
// Video en directo por RTSP decodificado con FFmpeg (ffmpeg\ffmpeg.exe), eventos via ISAPI.
// Compilar con src\build.bat (usa el compilador de .NET Framework que trae Windows).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

static class App
{
    public static readonly string Dir = Path.GetDirectoryName(Application.ExecutablePath);
    public static string Sub(string name)
    {
        string p = Path.Combine(Dir, name);
        Directory.CreateDirectory(p);
        return p;
    }
    public static string Safe(string s)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s;
    }

    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    // Windows 11 pone en "modo eficiencia" (nucleos lentos, a ratos parado) los programas que cree en segundo plano:
    // la IA se quedaba segundos sin CPU y lo que se veia llegaba con retraso. Esto le dice que no lo haga.
    [StructLayout(LayoutKind.Sequential)] struct THROTTLE { public uint Version, ControlMask, StateMask; }
    [DllImport("kernel32.dll")] static extern bool SetProcessInformation(IntPtr p, int cls, ref THROTTLE info, int size);
    public static void NoThrottle(IntPtr process)
    {
        try
        {
            var t = new THROTTLE { Version = 1, ControlMask = 1 | 4, StateMask = 0 };   // velocidad y temporizador: nunca limitar
            SetProcessInformation(process, 4, ref t, Marshal.SizeOf(typeof(THROTTLE)));
        }
        catch { }
    }

    [STAThread]
    static void Main()
    {
        try { SetProcessDPIAware(); } catch { }
        NoThrottle(Process.GetCurrentProcess().Handle);
        try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.AboveNormal; } catch { }
        ServicePointManager.DefaultConnectionLimit = 50;
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (!File.Exists(FF.Exe))
        {
            MessageBox.Show("No encuentro ffmpeg\\ffmpeg.exe junto al programa:\n" + FF.Exe, "Zentinel Cámara");
            return;
        }
        Pose.Init(Path.Combine(Dir, "ia"));
        if (Pose.Ready) { Faces.Init(Path.Combine(Dir, "ia")); DroneAI.Init(Path.Combine(Dir, "ia")); }
        else { Faces.Error = "Necesita la IA de personas"; DroneAI.Error = Faces.Error; }
        Application.Run(new MainForm());
    }
}

// ---------------------------------------------------------------- FFmpeg + job object (mata los ffmpeg si se cierra la app)
static class FF
{
    public static readonly string Exe = Path.Combine(App.Dir, "ffmpeg", "ffmpeg.exe");

    [StructLayout(LayoutKind.Sequential)]
    struct BASIC { public long a, b; public uint LimitFlags; public UIntPtr c, d; public uint e; public UIntPtr f; public uint g, h; }
    [StructLayout(LayoutKind.Sequential)]
    struct IOC { public ulong a, b, c, d, e, f; }
    [StructLayout(LayoutKind.Sequential)]
    struct EXT { public BASIC Basic; public IOC Io; public UIntPtr a, b, c, d; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string n);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr j, int cls, ref EXT info, int len);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr j, IntPtr p);

    static IntPtr job = IntPtr.Zero;
    static FF()
    {
        try
        {
            job = CreateJobObject(IntPtr.Zero, null);
            var e = new EXT(); e.Basic.LimitFlags = 0x2000; // KILL_ON_JOB_CLOSE
            SetInformationJobObject(job, 9, ref e, Marshal.SizeOf(typeof(EXT)));
        }
        catch { }
    }

    public static Process Start(string args)
    {
        var psi = new ProcessStartInfo(Exe, args)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true
        };
        var p = Process.Start(psi);
        try { if (job != IntPtr.Zero) AssignProcessToJobObject(job, p.Handle); } catch { }
        App.NoThrottle(p.Handle);   // el ffmpeg que decodifica el video tampoco debe ir a medio gas
        try { p.PriorityClass = ProcessPriorityClass.AboveNormal; } catch { }
        return p;
    }

    public static void Kill(Process p)
    {
        if (p == null) return;
        try { if (!p.HasExited) p.Kill(); } catch { }
    }
}

// ---------------------------------------------------------------- reducir un fotograma BGR24 al tamano de la vista
// Antes: copiar el fotograma entero a un Bitmap y reducirlo con GDI+ (lento, y pasaba 6 MB mas por la memoria
// en cada fotograma). Ahora se calcula directamente la imagen pequena leyendo solo los pixeles que hacen falta
// (bilineal, la misma calidad que daba GDI+ en modo Bilinear).
class Scaler
{
    byte[] tmp; int[] xi, xw; int lastW, lastDw;

    public Bitmap Scale(byte[] src, int w, int h, int dw, int dh)
    {
        int row = dw * 3;
        if (tmp == null || tmp.Length != row * dh) tmp = new byte[row * dh];
        if (xi == null || lastW != w || lastDw != dw)
        {
            xi = new int[dw]; xw = new int[dw]; lastW = w; lastDw = dw;
            for (int x = 0; x < dw; x++)
            {
                float fx = (x + 0.5f) * w / dw - 0.5f;
                if (fx < 0) fx = 0;
                int x0 = Math.Min(w - 2, (int)fx);
                xi[x] = x0 * 3; xw[x] = (int)((fx - x0) * 256);
            }
        }
        int srow = w * 3;
        var dst = tmp;
        for (int y = 0; y < dh; y++)
        {
            float fy = (y + 0.5f) * h / dh - 0.5f;
            if (fy < 0) fy = 0;
            int y0 = Math.Min(h - 2, (int)fy);
            int wy = (int)((fy - y0) * 256), wy0 = 256 - wy;
            int r0 = y0 * srow, r1 = r0 + srow, d = y * row;
            for (int x = 0; x < dw; x++)
            {
                int a = r0 + xi[x], b = r1 + xi[x], wx = xw[x], wx0 = 256 - wx;
                dst[d++] = (byte)(((src[a] * wx0 + src[a + 3] * wx) * wy0 + (src[b] * wx0 + src[b + 3] * wx) * wy) >> 16);
                dst[d++] = (byte)(((src[a + 1] * wx0 + src[a + 4] * wx) * wy0 + (src[b + 1] * wx0 + src[b + 4] * wx) * wy) >> 16);
                dst[d++] = (byte)(((src[a + 2] * wx0 + src[a + 5] * wx) * wy0 + (src[b + 2] * wx0 + src[b + 5] * wx) * wy) >> 16);
            }
        }
        var bmp = new Bitmap(dw, dh, PixelFormat.Format24bppRgb);
        var bd = bmp.LockBits(new Rectangle(0, 0, dw, dh), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try
        {
            if (bd.Stride == row) Marshal.Copy(dst, 0, bd.Scan0, dst.Length);
            else for (int y = 0; y < dh; y++) Marshal.Copy(dst, y * row, IntPtr.Add(bd.Scan0, y * bd.Stride), row);
        }
        finally { bmp.UnlockBits(bd); }
        return bmp;
    }
}

// ---------------------------------------------------------------- datos
class Cam
{
    public string Name = "Camara";
    public string Ip = "";
    public int Port = 80;
    public string Channel = "101";
    public string User = "admin";
    public string Pass = "";
    public bool AutoRecord = true;   // grabar clip al detectar persona

    // Camara del dron: Ip es la URL del MJPEG que sirve la app del mando (http://127.0.0.1:8096/ via adb forward).
    // Sin ISAPI, sin contrasena, sin grabacion y sin buscar drones en ella.
    public bool IsDrone { get { return Ip.StartsWith("http"); } }
    public string Base { get { return IsDrone ? Ip.TrimEnd('/') : "http://" + Ip + ":" + Port; } }
    // opciones de entrada de ffmpeg para el video en directo
    public string Input(string channel)
    {
        if (IsDrone) return "-f mpjpeg -rw_timeout 5000000 -i \"" + Ip + "\"";
        return "-rtsp_transport tcp -timeout 5000000 -i \"" + Rtsp(channel) + "\"";
    }
    public CredentialCache Creds(string url)
    {
        var c = new CredentialCache();
        c.Add(new Uri(url), "Digest", new NetworkCredential(User, Pass));
        return c;
    }
    public string Rtsp(string channel)
    {
        return "rtsp://" + Uri.EscapeDataString(User) + ":" + Uri.EscapeDataString(Pass) + "@" + Ip + ":554/Streaming/Channels/" + channel;
    }
    // canal principal del mismo numero de camara (101 -> 101, 102 -> 101, 202 -> 201)
    public string MainChannel
    {
        get { return Channel.Length >= 3 ? Channel.Substring(0, Channel.Length - 2) + "01" : "101"; }
    }
}

static class Settings
{
    static string FilePath { get { return Path.Combine(App.Dir, "ajustes.txt"); } }
    // ancho maximo de la vista (0 = resolucion original de la camara)
    public static int MaxWidth = 1920;
    // deteccion de personas/esqueleto con IA en el PC
    public static bool Ai = true;
    // deteccion y reconocimiento de caras (necesita Ai)
    public static bool Faces = true;
    // tarjeta con el plano de la sala
    public static bool Map = true;
    // puerto de la API local de posiciones (0 = apagada)
    public static int ApiPort = 8095;
    // borrado automatico de grabaciones y fotos de eventos (0 = sin limite)
    public static int KeepDays = 30;
    public static int MaxGB = 20;
    // buscar el dron solo (IA de drones + aspecto guardado) cuando no se esta siguiendo
    public static bool DroneAuto = true;
    // acciones sospechosas (Actions.cs): 0 apagado, 1 solo registrar en Diagnostico\acciones.log, 2 avisar
    public static int Actions = 1;
    // segundos en la imagen (o en una zona vigilada) para avisar de merodeo
    public static int LoiterSec = 60;

    public static void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            foreach (string line in File.ReadAllLines(FilePath))
            {
                string[] kv = line.Split('=');
                if (kv.Length != 2) continue;
                if (kv[0].Trim() == "anchoMaximo") int.TryParse(kv[1].Trim(), out MaxWidth);
                if (kv[0].Trim() == "ia") Ai = kv[1].Trim() != "0";
                if (kv[0].Trim() == "caras") Faces = kv[1].Trim() != "0";
                if (kv[0].Trim() == "plano") Map = kv[1].Trim() != "0";
                if (kv[0].Trim() == "api") int.TryParse(kv[1].Trim(), out ApiPort);
                if (kv[0].Trim() == "diasGuardar") int.TryParse(kv[1].Trim(), out KeepDays);
                if (kv[0].Trim() == "maxGB") int.TryParse(kv[1].Trim(), out MaxGB);
                if (kv[0].Trim() == "dronAuto") DroneAuto = kv[1].Trim() != "0";
                if (kv[0].Trim() == "acciones") { int.TryParse(kv[1].Trim(), out Actions); Actions = Math.Max(0, Math.Min(2, Actions)); }
                if (kv[0].Trim() == "merodeoSeg") { int.TryParse(kv[1].Trim(), out LoiterSec); if (LoiterSec < 5) LoiterSec = 60; }
            }
        }
        catch { }
    }
    public static void Save()
    {
        string nl = Environment.NewLine;
        try
        {
            File.WriteAllText(FilePath, "anchoMaximo=" + MaxWidth + nl + "ia=" + (Ai ? "1" : "0") + nl + "caras=" + (Faces ? "1" : "0") + nl + "plano=" + (Map ? "1" : "0") + nl + "api=" + ApiPort + nl +
                "diasGuardar=" + KeepDays + nl + "maxGB=" + MaxGB + nl + "dronAuto=" + (DroneAuto ? "1" : "0") + nl +
                "acciones=" + Actions + nl + "merodeoSeg=" + LoiterSec + nl);
        }
        catch { }
    }
}

// ---------------------------------------------------------------- diagnostico de rendimiento (Diagnostico\rendimiento.log)
static class Perf
{
    static readonly object sync = new object();
    static DateTime last = DateTime.MinValue;
    static int skipped;
    public static void Log(string line)
    {
        lock (sync)
        {
            // como mucho 2 lineas por segundo, para no llenar el disco si algo va lento todo el rato
            if ((DateTime.Now - last).TotalMilliseconds < 500) { skipped++; return; }
            last = DateTime.Now;
            try
            {
                string f = Path.Combine(App.Sub("Diagnostico"), "rendimiento.log");
                if (File.Exists(f) && new FileInfo(f).Length > 2 * 1024 * 1024) File.Delete(f);
                File.AppendAllText(f, DateTime.Now.ToString("dd/MM HH:mm:ss.fff") + "  " + line + (skipped > 0 ? "  (+" + skipped + " sin apuntar)" : "") + Environment.NewLine, Encoding.UTF8);
                skipped = 0;
            }
            catch { }
        }
    }
}

// ---------------------------------------------------------------- borrado automatico
// Borra los videos de Grabaciones y las fotos de Eventos mas antiguos que KeepDays dias,
// y si aun ocupan mas de MaxGB, sigue borrando los mas viejos. Capturas manuales no se tocan.
static class Cleanup
{
    static readonly object busy = new object();
    static readonly string[] Exts = { ".mp4", ".avi", ".jpg" };

    // sin esperar: si ya hay una limpieza en marcha no hace nada
    public static void RunAsync()
    {
        ThreadPool.QueueUserWorkItem(delegate
        {
            if (!Monitor.TryEnter(busy)) return;
            try { int n; long b; Run(out n, out b); } catch { }
            finally { Monitor.Exit(busy); }
        });
    }

    public static void Run(out int deleted, out long freed)
    {
        lock (busy)
        {
            deleted = 0; freed = 0;
            var files = new List<FileInfo>();
            foreach (string sub in new[] { "Grabaciones", "Eventos" })
            {
                var d = new DirectoryInfo(Path.Combine(App.Dir, sub));
                if (!d.Exists) continue;
                foreach (var f in d.GetFiles())
                    if (Array.IndexOf(Exts, f.Extension.ToLowerInvariant()) >= 0) files.Add(f);
            }
            long total = 0;
            foreach (var f in files) total += f.Length;
            // no tocar lo escrito en los ultimos 10 minutos (puede ser una grabacion en curso)
            DateTime fresh = DateTime.Now.AddMinutes(-10);
            files.RemoveAll(delegate(FileInfo f) { return f.LastWriteTime > fresh; });
            files.Sort(delegate(FileInfo a, FileInfo b) { return a.LastWriteTime.CompareTo(b.LastWriteTime); });

            DateTime cutoff = Settings.KeepDays > 0 ? DateTime.Now.AddDays(-Settings.KeepDays) : DateTime.MinValue;
            long limit = Settings.MaxGB > 0 ? (long)Settings.MaxGB << 30 : long.MaxValue;
            foreach (var f in files)
            {
                // ordenados del mas viejo al mas nuevo: en cuanto uno no sobra, los siguientes tampoco
                if (f.LastWriteTime >= cutoff && total <= limit) break;
                try { long len = f.Length; f.Delete(); deleted++; freed += len; total -= len; }
                catch { }
            }
            if (deleted > 0)
            {
                string line = DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss") + "  Borrados " + deleted + " archivos (" +
                    (freed / 1048576.0).ToString("0.0") + " MB). Ocupado ahora: " + (total / 1073741824.0).ToString("0.00") + " GB";
                try { File.AppendAllText(Path.Combine(App.Dir, "limpieza.log"), line + Environment.NewLine, Encoding.UTF8); } catch { }
            }
        }
    }
}

static class Store
{
    static string FilePath { get { return Path.Combine(App.Dir, "camaras.txt"); } }

    static string Enc(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(s), null, DataProtectionScope.CurrentUser));
    }
    static string Dec(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s), null, DataProtectionScope.CurrentUser)); }
        catch { return ""; }
    }

    public static List<Cam> Load()
    {
        var list = new List<Cam>();
        if (!File.Exists(FilePath))
        {
            list.Add(new Cam { Name = "Camara 175", Ip = "192.168.4.175" });
            list.Add(new Cam { Name = "Camara 160", Ip = "192.168.4.160" });
            Save(list);
            return list;
        }
        foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
        {
            if (line.Trim().Length == 0 || line.StartsWith("#")) continue;
            string[] f = line.Split('\t');
            if (f.Length < 6) continue;
            var c = new Cam();
            c.Name = f[0]; c.Ip = f[1];
            int.TryParse(f[2], out c.Port); if (c.Port <= 0) c.Port = 80;
            c.Channel = f[3]; c.User = f[4]; c.Pass = Dec(f[5]);
            c.AutoRecord = f.Length < 7 || f[6] != "0";
            list.Add(c);
        }
        return list;
    }

    public static void Save(List<Cam> list)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# nombre\tip\tpuerto\tcanal\tusuario\tcontrasena(cifrada DPAPI)\tautograbar");
        foreach (var c in list)
            sb.AppendLine(string.Join("\t", new string[] {
                c.Name.Replace("\t", " "), c.Ip, c.Port.ToString(), c.Channel, c.User, Enc(c.Pass), c.AutoRecord ? "1" : "0" }));
        File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
    }
}

// ---------------------------------------------------------------- vista de una camara
class CamView : Panel
{
    public readonly Cam Cam;
    readonly PictureBox pic = new PictureBox();
    volatile bool run;
    Thread videoThread, eventThread;
    volatile Process videoProc;
    readonly object recLock = new object();
    Process recProc; string recPath;
    DateTime autoStopAt = DateTime.MinValue;
    bool manualRec;
    volatile string status = "Conectando...";
    volatile int pending;
    double fps;
    string resText = "";
    DateTime personUntil = DateTime.MinValue;
    bool selected;
    // IA
    Thread aiThread;
    readonly AutoResetEvent aiSignal = new AutoResetEvent(false);
    volatile bool aiBusy;
    byte[] aiBuf; int aiW, aiH;
    readonly float[] aiInput = new float[3 * Pose.Size * Pose.Size];
    volatile List<Person> aiPeople;
    DateTime aiTime = DateTime.MinValue;
    volatile int aiMs;
    volatile string aiErr = "";
    volatile int viewW, viewH;
    volatile List<FaceHit> aiFaces;
    DateTime aiFaceTime = DateTime.MinValue;
    volatile List<PersonGeo> aiGeo;
    readonly Dictionary<int, DateTime> sampleTimes = new Dictionary<int, DateTime>();
    DateTime lastSample = DateTime.MinValue, lastHeight = DateTime.MinValue;
    public CamGeo Geo { get { return global::Geo.Get(Cam.Name); } }
    // acciones sospechosas (seguimiento de personas + reglas)
    public readonly CamActions Acts;
    // dron
    public readonly DroneTracker Tracker = new DroneTracker();
    readonly object droneLock = new object();
    RectangleF? pendingDrone;
    volatile DroneGeo aiDrone;
    public event Action<CamView> DroneMarked;
    Point dragStart; Rectangle dragRect; bool dragging;
    public DroneGeo DroneSnapshot()
    {
        var d = aiDrone;
        return d != null && Tracker.Active && (DateTime.Now - aiTime).TotalSeconds < 1.5 ? d : null;
    }
    public void ForgetDrone() { Tracker.Clear(); aiDrone = null; }
    // lo que se esta siguiendo no es el dron: olvidarlo y no volver a cogerlo en ese sitio
    public bool NotTheDrone()
    {
        if (!Tracker.Active || Tracker.Seen == DateTime.MinValue || aiW <= 0) return false;
        DroneLook.AddNotDrone(Cam.Name, aiW, aiH, Tracker.Box);
        ForgetDrone();
        return true;
    }

    // rectangulo de la imagen dentro del PictureBox (modo Zoom)
    RectangleF ImageRect()
    {
        var img = pic.Image;
        if (img == null) return RectangleF.Empty;
        float s = Math.Min((float)pic.ClientSize.Width / img.Width, (float)pic.ClientSize.Height / img.Height);
        float w = img.Width * s, h = img.Height * s;
        return new RectangleF((pic.ClientSize.Width - w) / 2, (pic.ClientSize.Height - h) / 2, w, h);
    }

    void DragDown(object s, MouseEventArgs e)
    {
        if (!Drone.Marking || e.Button != MouseButtons.Left) return;
        dragging = true; dragStart = e.Location; dragRect = Rectangle.Empty;
    }
    void DragMove(object s, MouseEventArgs e)
    {
        if (!dragging) return;
        dragRect = Rectangle.FromLTRB(Math.Min(dragStart.X, e.X), Math.Min(dragStart.Y, e.Y), Math.Max(dragStart.X, e.X), Math.Max(dragStart.Y, e.Y));
        pic.Invalidate();
    }
    void DragUp(object s, MouseEventArgs e)
    {
        if (!dragging) return;
        dragging = false; pic.Invalidate();
        var ir = ImageRect();
        if (dragRect.Width < 6 || dragRect.Height < 4 || ir.Width <= 0 || aiW <= 0) return;
        // de la pantalla a pixeles del fotograma que analiza la IA
        float fx = aiW / ir.Width, fy = aiH / ir.Height;
        var r = new RectangleF((dragRect.X - ir.X) * fx, (dragRect.Y - ir.Y) * fy, dragRect.Width * fx, dragRect.Height * fy);
        lock (droneLock) pendingDrone = r;
        Drone.Marking = false;
        if (DroneMarked != null) DroneMarked(this);
    }
    void PaintDrag(object s, PaintEventArgs e)
    {
        if (!dragging || dragRect.Width <= 0) return;
        using (var pen = new Pen(Theme.Accent, 1.5f) { DashPattern = new[] { 5f, 3f } }) e.Graphics.DrawRectangle(pen, dragRect);
    }
    static bool FacesOn { get { return Settings.Ai && Settings.Faces && Faces.Ready; } }

    public event Action<CamView, string, bool> Detection;   // (vista, descripcion, esPersona)
    public event Action<CamView> Clicked, DoubleClicked2;

    const int HeaderH = 46;
    static readonly Font fName = Theme.Cond(11f), fIp = Theme.Mono(8.5f), fPill = Theme.Mono(8.5f), fPillB = Theme.Cond(9f), fEmpty = Theme.Ui(10f), fStatus = Theme.Semi(8.5f);

    public CamView(Cam cam)
    {
        Cam = cam;
        Acts = new CamActions(cam.Name);
        BackColor = Theme.Bg;
        Padding = new Padding(10, HeaderH, 10, 10);
        Margin = new Padding(6);
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Cursor = Cursors.Hand;
        pic.Dock = DockStyle.Fill; pic.SizeMode = PictureBoxSizeMode.Zoom; pic.BackColor = Theme.Video;
        pic.Resize += delegate { viewW = pic.ClientSize.Width; viewH = pic.ClientSize.Height; };
        pic.Paint += PaintEmpty;
        pic.Paint += PaintDrag;
        pic.MouseDown += DragDown; pic.MouseMove += DragMove; pic.MouseUp += DragUp;
        Controls.Add(pic);
        EventHandler click = delegate { if (Clicked != null) Clicked(this); };
        EventHandler dbl = delegate { if (DoubleClicked2 != null) DoubleClicked2(this); };
        pic.Click += click; Click += click;
        pic.DoubleClick += dbl; DoubleClick += dbl;
        var tip = new ToolTip();
        tip.SetToolTip(pic, "Clic: seleccionar · Doble clic: pantalla completa");
        var t = new System.Windows.Forms.Timer { Interval = 300 };
        t.Tick += delegate { RefreshLabel(); };
        t.Start();
        Disposed += delegate { t.Dispose(); tip.Dispose(); };
    }

    // datos para la barra de estado
    public bool Online { get { return run && status == ""; } }
    public int AiMs { get { return aiMs; } }
    volatile int aiLoopMs;
    public int AiLoopMs { get { return aiLoopMs; } }   // vuelta completa de la IA (personas + caras + medidas + dron)

    // ultimas personas detectadas (coordenadas del fotograma w x h), o null si son viejas
    public List<Person> PeopleSnapshot(out int w, out int h)
    {
        w = aiW; h = aiH;
        var p = aiPeople;
        return p != null && Settings.Ai && (DateTime.Now - aiTime).TotalSeconds < 1.5 ? p : null;
    }
    public List<FaceHit> FacesSnapshot()
    {
        var f = aiFaces;
        return f != null && (DateTime.Now - aiFaceTime).TotalSeconds < 2 ? f : null;
    }
    // posiciones y estaturas de la ultima pasada de la IA
    public List<PersonGeo> GeoSnapshot()
    {
        var g = aiGeo;
        return g != null && (DateTime.Now - aiTime).TotalSeconds < 1.5 ? g : null;
    }
    public int PeopleNow
    {
        get { var p = aiPeople; return p != null && (DateTime.Now - aiTime).TotalSeconds < 2 ? p.Count : 0; }
    }

    // mensaje centrado cuando aun no hay imagen
    void PaintEmpty(object s, PaintEventArgs e)
    {
        if (pic.Image != null) return;
        var g = e.Graphics;
        bool err = status.StartsWith("Sin contraseña") || status.StartsWith("Usuario") || status.StartsWith("Acceso");
        string glyph = err ? Icons.Lock : Icons.Video;
        var ic = Icons.Get(glyph, Theme.Dim, 40);
        int cy = pic.Height / 2;
        g.DrawImage(ic, (pic.Width - 40) / 2, cy - 44);
        TextRenderer.DrawText(g, status == "" ? "Esperando imagen..." : status, fEmpty,
            new Rectangle(10, cy + 6, pic.Width - 20, 40), err ? Theme.Amber : Theme.Dim,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
    }

    public bool Selected { get { return selected; } set { selected = value; Invalidate(); RefreshLabel(); } }
    public bool Recording
    {
        get
        {
            lock (recLock)
            {
                if (recProc != null && recProc.HasExited) { recProc = null; manualRec = false; }
                return recProc != null;
            }
        }
    }

    // tarjeta: fondo plano con linea fina, esquinas de encuadre alrededor del video (gris / cian seleccionada /
    // rojo alarma), cabecera con punto de estado, nombre, IP y chips
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Theme.Bg);
        bool person = DateTime.Now < personUntil;
        var card = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        Theme.FillRound(g, Theme.Card, card, Theme.KeyR);
        Color frame = person ? Theme.SoftRed : (selected ? Theme.Accent : Theme.Border);
        Theme.DrawRound(g, frame, 1f, card, Theme.KeyR);
        var vr = RectangleF.Inflate(pic.Bounds, 4, 4);
        using (var pen = new Pen(person ? Theme.SoftRed : (selected ? Theme.Accent : Theme.Edge), person ? 2f : 1.5f))
            Theme.Corners(g, pen, vr, 12);

        float cy = HeaderH / 2f + 1;
        bool err = status.StartsWith("Sin contraseña") || status.StartsWith("Usuario") || status.StartsWith("Acceso") || status.StartsWith("No se pudo");
        Color dot = status == "" ? Theme.Green : (err ? Theme.SoftRed : Theme.Amber);
        using (var b = new SolidBrush(dot)) g.FillEllipse(b, 14, cy - 3, 6, 6);

        // chips a la derecha (de derecha a izquierda): alarma y grabacion solidos en rojo, el resto solo con linea fina
        float x = Width - 12;
        float minX = 140;
        if (Recording && x > minX)
            x -= Theme.Pill(g, Theme.Caps(manualRec ? "Rec" : "Rec auto"), fPillB, Color.White, Theme.Red, x, cy, true, Icons.Record) + 6;
        if (person && x > minX)
            x -= Theme.Pill(g, Theme.Caps("Persona"), fPillB, Color.White, Theme.Red, x, cy, true, Icons.Warning) + 6;
        if (status == "")
        {
            if (Settings.Ai && Pose.Ready && x > minX)
            {
                var ppl = aiPeople;
                bool fresh = ppl != null && (DateTime.Now - aiTime).TotalSeconds < 2;
                string t = aiErr != "" ? "IA error" : (fresh ? ppl.Count + " · " + aiMs + " ms" : "IA");
                bool some = fresh && ppl.Count > 0;
                x -= Theme.Pill(g, t, fPill, some ? Theme.Green : (aiErr != "" ? Theme.Amber : Theme.Dim), Color.Empty, x, cy, true, Icons.Person,
                    some ? Color.FromArgb(120, Theme.Green) : Theme.Edge) + 6;
            }
            // camara del dron: sus datos (bateria, altura, estado) llegan de su mando enrolado
            string tel = Cam.IsDrone ? Fleet.Telemetry(DronePort) : null;
            if (tel != null && x > minX + 60)
                x -= Theme.Pill(g, tel, fPill, Theme.AccentHi, Color.Empty, x, cy, true, null, Theme.Edge) + 6;
            if (x > minX + 60)
                x -= Theme.Pill(g, resText + " · " + fps.ToString("0") + " fps", fPill, Theme.Dim, Color.Empty, x, cy, true, null) + 6;
        }
        else if (x > minX)
            x -= Theme.Pill(g, status.Length > 28 ? status.Substring(0, 28) + "…" : status, fStatus, err ? Theme.SoftRed : Theme.Amber,
                err ? Theme.RedSmoke : Theme.AmberSmoke, x, cy, true, null, err ? Theme.SoftRed : Theme.Amber) + 6;

        // nombre e IP (la camara del dron lleva su icono delante)
        int nx = 30;
        if (Cam.IsDrone && x > minX) { g.DrawImage(Icons.Get(Icons.Drone, Theme.Text, 18), nx - 2, (int)cy - 9); nx += 22; }
        int avail = (int)x - nx - 6;
        if (avail > 20)
        {
            var nsz = TextRenderer.MeasureText(g, Cam.Name, fName, Size.Empty, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, Cam.Name, fName, new Rectangle(nx, (int)cy - fName.Height / 2 - 2, Math.Min(nsz.Width + 2, avail), fName.Height + 4), Theme.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            int ipx = nx + nsz.Width + 8;
            if (ipx + 40 < x)
                TextRenderer.DrawText(g, Cam.Ip, fIp, new Rectangle(ipx, (int)cy - 11, (int)x - ipx - 4, 22), Theme.Dim,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }

    void RefreshLabel()
    {
        if (IsDisposed) return;
        Invalidate(false);
        if (pic.Image == null) pic.Invalidate();
        if (!manualRec && Recording && DateTime.Now > autoStopAt) StopRecording();
    }

    public void Start()
    {
        if (string.IsNullOrEmpty(Cam.Pass) && !Cam.IsDrone) { status = "Sin contraseña: selecciónala y pulsa Editar"; return; }
        run = true;
        status = "Conectando...";
        videoThread = new Thread(VideoLoop) { IsBackground = true }; videoThread.Start();
        if (!Cam.IsDrone) { eventThread = new Thread(EventLoop) { IsBackground = true }; eventThread.Start(); }
        aiThread = new Thread(AiLoop) { IsBackground = true, Priority = ThreadPriority.Normal }; aiThread.Start();
        faceBusy = false;
        faceThread = new Thread(FaceLoop) { IsBackground = true, Priority = ThreadPriority.Normal }; faceThread.Start();
    }

    int statN, statMax; long statPose, statLoop; DateTime statAt = DateTime.MinValue;
    DateTime lastBusyScene = DateTime.MinValue;

    // ---- IA: analiza el ultimo fotograma disponible, hasta ~10 veces por segundo
    void AiLoop()
    {
        var sw = new Stopwatch();
        while (run)
        {
            aiSignal.WaitOne(500);
            if (!run) break;
            if (!aiBusy) continue;
            sw.Restart();
            try
            {
                int ms;
                var ppl = Pose.Detect(aiBuf, aiW, aiH, aiInput, 0.45f, out ms);
                aiMs = ms;
                long tPose = sw.ElapsedMilliseconds;
                aiPeople = ppl; aiTime = DateTime.Now; aiErr = "";
                // caras: solo si hay personas, y como mucho ~3 veces por segundo por camara. Van en su propio hilo
                // (FaceLoop) con una copia del fotograma: tardan 100-500 ms y aqui dentro frenaban a las personas,
                // con lo que los recuadros y esqueletos iban a 1-2 por segundo en vez de 10.
                if (FacesOn && ppl.Count > 0)
                {
                    if (!faceBusy && (DateTime.Now - faceStart).TotalMilliseconds >= 300)
                    {
                        if (faceBuf == null || faceBuf.Length != aiBuf.Length) faceBuf = new byte[aiBuf.Length];
                        Buffer.BlockCopy(aiBuf, 0, faceBuf, 0, aiBuf.Length);
                        faceW = aiW; faceH = aiH; facePpl = ppl; faceStart = DateTime.Now;
                        faceBusy = true; faceSignal.Set();
                    }
                }
                else if (ppl.Count == 0) aiFaces = null;
                long tFaces = sw.ElapsedMilliseconds;

                // geometria: si la camara se ha movido, empezar de cero; si no, aprender de las personas de pie
                var geo = Geo;
                if (geo.CheckMoved(aiBuf, aiW, aiH, ppl))
                {
                    geo.Reset("La cámara se ha movido: recalibrando con las personas que pasen");
                    DroneLook.ForgetNotDrones(Cam.Name);   // los sitios descartados eran de la vista anterior
                    if (Detection != null) Detection(this, "La cámara se ha movido: recalibrando medidas", false);
                }
                long tMoved = sw.ElapsedMilliseconds;
                if ((DateTime.Now - lastSample).TotalMilliseconds >= 700)
                {
                    lastSample = DateTime.Now;
                    foreach (var p in ppl)
                    {
                        GeoSample s;
                        if (CamGeo.Standing(p, aiW, aiH, out s)) geo.AddSample(s);
                    }
                    geo.MaybeFit();
                }
                long tFit = sw.ElapsedMilliseconds;
                var measured = geo.Measure(ppl, aiW, aiH, FacesSnapshot());
                // recordar la estatura de cada cara reconocida (como mucho una medida cada 0,7 s por persona)
                if ((DateTime.Now - lastHeight).TotalMilliseconds >= 700)
                {
                    lastHeight = DateTime.Now;
                    foreach (var pg in measured) if (pg.Who != null && !double.IsNaN(pg.Height)) pg.Who.AddHeight(pg.Height);
                }
                aiGeo = measured;
                // acciones sospechosas: seguir a cada persona y comprobar las reglas
                if (Settings.Actions > 0)
                {
                    bool alert = Settings.Actions == 2;
                    foreach (var ev in Acts.Update(ppl, measured, aiW, aiH, DateTime.Now))
                    {
                        Actions.Log(Cam.Name, ev.Detail, alert);
                        if (!alert) continue;
                        personUntil = DateTime.Now.AddSeconds(5);
                        if (Detection != null) Detection(this, ev.Label, true);
                        if (Cam.AutoRecord) StartAutoRecording(20);
                    }
                }
                else Acts.Clear();
                long tGeo = sw.ElapsedMilliseconds;

                // dron: marcar (si el usuario acaba de dibujar el recuadro) o seguirlo
                RectangleF? pd;
                lock (droneLock) { pd = pendingDrone; pendingDrone = null; }
                if (pd != null)
                {
                    Tracker.Init(aiBuf, aiW, aiH, pd.Value);
                    DroneLook.Learn(Cam.Name, aiBuf, aiW, aiH, pd.Value);   // para reconocerlo solo la proxima vez
                    DroneSearch.LearnNotDrones(Cam.Name, aiBuf, aiW, aiH, pd.Value);   // y lo demas que la IA confunda, no
                }
                else
                {
                    // aqui solo el seguimiento local (barato); si se pierde, lo busca el hilo de busqueda
                    if (!Tracker.Lost) { Tracker.Update(aiBuf, aiW, aiH); VerifyDrone(); }
                    else if ((Settings.DroneAuto || Tracker.Active) && !Cam.IsDrone) AutoFindDrone();   // un dron no se busca a si mismo
                }
                aiDrone = Tracker.Active ? Drone.Locate(geo, Tracker, aiW, aiH) : null;
                long tAll = sw.ElapsedMilliseconds;
                aiLoopMs = (int)tAll;
                // resumen cada 30 s en Diagnostico\rendimiento.log, para ver como va de verdad sin mirar la pantalla
                statN++; statPose += ms; statLoop += tAll; if (ms > statMax) statMax = ms;
                double statSecs = (DateTime.Now - statAt).TotalSeconds;
                if (statSecs >= 30)
                {
                    if (statAt != DateTime.MinValue && statN > 0)
                        Perf.Log(Cam.Name + "  resumen: " + (statN / statSecs).ToString("0.0") + " pasadas/s · personas " + (statPose / statN) + " ms de media (máx " + statMax +
                                 ") · vuelta IA " + (statLoop / statN) + " ms · caras " + faceMs + " ms · búsqueda dron " + DroneSearch.LastMs + " ms · " + aiW + "x" + aiH + " · " + fps.ToString("0") + " fps");
                    statAt = DateTime.Now; statN = 0; statPose = statLoop = 0; statMax = 0;
                }
                // diagnostico: si una vuelta de la IA tarda mucho, apuntar en que se fue el tiempo
                if (tAll > 700)
                    Perf.Log(Cam.Name + "  vuelta IA " + tAll + " ms: personas " + tPose + " (calculo " + ms + ", esperando " + Math.Max(0, tPose - ms) + "), caras " + (tFaces - tPose) +
                             ", camara movida " + (tMoved - tFaces) + ", calibrar " + (tFit - tMoved) + ", medir " + (tGeo - tFit) + ", dron " + (tAll - tGeo) +
                             " · " + aiW + "x" + aiH + " · " + ppl.Count + " personas · busqueda dron " + DroneSearch.LastMs + " ms");
            }
            catch (Exception ex) { aiErr = ex.Message; Perf.Log(Cam.Name + "  error IA: " + ex.Message); }
            // con alguien en la imagen (o siguiendo al dron): 10 veces por segundo. Si lleva 3 s sin verse a nadie,
            // 4 por segundo: una persona que entra se detecta como mucho 0,25 s despues y la IA de personas gasta
            // menos de la mitad, que con dos camaras a 10 por segundo era lo que saturaba el PC.
            var seen = aiPeople;
            if ((seen != null && seen.Count > 0) || Tracker.Active) lastBusyScene = DateTime.Now;
            int period = (DateTime.Now - lastBusyScene).TotalSeconds < 3 ? 100 : 250;
            int rest = period - (int)sw.ElapsedMilliseconds;
            if (rest > 0) Thread.Sleep(rest);
            aiBusy = false;
        }
    }

    // ---- caras: hilo aparte por camara; AiLoop le pasa una copia del fotograma y las personas que habia en el
    byte[] faceBuf; int faceW, faceH; List<Person> facePpl;
    volatile bool faceBusy;
    volatile int faceMs;
    DateTime faceStart = DateTime.MinValue;
    Thread faceThread;
    readonly AutoResetEvent faceSignal = new AutoResetEvent(false);
    public int FaceMs { get { return faceMs; } }
    void FaceLoop()
    {
        var sw = new Stopwatch();
        while (run)
        {
            faceSignal.WaitOne(500);
            if (!run) break;
            if (!faceBusy) continue;
            sw.Restart();
            try
            {
                var faces = Faces.Process(faceBuf, faceW, faceH, facePpl, Cam.Name);
                var now = aiPeople;
                aiFaces = now != null && now.Count == 0 ? null : faces;   // si ya no hay nadie, no dejar caras viejas
                aiFaceTime = DateTime.Now;
                foreach (var f in faces)
                {
                    if (f.Who != null) Drone.SawFace(f.Who.Name, Cam.Name, Cam.IsDrone);   // al mando: dron y camaras (manda el dron)
                    if (f.NewAppearance && Detection != null) Detection(this, "Cara reconocida: " + f.Who.Name, true);
                }
            }
            catch (Exception ex) { Perf.Log(Cam.Name + "  error caras: " + ex.Message); }
            faceMs = (int)sw.ElapsedMilliseconds;
            if (faceMs > 700) Perf.Log(Cam.Name + "  caras lentas: " + faceMs + " ms · " + faceW + "x" + faceH + " · " + facePpl.Count + " personas");
            faceBusy = false;
        }
    }

    // buscar el dron (perdido o sin marcar) en el hilo de busqueda, sin esperar: como mucho cada segundo por camara.
    // Para no saltar de un sitio a otro, solo se da por encontrado si la IA esta muy segura (se parece mucho al
    // aspecto guardado) o si dos busquedas seguidas lo ven en el mismo sitio.
    DateTime lastDroneScan = DateTime.MinValue;
    RectangleF? droneCand; DateTime droneCandTime = DateTime.MinValue;
    void AutoFindDrone()
    {
        // cada 3 s por camara (antes 1 s): una busqueda entera son 12 pasadas de la IA de drones (~1 s de un nucleo),
        // y con dos camaras a 1 s el hilo de busqueda no paraba nunca. Una vez encontrado, el seguimiento es barato.
        if ((DateTime.Now - lastDroneScan).TotalMilliseconds < 3000) return;
        if (DroneSearch.Search(Cam.Name, aiBuf, aiW, aiH, delegate(byte[] f, int w, int h, DroneAI.Cand? c)
            {
                if (!run || w != aiW || h != aiH || !Tracker.Lost) return;
                if (c == null) { droneCand = null; return; }
                var box = c.Value.Box;
                bool sure = c.Value.Match >= 0.6f;
                bool again = droneCand != null && (DateTime.Now - droneCandTime).TotalSeconds < 4 && SamePlace(droneCand.Value, box);
                droneCand = box; droneCandTime = DateTime.Now;
                if (!sure && !again) return;
                droneCand = null; verifyMisses = 0; lastVerify = DateTime.Now;
                Tracker.Init(f, w, h, box);   // en el fotograma donde se encontro; luego el seguimiento local lo alcanza
            }))
            lastDroneScan = DateTime.Now;
    }

    // mientras se sigue: cada segundo la IA mira alrededor del recuadro. Si lo ve, lo recoloca (el seguimiento
    // por parecido se desvia poco a poco); si no lo ve 3 veces seguidas, se da por perdido y se vuelve a buscar.
    DateTime lastVerify = DateTime.MinValue;
    volatile int verifyMisses;
    void VerifyDrone()
    {
        if ((DateTime.Now - lastVerify).TotalMilliseconds < 1000) return;
        var box = Tracker.Box;
        if (DroneSearch.Verify(Cam.Name, aiBuf, aiW, aiH, box, delegate(byte[] f, int w, int h, DroneAI.Cand? c)
            {
                if (!run || w != aiW || h != aiH || !Tracker.Active) return;
                if (c == null)
                {
                    if (++verifyMisses >= 3) { Tracker.Clear(); verifyMisses = 0; }
                    return;
                }
                verifyMisses = 0;
                Tracker.Init(f, w, h, c.Value.Box);
            }))
            lastVerify = DateTime.Now;
    }

    static bool SamePlace(RectangleF a, RectangleF b)
    {
        float dx = (a.X + a.Width / 2) - (b.X + b.Width / 2), dy = (a.Y + a.Height / 2) - (b.Y + b.Height / 2);
        float s = Math.Max(Math.Max(a.Width, a.Height), Math.Max(b.Width, b.Height));
        return dx * dx + dy * dy < s * s;
    }

    public void Stop()
    {
        run = false;
        aiSignal.Set(); faceSignal.Set();
        FF.Kill(videoProc);
        StopRecording();
    }

    // Camara del dron: el puerto local de su video (el mando enrolado lo sirve ahi por USB; ver Enrol.cs)
    public int DronePort { get { try { return new Uri(Cam.Ip).Port; } catch { return 0; } } }

    // ---- video: ffmpeg decodifica el RTSP y nos pasa fotogramas BGR24 por la tuberia
    void VideoLoop()
    {
        var sizeRx = new Regex(@"(\d{2,5})x(\d{2,5})");
        while (run)
        {
            status = "Conectando...";
            // sin mando enrolado en este puerto no hay video que pedir (ni se le pide nada a ningun mando)
            if (Cam.IsDrone && !Fleet.PortEnrolled(DronePort)) { status = "Mando no enrolado"; Sleep(2000); continue; }
            int outW = DesiredWidth();
            string scale = "-vf \"scale=w=min(iw\\," + outW + "):h=-2:flags=bicubic\" ";
            bool restart = false;
            // baja latencia: sin buffer de entrada, decodificador sin hilos por fotograma (low_delay),
            // sondeo corto al conectar y salida sin reordenar/duplicar fotogramas
            // -filter_threads 1: por defecto el escalado reparte cada fotograma entre todos los hilos del PC (16) y
            // coordinarlos gastaba 0,4-1,8 nucleos por camara; con un hilo son 0,27 y tarda 7,6 ms por fotograma.
            string args = "-hide_banner -nostats -loglevel info -hwaccel auto -filter_threads 1 " +
                          "-fflags nobuffer+discardcorrupt -flags low_delay -probesize 1000000 -analyzeduration 1000000 " +
                          Cam.Input(Cam.Channel) + " -an " + scale +
                          "-fps_mode passthrough -pix_fmt bgr24 -f rawvideo pipe:1";
            Process p;
            try { p = FF.Start(args); }
            catch (Exception ex) { status = "No se pudo iniciar ffmpeg: " + ex.Message; return; }
            videoProc = p;

            int w = 0, h = 0;
            bool auth = false;
            string lastErr = "";
            var sizeReady = new ManualResetEvent(false);
            var errThread = new Thread(delegate()
            {
                bool output = false;
                try
                {
                    string line;
                    while ((line = p.StandardError.ReadLine()) != null)
                    {
                        if (line.IndexOf("401", StringComparison.Ordinal) >= 0 || line.IndexOf("Unauthorized", StringComparison.OrdinalIgnoreCase) >= 0) auth = true;
                        if (line.StartsWith("Output #0")) output = true;
                        if (output && w == 0 && line.Contains("Video:"))
                        {
                            var m = sizeRx.Match(line.Substring(line.IndexOf("Video:")));
                            if (m.Success) { w = int.Parse(m.Groups[1].Value); h = int.Parse(m.Groups[2].Value); sizeReady.Set(); }
                        }
                        if (line.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0 || line.Contains("failed")) lastErr = line.Trim();
                    }
                }
                catch { }
                sizeReady.Set();
            }) { IsBackground = true };
            errThread.Start();

            if (sizeReady.WaitOne(20000) && w > 0 && h > 0 && run)
            {
                resText = w + "x" + h;
                int fsz = w * h * 3;
                // tres buffers: el lector siempre lee a tiempo real y nosotros cogemos solo el ultimo fotograma,
                // asi el retraso nunca se acumula aunque el pintado o la IA vayan mas lentos
                byte[] readBuf = new byte[fsz], latest = new byte[fsz], buf = new byte[fsz];
                bool hasNew = false, eof = false;
                object fl = new object();
                var frameEv = new AutoResetEvent(false);
                int count = 0;
                var s = p.StandardOutput.BaseStream;
                var reader = new Thread(delegate()
                {
                    try
                    {
                        while (run && ReadFull(s, readBuf))
                        {
                            lock (fl) { var t = latest; latest = readBuf; readBuf = t; hasNew = true; }
                            Interlocked.Increment(ref count);
                            frameEv.Set();
                        }
                    }
                    catch { }
                    eof = true; frameEv.Set();
                }) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
                reader.Start();
                var sw = Stopwatch.StartNew();
                var scaler = new Scaler();
                try
                {
                    while (run)
                    {
                        frameEv.WaitOne(1000);
                        if (sw.ElapsedMilliseconds >= 1000)
                        {
                            fps = Interlocked.Exchange(ref count, 0) * 1000.0 / sw.ElapsedMilliseconds; sw.Restart();
                            // si la ventana cambia mucho de tamano, pedir a ffmpeg otra resolucion
                            int want = DesiredWidth();
                            if (Math.Abs(want - outW) > outW / 5) { restart = true; break; }
                        }
                        bool got = false;
                        lock (fl) { if (hasNew) { var t = buf; buf = latest; latest = t; hasNew = false; got = true; } }
                        if (!got) { if (eof) break; continue; }
                        status = "";
                        if (Settings.Ai && Pose.Ready && !aiBusy)
                        {
                            if (aiBuf == null || aiBuf.Length != buf.Length) aiBuf = new byte[buf.Length];
                            Buffer.BlockCopy(buf, 0, aiBuf, 0, buf.Length);
                            aiW = w; aiH = h; aiBusy = true; aiSignal.Set();
                        }
                        if (pending > 1) continue;   // la interfaz va atrasada: saltar fotograma
                        var ppl = aiPeople;
                        bool overlay = Settings.Ai && ppl != null && ppl.Count > 0 && (DateTime.Now - aiTime).TotalMilliseconds < 1000;
                        int tw = viewW, th = viewH;
                        Bitmap disp;
                        float sc = 1f;
                        if (tw > 16 && th > 16 && (tw < w || th < h) && w >= 2 && h >= 2)
                        {
                            // escalar aqui (hilo de la camara) para que la ventana solo tenga que pintar;
                            // directo del fotograma al tamano de la vista (ver Scaler): 3 ms en vez de 11
                            sc = Math.Min((float)tw / w, (float)th / h);
                            int dw = Math.Max(1, (int)(w * sc)), dh = Math.Max(1, (int)(h * sc));
                            disp = scaler.Scale(buf, w, h, dw, dh);
                        }
                        else disp = ToBitmap(buf, w, h);
                        var fcs = aiFaces;
                        bool faceOverlay = FacesOn && fcs != null && fcs.Count > 0 && (DateTime.Now - aiFaceTime).TotalMilliseconds < 1000;
                        var drn = Settings.Ai ? DroneSnapshot() : null;
                        bool actOn = Settings.Ai && Settings.Actions > 0;
                        var marks = actOn ? Acts.MarksSnapshot() : null;
                        var zones = actOn ? Acts.Zones : null;
                        bool actOverlay = (marks != null && marks.Count > 0) || (zones != null && zones.Count > 0);
                        if (overlay || faceOverlay || drn != null || actOverlay)
                            using (var g = Graphics.FromImage(disp))
                            {
                                if (actOverlay) Actions.Draw(g, null, zones, w, h, sc, disp.Width);   // zonas debajo de todo
                                if (overlay) Pose.Draw(g, ppl, sc, disp.Width);
                                if (faceOverlay) Faces.Draw(g, fcs, sc, disp.Width);
                                if (overlay) global::Geo.Draw(g, GeoSnapshot(), sc, disp.Width);
                                if (drn != null) Drone.Draw(g, drn, GeoSnapshot(), sc, disp.Width);
                                if (marks != null && marks.Count > 0) Actions.Draw(g, marks, null, w, h, sc, disp.Width);
                            }
                        Show(disp);
                    }
                }
                catch { }
            }
            FF.Kill(p);
            try { errThread.Join(2000); } catch { }
            if (!run) break;
            if (restart) continue;
            fps = 0;
            if (auth)
            {
                // parar para no bloquear la cuenta en la camara por intentos fallidos
                status = "Usuario o contraseña incorrectos (Editar)"; run = false; break;
            }
            status = "Sin conexión, reintentando..." + (lastErr != "" ? "  (" + Short(lastErr) + ")" : "");
            Sleep(3000);
        }
    }

    // ancho que pedimos a ffmpeg: el del recuadro en pantalla (minimo 960 para que la IA vea bien),
    // limitado por el ajuste de calidad (0 = sin limite, hasta la resolucion de la camara)
    int DesiredWidth()
    {
        // con caras hace falta mas detalle: al menos 1920 de ancho
        int want = Math.Max(viewW, FacesOn ? 1920 : 960);
        want = (want + 63) / 64 * 64;
        if (Settings.MaxWidth > 0) want = Math.Min(want, Settings.MaxWidth);
        return want;
    }

    static string Short(string s) { return s.Length > 80 ? s.Substring(0, 80) + "…" : s; }

    static bool ReadFull(Stream s, byte[] buf)
    {
        int off = 0;
        while (off < buf.Length)
        {
            int n = s.Read(buf, off, buf.Length - off);
            if (n <= 0) return false;
            off += n;
        }
        return true;
    }

    static Bitmap ToBitmap(byte[] buf, int w, int h)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try
        {
            int row = w * 3;
            if (bd.Stride == row) Marshal.Copy(buf, 0, bd.Scan0, buf.Length);
            else for (int y = 0; y < h; y++) Marshal.Copy(buf, y * row, IntPtr.Add(bd.Scan0, y * bd.Stride), row);
        }
        finally { bmp.UnlockBits(bd); }
        return bmp;
    }

    // ultimo fotograma en JPEG pequeno para el mando (/camara/<n>.jpg); solo se comprime si alguien lo ha
    // pedido en los ultimos 5 s, y como mucho 4 veces por segundo
    public static DateTime JpegWanted = DateTime.MinValue;
    public volatile byte[] Jpeg;
    public DateTime BigWanted = DateTime.MinValue; // el mando la tiene ampliada: 1280 px en vez de 640
    DateTime jpegAt = DateTime.MinValue;
    void UpdateJpeg(Bitmap bmp)
    {
        var now = DateTime.Now;
        if ((now - JpegWanted).TotalSeconds > 5 || (now - jpegAt).TotalMilliseconds < 250) return;
        jpegAt = now;
        try
        {
            int w = Math.Min((now - BigWanted).TotalSeconds < 3 ? 1280 : 640, bmp.Width), h = Math.Max(1, bmp.Height * w / bmp.Width);
            using (var small = new Bitmap(w, h, PixelFormat.Format24bppRgb))
            using (var ms = new MemoryStream())
            {
                using (var g = Graphics.FromImage(small)) { g.InterpolationMode = InterpolationMode.Bilinear; g.DrawImage(bmp, 0, 0, w, h); }
                var enc = Array.Find(ImageCodecInfo.GetImageEncoders(), e => e.MimeType == "image/jpeg");
                var ps = new EncoderParameters(1); ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 70L);
                small.Save(ms, enc, ps);
                Jpeg = ms.ToArray();
            }
        }
        catch { }
    }

    void Show(Bitmap bmp)
    {
        if (IsDisposed || !IsHandleCreated) { bmp.Dispose(); return; }
        UpdateJpeg(bmp);
        Interlocked.Increment(ref pending);
        try
        {
            BeginInvoke((Action)delegate
            {
                Interlocked.Decrement(ref pending);
                if (pic.IsDisposed) { bmp.Dispose(); return; }
                Image old = pic.Image; pic.Image = bmp;
                if (old != null) old.Dispose();
            });
        }
        catch { Interlocked.Decrement(ref pending); bmp.Dispose(); }
    }

    // ---- eventos: flujo de alarmas ISAPI (deteccion de personas / movimiento)
    void EventLoop()
    {
        string url = Cam.Base + "/ISAPI/Event/notification/alertStream";
        while (run)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Credentials = Cam.Creds(url);
                req.Timeout = 10000; req.ReadWriteTimeout = 60000; req.KeepAlive = true;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var s = resp.GetResponseStream())
                {
                    var buf = new byte[8192];
                    var acc = new StringBuilder();
                    while (run)
                    {
                        int n = s.Read(buf, 0, buf.Length);
                        if (n <= 0) break;
                        acc.Append(Encoding.UTF8.GetString(buf, 0, n));
                        string text = acc.ToString();
                        int end;
                        while ((end = text.IndexOf("</EventNotificationAlert>", StringComparison.Ordinal)) >= 0)
                        {
                            int len = end + "</EventNotificationAlert>".Length;
                            HandleEvent(text.Substring(0, len));
                            text = text.Substring(len);
                        }
                        if (text.Length > 200000) text = "";
                        acc.Clear(); acc.Append(text);
                    }
                }
            }
            catch (WebException ex)
            {
                var r = ex.Response as HttpWebResponse;
                if (r != null && (r.StatusCode == HttpStatusCode.Unauthorized || (int)r.StatusCode == 403)) return;
            }
            catch { }
            Sleep(3000);
        }
    }

    static string XmlTag(string xml, string tag)
    {
        int a = xml.IndexOf("<" + tag + ">", StringComparison.OrdinalIgnoreCase);
        if (a < 0) return "";
        a += tag.Length + 2;
        int b = xml.IndexOf("</" + tag + ">", a, StringComparison.OrdinalIgnoreCase);
        return b < 0 ? "" : xml.Substring(a, b - a).Trim();
    }

    void HandleEvent(string xml)
    {
        string type = XmlTag(xml, "eventType");
        string state = XmlTag(xml, "eventState");
        if (!state.Equals("active", StringComparison.OrdinalIgnoreCase)) return;   // latidos "inactive"
        string tl = type.ToLowerInvariant();
        if (tl == "videoloss" || tl == "") return;
        bool human = xml.IndexOf("<targetType>human", StringComparison.OrdinalIgnoreCase) >= 0
                  || tl.Contains("human") || tl.Contains("person") || tl.Contains("pir");
        bool smart = tl == "vmd" || tl.Contains("linedetection") || tl.Contains("fielddetection")
                  || tl.Contains("regionentrance") || tl.Contains("regionexiting") || human;
        if (!smart) return;

        string desc = XmlTag(xml, "eventDescription");
        string label = human ? "Persona" : "Movimiento";
        label += " (" + (desc != "" ? desc : type) + ")";

        if (human) personUntil = DateTime.Now.AddSeconds(5);
        if (Detection != null) Detection(this, label, human);
        if (human && Cam.AutoRecord) StartAutoRecording(20);
    }

    // ---- grabacion: segundo ffmpeg que copia el video original a MP4 (sin recomprimir)
    bool OpenRec()
    {
        if (string.IsNullOrEmpty(Cam.Pass)) return false;
        string file = Path.Combine(App.Sub("Grabaciones"), App.Safe(Cam.Name) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".mp4");
        string args = "-hide_banner -loglevel error -rtsp_transport tcp -i \"" + Cam.Rtsp(Cam.MainChannel) + "\" " +
                      "-map 0:v -map 0:a? -c:v copy -c:a aac -movflags +frag_keyframe+empty_moov+default_base_moof -y \"" + file + "\"";
        var p = FF.Start(args);
        p.ErrorDataReceived += delegate { };
        p.OutputDataReceived += delegate { };
        p.BeginErrorReadLine(); p.BeginOutputReadLine();
        recProc = p; recPath = file;
        return true;
    }

    public bool StartManualRecording()
    {
        lock (recLock)
        {
            if (recProc != null && !recProc.HasExited) { manualRec = true; return true; }
            if (!OpenRec()) return false;
            manualRec = true;
            return true;
        }
    }

    void StartAutoRecording(int seconds)
    {
        lock (recLock)
        {
            DateTime until = DateTime.Now.AddSeconds(seconds);
            if (until > autoStopAt) autoStopAt = until;
            if (recProc == null || recProc.HasExited) OpenRec();
        }
    }

    public string StopRecording()
    {
        Process p; string path;
        lock (recLock)
        {
            manualRec = false;
            p = recProc; path = recPath;
            recProc = null;
        }
        if (p == null) return null;
        ThreadPool.QueueUserWorkItem(delegate
        {
            try { p.StandardInput.Write('q'); p.StandardInput.Flush(); } catch { }
            try { if (!p.WaitForExit(5000)) FF.Kill(p); } catch { }
        });
        return path;
    }

    // ---- captura: foto a resolucion completa por ISAPI; si falla, el fotograma en pantalla
    public string SaveSnapshot(string folder)
    {
        string file = Path.Combine(App.Sub(folder), App.Safe(Cam.Name) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".jpg");
        if (!string.IsNullOrEmpty(Cam.Pass))
        {
            try
            {
                string url = Cam.Base + "/ISAPI/Streaming/channels/" + Cam.MainChannel + "/picture";
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Credentials = Cam.Creds(url); req.Timeout = 5000; req.ReadWriteTimeout = 5000;
                using (var resp = req.GetResponse())
                using (var s = resp.GetResponseStream())
                using (var fs = File.Create(file)) s.CopyTo(fs);
                return file;
            }
            catch { try { File.Delete(file); } catch { } }
        }
        Bitmap copy = null;
        try
        {
            Invoke((Action)delegate { if (pic.Image != null) copy = new Bitmap(pic.Image); });
        }
        catch { }
        if (copy == null) return null;
        using (copy) copy.Save(file, ImageFormat.Jpeg);
        return file;
    }

    void Sleep(int ms)
    {
        for (int i = 0; i < ms / 100 && run; i++) Thread.Sleep(100);
    }
}

// ---------------------------------------------------------------- ventana principal
class MainForm : Form
{
    List<Cam> cams;
    readonly List<CamView> views = new List<CamView>();
    readonly Panel grid = new Panel();
    readonly EventList log = new EventList();
    readonly Label logEmpty = new Label(), logCount = new Label();
    readonly FaceList faces = new FaceList();
    readonly Label faceEmpty = new Label(), faceCount = new Label();
    int faceVersion = -1; DateTime faceRepaint = DateTime.MinValue;
    CamView selected;
    Control solo;
    MapView map;
    ToolStripStatusLabel sGeo;
    ToolStripButton bRec, bSolo;
    ToolStripStatusLabel sOnline, sAi, sRec, sHint;
    ToolStripDropDownButton bDrone;
    int lastPending = -1;
    readonly Dictionary<CamView, DateTime> lastSnap = new Dictionary<CamView, DateTime>();

    public MainForm()
    {
        Text = "Zentinel Cámara";
        Width = 1500; Height = 900; MinimumSize = new Size(900, 560); StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Bg; ForeColor = Theme.Text;
        Font = Theme.Ui(9.5f);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        Settings.Load();

        // ---- barra superior
        var ts = new ToolStrip
        {
            GripStyle = ToolStripGripStyle.Hidden, AutoSize = false, Height = 58, Padding = new Padding(14, 0, 14, 0),
            Renderer = new DarkRenderer(), ImageScalingSize = new Size(18, 18), Font = Theme.Cond(10.5f), CanOverflow = true,
            ForeColor = Theme.Text, BackColor = Theme.Panel
        };
        Bitmap logo = null;
        try { using (var ico = new Icon(Icon, 32, 32)) logo = ico.ToBitmap(); } catch { }
        var brand = new ToolStripLabel(Theme.DisplayText("Zentinel")) { Image = logo, ImageScaling = ToolStripItemImageScaling.None,
            Font = Theme.Display(12f), ForeColor = Theme.Text, Margin = new Padding(0, 0, 6, 0) };
        ts.Items.Add(brand);
        // subtitulo pequeño y apagado; margen arriba para que su base quede alineada con la de MUNIN
        ts.Items.Add(new ToolStripLabel(Theme.DisplayText("Cámara")) { Font = Theme.Display(7f), ForeColor = Theme.Dim, Margin = new Padding(0, 4, 18, 0) });
        ts.Items.Add(new ToolStripSeparator());
        ts.Items.Add(Btn("Añadir", Icons.Add, "Añadir una cámara", delegate { AddCam(); }));
        ts.Items.Add(Btn("Editar", Icons.Edit, "Editar la cámara seleccionada", delegate { EditCam(); }));
        ts.Items.Add(Btn("", Icons.Delete, "Quitar la cámara seleccionada", delegate { DeleteCam(); }));
        ts.Items.Add(new ToolStripSeparator());
        ts.Items.Add(Btn("Captura", Icons.Camera, "Guardar una foto (de la seleccionada o de todas)", delegate { Snapshot(); }));
        bRec = Btn("Grabar", Icons.Record, "Grabar vídeo MP4 de la cámara seleccionada", delegate { ToggleRec(); });
        ts.Items.Add(bRec);
        bSolo = Btn("Ver todas", Icons.Grid, "Volver a la cuadrícula con todas las cámaras", delegate { solo = null; LayoutGrid(); });
        ts.Items.Add(bSolo);

        // a la derecha: IA, calidad y menu de herramientas
        var more = new ToolStripDropDownButton("Herramientas") { Image = Icons.Get(Icons.Bolt, Theme.Text, 18), Alignment = ToolStripItemAlignment.Right,
            Padding = new Padding(6, 0, 4, 0), Margin = new Padding(2, 10, 0, 10) };
        more.DropDown.Renderer = new DarkRenderer();
        more.DropDownItems.Add(DarkRenderer.Header("01", "Medidas"));
        more.DropDownItems.Add(MenuEntry("Medidas de la cámara (estatura y distancias)...", Icons.Map, delegate
        {
            if (selected == null) { Tip(); return; }
            using (var d = new GeoDialog(selected)) d.ShowDialog(this);
        }));
        more.DropDownItems.Add(MenuEntry("Alinear las dos cámaras automáticamente...", Icons.Map, delegate
        {
            double tx, ty, ang, em, e9;
            if (!CamAlign.Solve(out tx, out ty, out ang, out em, out e9))
            {
                MessageBox.Show(this, "Todavía no hay datos suficientes (" + CamAlign.Count + " de " + CamAlign.MinPairs + ").\n\n" +
                    "Hace falta que UNA sola persona esté de pie y quieta un momento en varios sitios de la sala, " +
                    "viéndose entera en las dos cámaras. Las dos cámaras tienen que estar ya calibradas.", "Alinear cámaras");
                return;
            }
            if (MessageBox.Show(this, "Resultado:\n" + views[1].Cam.Name + " está a " + tx.ToString("0.00") + " m (x) y " + ty.ToString("0.00") + " m (y) de " +
                views[0].Cam.Name + ", girada " + ang.ToString("0") + "°.\nDiscrepancia entre las dos: " + (em * 100).ToString("0") + " cm (mediana), " +
                (e9 * 100).ToString("0") + " cm (90 %), con " + CamAlign.Count + " parejas.\n\n¿Aplicarlo al plano?", "Alinear cámaras",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            MessageBox.Show(this, CamAlign.Apply(views), "Alinear cámaras");
        }));
        more.DropDownItems.Add(MenuEntry("Copiar dirección de la API de posiciones", Icons.Globe, delegate
        {
            if (PositionApi.Port > 0) { Clipboard.SetText("http://127.0.0.1:" + PositionApi.Port + "/posiciones"); MessageBox.Show(this, "Copiado: http://127.0.0.1:" + PositionApi.Port + "/posiciones"); }
            else MessageBox.Show(this, "La API de posiciones no está activa: " + PositionApi.Error);
        }));
        more.DropDownItems.Add(new ToolStripSeparator());
        more.DropDownItems.Add(DarkRenderer.Header("02", "Cámara"));
        more.DropDownItems.Add(MenuEntry("Optimizar cámara (25 fps, sin H.264+)", Icons.Bolt, delegate { OptimizeCams(); }));
        more.DropDownItems.Add(MenuEntry("Abrir web de la cámara", Icons.Globe, delegate { if (selected != null) Process.Start(selected.Cam.Base + "/"); else Tip(); }));
        more.DropDownItems.Add(new ToolStripSeparator());
        more.DropDownItems.Add(DarkRenderer.Header("03", "Archivos"));
        more.DropDownItems.Add(MenuEntry("Abrir carpeta del programa", Icons.Folder, delegate { Process.Start(App.Dir); }));
        more.DropDownItems.Add(MenuEntry("Ver grabaciones", Icons.Video, delegate { Process.Start(App.Sub("Grabaciones")); }));
        more.DropDownItems.Add(MenuEntry("Ver capturas", Icons.Camera, delegate { Process.Start(App.Sub("Capturas")); }));
        more.DropDownItems.Add(new ToolStripSeparator());
        more.DropDownItems.Add(DarkRenderer.Header("04", "Limpieza"));
        var keep = MenuEntry("Borrar grabaciones de más de...", Icons.Clear, null);
        keep.DropDown.Renderer = new DarkRenderer();
        int[] dVals = { 7, 15, 30, 60, 90, 0 };
        foreach (int dv in dVals)
        {
            int val = dv;
            var mi = new ToolStripMenuItem(val == 0 ? "No borrar nunca" : val + " días") { Checked = Settings.KeepDays == val, ForeColor = Theme.Text };
            mi.Click += delegate
            {
                Settings.KeepDays = val; Settings.Save();
                foreach (ToolStripMenuItem o in keep.DropDownItems) o.Checked = o == mi;
                Cleanup.RunAsync();
            };
            keep.DropDownItems.Add(mi);
        }
        more.DropDownItems.Add(keep);
        more.DropDownItems.Add(MenuEntry("Limpiar grabaciones antiguas ahora", Icons.Delete, delegate { CleanNow(); }));
        ts.Items.Add(more);

        string[] qNames = { "HD · 1280", "Full HD · 1920", "Original" };
        int[] qVals = { 1280, 1920, 0 };
        var quality = new ToolStripDropDownButton { Image = Icons.Get(Icons.Monitor, Theme.Text, 18), Alignment = ToolStripItemAlignment.Right,
            Padding = new Padding(6, 0, 4, 0), Margin = new Padding(2, 10, 0, 10), ToolTipText = "Calidad de la vista" };
        quality.DropDown.Renderer = new DarkRenderer();
        for (int i = 0; i < 3; i++)
        {
            int val = qVals[i]; string name = qNames[i];
            var mi = new ToolStripMenuItem(name) { Checked = Settings.MaxWidth == val, ForeColor = Theme.Text };
            mi.Click += delegate
            {
                Settings.MaxWidth = val; Settings.Save();
                foreach (ToolStripMenuItem o in quality.DropDownItems) o.Checked = o == mi;
                quality.Text = name; Rebuild();
            };
            quality.DropDownItems.Add(mi);
            if (Settings.MaxWidth == val) quality.Text = name;
        }
        if (quality.Text == "") quality.Text = "Full HD · 1920";
        ts.Items.Add(quality);

        var bAi = new ToolStripButton("Detección IA") { Image = Icons.Get(Icons.Person, Theme.Text, 18), CheckOnClick = true,
            Alignment = ToolStripItemAlignment.Right, Padding = new Padding(8, 0, 8, 0), Margin = new Padding(2, 10, 0, 10),
            ToolTipText = "Dibujar recuadro y esqueleto de las personas (pulsa para ver la cámara tal cual)" };
        bAi.Checked = Settings.Ai;
        if (!Pose.Ready) { bAi.Text = "IA no disponible"; bAi.Enabled = false; bAi.ToolTipText = Pose.Error; }
        bAi.CheckedChanged += delegate { Settings.Ai = bAi.Checked; Settings.Save(); };

        var bFaces = new ToolStripButton("Caras") { Image = Icons.Get(Icons.Contact, Theme.Text, 18), CheckOnClick = true,
            Alignment = ToolStripItemAlignment.Right, Padding = new Padding(8, 0, 8, 0), Margin = new Padding(2, 10, 0, 10),
            ToolTipText = "Detectar y reconocer caras (necesita la Detección IA)" };
        bFaces.Checked = Settings.Faces;
        if (!Faces.Ready) { bFaces.Enabled = false; bFaces.ToolTipText = "Caras no disponible: " + Faces.Error; }
        bFaces.CheckedChanged += delegate { Settings.Faces = bFaces.Checked; Settings.Save(); };
        var bMap = new ToolStripButton("Plano") { Image = Icons.Get(Icons.Map, Theme.Text, 18), CheckOnClick = true,
            Alignment = ToolStripItemAlignment.Right, Padding = new Padding(8, 0, 8, 0), Margin = new Padding(2, 10, 0, 10),
            ToolTipText = "Mostrar el plano de la sala con la posición y estatura de cada persona" };
        bMap.Checked = Settings.Map;
        bMap.CheckedChanged += delegate { Settings.Map = bMap.Checked; Settings.Save(); if (solo == map) solo = null; LayoutGrid(); };
        // dron: se marca arrastrando un recuadro sobre el y luego se sigue solo
        bDrone = new ToolStripDropDownButton("Dron") { Image = Icons.Get(Icons.Drone, Theme.Text, 18), Alignment = ToolStripItemAlignment.Right,
            Padding = new Padding(6, 0, 4, 0), Margin = new Padding(2, 10, 0, 10), ToolTipText = "Localizar el dron y calcular el camino hasta cada persona" };
        bDrone.DropDown.Renderer = new DarkRenderer();
        bDrone.DropDownItems.Add(DarkRenderer.Header("01", "Flota"));
        bDrone.DropDownItems.Add(MenuEntry("Drones enrolados (mandos Zentinel Drone)...", Icons.Drone, delegate
        {
            using (var d = new FleetDialog()) d.ShowDialog(this);
        }));
        bDrone.DropDownItems.Add(new ToolStripSeparator());
        bDrone.DropDownItems.Add(DarkRenderer.Header("02", "Seguimiento"));
        bDrone.DropDownItems.Add(MenuEntry("Marcar el dron (arrastra un recuadro sobre él)", Icons.Edit, delegate
        {
            Drone.Marking = true;
            sHint.Text = "Arrastra un recuadro ajustado alrededor del dron en una de las cámaras";
            sHint.ForeColor = Theme.AccentHi;
            foreach (var v in views) v.Cursor = Cursors.Cross;
        }));
        bDrone.DropDownItems.Add(MenuEntry("Olvidar el dron", Icons.Delete, delegate { foreach (var v in views) v.ForgetDrone(); }));
        bDrone.DropDownItems.Add(MenuEntry("Eso no es el dron (no volver a cogerlo ahí)", Icons.Delete, delegate { foreach (var v in views) v.NotTheDrone(); }));
        bDrone.DropDownItems.Add(new ToolStripSeparator());
        bDrone.DropDownItems.Add(DarkRenderer.Header("03", "Detección"));
        // deteccion automatica: IA de drones, comprobada con el aspecto que se guarda cada vez que se marca
        var autoItem = new ToolStripMenuItem("Detectar el dron automáticamente") { ForeColor = Theme.Text, CheckOnClick = true, Checked = Settings.DroneAuto };
        if (!DroneAI.Ready) autoItem.ToolTipText = "IA de drones no disponible (" + DroneAI.Error + "): solo se busca por el aspecto guardado";
        autoItem.CheckedChanged += delegate { Settings.DroneAuto = autoItem.Checked; Settings.Save(); };
        bDrone.DropDownItems.Add(autoItem);
        var lookInfo = new ToolStripMenuItem("") { Enabled = false };
        bDrone.DropDownItems.Add(lookInfo);
        bDrone.DropDownItems.Add(MenuEntry("Borrar el aspecto y los sitios descartados", Icons.Delete, delegate { DroneLook.Forget(); foreach (var v in views) v.ForgetDrone(); }));
        bDrone.DropDownOpening += delegate
        {
            int n = DroneLook.Count, no = DroneLook.NotCount;
            lookInfo.Text = (n == 0 ? "Sin aspecto guardado: márcalo una vez para que lo reconozca" : "Aspecto guardado de " + n + " marcado" + (n == 1 ? "" : "s")) +
                (no > 0 ? " · " + no + " sitio" + (no == 1 ? "" : "s") + " descartado" + (no == 1 ? "" : "s") : "");
        };
        bDrone.DropDownItems.Add(new ToolStripSeparator());
        bDrone.DropDownItems.Add(DarkRenderer.Header("04", "Altura"));
        var altMenu = new ToolStripMenuItem("Altura del dron") { ForeColor = Theme.Text, Image = Icons.Get(Icons.Up, Theme.Text, 16) };
        altMenu.DropDown.Renderer = new DarkRenderer();
        foreach (float a in new[] { 0f, 0.5f, 1f, 1.5f, 2f, 2.5f, 3f })
        {
            float val = a;
            var mi = new ToolStripMenuItem(val == 0 ? "Posado en el suelo" : val.ToString("0.0") + " m") { ForeColor = Theme.Text };
            mi.Click += delegate { Drone.Altitude = val; Drone.AltitudeTime = DateTime.Now; };
            altMenu.DropDownItems.Add(mi);
        }
        altMenu.DropDownOpening += delegate
        {
            foreach (ToolStripMenuItem o in altMenu.DropDownItems)
                o.Checked = o.Text == (Drone.Altitude <= 0.05f ? "Posado en el suelo" : Drone.Altitude.ToString("0.0") + " m");
        };
        bDrone.DropDownItems.Add(altMenu);
        bDrone.DropDownItems.Add(new ToolStripMenuItem("El dron puede mandar su altura a /dron/altura?m=1.5") { Enabled = false });
        // acciones sospechosas: apagado / solo registrar / avisar, y zonas por camara
        var bActs = new ToolStripDropDownButton("Acciones") { Image = Icons.Get(Icons.Warning, Theme.Text, 18), Alignment = ToolStripItemAlignment.Right,
            Padding = new Padding(6, 0, 4, 0), Margin = new Padding(2, 10, 0, 10), ToolTipText = "Detectar caídas, carreras, manos arriba, merodeo y zonas prohibidas" };
        bActs.DropDown.Renderer = new DarkRenderer();
        if (!Pose.Ready) bActs.Enabled = false;
        bActs.DropDownItems.Add(DarkRenderer.Header("01", "Modo"));
        var modeItems = new List<ToolStripMenuItem>();
        string[] modeNames = { "Apagado", "Solo registrar (Diagnostico\\acciones.log)", "Avisar (evento, foto y grabación)" };
        for (int i = 0; i < modeNames.Length; i++)
        {
            int mode = i;
            var mi = new ToolStripMenuItem(modeNames[i]) { ForeColor = Theme.Text };
            mi.Click += delegate { Settings.Actions = mode; Settings.Save(); };
            modeItems.Add(mi); bActs.DropDownItems.Add(mi);
        }
        bActs.DropDownItems.Add(new ToolStripSeparator());
        bActs.DropDownItems.Add(DarkRenderer.Header("02", "Zonas y registro"));
        bActs.DropDownItems.Add(MenuEntry("Editar zonas de la cámara seleccionada", Icons.Edit, delegate
        {
            var v = selected ?? (views.Count > 0 ? views[0] : null);
            if (v == null) return;
            string f = v.Acts.ZonesFile;
            if (!File.Exists(f))
                File.WriteAllText(f,
                    "# Zonas de " + v.Cam.Name + " (coordenadas 0..1 de la imagen: 0,0 arriba a la izquierda, 1,1 abajo a la derecha)" + Environment.NewLine +
                    "# nombre;prohibida|vigilada;HH:mm-HH:mm o *;x,y x,y x,y ..." + Environment.NewLine +
                    "# prohibida: avisa al pisarla (en su horario). vigilada: el merodeo solo cuenta dentro." + Environment.NewLine +
                    "#Puerta;prohibida;22:00-07:00;0.10,0.50 0.30,0.50 0.30,0.95 0.10,0.95" + Environment.NewLine, Encoding.UTF8);
            try { Process.Start("notepad.exe", "\"" + f + "\""); } catch { }
        }));
        bActs.DropDownItems.Add(MenuEntry("Ver registro de acciones", Icons.Video, delegate
        {
            string f = Path.Combine(App.Sub("Diagnostico"), "acciones.log");
            if (!File.Exists(f)) File.WriteAllText(f, "", Encoding.UTF8);
            try { Process.Start("notepad.exe", "\"" + f + "\""); } catch { }
        }));
        bActs.DropDownOpening += delegate { for (int i = 0; i < modeItems.Count; i++) modeItems[i].Checked = Settings.Actions == i; };

        ts.Items.Add(bDrone);
        ts.Items.Add(bMap);
        ts.Items.Add(bFaces);
        ts.Items.Add(bAi);
        ts.Items.Add(bActs);

        // ---- panel de detecciones
        var side = new Panel { Dock = DockStyle.Right, Width = 340, BackColor = Theme.Panel, Padding = new Padding(16, 14, 12, 12) };
        side.Paint += delegate(object s, PaintEventArgs pe) { using (var p = new Pen(Theme.Border)) pe.Graphics.DrawLine(p, 0, 0, 0, side.Height); };
        var head = new Panel { Dock = DockStyle.Top, Height = 44, BackColor = Theme.Panel };
        var hTitle = new Label { Text = Theme.DisplayText("Detecciones"), Font = Theme.Display(8.5f), ForeColor = Theme.Text, AutoSize = true, Location = new Point(0, 6) };
        logCount.Font = Theme.Ui(8.5f); logCount.ForeColor = Theme.Dim; logCount.AutoSize = true; logCount.Location = new Point(1, 26);
        logCount.Text = "Sin eventos";
        var bFolder = new FlatBtn("", false) { Glyph = Icons.Folder, Width = 34, Height = 32, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        var bClear = new FlatBtn("", false) { Glyph = Icons.Clear, Width = 34, Height = 32, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        bFolder.Location = new Point(head.Width - 34, 4); bClear.Location = new Point(head.Width - 72, 4);
        head.Resize += delegate { bFolder.Left = head.Width - 34; bClear.Left = head.Width - 72; };
        var tt = new ToolTip();
        tt.SetToolTip(bFolder, "Abrir las fotos de los eventos"); tt.SetToolTip(bClear, "Vaciar la lista");
        bFolder.Click += delegate { Process.Start(App.Sub("Eventos")); };
        bClear.Click += delegate { log.Items.Clear(); UpdateLogInfo(); };
        head.Controls.Add(hTitle); head.Controls.Add(logCount); head.Controls.Add(bFolder); head.Controls.Add(bClear);
        var gap = new Panel { Dock = DockStyle.Top, Height = 8, BackColor = Theme.Panel };
        log.Dock = DockStyle.Fill;
        log.DoubleClick += delegate { Process.Start(App.Sub("Eventos")); };
        logEmpty.Text = "Aún no hay detecciones.\nCuando una cámara vea a alguien aparecerá aquí.";
        logEmpty.ForeColor = Theme.Dim; logEmpty.BackColor = Theme.Panel; logEmpty.TextAlign = ContentAlignment.TopCenter;
        logEmpty.Dock = DockStyle.Fill; logEmpty.Padding = new Padding(10, 40, 10, 0);
        side.Width = 360;

        // ---- panel de caras (arriba del de detecciones)
        var facePanel = new Panel { Dock = DockStyle.Top, Height = 400, BackColor = Theme.Panel };
        var fHead = new Panel { Dock = DockStyle.Top, Height = 44, BackColor = Theme.Panel };
        fHead.Controls.Add(new Label { Text = Theme.DisplayText("Caras"), Font = Theme.Display(8.5f), ForeColor = Theme.Text, AutoSize = true, Location = new Point(0, 6) });
        faceCount.Font = Theme.Ui(8.5f); faceCount.ForeColor = Theme.Dim; faceCount.AutoSize = true; faceCount.Location = new Point(1, 26);
        fHead.Controls.Add(faceCount);
        var bFaceFolder = new FlatBtn("", false) { Glyph = Icons.Folder, Width = 34, Height = 32, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        var bFaceClear = new FlatBtn("", false) { Glyph = Icons.Clear, Width = 34, Height = 32, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        fHead.Resize += delegate { bFaceFolder.Left = fHead.Width - 34; bFaceClear.Left = fHead.Width - 72; bFaceFolder.Top = bFaceClear.Top = 4; };
        tt.SetToolTip(bFaceFolder, "Abrir la carpeta de caras guardadas");
        tt.SetToolTip(bFaceClear, "Quitar de la lista los desconocidos");
        bFaceFolder.Click += delegate { Process.Start(App.Sub("Caras")); };
        bFaceClear.Click += delegate { Faces.ClearUnknown(); RefreshFaces(true); };
        fHead.Controls.Add(bFaceFolder); fHead.Controls.Add(bFaceClear);
        faces.Dock = DockStyle.Fill;
        faceEmpty.Text = Faces.Ready ? "Aún no se ha visto ninguna cara.\nCuando alguien mire a una cámara aparecerá aquí."
                                     : "Reconocimiento de caras no disponible:\n" + Faces.Error;
        faceEmpty.ForeColor = Theme.Dim; faceEmpty.BackColor = Theme.Panel; faceEmpty.TextAlign = ContentAlignment.TopCenter;
        faceEmpty.Dock = DockStyle.Fill; faceEmpty.Padding = new Padding(10, 30, 10, 0);
        faces.MouseClick += delegate(object s, MouseEventArgs me)
        {
            int i = faces.IndexFromPoint(me.Location);
            if (i < 0) return;
            var id = faces.Items[i] as Identity;
            if (me.Button == MouseButtons.Left && id != null && !id.Known) NameFace(id);
        };
        var faceMenu = new ContextMenuStrip { Renderer = new DarkRenderer() };
        var miName = MenuEntry("Poner nombre", Icons.Edit, delegate { var id = faces.SelectedItem as Identity; if (id != null) NameFace(id); });
        var miForget = MenuEntry("Olvidar esta cara", Icons.Delete, delegate { var id = faces.SelectedItem as Identity; if (id != null) ForgetFace(id); });
        faceMenu.Items.Add(miName); faceMenu.Items.Add(miForget);
        faces.MouseDown += delegate(object s, MouseEventArgs me)
        {
            if (me.Button != MouseButtons.Right) return;
            int i = faces.IndexFromPoint(me.Location);
            if (i < 0) return;
            faces.SelectedIndex = i;
            var id = faces.Items[i] as Identity;
            miName.Text = id != null && id.Known ? "Cambiar nombre" : "Poner nombre";
            faceMenu.Show(faces, me.Location);
        };
        facePanel.Controls.Add(faces); facePanel.Controls.Add(faceEmpty);
        facePanel.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 6, BackColor = Theme.Panel });
        facePanel.Controls.Add(fHead);
        var split = new Splitter { Dock = DockStyle.Top, Height = 14, BackColor = Theme.Panel, MinSize = 150, MinExtra = 150 };
        split.Paint += delegate(object s, PaintEventArgs pe)
        {
            using (var p = new Pen(Theme.Border)) pe.Graphics.DrawLine(p, 0, split.Height / 2, split.Width, split.Height / 2);
        };

        side.Controls.Add(log); side.Controls.Add(logEmpty); side.Controls.Add(gap); side.Controls.Add(head);
        side.Controls.Add(split); side.Controls.Add(facePanel);

        // ---- barra de estado
        var ss = new StatusStrip { Renderer = new DarkRenderer(), SizingGrip = false, Padding = new Padding(14, 4, 14, 4), Font = Theme.Ui(8.75f),
            BackColor = Theme.Panel, ForeColor = Theme.Dim };
        sOnline = new ToolStripStatusLabel { ForeColor = Theme.Dim, Margin = new Padding(0, 0, 18, 0) };
        sAi = new ToolStripStatusLabel { ForeColor = Theme.Dim, Margin = new Padding(0, 0, 18, 0), Image = Icons.Get(Icons.Cpu, Theme.Dim, 16) };
        sRec = new ToolStripStatusLabel { ForeColor = Theme.Dim, Image = Icons.Get(Icons.Record, Theme.Dim, 16) };
        sHint = new ToolStripStatusLabel { ForeColor = Theme.Dim, Spring = true, TextAlign = ContentAlignment.MiddleRight,
            Text = "Clic: seleccionar  ·  Doble clic: pantalla completa" };
        sGeo = new ToolStripStatusLabel { ForeColor = Theme.Dim, Margin = new Padding(18, 0, 0, 0), Image = Icons.Get(Icons.Map, Theme.Dim, 16) };
        ss.Items.AddRange(new ToolStripItem[] { sOnline, sAi, sRec, sGeo, sHint });

        grid.Dock = DockStyle.Fill; grid.BackColor = Theme.Bg; grid.Padding = new Padding(16);
        grid.Resize += delegate { LayoutGrid(); };

        Controls.Add(grid); Controls.Add(side); Controls.Add(ts); Controls.Add(ss);

        var statusTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        statusTimer.Tick += delegate { UpdateStatus(); };
        statusTimer.Start();
        // parejas para alinear las camaras entre si
        var alignTimer = new System.Windows.Forms.Timer { Interval = 250 };
        alignTimer.Tick += delegate { try { CamAlign.Feed(views); } catch { } };
        alignTimer.Start();

        // borrado automatico: al arrancar y despues cada hora
        var cleanTimer = new System.Windows.Forms.Timer { Interval = 3600 * 1000 };
        cleanTimer.Tick += delegate { Cleanup.RunAsync(); };
        cleanTimer.Start();
        Cleanup.RunAsync();

        map = new MapView(delegate { return views; });
        map.DoubleClicked2 += delegate { solo = solo == map ? null : (Control)map; LayoutGrid(); };
        // posiciones para el dron u otros programas: http://127.0.0.1:<puerto>/posiciones
        PositionApi.Start(Settings.ApiPort, delegate
        {
            try
            {
                List<CamView> vs = null;
                Invoke((Action)delegate { vs = new List<CamView>(views); });
                return PositionApi.Json(vs);
            }
            catch { return "{\"error\":\"no disponible\"}"; }
        });
        // camaras de vigilancia para la pestana «Camaras» del mando (sin la del propio dron)
        // mandos Hugin: al aceptar uno se crea su camara de dron; al quitarlo, se borra
        Fleet.Changed += delegate(Enrolled e, bool added)
        {
            try
            {
                BeginInvoke((Action)delegate
                {
                    string ip = "http://127.0.0.1:" + e.Port + "/";
                    var have = cams.FirstOrDefault(c => c.IsDrone && c.Ip.TrimEnd('/') == ip.TrimEnd('/'));
                    if (added && have == null) cams.Add(new Cam { Name = "Dron " + e.Name.Replace("Mando ", ""), Ip = ip, Pass = "" });
                    else if (!added && have != null) cams.Remove(have);
                    else { Rebuild(); return; } // ya estaba: solo se refresca su estado
                    Store.Save(cams); Rebuild();
                });
            }
            catch { }
        };
        Fleet.Start();
        PositionApi.Cams = delegate
        {
            var list = new List<CamView>();
            try { Invoke((Action)delegate { foreach (var v in views) if (!v.Cam.IsDrone) list.Add(v); }); } catch { }
            return list;
        };

        cams = Store.Load();
        Rebuild();
        UpdateStatus();
        UpdateLogInfo();
        FormClosing += delegate { statusTimer.Stop(); foreach (var v in views) { v.Stop(); v.Geo.Save(); } Thread.Sleep(600); };
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.DarkTitle(this); }

    ToolStripButton Btn(string text, string glyph, string tip, EventHandler h)
    {
        var b = new ToolStripButton(text)
        {
            Image = Icons.Get(glyph, Theme.Text, 18), ToolTipText = tip, ForeColor = Theme.Text,
            DisplayStyle = text == "" ? ToolStripItemDisplayStyle.Image : ToolStripItemDisplayStyle.ImageAndText,
            Padding = new Padding(8, 0, 8, 0), Margin = new Padding(2, 10, 2, 10), AutoSize = true
        };
        b.Click += h; return b;
    }

    ToolStripMenuItem MenuEntry(string text, string glyph, EventHandler h)
    {
        var m = new ToolStripMenuItem(text) { Image = Icons.Get(glyph, Theme.Text, 16), ForeColor = Theme.Text, Padding = new Padding(4, 6, 4, 6) };
        m.Click += h; return m;
    }

    void UpdateStatus()
    {
        // mando que pide enrolarse: el boton Dron lo dice en ambar hasta que se acepta o rechaza
        int pend = Fleet.Pending().Count;
        if (bDrone != null && pend != lastPending)
        {
            lastPending = pend;
            bDrone.Text = pend > 0 ? "Dron · " + pend + " pide enrolarse" : "Dron";
            bDrone.ForeColor = pend > 0 ? Theme.Amber : Theme.Text;
        }
        int on = 0, rec = 0, ms = 0, ppl = 0;
        foreach (var v in views) { if (v.Online) on++; if (v.Recording) rec++; ms = Math.Max(ms, v.AiLoopMs); ppl += v.PeopleNow; }
        sOnline.Image = Icons.Get(Icons.Wifi, on == views.Count && on > 0 ? Theme.Green : Theme.Amber, 16);
        sOnline.Text = on + " de " + views.Count + " cámaras en línea";
        sAi.Text = !Pose.Ready ? "IA no disponible" : (!Settings.Ai ? "IA desactivada" :
            "IA en " + Pose.Device + " · " + ppl + (ppl == 1 ? " persona" : " personas") + " · " + ms + " ms");
        sRec.Text = rec == 0 ? "Sin grabaciones" : rec + (rec == 1 ? " grabando" : " grabando");
        sRec.ForeColor = rec > 0 ? Theme.SoftRed : Theme.Dim;
        sRec.Image = Icons.Get(Icons.Record, rec > 0 ? Theme.Red : Theme.Dim, 16);
        bSolo.Visible = solo != null;
        UpdateRecButton();
        RefreshFaces(false);
        // medidas: resumen por camara
        var parts = new List<string>();
        bool allOk = views.Count > 0;
        foreach (var v in views)
        {
            var g = v.Geo;
            string st = !g.Ready ? (g.Samples < CamGeo.MinSamples ? "calibrando " + g.Samples + "/" + CamGeo.MinSamples : "calibrando") : (g.LensFov > 0 ? "OK" : "lente supuesta");
            if (!g.Ready || g.LensFov <= 0) allOk = false;
            parts.Add(v.Cam.Name + ": " + st);
        }
        if (views.Count >= 2) parts.Add("alinear " + Math.Min(CamAlign.Count, CamAlign.MinPairs) + "/" + CamAlign.MinPairs);
        sGeo.Text = "Medidas · " + string.Join(" · ", parts.ToArray());
        sGeo.ForeColor = allOk ? Theme.Dim : Theme.Amber;
    }

    // rehace la lista de caras si hay cambios; si no, la repinta de vez en cuando para el "hace x min"
    void RefreshFaces(bool force)
    {
        int ver = Faces.Version;
        if (!force && ver == faceVersion)
        {
            if ((DateTime.Now - faceRepaint).TotalSeconds >= 10) { faceRepaint = DateTime.Now; faces.Invalidate(); }
            return;
        }
        faceVersion = ver; faceRepaint = DateTime.Now;
        var all = Faces.All();
        bool same = all.Count == faces.Items.Count;
        for (int i = 0; same && i < all.Count; i++) same = ReferenceEquals(all[i], faces.Items[i]);
        if (same) faces.Invalidate();
        else
        {
            // la lista va de lo mas reciente a lo mas antiguo: al cambiar, volver arriba
            object sel = faces.SelectedItem;
            faces.BeginUpdate();
            faces.Items.Clear();
            foreach (var id in all) faces.Items.Add(id);
            if (sel != null && faces.Items.Contains(sel)) faces.SelectedItem = sel;
            if (faces.Items.Count > 0) faces.TopIndex = 0;
            faces.EndUpdate();
        }
        int nk = 0; foreach (var id in all) if (id.Known) nk++;
        faceEmpty.Visible = all.Count == 0; faces.Visible = all.Count > 0;
        faceCount.Text = all.Count == 0 ? (Faces.Ready ? "Nadie todavía" : "No disponible")
            : nk + (nk == 1 ? " conocida" : " conocidas") + " · " + (all.Count - nk) + " sin nombre";
    }

    void NameFace(Identity id)
    {
        using (var d = new NameDialog(id, Faces.KnownNames()))
            if (d.ShowDialog(this) == DialogResult.OK) { Faces.SetName(id, d.Result); RefreshFaces(true); }
    }

    void ForgetFace(Identity id)
    {
        string q = id.Known ? "¿Olvidar a \"" + id.Name + "\"? Se borran sus huellas guardadas y dejará de reconocerla."
                            : "¿Quitar \"" + id.Label + "\" de la lista?";
        if (MessageBox.Show(this, q, "Olvidar cara", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        Faces.Forget(id); RefreshFaces(true);
    }

    void UpdateLogInfo()
    {
        int n = log.Items.Count;
        logEmpty.Visible = n == 0; log.Visible = n > 0;
        logCount.Text = n == 0 ? "Sin eventos" : n + (n == 1 ? " evento" : " eventos") + " · doble clic para ver fotos";
    }

    void CleanNow()
    {
        string rule = (Settings.KeepDays > 0 ? "más de " + Settings.KeepDays + " días" : "sin límite de días") +
                      (Settings.MaxGB > 0 ? " o por encima de " + Settings.MaxGB + " GB en total" : "");
        int n; long b;
        Cursor = Cursors.WaitCursor;
        try { Cleanup.Run(out n, out b); }
        finally { Cursor = Cursors.Default; }
        MessageBox.Show(this, (n == 0 ? "No había nada que borrar." : "Borrados " + n + " archivos (" + (b / 1048576.0).ToString("0.0") + " MB).") +
            "\n\nRegla: grabaciones y fotos de eventos con " + rule + ".\nLas capturas manuales no se borran.", "Limpieza");
    }

    void Tip() { MessageBox.Show(this, "Primero haz clic en una cámara para seleccionarla.", "Zentinel Cámara"); }

    void Rebuild()
    {
        foreach (var v in views) { v.Stop(); v.Dispose(); }
        views.Clear(); selected = null; solo = null;
        foreach (var c in cams)
        {
            var v = new CamView(c);
            v.Clicked += Select;
            v.DoubleClicked2 += delegate(CamView x) { solo = solo == x ? null : x; LayoutGrid(); };
            v.Detection += OnDetection;
            v.DroneMarked += delegate(CamView x)
            {
                // un solo dron: se olvida en las demas camaras
                foreach (var o in views) { o.Cursor = Cursors.Hand; if (o != x) o.ForgetDrone(); }
                sHint.Text = "Clic: seleccionar  ·  Doble clic: pantalla completa"; sHint.ForeColor = Theme.Dim;
            };
            views.Add(v);
        }
        LayoutGrid();
        foreach (var v in views) v.Start();
        UpdateRecButton();
    }

    void LayoutGrid()
    {
        // reparte las camaras en la cuadricula que deja el video 16:9 mas grande y centra el bloque
        var show = new List<Control>();
        if (solo != null) show.Add(solo);
        else { show.AddRange(views.Cast<Control>()); if (Settings.Map && map != null) show.Add(map); }
        grid.SuspendLayout();
        foreach (Control c in grid.Controls.Cast<Control>().ToList()) if (!show.Contains(c)) grid.Controls.Remove(c);
        foreach (var v in show) if (!grid.Controls.Contains(v)) grid.Controls.Add(v);
        int n = show.Count;
        var area = grid.DisplayRectangle;
        const int gap = 14, chromeW = 20, chromeH = 46 + 10;
        if (n > 0 && area.Width > 50 && area.Height > 50)
        {
            int bestC = 1; float bestS = 0;
            for (int c = 1; c <= n; c++)
            {
                int r = (n + c - 1) / c;
                float cw = (area.Width - gap * (c - 1)) / (float)c, ch = (area.Height - gap * (r - 1)) / (float)r;
                float s = Math.Min((cw - chromeW) / 16f, (ch - chromeH) / 9f);
                if (s > bestS) { bestS = s; bestC = c; }
            }
            int cols = bestC, rows = (n + cols - 1) / cols;
            int w = (int)(16 * bestS) + chromeW, h = (int)(9 * bestS) + chromeH;
            int blockH = rows * h + gap * (rows - 1);
            int y0 = area.Y + (area.Height - blockH) / 2;
            for (int i = 0; i < n; i++)
            {
                int row = i / cols, col = i % cols;
                int inRow = Math.Min(cols, n - row * cols);
                int rowW = inRow * w + gap * (inRow - 1);
                int x0 = area.X + (area.Width - rowW) / 2;
                show[i].Dock = DockStyle.None;
                show[i].Bounds = new Rectangle(x0 + col * (w + gap), y0 + row * (h + gap), w, h);
            }
        }
        grid.ResumeLayout();
    }

    void Select(CamView v)
    {
        selected = v;
        foreach (var x in views) x.Selected = x == v;
        UpdateRecButton();
    }

    void UpdateRecButton()
    {
        bool r = selected != null && selected.Recording;
        string t = r ? "Parar" : "Grabar";
        if (bRec.Text != t)
        {
            bRec.Text = t;
            bRec.Image = Icons.Get(r ? Icons.Stop : Icons.Record, r ? Theme.Red : Theme.Text, 18);
        }
    }

    void OnDetection(CamView v, string label, bool human)
    {
        if (IsDisposed) return;
        bool snap = false;
        lock (lastSnap)
        {
            DateTime last;
            if (!lastSnap.TryGetValue(v, out last) || (DateTime.Now - last).TotalSeconds >= 3) { lastSnap[v] = DateTime.Now; snap = true; }
        }
        // la foto se descarga aparte para no frenar el hilo de alarmas ni el de la IA
        if (snap) ThreadPool.QueueUserWorkItem(delegate { try { v.SaveSnapshot("Eventos"); } catch { } });
        string line = DateTime.Now.ToString("dd/MM HH:mm:ss") + "  " + v.Cam.Name + ": " + label;
        try { File.AppendAllText(Path.Combine(App.Sub("Eventos"), "eventos.log"), line + Environment.NewLine, Encoding.UTF8); } catch { }
        try
        {
            BeginInvoke((Action)delegate
            {
                log.Items.Insert(0, new EventItem { Time = DateTime.Now, Cam = v.Cam.Name, Text = label, Human = human });
                while (log.Items.Count > 500) log.Items.RemoveAt(log.Items.Count - 1);
                UpdateLogInfo();
                UpdateRecButton();
            });
        }
        catch { }
    }

    void AddCam()
    {
        using (var d = new CamDialog(null))
            if (d.ShowDialog(this) == DialogResult.OK) { cams.Add(d.Result); Store.Save(cams); Rebuild(); }
    }

    void EditCam()
    {
        if (selected == null) { Tip(); return; }
        int i = cams.IndexOf(selected.Cam);
        using (var d = new CamDialog(selected.Cam))
            if (d.ShowDialog(this) == DialogResult.OK) { cams[i] = d.Result; Store.Save(cams); Rebuild(); }
    }

    void DeleteCam()
    {
        if (selected == null) { Tip(); return; }
        if (MessageBox.Show(this, "¿Quitar \"" + selected.Cam.Name + "\" de la lista?", "Eliminar",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        cams.Remove(selected.Cam); Store.Save(cams); Rebuild();
    }

    // Pone el canal principal a 25 fps y desactiva H.264+/H.265+ (menos retraso) via ISAPI
    void OptimizeCams()
    {
        var targets = selected != null ? new List<CamView> { selected } : views;
        string names = string.Join(", ", targets.ConvertAll(delegate(CamView v) { return v.Cam.Name; }).ToArray());
        if (MessageBox.Show(this, "Se cambiará la configuración de: " + names +
            "\n\n• Fotogramas del canal principal: 25 fps\n• H.264+ / H.265+: desactivado (menos retraso)\n\nEl vídeo se cortará un momento. ¿Continuar?",
            "Optimizar cámara", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        Cursor = Cursors.WaitCursor;
        var sb = new StringBuilder();
        foreach (var v in targets)
        {
            string r;
            try { r = Optimize(v.Cam); } catch (Exception ex) { r = "Error: " + ex.Message; }
            sb.AppendLine(v.Cam.Name + ": " + r);
        }
        Cursor = Cursors.Default;
        MessageBox.Show(this, sb.ToString(), "Optimizar cámara");
    }

    static string Optimize(Cam c)
    {
        if (string.IsNullOrEmpty(c.Pass)) return "sin contraseña configurada";
        string url = c.Base + "/ISAPI/Streaming/channels/" + c.MainChannel;
        var creds = c.Creds(url);
        var get = (HttpWebRequest)WebRequest.Create(url);
        get.Credentials = creds; get.Timeout = 8000;
        string xml;
        using (var resp = get.GetResponse()) using (var rd = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) xml = rd.ReadToEnd();
        // diagnostico: configuracion del canal tal cual la da la camara (no contiene contrasenas)
        try { File.WriteAllText(Path.Combine(App.Sub("Diagnostico"), App.Safe(c.Name) + "_canal.xml"), xml, Encoding.UTF8); } catch { }
        try
        {
            var g2 = (HttpWebRequest)WebRequest.Create(url + "/capabilities");
            g2.Credentials = creds; g2.Timeout = 8000;
            using (var resp = g2.GetResponse()) using (var rd = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                File.WriteAllText(Path.Combine(App.Sub("Diagnostico"), App.Safe(c.Name) + "_capacidades.xml"), rd.ReadToEnd(), Encoding.UTF8);
        }
        catch { }

        var before = new List<string>();
        var mFps = Regex.Match(xml, @"<maxFrameRate>(\d+)</maxFrameRate>");
        if (mFps.Success) before.Add((int.Parse(mFps.Groups[1].Value) / 100) + " fps");
        string newXml = Regex.Replace(xml, @"<maxFrameRate>\d+</maxFrameRate>", "<maxFrameRate>2500</maxFrameRate>");
        bool smartOn = Regex.IsMatch(newXml, @"<SmartCodec[^>]*>\s*<enabled>true</enabled>", RegexOptions.Singleline);
        before.Add("H.264+ " + (smartOn ? "activado" : "desactivado"));
        newXml = Regex.Replace(newXml, @"(<SmartCodec[^>]*>\s*<enabled>)true(</enabled>)", "$1false$2", RegexOptions.Singleline);
        if (newXml == xml) return "ya estaba optimizada (" + string.Join(", ", before.ToArray()) + ")";

        var put = (HttpWebRequest)WebRequest.Create(url);
        put.Method = "PUT"; put.Credentials = creds; put.Timeout = 15000; put.ContentType = "application/xml";
        byte[] body = Encoding.UTF8.GetBytes(newXml);
        put.ContentLength = body.Length;
        using (var s = put.GetRequestStream()) s.Write(body, 0, body.Length);
        string res;
        try
        {
            using (var resp = put.GetResponse()) using (var rd = new StreamReader(resp.GetResponseStream())) res = rd.ReadToEnd();
        }
        catch (WebException ex)
        {
            string detail = "";
            if (ex.Response != null) using (var rd = new StreamReader(ex.Response.GetResponseStream())) detail = rd.ReadToEnd();
            var sub = Regex.Match(detail, @"<subStatusCode>([^<]+)</subStatusCode>");
            return "la cámara rechazó el cambio" + (sub.Success ? " (" + sub.Groups[1].Value + ")" : " (" + ex.Message + ")");
        }
        // volver a leer para informar de lo que la camara ha aplicado de verdad
        string now = "";
        try
        {
            Thread.Sleep(1500);
            var chk = (HttpWebRequest)WebRequest.Create(url);
            chk.Credentials = creds; chk.Timeout = 8000;
            string x2;
            using (var resp = chk.GetResponse()) using (var rd = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) x2 = rd.ReadToEnd();
            var f2 = Regex.Match(x2, @"<maxFrameRate>(\d+)</maxFrameRate>");
            var res2 = Regex.Match(x2, @"<videoResolutionWidth>(\d+)</videoResolutionWidth>\s*<videoResolutionHeight>(\d+)</videoResolutionHeight>");
            bool s2 = Regex.IsMatch(x2, @"<SmartCodec[^>]*>\s*<enabled>true</enabled>", RegexOptions.Singleline);
            now = (res2.Success ? res2.Groups[1].Value + "x" + res2.Groups[2].Value + ", " : "") +
                  (f2.Success ? (int.Parse(f2.Groups[1].Value) / 100) + " fps, " : "") + "H.264+ " + (s2 ? "activado" : "desactivado");
            if (f2.Success && int.Parse(f2.Groups[1].Value) < 2500) now += "  (la cámara no admite 25 fps a esta resolución)";
        }
        catch { now = "(no se pudo releer)"; }
        string after = "antes: " + string.Join(", ", before.ToArray()) + "  →  ahora: " + now;
        if (res.Contains("<statusCode>7</statusCode>")) return "cambiado, la cámara pide reiniciar. " + after;
        return "OK. " + after;
    }

    void Snapshot()
    {
        var targets = selected != null ? new List<CamView> { selected } : views;
        int ok = 0;
        Cursor = Cursors.WaitCursor;
        foreach (var v in targets) if (v.SaveSnapshot("Capturas") != null) ok++;
        Cursor = Cursors.Default;
        MessageBox.Show(this, ok > 0 ? ok + " captura(s) guardada(s) en la carpeta Capturas." : "Aún no hay imagen que capturar.");
    }

    void ToggleRec()
    {
        if (selected == null) { Tip(); return; }
        if (selected.Recording)
        {
            string p = selected.StopRecording();
            if (p != null) MessageBox.Show(this, "Grabación guardada (MP4):\n" + p);
        }
        else if (!selected.StartManualRecording())
            MessageBox.Show(this, "Esta cámara no tiene contraseña configurada.");
        UpdateRecButton();
    }
}
