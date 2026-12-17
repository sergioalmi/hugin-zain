// Caras: deteccion con YuNet y reconocimiento con SFace (OpenCV Zoo), sobre ONNX Runtime.
// Solo se buscan caras dentro de las personas que ya ha encontrado YOLOv8-pose, usando su cabeza
// (nariz/ojos/orejas). Se recorta la cabeza del fotograma a resolucion completa y se meten hasta
// 4 cabezas en una sola imagen de 640x640 (una por cuadrante), asi una sola pasada de YuNet sirve.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

class FaceHit
{
    public RectangleF Box;           // en coordenadas del fotograma
    public float Score;
    public Identity Who;             // null si la cara es demasiado pequena para reconocerla
    public float Sim;
    public bool NewAppearance;       // persona conocida que no se veia desde hace rato
    public float[] Emb;              // huella (null si la cara es pequena)
    public bool Good;                // calidad suficiente para aprender de ella
    public int Tier;                 // 0 de lado/abajo, 1 de frente pequena, 2 buena
    public float Yaw, Norm;
}

class Identity
{
    public int Id;
    public string Name;              // null = desconocido
    public readonly List<float[]> Emb = new List<float[]>();
    public Bitmap Thumb; public float ThumbQ;
    public DateTime FirstSeen, LastSeen;
    public string LastCam = "";
    public int Count;
    public bool Known { get { return Name != null; } }

    // estatura recordada: mediana de las veces que se le ha podido medir de pie
    readonly List<double> heights = new List<double>();
    public double Height = double.NaN;
    public int HeightCount { get { lock (heights) return heights.Count; } }
    public void AddHeight(double h)
    {
        if (double.IsNaN(h) || h < 1.0 || h > 2.3) return;
        lock (heights)
        {
            heights.Add(h);
            if (heights.Count > 60) heights.RemoveAt(0);
            var a = heights.ToArray(); Array.Sort(a);
            Height = a.Length % 2 == 1 ? a[a.Length / 2] : (a[a.Length / 2 - 1] + a[a.Length / 2]) / 2;
        }
    }
    public string Label { get { return Name ?? ("Desconocido " + Id); } }
}

static class Faces
{
    public static bool Ready { get; private set; }
    public static string Error = "";
    // umbrales (coseno entre huellas). OpenCV recomienda 0.363 para SFace; ajustados con las fotos de Eventos
    // Medido con las caras guardadas: la misma persona 0,5-0,8; personas distintas hasta 0,35.
    public static float MatchKnown = 0.42f;    // para decir que es alguien con nombre
    public static float MatchUnknown = 0.40f;  // para agrupar desconocidos entre si
    public static float MatchMerge = 0.48f;    // para juntar dos grupos de desconocidos en uno (equivocarse aqui mezcla personas)
    public static float MatchTrack = 0.34f;    // misma posicion que hace un momento: aun asi tiene que parecerse
    public static float Margin = 0.08f;        // el elegido tiene que ganar al segundo por esto (si no, es dudoso)
    public static float MatchWeak = 0.48f;     // caras regulares: exigir mas parecido
    public static float NormGood = 8.5f, NormWeak = 7.5f;
    public static int MinLearnPx = 40;         // tamano minimo de cara para crear/aprender un desconocido
    public static float MinLearnScore = 0.75f;
    const float MinDetect = 0.6f;
    const int MinShowPx = 20, MinRecognizePx = 36;
    const int MaxUnknown = 40, MaxEmbUnknown = 15, MaxEmbKnown = 40;

    static OrtNet det, rec;
    static readonly object sync = new object();
    static readonly List<Identity> known = new List<Identity>(), unknown = new List<Identity>();
    static int nextId = 1;
    public static volatile int Version;        // cambia cuando hay algo nuevo que pintar en la lista

    static string Dir { get { return App.Sub("Caras"); } }

    public static void Init(string iaDir)
    {
        try
        {
            det = new OrtNet(iaDir, "face_detection_yunet_2023mar.onnx", 2);
            rec = new OrtNet(iaDir, "face_recognition_sface_2021dec.onnx", 4);
            Load();
            Ready = true;
        }
        catch (Exception ex) { Error = ex.Message; }
    }

