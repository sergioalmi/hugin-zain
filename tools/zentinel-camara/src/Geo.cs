// Geometria automatica de la camara a partir de las personas que pasan.
//
// Idea (autocalibracion con peatones, como Lv-Zhao-Nevatia 2006 / Liu-Collins-Liu 2011): una persona de pie
// es un segmento vertical que va del suelo a ~1,70 m. Con muchas personas en distintos sitios de la imagen
// se puede deducir la altura de la camara, su inclinacion, su giro, su angulo de vision y la curvatura de
// la lente buscando los valores con los que todas esas personas "miden" lo mismo. Con ese modelo:
//   pies en la imagen -> rayo -> corte con el suelo = posicion en metros respecto a la camara
//   cabeza en la imagen -> rayo -> a la distancia de los pies = estatura
// Si la camara se mueve, la imagen de fondo cambia: se borran las muestras y se recalibra sola.
// La escala sale de la estatura media (1,70 m) o, mejor, de la altura de la camara medida a mano.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows.Forms;

// ---------------------------------------------------------------- modelo de camara (inmutable)
class GeoModel
{
    public double H = 2.0;        // altura de la camara sobre el suelo (m)
    public double Pitch = 15;     // inclinacion hacia abajo (grados)
    public double Roll = 0;       // giro (grados)
    public double Hfov = 100;     // angulo de vision horizontal (grados, sin contar la curvatura)
    public double K1 = 0;         // curvatura de la lente (barril > 0)
    public double Aspect = 16.0 / 9.0;

    double f, hd;
    double rx, ry, rz, dx, dy, dz, fx, fy, fz;   // ejes de la camara en el mundo: derecha, abajo, delante

    public GeoModel Init()
    {
        f = (Aspect / 2) / Math.Tan(Hfov * Math.PI / 360);
        hd = 0.5 * Math.Sqrt(Aspect * Aspect + 1);
        double p = Pitch * Math.PI / 180, r = Roll * Math.PI / 180;
        fx = 0; fy = Math.Cos(p); fz = -Math.Sin(p);
        double Rx = 1, Ry = 0, Rz = 0, Dx = 0, Dy = -Math.Sin(p), Dz = -Math.Cos(p);
        double cr = Math.Cos(r), sr = Math.Sin(r);
        rx = cr * Rx + sr * Dx; ry = cr * Ry + sr * Dy; rz = cr * Rz + sr * Dz;
        dx = -sr * Rx + cr * Dx; dy = -sr * Ry + cr * Dy; dz = -sr * Rz + cr * Dz;
        return this;
    }

    public GeoModel With(double h, double pitch, double roll, double hfov, double k1)
    {
        return new GeoModel { H = h, Pitch = pitch, Roll = roll, Hfov = hfov, K1 = k1, Aspect = Aspect }.Init();
    }

    // rayo (en el mundo: X derecha, Y delante, Z arriba) para un punto de la imagen 0..1
    public void Ray(double u, double v, out double X, out double Y, out double Z)
    {
        double x = (u - 0.5) * Aspect, y = v - 0.5;
        double s = 1 + K1 * (x * x + y * y) / (hd * hd);
        x *= s; y *= s;
        X = x * rx + y * dx + f * fx; Y = x * ry + y * dy + f * fy; Z = x * rz + y * dz + f * fz;
    }

    // punto del mundo -> imagen 0..1 (false si queda detras de la camara)
    public bool Project(double X, double Y, double Z, out double u, out double v)
    {
        u = v = 0;
        double vx = X, vy = Y, vz = Z - H;
        double xc = vx * rx + vy * ry + vz * rz, yc = vx * dx + vy * dy + vz * dz, zc = vx * fx + vy * fy + vz * fz;
        if (zc <= 1e-6) return false;
        double xu = f * xc / zc, yu = f * yc / zc, xd = xu, yd = yu;
        for (int i = 0; i < 15; i++)
        {
            double s = 1 + K1 * (xd * xd + yd * yd) / (hd * hd);
            xd = xu / s; yd = yu / s;
        }
        u = xd / Aspect + 0.5; v = yd + 0.5;
        return true;
    }

    // corte con el plano horizontal a altura z (0 = suelo)
    public bool Ground(double u, double v, double z, out double X, out double Y)
    {
        double a, b, c; Ray(u, v, out a, out b, out c);
        X = Y = 0;
        double t = (z - H) / c;
        if (c >= -1e-6 || t <= 0) return false;   // el rayo no baja hacia el suelo
        X = t * a; Y = t * b;
        return Y > 0.05 && Y < 80;
    }

    // Altura del punto de "pies" que se usa. Antes eran los tobillos (suponiendo 8 cm), pero medido en una
    // foto con el dron como regla YOLO los pone a ~12 cm y eso alargaba las distancias 10-20 cm. Ahora el
    // punto es el contacto de la suela con el suelo (borde inferior de la persona), asi que la altura es 0.
    public const double AnkleZ = 0.0;

    // estatura de una persona con los tobillos en (fu,fv) y lo alto de la cabeza en (hu,hv)
    public double Height(double fu, double fv, double hu, double hv)
    {
        double X, Y;
        if (!Ground(fu, fv, AnkleZ, out X, out Y)) return double.NaN;
        double a, b, c; Ray(hu, hv, out a, out b, out c);
        double l2 = a * a + b * b;
        if (l2 < 1e-9) return double.NaN;
        double t = (X * a + Y * b) / l2;
        if (t <= 0) return double.NaN;
        return H + t * c;
    }
}

class GeoSample { public double Fu, Fv, Hu, Hv; }
class GeoRef { public double Fu, Fv, D; }   // pies de una persona a una distancia medida con cinta (m)

// medida de una persona en un momento
class PersonGeo
{
    public RectangleF Box;                 // en coordenadas del fotograma
    public double Fu, Fv;                  // pies en la imagen (0..1)
    public bool Located;                   // false = camara sin calibrar todavia (solo hay pies en la imagen)
    public double X, Y;                    // respecto a la camara (m): X derecha, Y delante
    public double RX, RY;                  // en el plano de la sala (con la posicion/rumbo de la camara)
    public double Dist, Bearing;           // distancia (m) y angulo respecto al eje de la camara (grados, + derecha)
    public double Height = double.NaN;     // estatura (m), NaN si no se ve entera
    public double Err;                     // error estimado de la posicion (m)
    public bool Est;                       // pies tapados: posicion estimada
    public string Label = "Persona"; public bool Known, Unknown;
    public Identity Who;                   // cara reconocida (para recordar su estatura)
    public RectangleF Face;                // recuadro de su cara (vacio si no se ve)
    // estatura a mostrar: la recordada de esa persona si la hay; si no, la de este momento
    public double ShowHeight { get { return Who != null && !double.IsNaN(Who.Height) ? Who.Height : Height; } }
}

