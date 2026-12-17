// Seguimiento del dron en la imagen y vector dron -> persona.
//
// El dron se puede marcar con un recuadro (arrastrando sobre el video) y desde ahi se sigue por apariencia: correlacion normalizada (NCC) de una plantilla en
// gris, buscando cerca de la ultima posicion, con ajuste de tamano y actualizacion lenta de la plantilla.
// Si se pierde, se busca en toda la imagen.
//
// Deteccion automatica (sin marcar): cuando no se esta siguiendo, una IA YOLO de drones (ia\dron.onnx, YOLOv5s
// de una clase) busca por trozos de la imagen (el dron es pequeno y a 416 px desapareceria). Como en interior
// confunde paneles del techo y ruedas de mesa con drones, cada candidato se compara con el aspecto del dron que
// el usuario marco alguna vez (Calibracion\dron_aspecto.txt), y solo se acepta si se parece. Ademas, con el
// aspecto guardado el seguimiento busca el dron por toda la imagen al arrancar, aunque la IA no lo vea.
//
// Posicion: con una sola camara, un punto de la imagen es un rayo; para saber donde esta el dron hace
// falta su altura. Posado = 0 (se usa la parte de abajo del recuadro); en vuelo, la altura la da el propio
// dron (barometro / sensor) por la API: /dron/altura?m=1.5
// El vector dron -> persona se calcula en la misma imagen y con el mismo modelo, asi que buena parte de los
// errores de calibracion (escala, inclinacion) afectan igual a los dos y se compensan en parte.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Diagnostics;

class DroneTracker
{
    public volatile bool Active;
    public RectangleF Box;           // en coordenadas del fotograma
    public float Score;
    public DateTime Seen = DateTime.MinValue;
    public bool Lost { get { return !Active || (DateTime.Now - Seen).TotalSeconds > 1.0; } }

    float[] tmpl; int tw, th;        // plantilla en gris (media 0, norma 1)
    float L = 1;                     // pixeles del fotograma por pixel de trabajo
    float[] gray; int gw, gh;
    int updates; DateTime lastGlobal = DateTime.MinValue;
    const int MaxT = 32;             // la plantilla se reduce a 32 px como maximo
    readonly object sync = new object();

    public void Clear() { lock (sync) { Active = false; tmpl = null; } }

    // empezar a buscar (por toda la imagen) un dron con este aspecto guardado, sin haberlo visto aun
    public void Arm(DroneLook.Look lk, int w, int h)
    {
        lock (sync)
        {
            L = Math.Max(1f, Math.Max(lk.W, lk.H) / MaxT);
            tw = lk.TW; th = lk.TH; tmpl = (float[])lk.T.Clone();
            Box = new RectangleF((w - lk.W) / 2, (h - lk.H) / 2, lk.W, lk.H);
            Score = 0; Seen = DateTime.MinValue; lastGlobal = DateTime.MinValue; updates = 0; Active = true;
        }
    }

    // aspecto actual de la plantilla (para buscarlo fuera, en el hilo de busqueda)
    public DroneLook.Look Export(string cam)
    {
        lock (sync)
        {
            if (!Active || tmpl == null) return null;
            return new DroneLook.Look { Cam = cam, FrameW = (int)Math.Round(gw * L), W = Box.Width, H = Box.Height, TW = tw, TH = th, T = (float[])tmpl.Clone() };
        }
    }

    // tamano de plantilla que usaria el seguimiento para un recuadro asi
    public static void TemplateSize(float bw, float bh, out int w, out int h)
    {
        float l = Math.Max(1f, Math.Max(bw, bh) / MaxT);
        w = Math.Max(6, (int)Math.Round(bw / l)); h = Math.Max(6, (int)Math.Round(bh / l));
    }

    void BuildGray(byte[] f, int w, int h)
    {
        gw = Math.Max(8, (int)(w / L)); gh = Math.Max(8, (int)(h / L));
        if (gray == null || gray.Length != gw * gh) gray = new float[gw * gh];
        for (int y = 0; y < gh; y++)
        {
            int sy = Math.Min(h - 1, (int)((y + 0.5f) * L));
            for (int x = 0; x < gw; x++)
            {
                int sx = Math.Min(w - 1, (int)((x + 0.5f) * L));
                int i = (sy * w + sx) * 3;
                gray[y * gw + x] = (f[i] + f[i + 1] * 2 + f[i + 2]) * 0.25f;
            }
        }
    }

    // parche de la imagen de trabajo (bilineal) al tamano de la plantilla, normalizado
    float[] Patch(float cx, float cy, float pw, float ph)
    {
        var p = new float[tw * th];
        double s = 0;
        for (int y = 0; y < th; y++)
            for (int x = 0; x < tw; x++)
            {
                float gx = cx - pw / 2 + (x + 0.5f) * pw / tw - 0.5f, gy = cy - ph / 2 + (y + 0.5f) * ph / th - 0.5f;
                int x0 = (int)Math.Floor(gx), y0 = (int)Math.Floor(gy);
                float fx = gx - x0, fy = gy - y0;
                float v = G(x0, y0) * (1 - fx) * (1 - fy) + G(x0 + 1, y0) * fx * (1 - fy) + G(x0, y0 + 1) * (1 - fx) * fy + G(x0 + 1, y0 + 1) * fx * fy;
                p[y * tw + x] = v; s += v;
            }
        Norm(p, (float)(s / p.Length));
        return p;
    }

