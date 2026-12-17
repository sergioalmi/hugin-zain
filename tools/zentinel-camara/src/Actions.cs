// Deteccion de acciones sospechosas a partir del esqueleto (YOLOv8-pose) y la posicion en metros (Geo),
// siguiendo a cada persona con PeopleTracker. Son reglas, no un modelo entrenado: cada una tiene que
// cumplirse un rato seguido antes de avisar, y luego hay una espera para no repetir el mismo aviso.
//
//   Caida            de pie -> tumbada en menos de 1,5 s, y sigue tumbada 2 s
//   En el suelo      tumbada mas de 15 s (sin haber visto la caida)
//   Corriendo        > 2,5 m/s (camara calibrada) o > 1,4 alturas de cuerpo por segundo, durante 1 s
//   Manos arriba     las dos munecas por encima de la cabeza durante 2 s
//   Merodeo          una persona sin reconocer mas de Settings.LoiterSec en la imagen (o en una zona vigilada)
//   Zona prohibida   los pies dentro de una zona prohibida (en su horario) durante 1 s
//
// Zonas por camara en Calibracion\<camara>_zonas.txt, una por linea (coordenadas 0..1 de la imagen):
//   nombre;prohibida|vigilada;HH:mm-HH:mm o *;x,y x,y x,y ...
//   p.ej.  Puerta;prohibida;22:00-07:00;0.10,0.50 0.30,0.50 0.30,0.95 0.10,0.95
// Si hay zonas vigiladas, el merodeo solo cuenta dentro de ellas; si no, en toda la imagen.
//
// Modo (Settings.Actions): 0 apagado, 1 solo registrar (Diagnostico\acciones.log), 2 avisar (evento + foto + grabacion).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Text;

class ActionEvent { public string Kind, Label, Detail; }
class ActionMark { public RectangleF Box; public string Text; }

class Zone
{
    public string Name;
    public bool Forbidden;
    public int FromMin = -1, ToMin = -1;   // horario en minutos del dia; -1 = siempre
    public PointF[] Pts;                    // 0..1

    public bool ActiveAt(DateTime t)
    {
        if (FromMin < 0) return true;
        int m = t.Hour * 60 + t.Minute;
        return FromMin <= ToMin ? (m >= FromMin && m < ToMin) : (m >= FromMin || m < ToMin);   // cruza medianoche
    }

    public bool Contains(float u, float v)
    {
        bool inside = false;
        for (int i = 0, j = Pts.Length - 1; i < Pts.Length; j = i++)
            if ((Pts[i].Y > v) != (Pts[j].Y > v) &&
                u < (Pts[j].X - Pts[i].X) * (v - Pts[i].Y) / (Pts[j].Y - Pts[i].Y) + Pts[i].X)
                inside = !inside;
        return inside;
    }

    static int ParseHm(string s)
    {
        var p = s.Trim().Split(':');
        int h, m;
        if (p.Length != 2 || !int.TryParse(p[0], out h) || !int.TryParse(p[1], out m)) return -1;
        return h * 60 + m;
    }

    public static List<Zone> Load(string file)
    {
        var res = new List<Zone>();
        if (!File.Exists(file)) return res;
        foreach (string raw in File.ReadAllLines(file))
        {
            string line = raw.Trim();
            if (line == "" || line.StartsWith("#")) continue;
            var f = line.Split(';');
            if (f.Length != 4) continue;
            var z = new Zone { Name = f[0].Trim(), Forbidden = f[1].Trim().ToLowerInvariant().StartsWith("prohib") };
            string hr = f[2].Trim();
            if (hr != "*" && hr != "")
            {
                var hp = hr.Split('-');
                if (hp.Length == 2) { z.FromMin = ParseHm(hp[0]); z.ToMin = ParseHm(hp[1]); }
                if (z.FromMin < 0 || z.ToMin < 0) z.FromMin = z.ToMin = -1;
            }
            var pts = new List<PointF>();
            foreach (string pt in f[3].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var xy = pt.Split(',');
                float x, y;
                if (xy.Length == 2 && float.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x)
                                   && float.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y))
                    pts.Add(new PointF(x, y));
            }
            if (pts.Count >= 3) { z.Pts = pts.ToArray(); res.Add(z); }
        }
        return res;
    }
}

