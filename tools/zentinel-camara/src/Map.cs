// Minimapa de la sala (tarjeta "Plano") y ventana de medidas de cada camara.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

// ---------------------------------------------------------------- minimapa
class MapView : Panel
{
    class Dot { public double X, Y, Height = double.NaN, Err; public string Label; public bool Known, Unknown, Est; public int Cam; }

    readonly Func<List<CamView>> getViews;
    List<Dot> dots = new List<Dot>(), prev = new List<Dot>();
    const int HeaderH = 46;
    static readonly Font fSmall = Theme.Ui(8.5f), fDist = Theme.Mono(8f), fMsg = Theme.Ui(10f),
        fIdx = new Font(Theme.UiFamily, 8f, FontStyle.Bold), fHead = Theme.Display(6.5f);
    public event Action<MapView> DoubleClicked2;

    public MapView(Func<List<CamView>> views)
    {
        getViews = views;
        BackColor = Theme.Bg; Margin = new Padding(6); Cursor = Cursors.Hand;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        var t = new Timer { Interval = 250 };
        t.Tick += delegate { if (Visible && Parent != null) { Collect(); Invalidate(); } };
        t.Start();
        Disposed += delegate { t.Dispose(); };
        DoubleClick += delegate { if (DoubleClicked2 != null) DoubleClicked2(this); };
    }

    void Collect()
    {
        var views = getViews();
        var raw = new List<Dot>();
        for (int ci = 0; ci < views.Count; ci++)
        {
            var ps = views[ci].GeoSnapshot();
            if (ps == null) continue;
            foreach (var p in ps)
                if (p.Located)
                    raw.Add(new Dot { X = p.RX, Y = p.RY, Height = p.ShowHeight, Err = p.Err, Label = p.Label, Known = p.Known, Unknown = p.Unknown, Est = p.Est, Cam = ci });
        }
        // la misma persona vista por dos camaras: juntar si estan cerca y no tienen nombres distintos
        var merged = new List<Dot>();
        foreach (var d in raw)
        {
            Dot m = merged.Find(delegate(Dot o)
            {
                return o.Cam != d.Cam && Dist(o, d) < 0.8 + o.Err + d.Err && (o.Label == d.Label || o.Label == "Persona" || d.Label == "Persona");
            });
            if (m == null) { merged.Add(d); continue; }
            // media ponderada por precision
            double wa = 1 / (0.05 + m.Err * m.Err), wb = 1 / (0.05 + d.Err * d.Err);
            m.X = (m.X * wa + d.X * wb) / (wa + wb); m.Y = (m.Y * wa + d.Y * wb) / (wa + wb);
            m.Est = m.Est && d.Est; m.Err = Math.Min(m.Err, d.Err);
            if (double.IsNaN(m.Height)) m.Height = d.Height;
            if (m.Label == "Persona") { m.Label = d.Label; m.Known = d.Known; m.Unknown = d.Unknown; }
        }
        // suavizado para que el punto no tiemble
        foreach (var d in merged)
        {
            Dot best = null; double bd = 0.8;
            foreach (var o in prev) { double dd = Dist(o, d); if (dd < bd) { bd = dd; best = o; } }
            if (best != null) { d.X = best.X * 0.5 + d.X * 0.5; d.Y = best.Y * 0.5 + d.Y * 0.5; }
        }
        prev = merged; dots = merged;
        drone = null;
        foreach (var v in views) { var d = v.DroneSnapshot(); if (d != null && d.Located) { drone = d; break; } }
    }
    DroneGeo drone;