    float G(int x, int y) { x = Math.Max(0, Math.Min(gw - 1, x)); y = Math.Max(0, Math.Min(gh - 1, y)); return gray[y * gw + x]; }

    static void Norm(float[] p, float mean)
    {
        double q = 0;
        for (int i = 0; i < p.Length; i++) { p[i] -= mean; q += p[i] * p[i]; }
        float n = (float)Math.Sqrt(q);
        if (n < 1e-3f) n = 1e-3f;
        for (int i = 0; i < p.Length; i++) p[i] /= n;
    }

    public void Init(byte[] f, int w, int h, RectangleF r)
    {
        lock (sync)
        {
            r.Intersect(new RectangleF(0, 0, w, h));
            if (r.Width < 4 || r.Height < 4) return;
            L = Math.Max(1f, Math.Max(r.Width, r.Height) / MaxT);
            tw = Math.Max(6, (int)Math.Round(r.Width / L)); th = Math.Max(6, (int)Math.Round(r.Height / L));
            BuildGray(f, w, h);
            tmpl = Patch((r.X + r.Width / 2) / L, (r.Y + r.Height / 2) / L, r.Width / L, r.Height / L);
            Box = r; Score = 1; Seen = DateTime.Now; Active = true; updates = 0;
        }
    }

    // NCC de la plantilla con la imagen en la posicion (x,y) = esquina superior izquierda, sin escalar
    float Ncc(int x, int y)
    {
        if (x < 0 || y < 0 || x + tw > gw || y + th > gh) return -1;
        double s = 0, s2 = 0, c = 0;
        for (int j = 0; j < th; j++)
        {
            int row = (y + j) * gw + x, trow = j * tw;
            for (int i = 0; i < tw; i++)
            {
                float v = gray[row + i];
                s += v; s2 += v * v; c += v * tmpl[trow + i];
            }
        }
        int n = tw * th;
        double var = s2 - s * s / n;
        if (var < 1e-3) return -1;
        // la plantilla tiene media 0, asi que sum(T*(I-media)) = sum(T*I)
        return (float)(c / Math.Sqrt(var));
    }

    void Search(int x0, int y0, int x1, int y1, int step, ref float best, ref int bx, ref int by)
    {
        for (int y = y0; y <= y1; y += step)
            for (int x = x0; x <= x1; x += step)
            {
                float v = Ncc(x, y);
                if (v > best) { best = v; bx = x; by = y; }
            }
    }

    // mejor parecido fuera del entorno del ganador: si el dron no destaca sobre el resto, no es fiable
    float Second(int x0, int y0, int x1, int y1, int step, int bx, int by)
    {
        float s = -1;
        for (int y = y0; y <= y1; y += step)
            for (int x = x0; x <= x1; x += step)
            {
                if (Math.Abs(x - bx) < tw && Math.Abs(y - by) < th) continue;
                float v = Ncc(x, y);
                if (v > s) { s = v; SecondAt = new RectangleF(x * L, y * L, tw * L, th * L); }
            }
        return s;
    }

    public float Margin;   // diferencia con el segundo mejor sitio
    public RectangleF BestAt, SecondAt;   // donde estaban el mejor y el segundo (diagnostico)

    // sigue al dron en un fotograma nuevo; devuelve true si lo ve
    public bool Update(byte[] f, int w, int h)
    {
        lock (sync)
        {
            if (!Active || tmpl == null) return false;
            BuildGray(f, w, h);
            float cx = (Box.X + Box.Width / 2) / L, cy = (Box.Y + Box.Height / 2) / L;
            float best = -1; int bx = 0, by = 0;
            bool lost = (DateTime.Now - Seen).TotalSeconds > 1.0;
            int x0, y0, x1, y1, step;
            if (!lost)
            {
                int rx = Math.Max(tw, th) * 2 + 4;
                x0 = Math.Max(0, (int)(cx - tw / 2f) - rx); x1 = Math.Min(gw - tw, (int)(cx - tw / 2f) + rx);
                y0 = Math.Max(0, (int)(cy - th / 2f) - rx); y1 = Math.Min(gh - th, (int)(cy - th / 2f) + rx);
                step = 2;
            }
            else if ((DateTime.Now - lastGlobal).TotalSeconds > 0.5)
            {
                // perdido: buscar en toda la imagen (mas grueso)
                lastGlobal = DateTime.Now;
                x0 = 0; y0 = 0; x1 = gw - tw; y1 = gh - th; step = 3;
            }
            else return false;
            Search(x0, y0, x1, y1, step, ref best, ref bx, ref by);
            // afinar alrededor del mejor
            int fx = bx, fy = by;
            Search(Math.Max(0, fx - 2), Math.Max(0, fy - 2), Math.Min(gw - tw, fx + 2), Math.Min(gh - th, fy + 2), 1, ref best, ref bx, ref by);
            Score = best;
            Margin = best - Second(x0, y0, x1, y1, step * 2, bx, by);
            BestAt = new RectangleF(bx * L, by * L, tw * L, th * L);
            // aceptar si se parece bastante, o si se parece algo pero destaca claramente sobre todo lo demas
            bool ok = lost ? (best >= 0.55f && Margin >= 0.12f) : (best >= 0.5f || (best >= 0.28f && Margin >= 0.1f));
            if (!ok) return false;

            float ncx = bx + tw / 2f, ncy = by + th / 2f;
            float pw = Box.Width / L, ph = Box.Height / L;
            // tamano: probar un poco mas grande / mas pequeno de vez en cuando (se acerca o se aleja)
            if (++updates % 3 == 0)
            {
                float bs = best, bsc = 1;
                foreach (float sc in new[] { 0.92f, 1.08f })
                {
                    var p = Patch(ncx, ncy, pw * sc, ph * sc);
                    float v = 0; for (int i = 0; i < p.Length; i++) v += p[i] * tmpl[i];
                    if (v > bs + 0.01f) { bs = v; bsc = sc; }
                }
                pw *= bsc; ph *= bsc;
            }
            Box = new RectangleF(ncx * L - pw * L / 2, ncy * L - ph * L / 2, pw * L, ph * L);
            Seen = DateTime.Now;
            // aprender poco a poco el aspecto actual (luz, giro), solo si estamos seguros
            if (best > 0.4f && Margin > 0.1f)
            {
                var cur = Patch(ncx, ncy, pw, ph);
                double s = 0;
                for (int i = 0; i < tmpl.Length; i++) { tmpl[i] = tmpl[i] * 0.85f + cur[i] * 0.15f; s += tmpl[i]; }
                Norm(tmpl, (float)(s / tmpl.Length));
            }
            // si el dron se ha hecho mucho mas grande o pequeno, rehacer la escala de trabajo
            float want = Math.Max(1f, Math.Max(Box.Width, Box.Height) / MaxT);
            if (want > L * 1.4f || want < L / 1.4f)
            {
                Init(f, w, h, Box);
            }
            return true;
        }
    }
}