// ---------------------------------------------------------------- geometria de una camara
class CamGeo
{
    public readonly string Cam;
    public volatile GeoModel Model = new GeoModel().Init();
    public volatile bool Ready;
    public double Residual;              // dispersion de estaturas con el modelo (m)
    public string State = "Esperando personas de pie...";
    // ajustes del usuario
    public double PosX, PosY, Heading;    // donde esta la camara en la sala y hacia donde mira (grados, 0 = +Y)
    public double FixedH;                 // altura de la camara medida a mano (0 = automatica)
    public double MeanHeight = 1.70;      // estatura media supuesta (o ajustada con una persona conocida)
    // lente: angulo de vision y curvatura. No cambian al mover la camara, asi que se miden una vez
    // (con una distancia conocida) y despues solo se recalcula la postura (altura, inclinacion, giro).
    // Sin esto, la estatura sale bien pero la distancia puede fallar mucho (medido en simulacion).
    public double LensFov;                // 0 = desconocido
    public double LensK1;
    public const double DefaultFov = 105, DefaultK1 = 0.1;   // lente tipica de 2,8 mm si no se ha medido
    public int Generation;                // cambia cada vez que se recalibra desde cero (camara movida)
    public readonly List<GeoRef> Refs = new List<GeoRef>();   // distancias de referencia para medir la lente

    readonly List<GeoSample> samples = new List<GeoSample>();
    readonly object sync = new object();
    int added; volatile bool fitting;
    DateTime lastFit = DateTime.MinValue;
    public const int MinSamples = 20, MaxSamples = 400;

    public CamGeo(string cam) { Cam = cam; }
    public int Samples { get { lock (sync) return samples.Count; } }

    // ---- muestras: personas de pie, enteras, rectas
    public static bool Standing(Person p, int w, int h, out GeoSample s)
    {
        s = null;
        const float vis = 0.5f;
        int[] need = { 5, 6, 11, 12, 13, 14, 15, 16 };
        foreach (int k in need) if (p.KpScore[k] < vis) return false;
        if (p.KpScore[0] < vis && p.KpScore[1] < vis && p.KpScore[2] < vis) return false;
        if (p.Box.Top < h * 0.01f || p.Box.Bottom > h * 0.995f) return false;   // cortada por arriba o abajo
        float sh = (p.Kp[5].Y + p.Kp[6].Y) / 2, hip = (p.Kp[11].Y + p.Kp[12].Y) / 2;
        float kn = (p.Kp[13].Y + p.Kp[14].Y) / 2, an = (p.Kp[15].Y + p.Kp[16].Y) / 2;
        if (!(sh < hip && hip < kn && kn < an)) return false;
        // piernas rectas: la rodilla cae en la linea cadera-tobillo y la pierna es larga (no sentado)
        for (int sd = 0; sd < 2; sd++)
        {
            PointF H = p.Kp[11 + sd], K = p.Kp[13 + sd], A = p.Kp[15 + sd];
            float lx = A.X - H.X, ly = A.Y - H.Y, len = (float)Math.Sqrt(lx * lx + ly * ly);
            if (len < 1) return false;
            float off = Math.Abs((K.X - H.X) * ly - (K.Y - H.Y) * lx) / len;
            if (off > 0.12f * len) return false;
        }
        if (an - hip < 0.38f * p.Box.Height || an - sh < 0.6f * p.Box.Height) return false;
        PointF foot; bool est;
        if (!FootPoint(p, out foot, out est) || est) return false;
        float hx = 0; int n = 0;
        for (int k = 0; k <= 4; k++) if (p.KpScore[k] >= vis) { hx += p.Kp[k].X; n++; }
        hx /= n;
        s = new GeoSample { Fu = foot.X / w, Fv = foot.Y / h, Hu = hx / w, Hv = p.Box.Top / h };
        return true;
    }

    public void AddSample(GeoSample s)
    {
        lock (sync)
        {
            // mantener variedad: si ya hay una muestra casi en el mismo sitio, se sustituye
            for (int i = 0; i < samples.Count; i++)
            {
                var o = samples[i];
                if (Math.Abs(o.Fu - s.Fu) < 0.015 && Math.Abs(o.Fv - s.Fv) < 0.015) { samples[i] = s; added++; return; }
            }
            samples.Add(s);
            if (samples.Count > MaxSamples) samples.RemoveAt(0);
            added++;
        }
    }

    public void Reset(string why)
    {
        lock (sync) { samples.Clear(); added = 0; }
        Ready = false; State = why; Generation++;
    }

    // recalcula el modelo en segundo plano si hay muestras nuevas
    public void MaybeFit()
    {
        if (fitting) return;
        lock (sync) { if (added == 0 || samples.Count < MinSamples) { if (samples.Count < MinSamples) State = "Calibrando: " + samples.Count + "/" + MinSamples + " muestras"; return; } }
        if ((DateTime.Now - lastFit).TotalSeconds < 3) return;
        fitting = true; lastFit = DateTime.Now;
        ThreadPool.QueueUserWorkItem(delegate { try { Fit(); Save(); } catch { } finally { fitting = false; } });
    }