// estado de una camara: seguimiento + reglas
class CamActions
{
    readonly string cam;
    readonly PeopleTracker tracker = new PeopleTracker();
    readonly Dictionary<string, DateTime> camAlerted = new Dictionary<string, DateTime>();
    List<Zone> zones = new List<Zone>();
    DateTime zonesChecked = DateTime.MinValue, zonesStamp = DateTime.MinValue;
    volatile List<ActionMark> marks;
    DateTime marksTime = DateTime.MinValue;

    public CamActions(string cam) { this.cam = cam; }

    public List<Zone> Zones { get { return zones; } }
    public string ZonesFile { get { return Path.Combine(App.Sub("Calibracion"), App.Safe(cam) + "_zonas.txt"); } }

    public List<ActionMark> MarksSnapshot()
    {
        var m = marks;
        return m != null && (DateTime.Now - marksTime).TotalSeconds < 1.5 ? m : null;
    }

    public void Clear() { tracker.Clear(); marks = null; }

    void ReloadZones(DateTime now)
    {
        if ((now - zonesChecked).TotalSeconds < 5) return;
        zonesChecked = now;
        try
        {
            string f = ZonesFile;
            DateTime st = File.Exists(f) ? File.GetLastWriteTime(f) : DateTime.MinValue;
            if (st == zonesStamp) return;
            zonesStamp = st;
            zones = Zone.Load(f);
        }
        catch { }
    }