// donde esta el dron
class DroneGeo
{
    public string Cam;
    public RectangleF Box;
    public float Score;
    public bool Visible, Located;
    public double X, Y, RX, RY, Alt, Err;
}

static class Drone
{
    // altura del dron sobre el suelo (m): 0 = posado. La puede mandar el propio dron por la API.
    public static volatile float Altitude;
    public static DateTime AltitudeTime = DateTime.MinValue;

    // Ultima cara reconocida, para el mando (/dron/cara). Manda la camara del dron: otra camara solo la
    // sustituye si el dron no ha reconocido a nadie en los ultimos 5 s.
    public static string FaceName, FaceCam;
    public static DateTime FaceTime = DateTime.MinValue;
    static readonly object faceSync = new object();
    public static void SawFace(string name, string cam, bool fromDrone)
    {
        lock (faceSync)
        {
            bool droneRecent = FaceCam != null && FaceCam.StartsWith("dron:") && (DateTime.Now - FaceTime).TotalSeconds < 5;
            if (!fromDrone && droneRecent) return;
            FaceName = name; FaceCam = (fromDrone ? "dron:" : "") + cam; FaceTime = DateTime.Now;
        }
    }
    public static volatile bool Marking;   // esperando a que el usuario arrastre un recuadro sobre el dron
    public static DroneGeo Locate(CamGeo geo, DroneTracker t, int w, int h)
    {
        if (t == null || !t.Active || t.Seen == DateTime.MinValue) return null;
        var d = new DroneGeo { Cam = geo.Cam, Box = t.Box, Score = t.Score, Visible = !t.Lost, Alt = Altitude };
        if (!d.Visible || !geo.Ready || w <= 0) return d;
        var m = geo.Model;
        double u = (t.Box.X + t.Box.Width / 2) / w, v, z;
        if (Altitude <= 0.05f) { v = t.Box.Bottom / (double)h; z = 0.02; }   // posado: donde toca el suelo
        else { v = (t.Box.Y + t.Box.Height / 2) / (double)h; z = Altitude; }  // en vuelo: centro, a su altura
        double X, Y;
        if (!m.Ground(u, v, z, out X, out Y)) return d;
        d.X = X; d.Y = Y; d.Located = true;
        double X2, Y2;
        d.Err = m.Ground(u, v - 4.0 / h, z, out X2, out Y2) ? Math.Sqrt((X2 - X) * (X2 - X) + (Y2 - Y) * (Y2 - Y)) : 1;
        double hr = geo.Heading * Math.PI / 180;
        d.RX = geo.PosX + X * Math.Cos(hr) + Y * Math.Sin(hr);
        d.RY = geo.PosY - X * Math.Sin(hr) + Y * Math.Cos(hr);
        return d;
    }