    static double Dist(Dot a, Dot b) { double dx = a.X - b.X, dy = a.Y - b.Y; return Math.Sqrt(dx * dx + dy * dy); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Theme.Bg);
        var card = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        Theme.FillRound(g, Theme.Card, card, Theme.KeyR);
        Theme.DrawRound(g, Theme.Border, 1f, card, Theme.KeyR);
        using (var p = new Pen(Theme.Accent, 2f)) Hud.Brackets(g, p, new RectangleF(1, 1, Width - 3, Height - 3), 12);
        float cy = HeaderH / 2f + 1;
        g.DrawImage(Icons.Get(Icons.Map, Theme.Accent, 18), 12, cy - 9);
        TextRenderer.DrawText(g, Theme.DisplayText("Plano de la sala"), Theme.Display(8.5f), new Point(36, (int)cy - 10), Theme.Text, TextFormatFlags.NoPadding);
        string sub = dots.Count == 0 ? "nadie localizado" : dots.Count + (dots.Count == 1 ? " persona" : " personas");
        if (PositionApi.Port > 0) sub += "  ·  API 127.0.0.1:" + PositionApi.Port + "/posiciones";
        var ssz = TextRenderer.MeasureText(sub, fSmall);
        TextRenderer.DrawText(g, sub, fSmall, new Point(Width - 14 - ssz.Width, (int)cy - 8), Theme.Dim, TextFormatFlags.NoPadding);

        var body = new RectangleF(10, HeaderH, Width - 20, Height - HeaderH - 10);
        using (var b = new SolidBrush(Theme.Video)) g.FillRectangle(b, body);
        using (var p = new Pen(Theme.Border)) g.DrawRectangle(p, body.X, body.Y, body.Width - 1, body.Height - 1);

        var views = getViews();
        var geos = new List<CamGeo>();
        bool any = false;
        foreach (var v in views) { var cg = v.Geo; geos.Add(cg); if (cg.Ready) any = true; }
        if (!any)
        {
            string msg = "Calibrando automáticamente con las personas que pasan de pie.\n\n";
            foreach (var cg in geos) msg += cg.Cam + ": " + cg.State + "\n";
            msg += "\nPara distancias exactas, mide la lente una vez en\nHerramientas → Medidas de la cámara.";
            TextRenderer.DrawText(g, msg, fMsg, Rectangle.Round(RectangleF.Inflate(body, -20, -20)), Theme.Dim,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            return;
        }

        // zona a dibujar: camaras + personas, minimo 8 x 8 m
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        Action<double, double> grow = delegate(double x, double y) { x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x); y1 = Math.Max(y1, y); };
        foreach (var cg in geos) if (cg.Ready) { grow(cg.PosX, cg.PosY); FovPoint(cg, -1, 6, grow); FovPoint(cg, 1, 6, grow); }
        foreach (var d in dots) grow(d.X, d.Y);
        if (drone != null) grow(drone.RX, drone.RY);
        double cx = (x0 + x1) / 2, cyw = (y0 + y1) / 2, wW = Math.Max(8, x1 - x0 + 2), wH = Math.Max(8, y1 - y0 + 2);
        var area = RectangleF.Inflate(body, -24, -20);
        float s = (float)Math.Min(area.Width / wW, area.Height / wH);
        float ox = area.X + area.Width / 2, oy = area.Y + area.Height / 2;
        // Y de la sala hacia arriba en el plano
        Func<double, double, PointF> P = delegate(double X, double Y) { return new PointF(ox + (float)((X - cx) * s), oy - (float)((Y - cyw) * s)); };

