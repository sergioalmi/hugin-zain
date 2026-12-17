// Seguimiento de personas entre fotogramas: da a cada persona un numero estable y guarda lo que ha hecho
// en los ultimos segundos (recuadro, esqueleto suavizado y posicion en metros), para poder reconocer acciones.
// Emparejamiento sencillo tipo ByteTrack: por solape de recuadros y cercania, sin modelo de apariencia.
using System;
using System.Collections.Generic;
using System.Drawing;

// una pasada de la IA para una persona seguida
class TrackFrame
{
    public DateTime T;
    public RectangleF Box;
    public PointF[] Kp = new PointF[17];
    public float[] KpScore = new float[17];
    public bool Located;          // hay posicion en metros (camara calibrada y pies visibles)
    public double RX, RY;         // posicion en el plano de la sala (m)
    public PointF Feet;           // pies en la imagen (px)
}

class PersonTrack
{
    public int Id;
    public DateTime First, Last;
    public int Hits;                                   // veces que se ha visto
    public readonly List<TrackFrame> Hist = new List<TrackFrame>();
    public Identity Who;                               // cara reconocida (la ultima que se le asocio)
    public double RefH;                                // altura del recuadro cuando esta de pie (px), para normalizar
    public bool Confirmed { get { return Hits >= 3; } }
    public TrackFrame Now { get { return Hist.Count > 0 ? Hist[Hist.Count - 1] : null; } }
    public double Seconds(DateTime now) { return (now - First).TotalSeconds; }
    public string Label { get { return Who != null ? Who.Label : "Persona " + Id; } }
    public bool Known { get { return Who != null && Who.Known; } }

    // estado de las reglas (lo usa Actions)
    public readonly Dictionary<string, Hold> Holds = new Dictionary<string, Hold>();
    public readonly Dictionary<string, DateTime> Alerted = new Dictionary<string, DateTime>();
    public string Action; public DateTime ActionUntil;  // accion a dibujar sobre la persona
    public DateTime UprightSeen = DateTime.MinValue;   // ultima vez que se la vio de pie
    public DateTime FallCandidate = DateTime.MinValue; // empezo a estar tumbada justo despues de estar de pie

    public Hold H(string name, double graceSec)
    {
        Hold h;
        if (!Holds.TryGetValue(name, out h)) Holds[name] = h = new Hold(graceSec);
        return h;
    }

    // fotograma de hace 'sec' segundos (el mas cercano que sea igual o anterior), o el primero
    public TrackFrame Ago(DateTime now, double sec)
    {
        for (int i = Hist.Count - 1; i >= 0; i--)
            if ((now - Hist[i].T).TotalSeconds >= sec) return Hist[i];
        return Hist.Count > 0 ? Hist[0] : null;
    }
}

// cuanto tiempo lleva cumpliendose una condicion, perdonando cortes de menos de 'grace' segundos
// (el esqueleto parpadea: un fotograma malo no debe reiniciar la cuenta)
class Hold
{
    readonly double grace;
    DateTime since = DateTime.MinValue, lastTrue = DateTime.MinValue;
    public Hold(double graceSec) { grace = graceSec; }
    public double Update(bool cond, DateTime now)
    {
        if (cond)
        {
            if (since == DateTime.MinValue || (now - lastTrue).TotalSeconds > grace) since = now;
            lastTrue = now;
            return (now - since).TotalSeconds;
        }
        if (since == DateTime.MinValue) return 0;
        if ((now - lastTrue).TotalSeconds > grace) { since = DateTime.MinValue; return 0; }
        return (lastTrue - since).TotalSeconds;
    }
    public void Reset() { since = lastTrue = DateTime.MinValue; }
}

class PeopleTracker
{
    public const double KeepSec = 12;      // historial que se guarda por persona
    public const double LostSec = 2.5;     // sin verla este tiempo, se da por ida
    readonly List<PersonTrack> tracks = new List<PersonTrack>();
    int nextId = 1;

    public List<PersonTrack> Tracks { get { return tracks; } }

    public void Clear() { tracks.Clear(); }