    // recuadro del dron y flechas hacia cada persona, sobre el video
    public static void Draw(Graphics g, DroneGeo d, List<PersonGeo> people, float s, int outWidth)
    {
        if (d == null) return;
        float k = Math.Max(1f, outWidth / 1280f);
        Color c = Theme.Text;   // dron: blanco neutro, para no competir con los colores de estado
        var r = new RectangleF(d.Box.X * s, d.Box.Y * s, d.Box.Width * s, d.Box.Height * s);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        // escuadras blancas de la marca (dos esquinas) y placa "DRON 85% · 1.2 m"
        using (var hair = new Pen(Color.FromArgb(d.Visible ? 90 : 120, c), 1f * k) { DashStyle = d.Visible ? DashStyle.Solid : DashStyle.Dash })
            g.DrawRectangle(hair, r.X, r.Y, r.Width, r.Height);
        if (d.Visible)
            using (var pen = new Pen(c, 2f * k)) Hud.Brackets(g, pen, r, Math.Max(6 * k, Math.Min(r.Width, r.Height) * 0.3f));
        string v = d.Visible ? (int)(d.Score * 100) + "%" + (d.Alt > 0.05 ? " · " + d.Alt.ToString("0.0") + " m alto" : "") : "perdido";
        Hud.Plate(g, r.X, r.Y - 3 * k, k, true, null, "Dron", c, v, d.Visible ? Theme.AccentHi : Theme.Dim);
        if (!d.Visible || !d.Located || people == null) return;
        var from = new PointF(r.X + r.Width / 2, d.Alt > 0.05 ? r.Y + r.Height / 2 : r.Bottom);
        using (var pen = new Pen(Color.FromArgb(170, c), 1.5f * k) { DashStyle = DashStyle.Dash, CustomEndCap = new AdjustableArrowCap(4, 5) })
            foreach (var p in people)
            {
                if (!p.Located) continue;
                var to = new PointF((p.Box.X + p.Box.Width / 2) * s, p.Box.Bottom * s);
                g.DrawLine(pen, from, to);
                double dx = p.RX - d.RX, dy = p.RY - d.RY;
                Hud.Plate(g, (from.X + to.X) / 2 + 4 * k, (from.Y + to.Y) / 2 - 9 * k, k, false, null, null, Color.Empty,
                    Math.Sqrt(dx * dx + dy * dy).ToString("0.0") + " m", c);
            }
    }
}

// lo que se sabe del aspecto del dron: lo que el usuario marco (en color, para comparar candidatos de la IA) y
// los sitios de cada camara que la IA confunde con un dron y no lo son (ruedas, techo...)
static class DroneLook
{
    public class Look
    {
        public string Cam;
        public int FrameW;      // ancho del fotograma donde se marco (para escalar a otras resoluciones)
        public float W, H;      // tamano del recuadro marcado, en pixeles de ese fotograma
        public int TW, TH;      // tamano de las plantillas
        public float[] T;       // gris, media 0, norma 1 (seguimiento)
        public float[] C;       // color BGR, media 0 por canal, norma 1 (comparar candidatos)
    }
    class NotDrone { public string Cam; public RectangleF R; }   // R en fracciones del fotograma

    const int MaxLooks = 12, MaxNot = 60;
    static readonly List<Look> looks = new List<Look>();
    static readonly List<NotDrone> nots = new List<NotDrone>();
    static readonly object sync = new object();
    static bool loaded;
    static string FilePath { get { return Path.Combine(App.Sub("Calibracion"), "dron_aspecto.txt"); } }

    public static int Count { get { lock (sync) { LoadOnce(); return looks.Count; } } }
    public static int NotCount { get { lock (sync) { LoadOnce(); return nots.Count; } } }

    // parche del recuadro r reducido a tw x th (media de cada celda). color=false: gris; true: B,G,R seguidos.
    public static float[] Sample(byte[] f, int w, int h, RectangleF r, int tw, int th, bool color)
    {
        int ch = color ? 3 : 1, n = tw * th;
        var p = new float[n * ch];
        float cw = r.Width / tw, chh = r.Height / th;
        int sub = Math.Max(1, Math.Min(4, (int)Math.Ceiling(Math.Max(cw, chh))));
        float inv = 1f / (sub * sub);
        for (int y = 0; y < th; y++)
            for (int x = 0; x < tw; x++)
            {
                float b = 0, g = 0, rr = 0;
                for (int j = 0; j < sub; j++)
                {
                    int sy = Math.Max(0, Math.Min(h - 1, (int)(r.Y + (y + (j + 0.5f) / sub) * chh)));
                    for (int i = 0; i < sub; i++)
                    {
                        int sx = Math.Max(0, Math.Min(w - 1, (int)(r.X + (x + (i + 0.5f) / sub) * cw)));
                        int k = (sy * w + sx) * 3;
                        b += f[k]; g += f[k + 1]; rr += f[k + 2];
                    }
                }
                int o = y * tw + x;
                if (color) { p[o] = b * inv; p[n + o] = g * inv; p[2 * n + o] = rr * inv; }
                else p[o] = (b + g * 2 + rr) * 0.25f * inv;
            }
        // media 0 por canal y norma 1 del conjunto
        double q = 0;
        for (int c = 0; c < ch; c++)
        {
            double s = 0;
            for (int i = 0; i < n; i++) s += p[c * n + i];
            float mean = (float)(s / n);
            for (int i = 0; i < n; i++) { p[c * n + i] -= mean; q += p[c * n + i] * p[c * n + i]; }
        }
        float nn = (float)Math.Sqrt(q);
        if (nn < 1e-3f) return null;   // parche liso: no sirve
        for (int i = 0; i < p.Length; i++) p[i] /= nn;
        return p;
    }

    public static void Learn(string cam, byte[] f, int w, int h, RectangleF r)
    {
        r.Intersect(new RectangleF(0, 0, w, h));
        if (r.Width < 4 || r.Height < 4) return;
        int tw, th; DroneTracker.TemplateSize(r.Width, r.Height, out tw, out th);
        var t = Sample(f, w, h, r, tw, th, false);
        var c = Sample(f, w, h, r, tw, th, true);
        if (t == null || c == null) return;
        lock (sync)
        {
            LoadOnce();
            looks.Add(new Look { Cam = cam, FrameW = w, W = r.Width, H = r.Height, TW = tw, TH = th, T = t, C = c });
            while (looks.Count > MaxLooks) looks.RemoveAt(0);   // se olvidan los mas viejos
            // si se marca el dron donde antes se dijo "no es el dron", eso ya no vale
            nots.RemoveAll(delegate(NotDrone nd) { return nd.Cam == cam && Near(Scale(nd.R, w, h), r); });
            Save();
        }
    }