    public List<ActionEvent> Update(List<Person> people, List<PersonGeo> geo, int w, int h, DateTime now)
    {
        ReloadZones(now);
        tracker.Update(people, geo, now);
        var evs = new List<ActionEvent>();
        bool anyWatched = false;
        foreach (var z in zones) if (!z.Forbidden) { anyWatched = true; break; }

        foreach (var tr in tracker.Tracks)
        {
            if (!tr.Confirmed || tr.Last != now) continue;   // solo las que se ven en esta pasada
            var f = tr.Now;
            float u = f.Feet.X / w, v = f.Feet.Y / h;

            // ---- postura
            PointF sh, hip, ank;
            bool hasSh = Mid(f, 5, 6, out sh), hasHip = Mid(f, 11, 12, out hip), hasAnk = Mid(f, 15, 16, out ank);
            double aspect = f.Box.Width / Math.Max(1f, f.Box.Height);
            double torso = hasSh && hasHip ? AngleFromVertical(sh, hip) : double.NaN;
            double legs = hasHip && hasAnk ? AngleFromVertical(hip, ank) : double.NaN;
            double refH = tr.RefH > 0 ? tr.RefH : f.Box.Height;
            bool legsFlat = !double.IsNaN(legs) && (legs > 50 || Dist(hip, ank) < 0.2 * refH);
            bool upright = !double.IsNaN(torso) ? torso < 25 && (double.IsNaN(legs) || legs < 25) : aspect < 0.6;
            bool lying = !double.IsNaN(torso)
                ? torso > 60 && (legsFlat || (double.IsNaN(legs) && aspect > 1.1))
                : aspect > 1.4 && f.Box.Height < 0.6 * refH;
            if (upright)
            {
                tr.UprightSeen = now;
                tr.RefH = tr.RefH <= 0 ? f.Box.Height : 0.9 * tr.RefH + 0.1 * f.Box.Height;
            }

            // ---- caida / en el suelo
            double lyingFor = tr.H("lying", 0.6).Update(lying, now);
            if (lying && lyingFor < 0.5 && tr.UprightSeen != DateTime.MinValue)
            {
                double gap = ((now - TimeSpan.FromSeconds(lyingFor)) - tr.UprightSeen).TotalSeconds;
                if (gap <= 1.5) tr.FallCandidate = now;
            }
            if (lying && lyingFor >= Actions.FallHoldSec && (now - tr.FallCandidate).TotalSeconds < 10)
            {
                if (Fire(evs, tr, "caida", "Caída", "tumbada " + lyingFor.ToString("0.0") + " s, torso " + Fmt(torso) + "°, piernas " + Fmt(legs) + "°", 120, now))
                    tr.Alerted["suelo"] = now;   // no repetir como "en el suelo"
            }
            else if (lying && lyingFor >= Actions.GroundSec)
                Fire(evs, tr, "suelo", "Persona en el suelo", "tumbada " + lyingFor.ToString("0") + " s", 300, now);

            // ---- corriendo
            bool running = false; string runInfo = "";
            var f0 = tr.Ago(now, 1.0);
            double dt = f0 != null ? (now - f0.T).TotalSeconds : 0;
            if (f0 != null && dt >= 0.6 && tr.Hits >= 5)
            {
                if (f.Located && f0.Located)
                {
                    double mps = Math.Sqrt((f.RX - f0.RX) * (f.RX - f0.RX) + (f.RY - f0.RY) * (f.RY - f0.RY)) / dt;
                    running = mps > Actions.RunMps; runInfo = mps.ToString("0.0") + " m/s";
                }
                else
                {
                    double bps = Dist(f.Feet, f0.Feet) / Math.Max(20, refH) / dt;
                    running = bps > Actions.RunBodiesPerSec; runInfo = bps.ToString("0.0") + " cuerpos/s";
                }
            }
            if (tr.H("run", 0.4).Update(running, now) >= Actions.RunHoldSec)
                Fire(evs, tr, "correr", "Corriendo", runInfo, 60, now);

            // ---- manos arriba
            bool handsUp = false;
            if (f.KpScore[9] >= 0.5f && f.KpScore[10] >= 0.5f && hasSh)
            {
                float headY = float.MaxValue;
                for (int k = 0; k <= 4; k++) if (f.KpScore[k] >= 0.5f) headY = Math.Min(headY, f.Kp[k].Y);
                if (headY == float.MaxValue) headY = sh.Y - (float)(0.15 * refH);
                float lim = headY - (float)(0.02 * refH);
                handsUp = f.Kp[9].Y < lim && f.Kp[10].Y < lim;
            }
            double upFor = tr.H("hands", 0.5).Update(handsUp, now);
            if (upFor >= Actions.HandsHoldSec)
                Fire(evs, tr, "manos", "Manos arriba", upFor.ToString("0.0") + " s", 120, now);

            // ---- zonas
            bool inWatched = !anyWatched;
            foreach (var z in zones)
            {
                if (!z.Contains(u, v)) continue;
                if (!z.Forbidden) { inWatched = true; continue; }
                if (!z.ActiveAt(now)) continue;
                if (tr.H("zona:" + z.Name, 0.5).Update(true, now) >= Actions.ZoneHoldSec)
                    Fire(evs, tr, "zona:" + z.Name, "Zona prohibida: " + z.Name, "pies en " + u.ToString("0.00", CultureInfo.InvariantCulture) + "," + v.ToString("0.00", CultureInfo.InvariantCulture), 60, now);
            }

            // ---- merodeo (solo desconocidos / sin cara)
            double loiter = tr.H("merodeo", 3).Update(inWatched, now);
            if (!tr.Known && loiter >= Settings.LoiterSec)
                Fire(evs, tr, "merodeo", "Merodeo (" + (int)loiter + " s)", "en " + (anyWatched ? "zona vigilada" : "la imagen") + " " + (int)loiter + " s", 300, now);
        }

        // lo que hay que dibujar
        var ms = new List<ActionMark>();
        foreach (var tr in tracker.Tracks)
            if (tr.Action != null && tr.ActionUntil > now && tr.Last == now)
                ms.Add(new ActionMark { Box = tr.Now.Box, Text = tr.Action });
        marks = ms; marksTime = now;
        return evs;
    }

    // avisa si no se ha avisado de lo mismo hace poco (por persona y, para no inundar, por camara)
    bool Fire(List<ActionEvent> evs, PersonTrack tr, string kind, string label, string info, double cooldownSec, DateTime now)
    {
        DateTime last;
        if (tr.Alerted.TryGetValue(kind, out last) && (now - last).TotalSeconds < cooldownSec) return false;
        if (camAlerted.TryGetValue(kind, out last) && (now - last).TotalSeconds < 15) return false;
        tr.Alerted[kind] = now; camAlerted[kind] = now;
        tr.Action = label; tr.ActionUntil = now.AddSeconds(5);
        evs.Add(new ActionEvent { Kind = kind, Label = label + ": " + tr.Label, Detail = label + " · " + tr.Label + " (#" + tr.Id + ") · " + info });
        return true;
    }