        var clip = g.Clip; g.SetClip(body);
        using (var grid = new Pen(Color.FromArgb(26, 138, 148, 160)))
        {
            double gx0 = Math.Floor(cx - wW), gx1 = Math.Ceiling(cx + wW), gy0 = Math.Floor(cyw - wH), gy1 = Math.Ceiling(cyw + wH);
            for (double x = gx0; x <= gx1; x += 1) g.DrawLine(grid, P(x, gy0), P(x, gy1));
            for (double y = gy0; y <= gy1; y += 1) g.DrawLine(grid, P(gx0, y), P(gx1, y));
        }
        // camaras: cono de vision muy suave en el acento, cuadrado blanco y su numero en cian (el mismo de la leyenda)
        for (int i = 0; i < geos.Count; i++)
        {
            var cg = geos[i];
            if (!cg.Ready) continue;
            var c = P(cg.PosX, cg.PosY);
            PointF a = PointF.Empty, b = PointF.Empty;
            FovPoint(cg, -1, 8, delegate(double x, double y) { a = P(x, y); });
            FovPoint(cg, 1, 8, delegate(double x, double y) { b = P(x, y); });
            using (var br = new SolidBrush(Color.FromArgb(14, Theme.Accent))) g.FillPolygon(br, new[] { c, a, b });
            using (var pen = new Pen(Color.FromArgb(60, Theme.Accent), 1)) { g.DrawLine(pen, c, a); g.DrawLine(pen, c, b); }
            using (var br = new SolidBrush(Theme.Video)) g.FillRectangle(br, c.X - 5, c.Y - 5, 10, 10);
            using (var pen = new Pen(Theme.Text, 1.5f)) g.DrawRectangle(pen, c.X - 5, c.Y - 5, 10, 10);
            TextRenderer.DrawText(g, (i + 1).ToString("00"), fIdx, new Point((int)c.X + 9, (int)c.Y - 8), Theme.Accent, TextFormatFlags.NoPadding);
        }
        // leyenda en tarjeta: CAMARAS / 01 nombre · estado
        {
            var rows = new List<string>();
            int lw = TextRenderer.MeasureText(Theme.DisplayText("Cámaras"), fHead).Width;
            foreach (var cg in geos)
            {
                string st = cg.Cam + (cg.Ready ? " · altura " + cg.Model.H.ToString("0.00") + " m, incl. " + cg.Model.Pitch.ToString("0") + "°" + (cg.LensFov > 0 ? " · lente medida" : " · lente supuesta")
                                               : " · " + cg.State);
                rows.Add(st);
                lw = Math.Max(lw, 24 + TextRenderer.MeasureText(st, fSmall).Width);
            }
            var lr = new RectangleF(body.X + 10, body.Y + 10, lw + 24, 34 + rows.Count * 18);
            Theme.FillRound(g, Color.FromArgb(230, Theme.Card), lr, Theme.KeyR);
            Theme.DrawRound(g, Theme.Border, 1f, lr, Theme.KeyR);
            using (var p = new Pen(Theme.Accent, 2f)) Hud.Brackets(g, p, lr, 8);
            TextRenderer.DrawText(g, Theme.DisplayText("Cámaras"), fHead, new Point((int)lr.X + 12, (int)lr.Y + 10), Theme.Dim, TextFormatFlags.NoPadding);
            int ly = (int)lr.Y + 28;
            for (int i = 0; i < geos.Count; i++)
            {
                var cg = geos[i];
                TextRenderer.DrawText(g, (i + 1).ToString("00"), fIdx, new Point((int)lr.X + 12, ly), Theme.Accent, TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, rows[i], fSmall, new Point((int)lr.X + 36, ly), cg.Ready && cg.LensFov > 0 ? Theme.Dim : Theme.Amber, TextFormatFlags.NoPadding);
                ly += 18;
            }
        }
        // escala
        var s0 = new PointF(body.X + 14, body.Bottom - 16);
        using (var pen = new Pen(Theme.Dim, 1.5f)) { g.DrawLine(pen, s0.X, s0.Y, s0.X + s, s0.Y); g.DrawLine(pen, s0.X, s0.Y - 3, s0.X, s0.Y + 3); g.DrawLine(pen, s0.X + s, s0.Y - 3, s0.X + s, s0.Y + 3); }
        TextRenderer.DrawText(g, "1 m", fDist, new Point((int)(s0.X + s + 6), (int)s0.Y - 8), Theme.Dim, TextFormatFlags.NoPadding);

        // distancias entre personas
        if (dots.Count >= 2 && dots.Count <= 6)
            using (var pen = new Pen(Color.FromArgb(90, Theme.Dim), 1f) { DashStyle = DashStyle.Dash })
                for (int i = 0; i < dots.Count; i++)
                    for (int j = i + 1; j < dots.Count; j++)
                    {
                        var a = P(dots[i].X, dots[i].Y); var b = P(dots[j].X, dots[j].Y);
                        g.DrawLine(pen, a, b);
                        string t = Dist(dots[i], dots[j]).ToString("0.0") + " m";
                        var sz = TextRenderer.MeasureText(t, fDist);
                        var m = new PointF((a.X + b.X) / 2 - sz.Width / 2, (a.Y + b.Y) / 2 - sz.Height / 2);
                        using (var bg = new SolidBrush(Color.FromArgb(200, Theme.Video))) g.FillRectangle(bg, m.X - 3, m.Y, sz.Width + 6, sz.Height);
                        TextRenderer.DrawText(g, t, fDist, Point.Round(m), Theme.Text, TextFormatFlags.NoPadding);
                    }