    // "esto no es el dron" en esta camara (no volver a cogerlo)
    public static void AddNotDrone(string cam, int w, int h, RectangleF r)
    {
        if (w <= 0 || h <= 0 || r.Width <= 0) return;
        lock (sync)
        {
            LoadOnce();
            if (IsNotDroneLocked(cam, w, h, r)) return;
            nots.Add(new NotDrone { Cam = cam, R = new RectangleF(r.X / w, r.Y / h, r.Width / w, r.Height / h) });
            while (nots.Count > MaxNot) nots.RemoveAt(0);
            Save();
        }
    }

    public static bool IsNotDrone(string cam, int w, int h, RectangleF r)
    {
        lock (sync) { LoadOnce(); return IsNotDroneLocked(cam, w, h, r); }
    }

    static bool IsNotDroneLocked(string cam, int w, int h, RectangleF r)
    {
        foreach (var nd in nots) if (nd.Cam == cam && Near(Scale(nd.R, w, h), r)) return true;
        return false;
    }

    static RectangleF Scale(RectangleF n, int w, int h) { return new RectangleF(n.X * w, n.Y * h, n.Width * w, n.Height * h); }

    // mismo sitio y tamano parecido
    static bool Near(RectangleF a, RectangleF b)
    {
        float dx = (a.X + a.Width / 2) - (b.X + b.Width / 2), dy = (a.Y + a.Height / 2) - (b.Y + b.Height / 2);
        float s = Math.Max(Math.Max(a.Width, a.Height), Math.Max(b.Width, b.Height));
        float ra = (float)Math.Sqrt(a.Width * a.Height), rb = (float)Math.Sqrt(b.Width * b.Height);
        return dx * dx + dy * dy < (0.5f * s) * (0.5f * s) && ra < rb * 2.5f && rb < ra * 2.5f;
    }

    // el ultimo aspecto marcado en esta camara (o en cualquiera, si en esta no hay), a la escala del fotograma w
    public static Look For(string cam, int w)
    {
        Look lk = null;
        lock (sync)
        {
            LoadOnce();
            for (int i = looks.Count - 1; i >= 0 && lk == null; i--) if (looks[i].Cam == cam) lk = looks[i];
            if (lk == null && looks.Count > 0) lk = looks[looks.Count - 1];
        }
        if (lk == null || lk.FrameW == w || lk.FrameW <= 0) return lk;
        float k = (float)w / lk.FrameW;
        return new Look { Cam = lk.Cam, FrameW = w, W = lk.W * k, H = lk.H * k, TW = lk.TW, TH = lk.TH, T = lk.T, C = lk.C };
    }

    // cuanto se parece (en color) lo que hay en el recuadro r a alguno de los aspectos guardados (-1..1)
    public static float Match(byte[] f, int w, int h, RectangleF r, Look extra)
    {
        var all = new List<Look>();
        lock (sync) { LoadOnce(); all.AddRange(looks); }
        if (extra != null && extra.C != null) all.Add(extra);
        float best = -1;
        float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, side = (float)Math.Sqrt(r.Width * r.Height);
        foreach (var lk in all)
        {
            // la IA ajusta el recuadro distinto que el usuario: varias escalas con la forma guardada, algo desplazado
            float asp = (float)Math.Sqrt(lk.W / lk.H);
            foreach (float sc in new[] { 0.8f, 1f, 1.25f, 1.5f })
            {
                float bw = side * asp * sc, bh = side / asp * sc;
                for (int oy = -2; oy <= 2; oy++)
                    for (int ox = -2; ox <= 2; ox++)
                    {
                        var p = Sample(f, w, h, new RectangleF(cx + ox * bw * 0.07f - bw / 2, cy + oy * bh * 0.07f - bh / 2, bw, bh), lk.TW, lk.TH, true);
                        if (p == null) continue;
                        float v = 0; for (int i = 0; i < p.Length; i++) v += p[i] * lk.C[i];
                        if (v > best) best = v;
                    }
            }
        }
        return best;
    }

    public static void ForgetNotDrones(string cam)
    {
        lock (sync)
        {
            LoadOnce();
            if (nots.RemoveAll(delegate(NotDrone nd) { return nd.Cam == cam; }) > 0) Save();
        }
    }

    public static void Forget()
    {
        lock (sync) { looks.Clear(); nots.Clear(); loaded = true; try { File.Delete(FilePath); } catch { } }
    }

    static float[] Floats(string s, int n)
    {
        string[] v = s.Split(' ');
        if (v.Length != n) return null;
        var a = new float[n];
        for (int i = 0; i < n; i++) a[i] = float.Parse(v[i], CultureInfo.InvariantCulture);
        return a;
    }