    public void Fit()
    {
        List<GeoSample> s;
        lock (sync) { s = new List<GeoSample>(samples); added = 0; }
        if (s.Count < MinSamples) return;
        double vmin = 1, vmax = 0;
        foreach (var x in s) { vmin = Math.Min(vmin, x.Fv); vmax = Math.Max(vmax, x.Fv); }
        var cur = Model;
        List<GeoRef> refs; lock (sync) refs = new List<GeoRef>(Refs);
        // con distancias de referencia y la lente sin medir: se aprende la lente (y la escala sale de las distancias)
        bool learnLens = LensFov <= 0 && refs.Count > 0;
        // sin medir, la lente se fija en un valor tipico en vez de calcularla: medido con las grabaciones de las
        // dos camaras, calcularla sola daba 50 cm de discrepancia entre ellas y fijarla en 95-115° unos 34 cm
        double fixedH = FixedH, mean = MeanHeight;
        double lf = LensFov > 0 ? LensFov : DefaultFov, lk = LensFov > 0 ? LensK1 : DefaultK1;
        bool lens = !learnLens;
        Func<double[], double> cost = delegate(double[] p)
        {
            if (lens) { p = (double[])p.Clone(); p[3] = lf; p[4] = lk; }
            double c = Cost(p, s, fixedH > 0 ? fixedH : 0, mean, cur.Aspect, learnLens);
            if (learnLens && c < 1e8) c += RefCost(p, refs, fixedH, cur.Aspect);
            return c;
        };
        double[] best = null; double bc = double.MaxValue;
        var starts = new List<double[]>();
        starts.Add(new[] { cur.H, cur.Pitch, cur.Roll, lens ? lf : cur.Hfov, lens ? lk : cur.K1 });
        foreach (double h0 in new[] { 1.2, 2.5, 4.0 })
            foreach (double p0 in new[] { 0.0, 20.0, 45.0 })
                starts.Add(new[] { fixedH > 0 ? fixedH : h0, p0, 0, lens ? lf : 100, lens ? lk : 0.1 });
        var step = lens ? new[] { 0.4, 6, 3, 1e-9, 1e-9 } : new[] { 0.4, 6, 3, 10, 0.08 };
        foreach (var st in starts)
        {
            var r = NelderMead(cost, st, step, 700);
            double c = cost(r);
            if (c < bc) { bc = c; best = r; }
        }
        if (lens) { best[3] = lf; best[4] = lk; }
        var m = cur.With(fixedH > 0 ? fixedH : best[0], best[1], best[2], best[3], best[4]);
        if (learnLens)
        {
            // lente aprendida: se guarda para siempre; la estatura media pasa a ser la medida de verdad
            LensFov = m.Hfov; LensK1 = m.K1;
            var hl = new List<double>();
            foreach (var x in s) { double v = m.Height(x.Fu, x.Fv, x.Hu, x.Hv); if (!double.IsNaN(v)) hl.Add(v); }
            if (hl.Count > 0 && fixedH <= 0) MeanHeight = Median(hl);
        }
        // dispersion robusta de estaturas con el modelo final
        var hs = new List<double>();
        foreach (var x in s) { double v = m.Height(x.Fu, x.Fv, x.Hu, x.Hv); if (!double.IsNaN(v)) hs.Add(v); }
        double med = Median(hs);
        var dev = new List<double>(); foreach (double v in hs) dev.Add(Math.Abs(v - med));
        Residual = Median(dev) * 1.4826;
        Model = m;
        bool spread = vmax - vmin >= 0.06;
        Ready = hs.Count >= MinSamples * 0.8 && spread && Residual < 0.15;
        State = Ready ? "Calibrada con " + s.Count + " muestras (±" + (Residual * 100).ToString("0") + " cm en estaturas)"
              : !spread ? "Calibrando: faltan personas a distintas distancias"
              : "Calibrando: medidas poco coherentes (±" + (Residual * 100).ToString("0") + " cm)";
        if (Ready && LensFov <= 0) State += " · lente supuesta (" + DefaultFov + "°): distancias aproximadas";
    }

    static double RefCost(double[] p, List<GeoRef> refs, double fixedH, double aspect)
    {
        var m = new GeoModel { H = fixedH > 0 ? fixedH : p[0], Pitch = p[1], Roll = p[2], Hfov = p[3], K1 = p[4], Aspect = aspect }.Init();
        double c = 0;
        foreach (var r in refs)
        {
            double X, Y;
            if (!m.Ground(r.Fu, r.Fv, GeoModel.AnkleZ, out X, out Y)) { c += 100; continue; }
            double e = (Math.Sqrt(X * X + Y * Y) - r.D) / (0.02 * r.D + 0.03);
            c += 4 * e * e;
        }
        return c;
    }

    // freeScale: la escala la dan otras cosas (altura medida o distancias): solo se pide que todos midan parecido
    static double Cost(double[] p, List<GeoSample> s, double fixedH, double mean, double aspect, bool freeScale = false)
    {
        double H = fixedH > 0 ? fixedH : p[0], pitch = p[1], roll = p[2], hfov = p[3], k1 = p[4];
        if (H < 0.3 || H > 12 || pitch < -30 || pitch > 89 || Math.Abs(roll) > 25 || hfov < 40 || hfov > 140 || k1 < -0.2 || k1 > 0.8) return 1e9;
        var m = new GeoModel { H = H, Pitch = pitch, Roll = roll, Hfov = hfov, K1 = k1, Aspect = aspect }.Init();
        var hs = new double[s.Count]; int bad = 0;
        for (int i = 0; i < s.Count; i++)
        {
            hs[i] = m.Height(s[i].Fu, s[i].Fv, s[i].Hu, s[i].Hv);
            if (double.IsNaN(hs[i]) || hs[i] < 0.5 || hs[i] > 3) bad++;
        }
        double target = mean;
        if (fixedH > 0 || freeScale)
        {
            // con la altura de la camara conocida, la escala ya esta fijada: solo se pide que todos midan parecido
            var ok = new List<double>(); foreach (double v in hs) if (!double.IsNaN(v)) ok.Add(v);
            target = ok.Count > 0 ? Median(ok) : mean;
        }
        double c = bad * 4.0;
        const double sigma = 0.07;   // dispersion tipica de estaturas de adultos
        bool rel = fixedH > 0 || freeScale;
        foreach (double v in hs)
        {
            if (double.IsNaN(v)) continue;
            // con escala libre se compara en proporcion (si no, encogiendo a todos "mejora" y se degenera)
            double r = rel ? Math.Abs(v / target - 1) / (sigma / 1.70) : Math.Abs(v - target) / sigma;
            c += r < 2 ? r * r : 4 * r - 4;   // Huber: las personas muy altas/bajas o mal detectadas pesan menos
        }
        if (rel) c += Math.Pow((target - 1.70) / 0.12, 2);   // la estatura media de adultos ronda 1,70
        // preferencias suaves: lente de vigilancia gran angular, poca curvatura y camara sin girar
        c += Math.Pow((hfov - 100) / 30, 2) + Math.Pow(k1 / 0.35, 2) + Math.Pow(roll / 8, 2);
        return c;
    }

    static double Median(List<double> v)
    {
        if (v.Count == 0) return 0;
        var a = v.ToArray(); Array.Sort(a);
        return a.Length % 2 == 1 ? a[a.Length / 2] : (a[a.Length / 2 - 1] + a[a.Length / 2]) / 2;
    }