    // punto medio de dos puntos del esqueleto (o el unico fiable)
    static bool Mid(TrackFrame f, int a, int b, out PointF p)
    {
        bool okA = f.KpScore[a] >= 0.5f, okB = f.KpScore[b] >= 0.5f;
        if (okA && okB) { p = new PointF((f.Kp[a].X + f.Kp[b].X) / 2, (f.Kp[a].Y + f.Kp[b].Y) / 2); return true; }
        if (okA) { p = f.Kp[a]; return true; }
        if (okB) { p = f.Kp[b]; return true; }
        p = PointF.Empty; return false;
    }
    static double AngleFromVertical(PointF top, PointF bottom)
    {
        return Math.Atan2(Math.Abs(bottom.X - top.X), Math.Abs(bottom.Y - top.Y)) * 180 / Math.PI;
    }
    static double Dist(PointF a, PointF b) { double dx = a.X - b.X, dy = a.Y - b.Y; return Math.Sqrt(dx * dx + dy * dy); }
    static string Fmt(double d) { return double.IsNaN(d) ? "?" : d.ToString("0"); }
}

static class Actions
{
    // umbrales (segundos que tiene que durar cada cosa antes de avisar)
    public const double FallHoldSec = 2, GroundSec = 15, RunHoldSec = 1, HandsHoldSec = 2, ZoneHoldSec = 1;
    public const double RunMps = 2.5, RunBodiesPerSec = 1.4;

    static readonly object sync = new object();
    public static void Log(string cam, string line, bool alert)
    {
        lock (sync)
        {
            try
            {
                string f = Path.Combine(App.Sub("Diagnostico"), "acciones.log");
                if (File.Exists(f) && new FileInfo(f).Length > 2 * 1024 * 1024) File.Delete(f);
                File.AppendAllText(f, DateTime.Now.ToString("dd/MM HH:mm:ss.fff") + "  " + (alert ? "[aviso]    " : "[registro] ") + cam + "  " + line + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }
    }

    // zonas (finas) y personas con una accion detectada (recuadro rojo con el nombre de la accion)
    public static void Draw(Graphics g, List<ActionMark> marks, List<Zone> zones, int frameW, int frameH, float s, int outWidth)
    {
        float k = Math.Max(1f, outWidth / 1280f);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (zones != null && zones.Count > 0)
            foreach (var z in zones)
            {
                bool on = !z.Forbidden || z.ActiveAt(DateTime.Now);
                Color c = z.Forbidden ? Color.FromArgb(on ? 220 : 90, Theme.SoftRed) : Color.FromArgb(160, Theme.Amber);
                var pts = new PointF[z.Pts.Length];
                for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(z.Pts[i].X * frameW * s, z.Pts[i].Y * frameH * s);
                using (var pen = new Pen(c, 1.5f * k) { DashPattern = new[] { 6f, 4f } }) g.DrawPolygon(pen, pts);
                Hud.Plate(g, pts[0].X + 4 * k, pts[0].Y + 4 * k, k, false, null, z.Name, c, null, Color.Empty, true, c);
            }
        if (marks == null || marks.Count == 0) return;
        // alarma: recuadro rojo fino con las escuadras de la marca en rojo (2 px) y placa roja solida con texto blanco
        using (var pen = new Pen(Theme.SoftRed, 1.5f * k))
        using (var corner = new Pen(Theme.SoftRed, 2.5f * k))
            foreach (var m in marks)
            {
                var r = new RectangleF(m.Box.X * s, m.Box.Y * s, m.Box.Width * s, m.Box.Height * s);
                g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
                Hud.Brackets(g, corner, r, Math.Max(14 * k, Math.Min(32 * k, Math.Min(r.Width, r.Height) * 0.2f)));
                Hud.Plate(g, r.X + 3 * k, r.Y + 4 * k, k, false, null, m.Text, Color.White, null, Color.Empty, true, default(Color), Theme.Red);
            }
    }
}