    static void LoadOnce()
    {
        if (loaded) return;
        loaded = true;
        try
        {
            if (!File.Exists(FilePath)) return;
            var ci = CultureInfo.InvariantCulture;
            foreach (string line in File.ReadAllLines(FilePath))
            {
                string[] p = line.Split('\t');
                try
                {
                    if (p.Length == 9 && p[0] == "dron")
                    {
                        var lk = new Look { Cam = p[1], FrameW = int.Parse(p[2]), W = float.Parse(p[3], ci), H = float.Parse(p[4], ci), TW = int.Parse(p[5]), TH = int.Parse(p[6]) };
                        lk.T = Floats(p[7], lk.TW * lk.TH); lk.C = Floats(p[8], 3 * lk.TW * lk.TH);
                        if (lk.T != null && lk.C != null) looks.Add(lk);
                    }
                    else if (p.Length == 6 && p[0] == "no")
                        nots.Add(new NotDrone { Cam = p[1], R = new RectangleF(float.Parse(p[2], ci), float.Parse(p[3], ci), float.Parse(p[4], ci), float.Parse(p[5], ci)) });
                    // lineas de la version anterior (solo gris, sin ancho de fotograma): se ignoran
                }
                catch { }
            }
        }
        catch { }
    }

    static string Join(float[] a)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < a.Length; i++) { if (i > 0) sb.Append(' '); sb.Append(a[i].ToString("0.#####", CultureInfo.InvariantCulture)); }
        return sb.ToString();
    }

    static void Save()
    {
        try
        {
            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder("# dron: camara, ancho fotograma, ancho, alto, plantilla (gris y color). no: sitios que no son el dron (fracciones)\r\n");
            foreach (var lk in looks)
                sb.Append("dron\t").Append(lk.Cam).Append('\t').Append(lk.FrameW).Append('\t').Append(lk.W.ToString("0.#", ci)).Append('\t').Append(lk.H.ToString("0.#", ci))
                  .Append('\t').Append(lk.TW).Append('\t').Append(lk.TH).Append('\t').Append(Join(lk.T)).Append('\t').Append(Join(lk.C)).Append("\r\n");
            foreach (var nd in nots)
                sb.Append("no\t").Append(nd.Cam).Append('\t').Append(nd.R.X.ToString("0.#####", ci)).Append('\t').Append(nd.R.Y.ToString("0.#####", ci))
                  .Append('\t').Append(nd.R.Width.ToString("0.#####", ci)).Append('\t').Append(nd.R.Height.ToString("0.#####", ci)).Append("\r\n");
            File.WriteAllText(FilePath, sb.ToString());
        }
        catch { }
    }
}

// trabajo de la IA de drones, que es cara: va en UN solo hilo para todas las camaras, por turnos, y nunca frena el
// video ni la IA de personas. Tres encargos:
//  - buscar: el dron no se esta siguiendo -> IA por trozos en toda la imagen
//  - comprobar: se esta siguiendo -> IA solo alrededor del recuadro, para recolocarlo si el seguimiento se desvia
//    y para darlo por perdido si ya no esta (asi no se queda pegado al suelo ni salta de un sitio a otro)
//  - aprender: el usuario acaba de marcarlo -> lo demas que la IA confunda en esa camara no es el dron
static class DroneSearch
{
    enum Kind { Search, Verify, Learn }
    class Job { public Kind K; public string Cam; public int W, H; public RectangleF Box; public Action<byte[], int, int, DroneAI.Cand?> Done; }
    static Job job;
    static byte[] buf = new byte[0];
    static volatile bool running;
    static Thread thread;
    static readonly object sync = new object();
    static readonly AutoResetEvent ev = new AutoResetEvent(false);
    public static volatile int LastMs;
    static DateTime lastSearchEnd = DateTime.MinValue;

    // done(fotograma, w, h, candidato o null) se llama en el hilo de busqueda. false = ocupado, probar luego
    public static bool Search(string cam, byte[] f, int w, int h, Action<byte[], int, int, DroneAI.Cand?> done)
    {
        return DroneAI.Ready && Put(new Job { K = Kind.Search, Cam = cam, W = w, H = h, Done = done }, f, false);
    }

    public static bool Verify(string cam, byte[] f, int w, int h, RectangleF box, Action<byte[], int, int, DroneAI.Cand?> done)
    {
        return DroneAI.Ready && Put(new Job { K = Kind.Verify, Cam = cam, W = w, H = h, Box = box, Done = done }, f, false);
    }

    public static void LearnNotDrones(string cam, byte[] f, int w, int h, RectangleF marked)
    {
        if (DroneAI.Ready) Put(new Job { K = Kind.Learn, Cam = cam, W = w, H = h, Box = marked }, f, true);
    }