    static double[] NelderMead(Func<double[], double> f, double[] x0, double[] step, int iters)
    {
        int n = x0.Length;
        var P = new double[n + 1][]; var F = new double[n + 1];
        for (int i = 0; i <= n; i++)
        {
            P[i] = (double[])x0.Clone();
            if (i > 0) P[i][i - 1] += step[i - 1];
            F[i] = f(P[i]);
        }
        for (int it = 0; it < iters; it++)
        {
            Array.Sort(F, P);
            if (Math.Abs(F[n] - F[0]) < 1e-7 * (1 + Math.Abs(F[0])) && it > 50) break;
            var c = new double[n];
            for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) c[j] += P[i][j] / n;
            Func<double, double[]> along = delegate(double t) { var r = new double[n]; for (int j = 0; j < n; j++) r[j] = c[j] + t * (P[n][j] - c[j]); return r; };
            var xr = along(-1); double fr = f(xr);
            if (fr < F[0])
            {
                var xe = along(-2); double fe = f(xe);
                if (fe < fr) { P[n] = xe; F[n] = fe; } else { P[n] = xr; F[n] = fr; }
            }
            else if (fr < F[n - 1]) { P[n] = xr; F[n] = fr; }
            else
            {
                var xc = fr < F[n] ? along(-0.5) : along(0.5); double fc = f(xc);
                if (fc < Math.Min(fr, F[n])) { P[n] = xc; F[n] = fc; }
                else
                    for (int i = 1; i <= n; i++)
                    {
                        for (int j = 0; j < n; j++) P[i][j] = P[0][j] + 0.5 * (P[i][j] - P[0][j]);
                        F[i] = f(P[i]);
                    }
            }
        }
        Array.Sort(F, P);
        return P[0];
    }

    // ---- medir a las personas de un fotograma
    public List<PersonGeo> Measure(List<Person> people, int w, int h, List<FaceHit> faces)
    {
        var res = new List<PersonGeo>();
        if (people == null) return res;
        var m = Model;
        bool ready = Ready;
        double hr = Heading * Math.PI / 180, ch = Math.Cos(hr), shd = Math.Sin(hr);
        foreach (var p in people)
        {
            PointF foot; bool est;
            if (!FootPoint(p, out foot, out est)) continue;
            double fu = foot.X / w, fv = foot.Y / h, X, Y;
            if (!ready || !m.Ground(fu, fv, GeoModel.AnkleZ, out X, out Y))
            {
                var un = new PersonGeo { Box = p.Box, Fu = fu, Fv = fv, Est = est, X = double.NaN, Y = double.NaN, Dist = double.NaN };
                MatchFace(un, faces);
                res.Add(un);
                continue;
            }
            var g = new PersonGeo { Box = p.Box, Fu = fu, Fv = fv, Located = true, X = X, Y = Y, Est = est };
            g.Dist = Math.Sqrt(X * X + Y * Y);
            g.Bearing = Math.Atan2(X, Y) * 180 / Math.PI;
            // sala: girar segun el rumbo de la camara y desplazar a su posicion
            g.RX = PosX + X * ch + Y * shd;
            g.RY = PosY - X * shd + Y * ch;
            // error: cuanto se mueve el punto si los pies estan 4 px mas arriba o abajo
            double X2, Y2; double dv = 4.0 / h;
            g.Err = m.Ground(fu, fv - dv, GeoModel.AnkleZ, out X2, out Y2) ? Math.Sqrt((X2 - X) * (X2 - X) + (Y2 - Y) * (Y2 - Y)) : 9;
            if (est) g.Err = Math.Max(g.Err * 3, 0.4);
            GeoSample s;
            if (!est && Standing(p, w, h, out s)) g.Height = m.Height(s.Fu, s.Fv, s.Hu, s.Hv);
            MatchFace(g, faces);
            res.Add(g);
        }
        return res;
    }

    static void MatchFace(PersonGeo g, List<FaceHit> faces)
    {
        if (faces == null) return;
        foreach (var fh in faces)
        {
            var c = new PointF(fh.Box.X + fh.Box.Width / 2, fh.Box.Y + fh.Box.Height / 2);
            if (!g.Box.Contains(c)) continue;
            g.Face = fh.Box;
            if (fh.Who != null) { g.Who = fh.Who; g.Label = fh.Who.Label; g.Known = fh.Who.Known; g.Unknown = !fh.Who.Known; }
            break;
        }
    }

    // punto donde la persona pisa el suelo (entre las dos suelas), en pixeles; est = estimado (pies tapados)
    public static bool FootPoint(Person p, out PointF foot, out bool est)
    {
        const float vis = 0.45f;
        foot = PointF.Empty; est = false;
        bool la = p.KpScore[15] >= vis, ra = p.KpScore[16] >= vis;
        if (la || ra)
        {
            float ax = la && ra ? (p.Kp[15].X + p.Kp[16].X) / 2 : (la ? p.Kp[15].X : p.Kp[16].X);
            float ay = la && ra ? (p.Kp[15].Y + p.Kp[16].Y) / 2 : (la ? p.Kp[15].Y : p.Kp[16].Y);
            float low = la && ra ? Math.Max(p.Kp[15].Y, p.Kp[16].Y) : ay;
            // de tobillo a suela: lo que hay del tobillo mas bajo al borde inferior de la persona
            // (limitado: si algo tapa los pies el recuadro no llega al suelo)
            float sole = Math.Max(0, Math.Min(p.Box.Bottom - low, p.Box.Height * 0.06f));
            foot = new PointF(ax, ay + sole);
            return true;
        }
        est = true;
        // rodilla + (rodilla - cadera): la espinilla mide mas o menos lo mismo que el muslo; + suela
        float x = 0, y = 0, leg = 0; int n = 0;
        for (int s = 0; s < 2; s++)
            if (p.KpScore[11 + s] >= vis && p.KpScore[13 + s] >= vis)
            {
                x += p.Kp[13 + s].X * 2 - p.Kp[11 + s].X; y += p.Kp[13 + s].Y * 2 - p.Kp[11 + s].Y; n++;
                leg += Math.Abs(p.Kp[13 + s].Y - p.Kp[11 + s].Y);
            }
        if (n > 0) { foot = new PointF(x / n, y / n + leg / n * 0.25f); return true; }
        // cadera + 1,9 x (cadera - hombros): las piernas (hasta la suela) miden ~1,9 veces el tronco
        if (p.KpScore[11] >= vis && p.KpScore[12] >= vis && p.KpScore[5] >= vis && p.KpScore[6] >= vis)
        {
            float hx = (p.Kp[11].X + p.Kp[12].X) / 2, hy = (p.Kp[11].Y + p.Kp[12].Y) / 2;
            float sx = (p.Kp[5].X + p.Kp[6].X) / 2, sy = (p.Kp[5].Y + p.Kp[6].Y) / 2;
            foot = new PointF(hx + (hx - sx) * 1.9f, hy + (hy - sy) * 1.9f);
            return true;
        }
        return false;
    }

    // ---- deteccion de movimiento de la camara: el fondo (sin las personas) cambia de golpe y se queda cambiado
    const int TW = 64, TH = 36;
    float[] refThumb; int moveCount; DateTime lastCheck = DateTime.MinValue;

    // devuelve true si acaba de detectar que la camara se ha movido
    public bool CheckMoved(byte[] frame, int w, int h, List<Person> people)
    {
        if ((DateTime.Now - lastCheck).TotalSeconds < 2) return false;
        lastCheck = DateTime.Now;
        var t = new float[TW * TH]; var mask = new bool[TW * TH];
        if (people != null)
            foreach (var p in people)
            {
                int x0 = Math.Max(0, (int)(p.Box.Left / w * TW) - 1), x1 = Math.Min(TW - 1, (int)(p.Box.Right / w * TW) + 1);
                int y0 = Math.Max(0, (int)(p.Box.Top / h * TH) - 1), y1 = Math.Min(TH - 1, (int)(p.Box.Bottom / h * TH) + 1);
                for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) mask[y * TW + x] = true;
            }
        double mean = 0; int n = 0;
        for (int y = 0; y < TH; y++)
            for (int x = 0; x < TW; x++)
            {
                int sx = (int)((x + 0.5) * w / TW), sy = (int)((y + 0.5) * h / TH);
                int i = (sy * w + sx) * 3;
                float g = (frame[i] + frame[i + 1] + frame[i + 2]) / 3f;
                t[y * TW + x] = g;
                if (!mask[y * TW + x]) { mean += g; n++; }
            }
        if (n < TW * TH / 4) return false;   // casi todo tapado por personas
        mean /= n;
        for (int i = 0; i < t.Length; i++) t[i] -= (float)mean;   // quitar cambios de luz generales
        if (refThumb == null) { refThumb = t; return false; }
        double diff = 0; int m = 0;
        for (int i = 0; i < t.Length; i++) if (!mask[i]) { diff += Math.Abs(t[i] - refThumb[i]); m++; }
        diff /= m;
        if (diff > 16) moveCount++;
        else { moveCount = 0; for (int i = 0; i < t.Length; i++) if (!mask[i]) refThumb[i] = refThumb[i] * 0.9f + t[i] * 0.1f; }
        if (moveCount >= 2) { refThumb = t; moveCount = 0; return true; }
        return false;
    }

    // ---- disco
    static string FileOf(string cam) { return Path.Combine(App.Sub("Calibracion"), App.Safe(cam) + ".txt"); }

    public void Save()
    {
        var ci = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        var m = Model;
        sb.AppendLine("# geometria de la camara (se recalcula sola). Valores en metros y grados.");
        sb.AppendLine("version 2   # 2 = pies en la suela (antes tobillos)");
        sb.AppendLine("posX " + PosX.ToString(ci)); sb.AppendLine("posY " + PosY.ToString(ci)); sb.AppendLine("rumbo " + Heading.ToString(ci));
        sb.AppendLine("alturaCamara " + FixedH.ToString(ci) + "   # 0 = automatica");
        sb.AppendLine("estaturaMedia " + MeanHeight.ToString(ci));
        sb.AppendLine("lente " + LensFov.ToString("R", ci) + " " + LensK1.ToString("R", ci) + "   # angulo de vision y curvatura; 0 = sin medir");
        lock (sync)
            foreach (var r in Refs) sb.AppendLine("ref " + string.Join(" ", new[] { r.Fu, r.Fv, r.D }.ToStringArray(ci)));
        sb.AppendLine("modelo " + string.Join(" ", new[] { m.H, m.Pitch, m.Roll, m.Hfov, m.K1, m.Aspect }.ToStringArray(ci)));
        lock (sync)
            foreach (var s in samples) sb.AppendLine("s " + string.Join(" ", new[] { s.Fu, s.Fv, s.Hu, s.Hv }.ToStringArray(ci)));
        try { File.WriteAllText(FileOf(Cam), sb.ToString(), Encoding.UTF8); } catch { }
    }

    public static CamGeo Load(string cam)
    {
        var g = new CamGeo(cam);
        try
        {
            if (!File.Exists(FileOf(cam))) return g;
            var ci = CultureInfo.InvariantCulture;
            int version = 1;
            foreach (string line in File.ReadAllLines(FileOf(cam), Encoding.UTF8))
            {
                string l = line; int hash = l.IndexOf('#'); if (hash >= 0) l = l.Substring(0, hash);
                var f = l.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (f.Length < 2) continue;
                // muestras y referencias de la version 1 usaban los tobillos: se descartan (se recalibra sola)
                if (version < 2 && (f[0] == "s" || f[0] == "ref")) continue;
                switch (f[0])
                {
                    case "version": version = int.Parse(f[1], ci); break;
                    case "posX": g.PosX = double.Parse(f[1], ci); break;
                    case "posY": g.PosY = double.Parse(f[1], ci); break;
                    case "rumbo": g.Heading = double.Parse(f[1], ci); break;
                    case "alturaCamara": g.FixedH = double.Parse(f[1], ci); break;
                    case "estaturaMedia": g.MeanHeight = double.Parse(f[1], ci); break;
                    case "lente":
                        g.LensFov = double.Parse(f[1], ci);
                        if (f.Length > 2) g.LensK1 = double.Parse(f[2], ci);
                        break;
                    case "ref":
                        if (f.Length >= 4) g.Refs.Add(new GeoRef { Fu = double.Parse(f[1], ci), Fv = double.Parse(f[2], ci), D = double.Parse(f[3], ci) });
                        break;
                    case "modelo":
                        if (f.Length >= 7)
                            g.Model = new GeoModel { H = double.Parse(f[1], ci), Pitch = double.Parse(f[2], ci), Roll = double.Parse(f[3], ci),
                                Hfov = double.Parse(f[4], ci), K1 = double.Parse(f[5], ci), Aspect = double.Parse(f[6], ci) }.Init();
                        break;
                    case "s":
                        if (f.Length >= 5) g.samples.Add(new GeoSample { Fu = double.Parse(f[1], ci), Fv = double.Parse(f[2], ci), Hu = double.Parse(f[3], ci), Hv = double.Parse(f[4], ci) });
                        break;
                }
            }
            if (g.samples.Count >= MinSamples) g.Fit();
        }
        catch { }
        return g;
    }

    public void AddRef(GeoRef r) { lock (sync) Refs.Add(r); }
    public void RemoveRef(int i) { lock (sync) if (i >= 0 && i < Refs.Count) Refs.RemoveAt(i); }
    public List<GeoRef> RefsCopy() { lock (sync) return new List<GeoRef>(Refs); }

    // aprender la lente con las distancias de referencia (devuelve un texto con el resultado)
    public string LearnLens()
    {
        if (Samples < MinSamples) return "Hacen falta al menos " + MinSamples + " muestras de personas de pie (hay " + Samples + "). Deja que pase gente un rato.";
        if (RefsCopy().Count == 0) return "Añade al menos una distancia de referencia (mejor 3).";
        double oldF = LensFov, oldK = LensK1;
        LensFov = 0;
        Fit();
        if (LensFov <= 0) { LensFov = oldF; LensK1 = oldK; return "No se pudo calcular la lente."; }
        Save();
        string txt = "Lente medida: ángulo de visión " + LensFov.ToString("0.0") + "°, curvatura " + LensK1.ToString("0.00") +
                     ".\nEstatura media de la gente vista: " + MeanHeight.ToString("0.00") + " m.";
        var m = Model;
        foreach (var r in RefsCopy())
        {
            double X, Y;
            if (m.Ground(r.Fu, r.Fv, GeoModel.AnkleZ, out X, out Y))
                txt += "\n  referencia " + r.D.ToString("0.00") + " m → ahora mide " + Math.Sqrt(X * X + Y * Y).ToString("0.00") + " m";
        }
        return txt;
    }

    // ajustar la escala con una persona de estatura conocida
    public void CalibrateWith(double measured, double real)
    {
        if (measured <= 0.5 || real <= 0.5) return;
        if (FixedH > 0) FixedH *= real / measured;
        else MeanHeight *= real / measured;
        Fit(); Save();
    }
}