        // dron: rombo naranja y flechas hacia cada persona (distancia y rumbo en la sala)
        if (drone != null)
        {
            Color oc = Theme.Text;  // dron: blanco neutro (no es un estado)
            var dp = P(drone.RX, drone.RY);
            using (var pen = new Pen(Color.FromArgb(210, oc), 2f) { DashStyle = DashStyle.Dash, CustomEndCap = new AdjustableArrowCap(5, 6) })
                foreach (var d in dots)
                {
                    var q = P(d.X, d.Y);
                    double len = Math.Sqrt((q.X - dp.X) * (q.X - dp.X) + (q.Y - dp.Y) * (q.Y - dp.Y));
                    if (len < 20) continue;
                    // acortar para que la flecha no tape el punto de la persona
                    var end = new PointF(q.X - (float)((q.X - dp.X) * 12 / len), q.Y - (float)((q.Y - dp.Y) * 12 / len));
                    g.DrawLine(pen, dp, end);
                    double dx = d.X - drone.RX, dy = d.Y - drone.RY;
                    double rumbo = (Math.Atan2(dx, dy) * 180 / Math.PI + 360) % 360;
                    string t = Math.Sqrt(dx * dx + dy * dy).ToString("0.0") + " m · " + rumbo.ToString("0") + "°";
                    var sz = TextRenderer.MeasureText(t, fDist);
                    var m = new PointF((dp.X + q.X) / 2 - sz.Width / 2, (dp.Y + q.Y) / 2 - sz.Height - 2);
                    using (var bg = new SolidBrush(Color.FromArgb(210, Theme.Video))) g.FillRectangle(bg, m.X - 3, m.Y, sz.Width + 6, sz.Height);
                    TextRenderer.DrawText(g, t, fDist, Point.Round(m), oc, TextFormatFlags.NoPadding);
                }
            var dia = new[] { new PointF(dp.X, dp.Y - 9), new PointF(dp.X + 9, dp.Y), new PointF(dp.X, dp.Y + 9), new PointF(dp.X - 9, dp.Y) };
            using (var b = new SolidBrush(Theme.Video)) g.FillPolygon(b, dia);
            using (var pen = new Pen(oc, 1.5f)) g.DrawPolygon(pen, dia);
            Hud.Plate(g, dp.X + 14, dp.Y - 9.5f, 1, false, null, "Dron", oc, drone.Alt > 0.05 ? drone.Alt.ToString("0.0") + " m alto" : "posado", Theme.AccentHi);
        }

        // personas: halo del tamano del error estimado, anillo con punto (anillo solo = pies tapados) y placa a la derecha
        // (cian como en el video; verde conocida, ambar sin nombre)
        foreach (var d in dots)
        {
            var q = P(d.X, d.Y);
            Color c = d.Known ? Theme.Green : (d.Unknown ? Theme.Amber : Theme.Accent);
            float er = Math.Max(10, (float)(d.Err * s));
            using (var halo = new SolidBrush(Color.FromArgb(28, c))) g.FillEllipse(halo, q.X - er, q.Y - er, er * 2, er * 2);
            using (var b = new SolidBrush(Theme.Video)) g.FillEllipse(b, q.X - 7, q.Y - 7, 14, 14);
            using (var pen = new Pen(c, 2f)) g.DrawEllipse(pen, q.X - 7, q.Y - 7, 14, 14);
            if (!d.Est) using (var b = new SolidBrush(c)) g.FillEllipse(b, q.X - 3, q.Y - 3, 6, 6);
            string h = double.IsNaN(d.Height) ? null : d.Height.ToString("0.00") + " m";
            if (d.Label == "Persona") Hud.Plate(g, q.X + 13, q.Y - 9.5f, 1, false, null, d.Label, Theme.Text, h, Theme.AccentHi);
            else Hud.Plate(g, q.X + 13, q.Y - 9.5f, 1, false, null, null, Color.Empty, d.Label + (h != null ? "  " + h : ""), Theme.Text, false, c);
            string pos = "x " + d.X.ToString("0.0") + "  y " + d.Y.ToString("0.0") + " m  ±" + (d.Err * 100).ToString("0") + " cm" + (d.Est ? "  (pies tapados)" : "");
            TextRenderer.DrawText(g, pos, fDist, new Point((int)q.X + 13, (int)q.Y + 13), Theme.Dim, TextFormatFlags.NoPadding);
        }
        g.Clip = clip;
    }

    // punto a 'dist' metros en el borde izquierdo (-1) o derecho (+1) del campo de vision, en la sala
    static void FovPoint(CamGeo cg, int side, double dist, Action<double, double> f)
    {
        double half = (cg.LensFov > 0 ? cg.LensFov : cg.Model.Hfov) / 2 * Math.PI / 180;
        double ang = cg.Heading * Math.PI / 180 + side * half;
        f(cg.PosX + Math.Sin(ang) * dist, cg.PosY + Math.Cos(ang) * dist);
    }
}