    // ---------------------------------------------------------------- deteccion + reconocimiento
    public static List<FaceHit> Process(byte[] frame, int w, int h, List<Person> people, string cam)
    {
        var hits = new List<FaceHit>();
        if (!Ready || people == null) return hits;
        // cabezas con la cara visible (nariz u ojos), de 4 en 4
        var heads = new List<RectangleF>();
        foreach (var p in people)
        {
            RectangleF r;
            if (HeadCrop(p, w, h, out r)) heads.Add(r);
        }
        for (int i = 0; i < heads.Count; i += 4)
            DetectGroup(frame, w, h, heads.GetRange(i, Math.Min(4, heads.Count - i)), hits, cam);
        if (cam != null) EndPass(cam, hits);   // cam null = solo analizar (pruebas)
        return hits;
    }

    // recuadro cuadrado alrededor de la cabeza a partir de los puntos del esqueleto
    static bool HeadCrop(Person p, int w, int h, out RectangleF r)
    {
        r = RectangleF.Empty;
        const float vis = 0.5f;
        if (p.KpScore[0] < vis && p.KpScore[1] < vis && p.KpScore[2] < vis) return false;   // de espaldas
        float sx = 0, sy = 0; int n = 0;
        float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
        for (int k = 0; k <= 4; k++)
        {
            if (p.KpScore[k] < vis) continue;
            sx += p.Kp[k].X; sy += p.Kp[k].Y; n++;
            minX = Math.Min(minX, p.Kp[k].X); maxX = Math.Max(maxX, p.Kp[k].X);
            minY = Math.Min(minY, p.Kp[k].Y); maxY = Math.Max(maxY, p.Kp[k].Y);
        }
        float cx = sx / n, cy = sy / n;
        float side = Math.Max(maxX - minX, maxY - minY) * 3f;
        if (p.KpScore[5] >= vis && p.KpScore[6] >= vis)
        {
            float dx = p.Kp[5].X - p.Kp[6].X, dy = p.Kp[5].Y - p.Kp[6].Y;
            side = Math.Max(side, (float)Math.Sqrt(dx * dx + dy * dy) * 1.2f);
        }
        side = Math.Max(side, p.Box.Width * 0.5f);
        side = Math.Max(side, 32);
        side = Math.Min(side, Math.Min(w, h));
        float x = Math.Max(0, Math.Min(w - side, cx - side / 2));
        float y = Math.Max(0, Math.Min(h - side, cy - side / 2));
        r = new RectangleF(x, y, side, side);
        return true;
    }

    static void DetectGroup(byte[] frame, int w, int h, List<RectangleF> crops, List<FaceHit> hits, string cam)
    {
        const int S = 640, Q = 320, plane = S * S;
        var input = new float[3 * plane];   // YuNet: BGR, 0..255, sin normalizar; lo que sobra a 0
        var scale = new float[crops.Count];
        for (int q = 0; q < crops.Count; q++)
        {
            var c = crops[q];
            float s = Math.Min(Q / c.Width, 3f);
            scale[q] = s;
            int ox = (q % 2) * Q, oy = (q / 2) * Q;
            int cs = Math.Min(Q, (int)(c.Width * s));
            float inv = 1f / s;
            for (int v = 0; v < cs; v++)
                for (int u = 0; u < cs; u++)
                {
                    float b, g, r;
                    Sample(frame, w, h, c.X + (u + 0.5f) * inv - 0.5f, c.Y + (v + 0.5f) * inv - 0.5f, out b, out g, out r);
                    int d = (oy + v) * S + ox + u;
                    input[d] = b; input[plane + d] = g; input[2 * plane + d] = r;
                }
        }

        long[][] shapes;
        var o = det.Run(input, new long[] { 1, 3, S, S }, out shapes);
        var cands = new List<KeyValuePair<float, float[]>>();   // score, [x1,y1,w,h, 10 landmarks] en coordenadas del lienzo
        int[] strides = { 8, 16, 32 };
        for (int si = 0; si < 3; si++)
        {
            int st = strides[si], cols = S / st, rows = S / st;
            float[] cls = o[det.OutputIndex("cls_" + st)], obj = o[det.OutputIndex("obj_" + st)];
            float[] bb = o[det.OutputIndex("bbox_" + st)], kp = o[det.OutputIndex("kps_" + st)];
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    int i = r * cols + c;
                    float cs = Clamp01(cls[i]), os = Clamp01(obj[i]);
                    float score = (float)Math.Sqrt(cs * os);
                    if (score < MinDetect) continue;
                    float cx = (c + bb[i * 4]) * st, cy = (r + bb[i * 4 + 1]) * st;
                    float bw = (float)Math.Exp(bb[i * 4 + 2]) * st, bh = (float)Math.Exp(bb[i * 4 + 3]) * st;
                    var f = new float[14];
                    f[0] = cx - bw / 2; f[1] = cy - bh / 2; f[2] = bw; f[3] = bh;
                    for (int n = 0; n < 5; n++)
                    {
                        f[4 + n * 2] = (kp[i * 10 + n * 2] + c) * st;
                        f[5 + n * 2] = (kp[i * 10 + n * 2 + 1] + r) * st;
                    }
                    cands.Add(new KeyValuePair<float, float[]>(score, f));
                }
        }
        cands.Sort(delegate(KeyValuePair<float, float[]> a, KeyValuePair<float, float[]> b) { return b.Key.CompareTo(a.Key); });