static class GeoExt
{
    public static string[] ToStringArray(this double[] a, IFormatProvider f)
    {
        var r = new string[a.Length];
        for (int i = 0; i < a.Length; i++) r[i] = a[i].ToString("R", f);
        return r;
    }
}

static class Geo
{
    static readonly Dictionary<string, CamGeo> all = new Dictionary<string, CamGeo>();
    public static CamGeo Get(string cam)
    {
        lock (all)
        {
            CamGeo g;
            if (!all.TryGetValue(cam, out g)) all[cam] = g = CamGeo.Load(cam);
            return g;
        }
    }

    // en el video: estatura junto a la cara (o la cabeza) y distancia a la camara junto a los pies
    public static void Draw(Graphics g, List<PersonGeo> people, float s, int outWidth)
    {
        if (people == null || people.Count == 0) return;
        float k = Math.Max(1f, outWidth / 1280f);
        // cifras en monoespaciada sobre placas como las de las personas; la estatura en cian
        foreach (var p in people)
        {
            double hgt = p.ShowHeight;
            if (!double.IsNaN(hgt))
            {
                // estatura pegada a la derecha de la cara; si no se ve la cara, sobre la cabeza (centrada a ojo)
                string ht = hgt.ToString("0.00") + " m";
                float hx, hy;
                if (!p.Face.IsEmpty) { hx = p.Face.Right * s + 4 * k; hy = (p.Face.Y + p.Face.Height / 2) * s - 9.5f * k; }
                else { hx = (p.Box.X + p.Box.Width / 2) * s - 26 * k; hy = p.Box.Y * s + 4 * k; }
                Hud.Plate(g, hx, hy, k, false, null, null, Color.Empty, ht, Theme.AccentHi);
            }
            if (!p.Located) continue;
            Hud.Plate(g, p.Box.X * s, p.Box.Bottom * s + 3 * k, k, false, null, null, Color.Empty,
                "a " + p.Dist.ToString("0.0") + " m" + (p.Est ? " ~" : ""), Theme.Text);
        }
    }
}