    static bool Put(Job j, byte[] f, bool replace)
    {
        lock (sync)
        {
            if (running) return false;                     // ocupado leyendo buf: no se puede pisar
            // descanso entre busquedas completas (al menos 1,5 s, o lo que tardo la ultima): antes iban una detras
            // de otra y el hilo ocupaba un nucleo entero todo el rato, frenando al video y a la IA de personas
            if (j.K == Kind.Search && (DateTime.Now - lastSearchEnd).TotalMilliseconds < Math.Max(1500, LastMs)) return false;
            if (job != null && !replace) return false;     // hay otro pendiente (el de aprender si lo sustituye)
            int n = j.W * j.H * 3;
            if (buf.Length != n) buf = new byte[n];
            Buffer.BlockCopy(f, 0, buf, 0, n);
            job = j;
            if (thread == null)
            {
                thread = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.Normal, Name = "IA dron" };
                thread.Start();
            }
        }
        ev.Set();
        return true;
    }

    static void Loop()
    {
        while (true)
        {
            ev.WaitOne();
            Job j;
            lock (sync) { j = job; job = null; if (j == null) continue; running = true; }
            var sw = Stopwatch.StartNew();
            try
            {
                if (j.K == Kind.Learn)
                {
                    foreach (var c in DroneAI.Detect(buf, j.W, j.H, DroneAI.MinConf))
                        if (RectangleF.Intersect(c.Box, j.Box).IsEmpty) DroneLook.AddNotDrone(j.Cam, j.W, j.H, c.Box);
                }
                else if (j.K == Kind.Search) j.Done(buf, j.W, j.H, DroneAI.Find(buf, j.W, j.H, j.Cam, null));
                else j.Done(buf, j.W, j.H, DroneAI.FindNear(buf, j.W, j.H, j.Cam, j.Box));
            }
            catch (Exception ex) { Perf.Log("IA dron: " + ex.Message); }
            LastMs = (int)sw.ElapsedMilliseconds;
            if (LastMs > 3000) Perf.Log("IA dron lenta: " + LastMs + " ms (" + j.K + ", " + j.Cam + ")");
            if (j.K == Kind.Search) lastSearchEnd = DateTime.Now;
            running = false;
        }
    }
}

// IA de drones (YOLOv5, ia\dron.onnx): entrada 1x3x416x416, salida 1xNx(5+clases) = cx,cy,w,h,objeto,clases
static class DroneAI
{
    static OrtNet net;
    public static bool Ready { get; private set; }
    public static string Error = "";
    const int S = 416;
    public const float MinConf = 0.2f;        // candidatos
    // Medido con fotos de la sala: el dron real da parecido 0,48-0,89 (aunque la IA solo este al 25%), y el techo y
    // las ruedas 0,22-0,27 aunque la IA este al 53-67%. Asi que manda el parecido, no la seguridad de la IA.
    public const float SureConf = 0.85f;      // a partir de aqui se cree a la IA aunque no se parezca al aspecto guardado
    public const float MinMatch = 0.45f;      // parecido (color) con el aspecto guardado (el dron real: 0,47-0,62)
    public const float NearMatch = 0.3f;      // al recolocar junto a donde se le sigue
    public const float AloneConf = 0.75f;     // sin aspecto guardado (mejor marcarlo una vez)

    public struct Cand { public RectangleF Box; public float Conf, Match; }

    public static void Init(string dir)
    {
        try
        {
            if (!File.Exists(Path.Combine(dir, "dron.onnx"))) { Error = "Falta ia\\dron.onnx"; return; }
            // un solo hilo: sin hilos de ONNX Runtime esperando en bucle, que dejaban sin CPU a la IA de personas
            net = new OrtNet(dir, "dron.onnx", 1);
            Ready = true;
        }
        catch (Exception ex) { Error = ex.Message; }
    }

    // trozos de ~31% del ancho (800 px a 2560, 600 a 1920): el dron sale igual de grande para la IA sea cual sea la resolucion
    static int TileSize(int w) { return Math.Max(320, (int)(w * 0.31f)); }

    // candidatos a dron en todo el fotograma (BGR24), en coordenadas del fotograma
    public static List<Cand> Detect(byte[] f, int w, int h, float minConf)
    {
        var all = new List<Cand>();
        if (!Ready) return all;
        int tile = TileSize(w);
        int tw = Math.Min(tile, w), th = Math.Min(tile, h);
        int cols = w <= tw ? 1 : (int)Math.Ceiling((w - tw) / (tw * 0.8)) + 1;   // ~20% de solape
        int rows = h <= th ? 1 : (int)Math.Ceiling((h - th) / (th * 0.8)) + 1;
        var input = new float[3 * S * S];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                RunTile(f, w, h, cols == 1 ? 0 : (w - tw) * c / (cols - 1), rows == 1 ? 0 : (h - th) * r / (rows - 1), tw, th, minConf, input, all);
        return Nms(all);
    }

    // candidatos solo en un trozo centrado en el recuadro (una pasada de la IA: barato)
    public static List<Cand> DetectAround(byte[] f, int w, int h, RectangleF box, float minConf)
    {
        var all = new List<Cand>();
        if (!Ready) return all;
        int side = Math.Max(TileSize(w), (int)(3 * Math.Max(box.Width, box.Height)));
        int tw = Math.Min(side, w), th = Math.Min(side, h);
        int tx = Math.Max(0, Math.Min(w - tw, (int)(box.X + box.Width / 2 - tw / 2f)));
        int ty = Math.Max(0, Math.Min(h - th, (int)(box.Y + box.Height / 2 - th / 2f)));
        RunTile(f, w, h, tx, ty, tw, th, minConf, new float[3 * S * S], all);
        return Nms(all);
    }