        // la mejor cara de cada cuadrante (una cara por persona)
        var best = new KeyValuePair<float, float[]>?[crops.Count];
        foreach (var cand in cands)
        {
            var f = cand.Value;
            float mx = f[0] + f[2] / 2, my = f[1] + f[3] / 2;
            int q = (my >= Q ? 2 : 0) + (mx >= Q ? 1 : 0);
            if (q >= crops.Count || best[q] != null) continue;
            best[q] = cand;
        }

        for (int q = 0; q < crops.Count; q++)
        {
            if (best[q] == null) continue;
            var f = best[q].Value.Value;
            float s = scale[q];
            int ox = (q % 2) * Q, oy = (q / 2) * Q;
            var c = crops[q];
            Func<float, float> X = delegate(float v) { return c.X + (v - ox) / s; };
            Func<float, float> Y = delegate(float v) { return c.Y + (v - oy) / s; };
            var hit = new FaceHit { Score = best[q].Value.Key };
            hit.Box = new RectangleF(X(f[0]), Y(f[1]), f[2] / s, f[3] / s);
            if (hit.Box.Width < MinShowPx) continue;
            var lm = new PointF[5];
            for (int n = 0; n < 5; n++) lm[n] = new PointF(X(f[4 + n * 2]), Y(f[5 + n * 2]));
            if (hit.Box.Width >= MinRecognizePx)
            {
                float[] emb = Embed(frame, w, h, lm);
                hit.Emb = emb; hit.Norm = lastNorm;
                hit.Tier = Quality(hit, lm); hit.Good = hit.Tier == 2;
                if (cam != null) Identify(hit, emb, lm, frame, w, h, cam, hits);
            }
            hits.Add(hit);
        }
    }

    // ---- SFace: alinear la cara a 112x112 con los 5 puntos y sacar su huella (128 numeros)
    static readonly float[] RefX = { 38.2946f, 73.5318f, 56.0252f, 41.5493f, 70.7299f };
    static readonly float[] RefY = { 51.6963f, 51.5014f, 71.7366f, 92.3655f, 92.2041f };

    static float[] Embed(byte[] frame, int w, int h, PointF[] lm)
    {
        // transformacion de semejanza (giro + escala + traslado) de la plantilla 112x112 al fotograma
        float mx = 0, my = 0, mX = 0, mY = 0;
        for (int i = 0; i < 5; i++) { mx += RefX[i]; my += RefY[i]; mX += lm[i].X; mY += lm[i].Y; }
        mx /= 5; my /= 5; mX /= 5; mY /= 5;
        float num1 = 0, num2 = 0, den = 0;
        for (int i = 0; i < 5; i++)
        {
            float x = RefX[i] - mx, y = RefY[i] - my, Xs = lm[i].X - mX, Ys = lm[i].Y - mY;
            num1 += x * Xs + y * Ys; num2 += x * Ys - y * Xs; den += x * x + y * y;
        }
        float a = num1 / den, b = num2 / den;
        float tx = mX - (a * mx - b * my), ty = mY - (b * mx + a * my);

        const int N = 112, plane = N * N;
        var input = new float[3 * plane];   // SFace: RGB, 0..255
        for (int v = 0; v < N; v++)
            for (int u = 0; u < N; u++)
            {
                float sx = a * u - b * v + tx, sy = b * u + a * v + ty;
                float B, G, R;
                Sample(frame, w, h, sx, sy, out B, out G, out R);
                int d = v * N + u;
                input[d] = R; input[plane + d] = G; input[2 * plane + d] = B;
            }
        long[][] shapes;
        float[] e = rec.Run(input, new long[] { 1, 3, N, N }, out shapes)[0];
        lastNorm = Normalize(e);
        return e;
    }

    // nivel de calidad de la cara:
    //  2 = buena: puede crear un desconocido nuevo y ensenar variantes
    //  1 = regular: solo se identifica si se parece mucho (MatchWeak)
    //  0 = mirando abajo, de nuca o muy borrosa: no se identifica (salvo que siga en el mismo sitio que antes)
    // La medida principal es la longitud de la huella antes de normalizarla (Norm): medido con las fotos de
    // Eventos, las caras mirando abajo o de nuca dan 4-6 y las caras reales 8-13. Los puntos de YuNet
    // (para saber si mira de frente) fallan justo con las cabezas agachadas, asi que solo se usan para descartar perfiles.
    public static int Quality(FaceHit hit, PointF[] lm)
    {
        float ex = lm[1].X - lm[0].X, ey = lm[1].Y - lm[0].Y;
        float ed = (float)Math.Sqrt(ex * ex + ey * ey);
        if (ed <= 1) return 0;
        // giro izquierda/derecha: donde cae la nariz entre los ojos (0.5 = de frente)
        hit.Yaw = ((lm[2].X - lm[0].X) * ex + (lm[2].Y - lm[0].Y) * ey) / (ed * ed);
        bool profile = hit.Yaw < 0.15f || hit.Yaw > 0.85f;
        if (hit.Norm >= NormGood && !profile && hit.Box.Width >= MinLearnPx && hit.Score >= MinLearnScore) return 2;
        if (hit.Norm >= NormWeak) return 1;
        return 0;
    }

    static bool GoodQuality(FaceHit hit, PointF[] lm) { return Quality(hit, lm) == 2; }

    // seguimiento: la cara que en la pasada anterior estaba en el mismo sitio de la misma camara
    static readonly Dictionary<string, KeyValuePair<DateTime, List<FaceHit>>> tracks = new Dictionary<string, KeyValuePair<DateTime, List<FaceHit>>>();

    static Identity Tracked(string cam, RectangleF box)
    {
        KeyValuePair<DateTime, List<FaceHit>> t;
        if (!tracks.TryGetValue(cam, out t) || (DateTime.Now - t.Key).TotalSeconds > 1.5) return null;
        Identity best = null; float bd = float.MaxValue;
        foreach (var p in t.Value)
        {
            if (p.Who == null) continue;
            float dx = (p.Box.X + p.Box.Width / 2) - (box.X + box.Width / 2), dy = (p.Box.Y + p.Box.Height / 2) - (box.Y + box.Height / 2);
            float d = (float)Math.Sqrt(dx * dx + dy * dy);
            if (d < Math.Max(box.Width, p.Box.Width) * 1.2f && d < bd) { bd = d; best = p.Who; }
        }
        return best;
    }

    public static void EndPass(string cam, List<FaceHit> hits)
    {
        lock (sync) tracks[cam] = new KeyValuePair<DateTime, List<FaceHit>>(DateTime.Now, hits);
    }

    // others = caras ya identificadas en este mismo fotograma: dos caras a la vez no pueden ser la misma persona
    static void Identify(FaceHit hit, float[] emb, PointF[] lm, byte[] frame, int w, int h, string cam, List<FaceHit> others)
    {
        DateTime now = DateTime.Now;
        int tier = hit.Tier;
        bool good = tier == 2;
        // parecido minimo segun la calidad de la cara (de lado o mirando abajo: nunca)
        float need = tier == 2 ? MatchKnown : (tier == 1 ? MatchWeak : 2f);
        float needU = tier == 2 ? MatchUnknown : (tier == 1 ? MatchWeak : 2f);
        lock (sync)
        {
            // el conocido mas parecido y el segundo (si hay duda entre dos, no se le pone nombre)
            Identity who = null; float bestSim = 0, second = 0;
            foreach (var id in known)
            {
                if (UsedBy(others, id)) continue;
                float s = BestSim(id, emb);
                if (s > bestSim) { second = bestSim; bestSim = s; who = id; }
                else if (s > second) second = s;
            }
            Identity prev = Tracked(cam, hit.Box);
            float prevSim = prev != null && !UsedBy(others, prev) ? BestSim(prev, emb) : -1;
            if (who != null && bestSim >= need && bestSim - second >= Margin)
            {
                if ((now - who.LastSeen).TotalSeconds > 120) hit.NewAppearance = true;
            }
            else if (prev != null && prevSim >= MatchTrack && (!prev.Known || prevSim >= bestSim - 0.02f))
            {
                // misma cara que hace un momento en el mismo sitio, y se sigue pareciendo a esa persona mas que a nadie:
                // no crear otra persona. (Antes bastaba con 0,20 y el nombre saltaba a quien se pusiera al lado.)
                // es la misma cara que hace un momento en el mismo sitio: no crear otra persona
                who = prev; bestSim = prevSim;
                if (!who.Known && good) Learn(who, emb);
            }
            else
            {
                who = null; float bu = 0;
                foreach (var id in unknown)
                {
                    if (UsedBy(others, id)) continue;
                    float s = BestSim(id, emb);
                    if (s > bu) { bu = s; who = id; }
                }
                if (who == null || bu < needU)
                {
                    // solo se crea un desconocido nuevo con una cara de calidad; si no, se queda como "Cara"
                    if (!good) { hit.Who = null; return; }
                    if (unknown.Count >= MaxUnknown)
                    {
                        Identity oldest = unknown[0];
                        foreach (var id in unknown) if (id.LastSeen < oldest.LastSeen) oldest = id;
                        unknown.Remove(oldest);
                    }
                    who = new Identity { Id = nextId++, FirstSeen = now };
                    unknown.Add(who);
                    bu = 1;
                }
                bestSim = bu;
                if (good) Learn(who, emb);
                // si esta cara tambien se parece a otros grupos de desconocidos, son la misma persona: juntarlos
                if (good)
                    for (int i = unknown.Count - 1; i >= 0; i--)
                    {
                        var o = unknown[i];
                        if (o == who || UsedBy(others, o) || BestSim(o, emb) < MatchMerge) continue;
                        foreach (var e in o.Emb) if (who.Emb.Count < MaxEmbUnknown) who.Emb.Add(e);
                        who.Count += o.Count;
                        if (o.FirstSeen < who.FirstSeen) who.FirstSeen = o.FirstSeen;
                        if (o.ThumbQ > who.ThumbQ) { who.Thumb = o.Thumb; who.ThumbQ = o.ThumbQ; }
                        unknown.RemoveAt(i);
                    }
            }

            hit.Who = who; hit.Sim = bestSim;
            who.LastSeen = now; who.LastCam = cam; who.Count++;
            float q = hit.Box.Width * hit.Score;
            if (who.Thumb == null || q > who.ThumbQ * 1.15f)
            {
                // la miniatura nueva se guarda antes de publicarla (luego solo la usa la interfaz);
                // la anterior no se libera porque la lista puede estar pintandola
                var t = Thumb(frame, w, h, hit.Box);
                if (who.Known) SaveThumb(who.Name, t);
                who.Thumb = t; who.ThumbQ = q;
            }
            Version++;
        }
    }

    static bool UsedBy(List<FaceHit> others, Identity id)
    {
        if (others != null) foreach (var o in others) if (o.Who == id) return true;
        return false;
    }

    // los desconocidos van aprendiendo variantes de su cara (para poder ponerles nombre despues)
    static void Learn(Identity id, float[] emb)
    {
        if (id.Emb.Count < MaxEmbUnknown && BestSim(id, emb) < 0.8f) id.Emb.Add(emb);
    }

    static float BestSim(Identity id, float[] e)
    {
        float best = -1;
        foreach (var x in id.Emb) { float s = Dot(x, e); if (s > best) best = s; }
        return best;
    }

    // ---------------------------------------------------------------- nombres
    public static List<Identity> All()
    {
        lock (sync)
        {
            var l = new List<Identity>(known.Count + unknown.Count);
            foreach (var i in known) if (i.Count > 0 || i.Thumb != null) l.Add(i);
            l.AddRange(unknown);
            l.Sort(delegate(Identity a, Identity b) { return b.LastSeen.CompareTo(a.LastSeen); });
            return l;
        }
    }

    public static string[] KnownNames()
    {
        lock (sync) { var n = new List<string>(); foreach (var i in known) n.Add(i.Name); return n.ToArray(); }
    }

    // poner nombre a un desconocido (o cambiarlo a un conocido). Si el nombre ya existe, se juntan.
    public static void SetName(Identity id, string name)
    {
        name = name.Trim();
        if (name == "") return;
        lock (sync)
        {
            Identity same = known.Find(delegate(Identity k) { return k != id && string.Equals(k.Name, name, StringComparison.OrdinalIgnoreCase); });
            if (id.Known) DeleteFiles(id);
            if (same != null)
            {
                foreach (var e in id.Emb) if (same.Emb.Count < MaxEmbKnown) same.Emb.Add(e);
                if (!double.IsNaN(id.Height) && double.IsNaN(same.Height)) same.AddHeight(id.Height);
                if (id.ThumbQ > same.ThumbQ) { same.Thumb = id.Thumb; same.ThumbQ = id.ThumbQ; }
                if (id.LastSeen > same.LastSeen) { same.LastSeen = id.LastSeen; same.LastCam = id.LastCam; }
                same.Count += id.Count;
                known.Remove(id); unknown.Remove(id);
                Save(same);
            }
            else
            {
                id.Name = name;
                unknown.Remove(id);
                if (!known.Contains(id)) known.Add(id);
                Save(id);
            }
            Version++;
        }
    }

    public static void Forget(Identity id)
    {
        lock (sync)
        {
            if (id.Known) DeleteFiles(id);
            known.Remove(id); unknown.Remove(id);
            Version++;
        }
    }

    public static void ClearUnknown()
    {
        lock (sync) { unknown.Clear(); Version++; }
    }

    // ---------------------------------------------------------------- disco: Caras\<nombre>.txt (huellas) y <nombre>.jpg
    static string FileBase(string name) { return Path.Combine(Dir, App.Safe(name)); }
    public static string PhotoPath(string name) { return FileBase(name) + ".jpg"; }

    static void Save(Identity id)
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("# " + id.Name);
            foreach (var e in id.Emb)
            {
                var parts = new string[e.Length];
                for (int i = 0; i < e.Length; i++) parts[i] = e[i].ToString("R", CultureInfo.InvariantCulture);
                sb.AppendLine(string.Join(" ", parts));
            }
            File.WriteAllText(FileBase(id.Name) + ".txt", sb.ToString(), Encoding.UTF8);
            if (id.Thumb != null) SaveThumb(id.Name, id.Thumb);
        }
        catch { }
    }

    static void SaveThumb(string name, Bitmap b)
    {
        try { b.Save(FileBase(name) + ".jpg", ImageFormat.Jpeg); } catch { }
    }

    static void DeleteFiles(Identity id)
    {
        try { File.Delete(FileBase(id.Name) + ".txt"); } catch { }
        try { File.Delete(FileBase(id.Name) + ".jpg"); } catch { }
    }

    static void Load()
    {
        foreach (string f in Directory.GetFiles(Dir, "*.txt"))
        {
            try
            {
                var lines = File.ReadAllLines(f, Encoding.UTF8);
                var id = new Identity { Id = nextId++, Name = Path.GetFileNameWithoutExtension(f) };
                foreach (string l in lines)
                {
                    if (l.StartsWith("#")) { if (l.Length > 2) id.Name = l.Substring(2).Trim(); continue; }
                    var p = l.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (p.Length != 128) continue;
                    var e = new float[128];
                    for (int i = 0; i < 128; i++) e[i] = float.Parse(p[i], CultureInfo.InvariantCulture);
                    id.Emb.Add(e);
                }
                if (id.Emb.Count == 0) continue;
                string jpg = Path.ChangeExtension(f, ".jpg");
                if (File.Exists(jpg)) using (var b = new Bitmap(jpg)) id.Thumb = new Bitmap(b);
                known.Add(id);
            }
            catch { }
        }
    }

    // ---------------------------------------------------------------- utilidades
    static float Clamp01(float v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }
    static float Dot(float[] a, float[] b) { float s = 0; for (int i = 0; i < a.Length; i++) s += a[i] * b[i]; return s; }
    // devuelve la longitud original de la huella (sirve como medida de calidad de la cara)
    static float Normalize(float[] e)
    {
        float s = 0; foreach (float v in e) s += v * v;
        s = (float)Math.Sqrt(s); if (s < 1e-6f) return s;
        for (int i = 0; i < e.Length; i++) e[i] /= s;
        return s;
    }
    [ThreadStatic] static float lastNorm;

    // pixel BGR con interpolacion bilineal; fuera de la imagen = negro
    static void Sample(byte[] f, int w, int h, float x, float y, out float b, out float g, out float r)
    {
        if (x < 0 || y < 0 || x > w - 1 || y > h - 1) { b = g = r = 0; return; }
        int x0 = (int)x, y0 = (int)y, x1 = Math.Min(x0 + 1, w - 1), y1 = Math.Min(y0 + 1, h - 1);
        float fx = x - x0, fy = y - y0;
        float w00 = (1 - fx) * (1 - fy), w01 = fx * (1 - fy), w10 = (1 - fx) * fy, w11 = fx * fy;
        int i00 = (y0 * w + x0) * 3, i01 = (y0 * w + x1) * 3, i10 = (y1 * w + x0) * 3, i11 = (y1 * w + x1) * 3;
        b = f[i00] * w00 + f[i01] * w01 + f[i10] * w10 + f[i11] * w11;
        g = f[i00 + 1] * w00 + f[i01 + 1] * w01 + f[i10 + 1] * w10 + f[i11 + 1] * w11;
        r = f[i00 + 2] * w00 + f[i01 + 2] * w01 + f[i10 + 2] * w10 + f[i11 + 2] * w11;
    }

    // miniatura cuadrada de 96x96 alrededor de la cara
    static Bitmap Thumb(byte[] frame, int w, int h, RectangleF box)
    {
        const int T = 96;
        float side = Math.Max(box.Width, box.Height) * 1.5f;
        float x0 = box.X + box.Width / 2 - side / 2, y0 = box.Y + box.Height / 2 - side / 2;
        var bmp = new Bitmap(T, T, PixelFormat.Format24bppRgb);
        var bd = bmp.LockBits(new Rectangle(0, 0, T, T), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try
        {
            var row = new byte[bd.Stride];
            for (int v = 0; v < T; v++)
            {
                for (int u = 0; u < T; u++)
                {
                    float b, g, r;
                    Sample(frame, w, h, x0 + (u + 0.5f) * side / T, y0 + (v + 0.5f) * side / T, out b, out g, out r);
                    row[u * 3] = (byte)b; row[u * 3 + 1] = (byte)g; row[u * 3 + 2] = (byte)r;
                }
                Marshal.Copy(row, 0, IntPtr.Add(bd.Scan0, v * bd.Stride), bd.Stride);
            }
        }
        finally { bmp.UnlockBits(bd); }
        return bmp;
    }

    // ---------------------------------------------------------------- dibujo sobre el video
    public static void Draw(Graphics g, List<FaceHit> faces, float s, int outWidth)
    {
        if (faces == null || faces.Count == 0) return;
        float k = Math.Max(1f, outWidth / 1280f);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (var f in faces)
        {
            var r = new RectangleF(f.Box.X * s, f.Box.Y * s, f.Box.Width * s, f.Box.Height * s);
            bool kn = f.Who != null && f.Who.Known;
            Color c = f.Who == null ? Theme.Text : (kn ? Theme.Green : Theme.Amber);
            // cara: solo esquinas finas (verde conocida, ambar sin nombre) y placa debajo con raya de estado;
            // el nombre en blanco (Segoe: los nombres son largos para Michroma)
            using (var pen = new Pen(c, 1.5f * k)) Theme.Corners(g, pen, r, Math.Max(6 * k, r.Width * 0.25f));
            if (f.Who == null) Hud.Plate(g, r.X, r.Bottom + 3 * k, k, false, null, "Cara", Theme.Dim, null, Color.Empty);
            else Hud.Plate(g, r.X, r.Bottom + 3 * k, k, false, null, null, Color.Empty,
                kn ? f.Who.Name + "  " + (int)(f.Sim * 100) + "%" : f.Who.Label, kn ? Theme.Text : Theme.Amber, false, c);
        }
    }
}