// ---------------------------------------------------------------- alineacion automatica entre dos camaras
// Cuando las dos camaras ven a la vez a una sola persona quieta, sus dos posiciones son el mismo punto del
// suelo. Con muchas de esas parejas se calcula donde esta la segunda camara respecto a la primera (giro +
// desplazamiento, Procrustes 2D). Probado con las grabaciones: 160 queda a ~1,1 m a la izquierda de 175,
// girada ~8°, con 34 cm de discrepancia mediana entre ambas.
static class CamAlign
{
    class Pair { public double Ax, Ay, Bx, By; }
    static readonly List<Pair> pairs = new List<Pair>();
    static string camA, camB; static int genA = -1, genB = -1;
    static double[] lastA, lastB; static DateTime lastT = DateTime.MinValue;
    public const int MinPairs = 25;

    public static int Count { get { lock (pairs) return pairs.Count; } }

    // se llama cada ~250 ms con las camaras abiertas
    public static void Feed(List<CamView> views)
    {
        if (views.Count < 2) return;
        CamView A = views[0], B = views[1];
        var ga = A.Geo; var gb = B.Geo;
        lock (pairs)
        {
            // si cambian las camaras o alguna se ha movido, las parejas ya no valen
            if (camA != A.Cam.Name || camB != B.Cam.Name || genA != ga.Generation || genB != gb.Generation)
            {
                pairs.Clear(); camA = A.Cam.Name; camB = B.Cam.Name; genA = ga.Generation; genB = gb.Generation; lastA = lastB = null;
            }
        }
        var pa = One(A.GeoSnapshot()); var pb = One(B.GeoSnapshot());
        if (pa == null || pb == null) { lastA = lastB = null; return; }
        var a = new[] { pa.X, pa.Y }; var b = new[] { pb.X, pb.Y };
        // quieta: casi la misma posicion que hace 0,75 s en las dos camaras
        if (lastA != null && (DateTime.Now - lastT).TotalSeconds >= 0.75)
        {
            if (D(a, lastA) < 0.12 && D(b, lastB) < 0.12)
                lock (pairs)
                {
                    pairs.Add(new Pair { Ax = a[0], Ay = a[1], Bx = b[0], By = b[1] });
                    if (pairs.Count > 400) pairs.RemoveAt(0);
                }
            lastA = a; lastB = b; lastT = DateTime.Now;
        }
        else if (lastA == null) { lastA = a; lastB = b; lastT = DateTime.Now; }
    }