// ---------------------------------------------------------------- ventana de medidas de una camara
class GeoDialog : Form
{
    readonly CamView view;
    readonly CamGeo geo;
    readonly Label status = new Label();
    readonly ListBox people = new ListBox(), refs = new ListBox();
    readonly TextBox tDist = new TextBox(), tReal = new TextBox(), tCamH = new TextBox(), tMean = new TextBox(),
                     tPosX = new TextBox(), tPosY = new TextBox(), tHead = new TextBox();
    List<PersonGeo> shown = new List<PersonGeo>();

    public GeoDialog(CamView v)
    {
        view = v; geo = v.Geo;
        Text = "Medidas · " + v.Cam.Name;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Panel; ForeColor = Theme.Text; Font = Theme.Ui(9.5f);
        ClientSize = new Size(900, 640);

        int L = 24, R = 470;
        Title("Estado", L, 16);
        status.Location = new Point(L, 44); status.Size = new Size(420, 130); status.ForeColor = Theme.Dim;
        Controls.Add(status);
        var bReset = new FlatBtn("Recalibrar desde cero", false) { Location = new Point(L, 180), Width = 200 };
        bReset.Click += delegate { geo.Reset("Recalibrando desde cero"); geo.Save(); };
        Controls.Add(bReset);

        Title("Personas que se ven ahora", L, 232);
        Note("Elige una que esté quieta y de pie para usarla de referencia.", L, 258);
        people.Location = new Point(L, 282); people.Size = new Size(420, 130);
        Style(people);
        Controls.Add(people);

        Title("1. Medir la lente (una vez)", R, 16);
        Note("La persona elegida se pone de pie en un punto cuya distancia\nal pie de la cámara mides con una cinta. Mejor 3 puntos\ndistintos (cerca, medio y lejos, a los lados).", R, 42);
        Field("Distancia real (m)", tDist, R, 100, 140);
        var bAdd = new FlatBtn("Añadir referencia", false) { Location = new Point(R + 156, 120), Width = 160 };
        bAdd.Click += delegate { AddRef(); };
        Controls.Add(bAdd);
        refs.Location = new Point(R, 164); refs.Size = new Size(400, 76); Style(refs); Controls.Add(refs);
        var bDelRef = new FlatBtn("Quitar", false) { Location = new Point(R, 248), Width = 90 };
        bDelRef.Click += delegate { geo.RemoveRef(refs.SelectedIndex); RefreshRefs(); };
        var bLearn = new FlatBtn("Aprender lente", true) { Location = new Point(R + 100, 248), Width = 150 };
        bLearn.Click += delegate
        {
            Cursor = Cursors.WaitCursor;
            string r = geo.LearnLens();
            Cursor = Cursors.Default;
            MessageBox.Show(this, r, "Lente");
            RefreshAll();
        };
        Controls.Add(bDelRef); Controls.Add(bLearn);

        Title("2. Escala (opcional)", R, 296);
        Field("Altura de la cámara (m)", tCamH, R, 322, 180);
        Field("Estatura media (m)", tMean, R + 200, 322, 180);
        Field("Estatura real de la elegida (m)", tReal, R, 380, 180);
        var bScale = new FlatBtn("Ajustar", false) { Location = new Point(R + 200, 400), Width = 110 };
        bScale.Click += delegate { ScaleWith(); };
        Controls.Add(bScale);

        Title("3. Posición en la sala", R, 448);
        Note("Para juntar varias cámaras en el mismo plano (y para el dron).", R, 474);
        Field("X (m)", tPosX, R, 496, 120); Field("Y (m)", tPosY, R + 134, 496, 120); Field("Rumbo (°)", tHead, R + 268, 496, 120);

        tCamH.Text = geo.FixedH > 0 ? geo.FixedH.ToString("0.00") : "";
        tMean.Text = geo.MeanHeight.ToString("0.00");
        tPosX.Text = geo.PosX.ToString("0.##"); tPosY.Text = geo.PosY.ToString("0.##"); tHead.Text = geo.Heading.ToString("0.#");

        var ok = new FlatBtn("Guardar", true) { Location = new Point(ClientSize.Width - 24 - 110, ClientSize.Height - 54) };
        var cancel = new FlatBtn("Cerrar", false) { Location = new Point(ClientSize.Width - 24 - 230, ClientSize.Height - 54), DialogResult = DialogResult.Cancel };
        ok.Click += delegate { if (SaveFields()) DialogResult = DialogResult.OK; };
        Controls.Add(ok); Controls.Add(cancel);
        CancelButton = cancel;

        var t = new Timer { Interval = 500 };
        t.Tick += delegate { RefreshAll(); };
        t.Start();
        FormClosed += delegate { t.Dispose(); };
        RefreshAll(); RefreshRefs();
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.DarkTitle(this); }