    // personas de esta pasada (y sus medidas, si las hay) -> actualiza los seguimientos
    public void Update(List<Person> people, List<PersonGeo> geo, DateTime now)
    {
        if (people == null) people = new List<Person>();

        // costes de todas las parejas (persona seguida, deteccion); se emparejan de mejor a peor
        var pairs = new List<KeyValuePair<double, int>>();   // (puntuacion, t * 1000 + d)
        for (int t = 0; t < tracks.Count; t++)
        {
            var last = tracks[t].Now;
            if (last == null) continue;
            double gap = (now - tracks[t].Last).TotalSeconds;
            for (int d = 0; d < people.Count; d++)
            {
                var b = people[d].Box;
                double iou = IoU(last.Box, b);
                // centros cerca respecto a su tamano (por si se ha movido rapido entre dos pasadas)
                double hgt = Math.Max(20, Math.Max(last.Box.Height, b.Height));
                double dx = (last.Box.X + last.Box.Width / 2) - (b.X + b.Width / 2);
                double dy = (last.Box.Y + last.Box.Height / 2) - (b.Y + b.Height / 2);
                double dist = Math.Sqrt(dx * dx + dy * dy) / hgt;
                double sizeRatio = Math.Min(last.Box.Height, b.Height) / Math.Max(1f, Math.Max(last.Box.Height, b.Height));
                double maxDist = 0.6 + gap * 1.5;     // cuanto mas tiempo sin verla, mas lejos puede estar
                if (iou < 0.1 && (dist > maxDist || sizeRatio < 0.5)) continue;
                double score = iou + Math.Max(0, 1 - dist / maxDist) * 0.5;
                pairs.Add(new KeyValuePair<double, int>(score, t * 1000 + d));
            }
        }
        pairs.Sort(delegate(KeyValuePair<double, int> a, KeyValuePair<double, int> b) { return b.Key.CompareTo(a.Key); });
        var tUsed = new bool[tracks.Count];
        var dUsed = new bool[people.Count];
        foreach (var pr in pairs)
        {
            int t = pr.Value / 1000, d = pr.Value % 1000;
            if (tUsed[t] || dUsed[d]) continue;
            tUsed[t] = dUsed[d] = true;
            Add(tracks[t], people[d], geo, now);
        }
        for (int d = 0; d < people.Count; d++)
        {
            if (dUsed[d]) continue;
            var tr = new PersonTrack { Id = nextId++, First = now };
            tracks.Add(tr);
            Add(tr, people[d], geo, now);
        }
        tracks.RemoveAll(delegate(PersonTrack tr) { return (now - tr.Last).TotalSeconds > LostSec; });
    }

    static void Add(PersonTrack tr, Person p, List<PersonGeo> geo, DateTime now)
    {
        p.Id = tr.Id;   // numero de la placa sobre el video
        var f = new TrackFrame { T = now, Box = p.Box };
        var prev = tr.Now;
        bool fresh = prev != null && (now - prev.T).TotalSeconds < 0.6;
        for (int k = 0; k < 17; k++)
        {
            f.KpScore[k] = p.KpScore[k];
            // suavizado: mezclar con el anterior si los dos son fiables (quita el temblor del esqueleto)
            if (fresh && p.KpScore[k] >= 0.5f && prev.KpScore[k] >= 0.5f)
                f.Kp[k] = new PointF(0.6f * p.Kp[k].X + 0.4f * prev.Kp[k].X, 0.6f * p.Kp[k].Y + 0.4f * prev.Kp[k].Y);
            else f.Kp[k] = p.Kp[k];
        }
        f.Feet = new PointF(p.Box.X + p.Box.Width / 2, p.Box.Bottom);
        if (geo != null)
            foreach (var g in geo)
                if (g.Box == p.Box)
                {
                    if (g.Located && !g.Est) { f.Located = true; f.RX = g.RX; f.RY = g.RY; }
                    if (g.Who != null) tr.Who = g.Who;
                    break;
                }
        tr.Hist.Add(f);
        tr.Last = now;
        tr.Hits++;
        while (tr.Hist.Count > 2 && (now - tr.Hist[0].T).TotalSeconds > KeepSec) tr.Hist.RemoveAt(0);
    }

    static float IoU(RectangleF a, RectangleF b)
    {
        var i = RectangleF.Intersect(a, b);
        if (i.IsEmpty) return 0;
        float inter = i.Width * i.Height;
        return inter / (a.Width * a.Height + b.Width * b.Height - inter);
    }
}