    static PersonGeo One(List<PersonGeo> l)
    {
        if (l == null) return null;
        PersonGeo r = null; int n = 0;
        foreach (var p in l) { n++; if (p.Located && !p.Est) r = p; }
        return n == 1 ? r : null;   // solo si hay exactamente una persona (para no confundir quien es quien)
    }
    static double D(double[] a, double[] b) { return Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1])); }

    // calcula la colocacion de B respecto a A; devuelve false si no hay parejas suficientes
    public static bool Solve(out double tx, out double ty, out double angDeg, out double errMed, out double err90)
    {
        tx = ty = angDeg = errMed = err90 = 0;
        List<Pair> p; lock (pairs) p = new List<Pair>(pairs);
        int n = p.Count;
        if (n < MinPairs) return false;
        double mxa = 0, mya = 0, mxb = 0, myb = 0;
        foreach (var q in p) { mxa += q.Ax; mya += q.Ay; mxb += q.Bx; myb += q.By; }
        mxa /= n; mya /= n; mxb /= n; myb /= n;
        double sxx = 0, sxy = 0;
        foreach (var q in p)
        {
            double xa = q.Ax - mxa, ya = q.Ay - mya, xb = q.Bx - mxb, yb = q.By - myb;
            sxx += xb * xa + yb * ya; sxy += xb * ya - yb * xa;
        }
        double ang = Math.Atan2(sxy, sxx), c = Math.Cos(ang), s = Math.Sin(ang);
        tx = mxa - (c * mxb - s * myb); ty = mya - (s * mxb + c * myb);
        var e = new List<double>();
        foreach (var q in p)
        {
            double x = c * q.Bx - s * q.By + tx, y = s * q.Bx + c * q.By + ty;
            e.Add(Math.Sqrt((x - q.Ax) * (x - q.Ax) + (y - q.Ay) * (y - q.Ay)));
        }
        e.Sort();
        errMed = e[n / 2]; err90 = e[(int)(n * 0.9)];
        angDeg = ang * 180 / Math.PI;
        return true;
    }

    // coloca la camara B en el plano de la sala segun la posicion de A
    public static string Apply(List<CamView> views)
    {
        double tx, ty, ang, em, e9;
        if (views.Count < 2 || !Solve(out tx, out ty, out ang, out em, out e9)) return null;
        var ga = views[0].Geo; var gb = views[1].Geo;
        double ha = ga.Heading * Math.PI / 180;
        // sala = PosA + R(-rumboA) * (R(giro) * pB + t)  =>  rumboB = rumboA - giro, PosB = PosA + R(-rumboA) * t
        gb.Heading = ga.Heading - ang;
        gb.PosX = ga.PosX + tx * Math.Cos(ha) + ty * Math.Sin(ha);
        gb.PosY = ga.PosY - tx * Math.Sin(ha) + ty * Math.Cos(ha);
        gb.Save();
        return views[1].Cam.Name + " colocada respecto a " + views[0].Cam.Name + ":\n" +
               "  " + Math.Abs(tx).ToString("0.00") + " m a la " + (tx < 0 ? "izquierda" : "derecha") + ", " +
               Math.Abs(ty).ToString("0.00") + " m " + (ty < 0 ? "por detrás" : "por delante") + ", girada " + ang.ToString("0") + "°\n" +
               "  con " + Count + " parejas; discrepancia entre las dos cámaras: " + (em * 100).ToString("0") + " cm (mediana), " + (e9 * 100).ToString("0") + " cm (90 %)";
    }
}

// ---------------------------------------------------------------- salida para el dron: http://127.0.0.1:8095/posiciones
static class PositionApi
{
    public static int Port;
    public static string Error = "";
    static TcpListener listener;
    public static Func<List<CamView>> Cams;   // camaras de vigilancia (sin el dron), para /camaras y /camara/<n>.jpg