    void Title(string s, int x, int y) { Controls.Add(new Label { Text = s, Font = Theme.Semi(11.5f), ForeColor = Theme.Text, AutoSize = true, Location = new Point(x, y) }); }
    void Note(string s, int x, int y) { Controls.Add(new Label { Text = s, ForeColor = Theme.Dim, Font = Theme.Ui(8.75f), AutoSize = true, Location = new Point(x, y) }); }
    static void Style(ListBox l) { l.BackColor = Theme.Card; l.ForeColor = Theme.Text; l.BorderStyle = BorderStyle.None; l.Font = Theme.Ui(9f); l.IntegralHeight = false; }

    void Field(string label, TextBox tb, int x, int y, int w)
    {
        Controls.Add(new Label { Text = label, ForeColor = Theme.Dim, Font = Theme.Ui(8.75f), AutoSize = true, Location = new Point(x, y) });
        var box = new Panel { Location = new Point(x, y + 20), Size = new Size(w, 32), BackColor = Theme.Card, Padding = new Padding(10, 7, 10, 5) };
        tb.BorderStyle = BorderStyle.None; tb.BackColor = Theme.Card; tb.ForeColor = Theme.Text; tb.Dock = DockStyle.Fill; tb.Font = Theme.Ui(10f);
        box.Controls.Add(tb);
        box.Paint += delegate(object s, PaintEventArgs pe)
        {
            pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.DrawRound(pe.Graphics, tb.Focused ? Theme.Accent : Theme.Edge, 1f, new RectangleF(0.5f, 0.5f, box.Width - 1.5f, box.Height - 1.5f), Theme.KeyR);
        };
        tb.GotFocus += delegate { box.Invalidate(); }; tb.LostFocus += delegate { box.Invalidate(); };
        Controls.Add(box);
    }

    static bool Num(string s, out double v)
    {
        return double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
    }