    static void RunTile(byte[] f, int w, int h, int tx, int ty, int tw, int th, float minConf, float[] input, List<Cand> all)
    {
        const int plane = S * S;
        const float pad = 114f / 255f, inv = 1f / 255f;
        {
            {
                float sc = (float)S / Math.Max(tw, th);
                int nw = Math.Min(S, (int)(tw * sc)), nh = Math.Min(S, (int)(th * sc));
                for (int i = 0; i < input.Length; i++) input[i] = pad;
                // reduccion por media de area (saltando pixeles, un dron de pocos pixeles desaparece)
                for (int y = 0; y < nh; y++)
                {
                    int y0 = ty + (int)(y / sc), y1 = Math.Max(y0 + 1, Math.Min(ty + th, ty + (int)((y + 1) / sc)));
                    int drow = y * S;
                    for (int x = 0; x < nw; x++)
                    {
                        int x0 = tx + (int)(x / sc), x1 = Math.Max(x0 + 1, Math.Min(tx + tw, tx + (int)((x + 1) / sc)));
                        int sb = 0, sg = 0, sr = 0, cnt = 0;
                        for (int yy = y0; yy < y1; yy++)
                        {
                            int s = (yy * w + x0) * 3;
                            for (int xx = x0; xx < x1; xx++, s += 3) { sb += f[s]; sg += f[s + 1]; sr += f[s + 2]; cnt++; }
                        }
                        float k2 = inv / cnt;
                        int d = drow + x;
                        input[d] = sr * k2; input[plane + d] = sg * k2; input[2 * plane + d] = sb * k2;
                    }
                }
                long[][] shapes;
                var o = net.Run(input, new long[] { 1, 3, S, S }, out shapes)[0];
                var sh = shapes[0];
                if (sh.Length != 3 || sh[2] < 6) throw new Exception("Salida de dron.onnx inesperada");
                int n = (int)sh[1], k = (int)sh[2];
                for (int i = 0; i < n; i++)
                {
                    int b = i * k;
                    float cls = 0; for (int j = 5; j < k; j++) cls = Math.Max(cls, o[b + j]);
                    float conf = o[b + 4] * cls;
                    if (conf < minConf) continue;
                    float bw = o[b + 2], bh = o[b + 3];
                    // recuadros enormes = techo / pared entera, no un dron; y nada mas pequeno que 4 px
                    if (bw > S * 0.4f || bh > S * 0.4f || bw < 4 || bh < 4) continue;
                    float cx = o[b] / sc + tx, cy = o[b + 1] / sc + ty;
                    bw /= sc; bh /= sc;
                    all.Add(new Cand { Conf = conf, Box = new RectangleF(cx - bw / 2, cy - bh / 2, bw, bh) });
                }
            }
        }
    }

    // NMS (tambien junta lo que se ve en dos trozos solapados)
    static List<Cand> Nms(List<Cand> all)
    {
        all.Sort(delegate(Cand a, Cand b) { return b.Conf.CompareTo(a.Conf); });
        var res = new List<Cand>();
        foreach (var cd in all)
        {
            bool keep = true;
            foreach (var r in res) if (IoU(cd.Box, r.Box) > 0.4f) { keep = false; break; }
            if (keep) res.Add(cd);
            if (res.Count >= 20) break;
        }
        return res;
    }

    // el mejor candidato que sea de verdad el dron, o null
    public static Cand? Find(byte[] f, int w, int h, string cam, DroneLook.Look extra)
    {
        return Pick(Detect(f, w, h, MinConf), f, w, h, cam, extra, null);
    }

    // el dron cerca de donde se le esta siguiendo (para recolocar el recuadro), o null si ya no esta ahi
    public static Cand? FindNear(byte[] f, int w, int h, string cam, RectangleF box)
    {
        return Pick(DetectAround(f, w, h, box, MinConf), f, w, h, cam, null, box);
    }

    static Cand? Pick(List<Cand> cands, byte[] f, int w, int h, string cam, DroneLook.Look extra, RectangleF? near)
    {
        bool haveLook = DroneLook.Count > 0 || extra != null;
        Cand? best = null;
        float bestScore = 0;
        foreach (var c0 in cands)
        {
            var c = c0;
            if (near != null)
            {
                var n = near.Value;
                float dx = (c.Box.X + c.Box.Width / 2) - (n.X + n.Width / 2), dy = (c.Box.Y + c.Box.Height / 2) - (n.Y + n.Height / 2);
                float lim = 1.5f * Math.Max(Math.Max(n.Width, n.Height), Math.Max(c.Box.Width, c.Box.Height));
                if (dx * dx + dy * dy > lim * lim) continue;   // lejos de donde estaba: no es "recolocar"
            }
            else if (DroneLook.IsNotDrone(cam, w, h, c.Box)) continue;   // sitio que ya se sabe que no es el dron
            bool ok;
            if (haveLook)
            {
                // la IA sola no basta (un zapato o una rueda pueden darle 80-90%): tiene que parecerse al dron guardado.
                // Junto a donde ya se le sigue basta con menos parecido (la posicion ya es una prueba).
                c.Match = DroneLook.Match(f, w, h, c.Box, extra);
                float need = near != null ? NearMatch : MinMatch;
                ok = c.Match >= need || (c.Conf >= SureConf && c.Match >= need - 0.15f);
            }
            else ok = c.Conf >= AloneConf;
            if (!ok) continue;
            float score = c.Conf + Math.Max(0, c.Match);
            if (best == null || score > bestScore) { best = c; bestScore = score; }
        }
        return best;
    }

    static float IoU(RectangleF a, RectangleF b)
    {
        var i = RectangleF.Intersect(a, b);
        if (i.IsEmpty) return 0;
        float inter = i.Width * i.Height;
        return inter / (a.Width * a.Height + b.Width * b.Height - inter);
    }
}