    public static void Start(int port, Func<string> json)
    {
        if (port <= 0) return;
        try
        {
            listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            Port = port;
        }
        catch (Exception ex) { Error = ex.Message; return; }
        var t = new Thread(delegate()
        {
            while (true)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); } catch { return; }
                ThreadPool.QueueUserWorkItem(delegate { Serve(c, json); });
            }
        }) { IsBackground = true };
        t.Start();
    }

    static void Serve(TcpClient c, Func<string> json)
    {
        try
        {
            using (c)
            {
                c.ReceiveTimeout = 3000;
                var s = c.GetStream();
                var buf = new byte[4096];
                int n = s.Read(buf, 0, buf.Length);
                string req = Encoding.ASCII.GetString(buf, 0, Math.Max(0, n));
                string path = req.Split(' ').Length > 1 ? req.Split(' ')[1] : "/";
                string body, type = "application/json; charset=utf-8", status = "200 OK";
                string qid;
                if (path.StartsWith("/posiciones")) body = json();
                // enrolado de mandos Hugin (ver Enrol.cs)
                else if (path.StartsWith("/enlace")) body = Fleet.Enlace(Fleet.Query(path));
                else if (path.StartsWith("/desenrolar"))
                {
                    if (Fleet.Query(path).TryGetValue("id", out qid)) Fleet.Unenrol(qid);
                    body = "{\"estado\":\"desenrolado\"}";
                }
                // caras y camaras: solo para mandos enrolados
                else if ((path.StartsWith("/camara") || path.StartsWith("/dron/cara")) &&
                         !(Fleet.Query(path).TryGetValue("id", out qid) && Fleet.IsEnrolled(qid)))
                {
                    body = "{\"error\":\"mando no enrolado en Zentinel Camara\"}"; status = "403 Forbidden";
                }
                else if (path.StartsWith("/camaras"))
                {
                    // [{"n":0,"nombre":"Camara 175","personas":1}, ...]
                    var list = Cams != null ? Cams() : new List<CamView>();
                    var sb = new StringBuilder("[");
                    for (int i = 0; i < list.Count; i++)
                    {
                        sb.Append(i > 0 ? "," : "").Append("{\"n\":").Append(i).Append(",\"nombre\":").Append(S(list[i].Cam.Name))
                          .Append(",\"personas\":").Append(list[i].PeopleNow).Append("}");
                    }
                    body = sb.Append("]").ToString();
                }
                else if (path.StartsWith("/camara/"))
                {
                    // ultimo fotograma (640 px de ancho, JPEG) de la camara n: /camara/0.jpg
                    CamView.JpegWanted = DateTime.Now;
                    var list = Cams != null ? Cams() : new List<CamView>();
                    int i;
                    bool ok = int.TryParse(path.Substring(8).Split('.', '?')[0], out i) && i >= 0 && i < list.Count;
                    if (ok && path.Contains("grande")) list[i].BigWanted = DateTime.Now; // /camara/0.jpg?grande
                    byte[] img = ok ? list[i].Jpeg : null;
                    byte[] ih = Encoding.ASCII.GetBytes("HTTP/1.1 " + (img != null ? "200 OK" : "404 Not Found") + "\r\nContent-Type: image/jpeg\r\nContent-Length: " +
                        (img != null ? img.Length : 0) + "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
                    s.Write(ih, 0, ih.Length);
                    if (img != null) s.Write(img, 0, img.Length);
                    return;
                }
                else if (path.StartsWith("/dron/cara.jpg"))
                {
                    // foto de la ultima cara reconocida (la de la ficha en Caras\), para el recuadro del mando
                    string who = Drone.FaceName, file = who == null ? null : Faces.PhotoPath(who);
                    byte[] img = null;
                    try { if (file != null && File.Exists(file)) img = File.ReadAllBytes(file); } catch { }
                    byte[] ih = Encoding.ASCII.GetBytes("HTTP/1.1 " + (img != null ? "200 OK" : "404 Not Found") + "\r\nContent-Type: image/jpeg\r\nContent-Length: " +
                        (img != null ? img.Length : 0) + "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
                    s.Write(ih, 0, ih.Length);
                    if (img != null) s.Write(img, 0, img.Length);
                    return;
                }
                else if (path.StartsWith("/dron/cara"))
                {
                    // ultima persona reconocida: {"nombre":"Joaquin","camara":"Camara 160","dron":false,"hace_s":1.2}
                    string who = Drone.FaceName, cam = Drone.FaceCam ?? "";
                    bool fromDrone = cam.StartsWith("dron:");
                    body = who == null ? "{\"nombre\":null}" :
                        "{\"nombre\":" + S(who) + ",\"camara\":" + S(fromDrone ? cam.Substring(5) : cam) + ",\"dron\":" + (fromDrone ? "true" : "false") +
                        ",\"hace_s\":" + N((DateTime.Now - Drone.FaceTime).TotalSeconds) + "}";
                }
                else if (path.StartsWith("/dron/altura"))
                {
                    // el dron (o su programa) manda su altura sobre el suelo: /dron/altura?m=1.5
                    int q = path.IndexOf("m=");
                    double m;
                    if (q >= 0 && double.TryParse(path.Substring(q + 2).Split('&')[0].Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out m) && m >= 0 && m < 50)
                    {
                        Drone.Altitude = (float)m; Drone.AltitudeTime = DateTime.Now;
                        body = "{\"ok\":true,\"altura\":" + N(m) + "}";
                    }
                    else { body = "{\"ok\":false,\"error\":\"usa /dron/altura?m=1.5\"}"; status = "400 Bad Request"; }
                }
                else
                {
                    type = "text/plain; charset=utf-8";
                    body = "Zentinel Camara - posiciones de personas\nGET /posiciones  -> JSON (metros; x derecha, y delante de cada camara; sala_x/sala_y en el plano comun;\n                    'dron' y, en cada persona, 'desde_dron' = vector del dron a la persona)\n" +
                           "GET /dron/altura?m=1.5  -> el dron indica su altura sobre el suelo (0 = posado)\n";
                    if (path != "/") status = "404 Not Found";
                }
                byte[] b = Encoding.UTF8.GetBytes(body);
                string head = "HTTP/1.1 " + status + "\r\nContent-Type: " + type + "\r\nContent-Length: " + b.Length +
                              "\r\nAccess-Control-Allow-Origin: *\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
                byte[] hb = Encoding.ASCII.GetBytes(head);
                s.Write(hb, 0, hb.Length); s.Write(b, 0, b.Length);
            }
        }
        catch { }
    }

    static string N(double v) { return double.IsNaN(v) || double.IsInfinity(v) ? "null" : Math.Round(v, 3).ToString(CultureInfo.InvariantCulture); }
    static string S(string v) { return "\"" + (v ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""; }

    public static string Json(List<CamView> views)
    {
        var sb = new StringBuilder();
        sb.Append("{\"hora\":").Append(S(DateTime.Now.ToString("o"))).Append(",\"camaras\":[");
        for (int i = 0; i < views.Count; i++)
        {
            var g = Geo.Get(views[i].Cam.Name); var m = g.Model;
            if (i > 0) sb.Append(',');
            sb.Append("{\"nombre\":").Append(S(views[i].Cam.Name)).Append(",\"calibrada\":").Append(g.Ready ? "true" : "false")
              .Append(",\"lente_medida\":").Append(g.LensFov > 0 ? "true" : "false")
              .Append(",\"estado\":").Append(S(g.State))
              .Append(",\"altura_m\":").Append(N(m.H)).Append(",\"inclinacion_grados\":").Append(N(m.Pitch))
              .Append(",\"giro_grados\":").Append(N(m.Roll)).Append(",\"campo_vision_grados\":").Append(N(m.Hfov))
              .Append(",\"sala_x\":").Append(N(g.PosX)).Append(",\"sala_y\":").Append(N(g.PosY)).Append(",\"rumbo_grados\":").Append(N(g.Heading))
              .Append('}');
        }
        sb.Append("]");
        DroneGeo dr = null;
        foreach (var v in views) { var d = v.DroneSnapshot(); if (d != null) { dr = d; if (d.Located) break; } }
        sb.Append(",\"dron\":");
        if (dr == null) sb.Append("null");
        else
            sb.Append("{\"camara\":").Append(S(dr.Cam)).Append(",\"visible\":").Append(dr.Visible ? "true" : "false")
              .Append(",\"localizado\":").Append(dr.Located ? "true" : "false").Append(",\"confianza\":").Append(N(dr.Score))
              .Append(",\"altura\":").Append(N(dr.Alt)).Append(",\"altura_segundos\":").Append(N(Drone.AltitudeTime == DateTime.MinValue ? double.NaN : (DateTime.Now - Drone.AltitudeTime).TotalSeconds))
              .Append(",\"x\":").Append(N(dr.Located ? dr.X : double.NaN)).Append(",\"y\":").Append(N(dr.Located ? dr.Y : double.NaN))
              .Append(",\"sala_x\":").Append(N(dr.Located ? dr.RX : double.NaN)).Append(",\"sala_y\":").Append(N(dr.Located ? dr.RY : double.NaN))
              .Append(",\"error_m\":").Append(N(dr.Located ? dr.Err : double.NaN)).Append('}');
        sb.Append(",\"personas\":[");
        bool first = true;
        foreach (var v in views)
        {
            var ps = v.GeoSnapshot();
            if (ps == null) continue;
            foreach (var p in ps)
            {
                if (!p.Located) continue;
                if (!first) sb.Append(','); first = false;
                sb.Append("{\"camara\":").Append(S(v.Cam.Name)).Append(",\"nombre\":").Append(S(p.Label)).Append(",\"conocido\":").Append(p.Known ? "true" : "false")
                  .Append(",\"x\":").Append(N(p.X)).Append(",\"y\":").Append(N(p.Y))
                  .Append(",\"distancia\":").Append(N(p.Dist)).Append(",\"angulo_grados\":").Append(N(p.Bearing))
                  .Append(",\"sala_x\":").Append(N(p.RX)).Append(",\"sala_y\":").Append(N(p.RY))
                  .Append(",\"estatura\":").Append(N(p.ShowHeight)).Append(",\"error_m\":").Append(N(p.Err))
                  .Append(",\"pies_tapados\":").Append(p.Est ? "true" : "false");
                if (dr != null && dr.Located && dr.Visible)
                {
                    // vector del dron a la persona en el plano de la sala (rumbo 0 = +Y de la sala, 90 = +X)
                    double dx = p.RX - dr.RX, dy = p.RY - dr.RY;
                    sb.Append(",\"desde_dron\":{\"dx\":").Append(N(dx)).Append(",\"dy\":").Append(N(dy))
                      .Append(",\"distancia\":").Append(N(Math.Sqrt(dx * dx + dy * dy)))
                      .Append(",\"rumbo_grados\":").Append(N((Math.Atan2(dx, dy) * 180 / Math.PI + 360) % 360))
                      .Append(",\"misma_camara\":").Append(dr.Cam == v.Cam.Name ? "true" : "false").Append('}');
                }
                sb.Append('}');
            }
        }
        sb.Append("]}");
        return sb.ToString();
    }
}