    void RefreshAll()
    {
        var m = geo.Model;
        status.Text = geo.State + "\n\n" +
            "Altura de la cámara: " + m.H.ToString("0.00") + " m" + (geo.FixedH > 0 ? " (medida a mano)" : " (calculada)") + "\n" +
            "Inclinación: " + m.Pitch.ToString("0.0") + "°   Giro: " + m.Roll.ToString("0.0") + "°\n" +
            "Lente: " + (geo.LensFov > 0 ? geo.LensFov.ToString("0.0") + "°, curvatura " + geo.LensK1.ToString("0.00") + " (medida)"
                                          : m.Hfov.ToString("0") + "° (supuesta: las distancias pueden fallar)") + "\n" +
            "Muestras de personas de pie: " + geo.Samples;
        var ps = view.GeoSnapshot() ?? new List<PersonGeo>();
        int sel = people.SelectedIndex;
        shown = ps;
        people.BeginUpdate();
        people.Items.Clear();
        for (int i = 0; i < ps.Count; i++)
        {
            var p = ps[i];
            string t = (i + 1) + ". " + p.Label;
            if (p.Located) t += "  ·  a " + p.Dist.ToString("0.00") + " m";
            if (!double.IsNaN(p.Height)) t += "  ·  mide " + p.Height.ToString("0.00") + " m";
            if (p.Est) t += "  ·  pies tapados";
            people.Items.Add(t);
        }
        if (sel >= 0 && sel < people.Items.Count) people.SelectedIndex = sel;
        else if (people.Items.Count == 1) people.SelectedIndex = 0;
        people.EndUpdate();
    }

    void RefreshRefs()
    {
        refs.Items.Clear();
        var m = geo.Model;
        foreach (var r in geo.RefsCopy())
        {
            double X, Y; string now = m.Ground(r.Fu, r.Fv, GeoModel.AnkleZ, out X, out Y) ? Math.Sqrt(X * X + Y * Y).ToString("0.00") + " m" : "?";
            refs.Items.Add("real " + r.D.ToString("0.00") + " m   ·   el modelo dice " + now);
        }
    }

    PersonGeo Chosen()
    {
        int i = people.SelectedIndex;
        if (i < 0 || i >= shown.Count) { MessageBox.Show(this, "Elige primero una persona de la lista de la izquierda."); return null; }
        if (shown[i].Est) { MessageBox.Show(this, "A esa persona no se le ven los pies. Tiene que verse entera."); return null; }
        return shown[i];
    }

    void AddRef()
    {
        double d;
        if (!Num(tDist.Text, out d) || d <= 0.3) { MessageBox.Show(this, "Escribe la distancia en metros, por ejemplo 3,5"); return; }
        var p = Chosen(); if (p == null) return;
        geo.AddRef(new GeoRef { Fu = p.Fu, Fv = p.Fv, D = d });
        geo.Save();
        tDist.Text = "";
        RefreshRefs();
    }

    void ScaleWith()
    {
        double real;
        if (!Num(tReal.Text, out real) || real < 1 || real > 2.3) { MessageBox.Show(this, "Escribe su estatura en metros, por ejemplo 1,78"); return; }
        var p = Chosen(); if (p == null) return;
        if (double.IsNaN(p.Height)) { MessageBox.Show(this, "Todavía no se puede medir a esa persona: tiene que estar de pie y entera, con la cámara calibrada."); return; }
        geo.CalibrateWith(p.Height, real);
        tMean.Text = geo.MeanHeight.ToString("0.00");
        tCamH.Text = geo.FixedH > 0 ? geo.FixedH.ToString("0.00") : "";
        MessageBox.Show(this, "Escala ajustada: medía " + p.Height.ToString("0.00") + " m y debía medir " + real.ToString("0.00") + " m.");
    }

    bool SaveFields()
    {
        double h = 0, mean, x, y, hd;
        if (tCamH.Text.Trim() != "" && (!Num(tCamH.Text, out h) || h < 0.2 || h > 15)) { MessageBox.Show(this, "Altura de la cámara no válida."); return false; }
        if (!Num(tMean.Text, out mean) || mean < 1.2 || mean > 2.1) { MessageBox.Show(this, "Estatura media no válida."); return false; }
        if (!Num(tPosX.Text, out x) || !Num(tPosY.Text, out y) || !Num(tHead.Text, out hd)) { MessageBox.Show(this, "Posición no válida."); return false; }
        bool refit = Math.Abs(h - geo.FixedH) > 1e-6 || Math.Abs(mean - geo.MeanHeight) > 1e-6;
        geo.FixedH = h; geo.MeanHeight = mean; geo.PosX = x; geo.PosY = y; geo.Heading = hd;
        if (refit && geo.Samples >= CamGeo.MinSamples) geo.Fit();
        geo.Save();
        return true;
    }
}
