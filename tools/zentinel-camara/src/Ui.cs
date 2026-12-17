// Estilo visual: tema oscuro, iconos (Segoe Fluent Icons), barra de herramientas, panel de detecciones y dialogo.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class Theme
{
    // Sala de control: grafito casi negro, lineas finas de 1 px, un solo acento cian y los colores de estado
    // (verde = bien, ambar = atencion, rojo = alarma). Ver ESTILO.md. Contrastes de texto medidos sobre Card.
    public static readonly Color Bg = Color.FromArgb(11, 13, 16);          // #0B0D10 fondo de la ventana
    public static readonly Color Panel = Color.FromArgb(17, 20, 24);       // #111418 barras y panel lateral
    public static readonly Color Card = Color.FromArgb(21, 25, 30);        // #15191E tarjetas, campos
    public static readonly Color CardHi = Color.FromArgb(30, 36, 43);      // #1E242B hover / fila seleccionada
    public static readonly Color Video = Color.FromArgb(7, 9, 11);         // #07090B fondo del video
    public static readonly Color Border = Color.FromArgb(38, 44, 52);      // #262C34 linea fina (hairline)
    public static readonly Color Edge = Color.FromArgb(58, 67, 78);        // #3A434E linea marcada, hover, esquinas
    public static readonly Color Text = Color.FromArgb(230, 234, 238);     // #E6EAEE texto (14.6:1)
    public static readonly Color Dim = Color.FromArgb(138, 148, 160);      // #8A94A0 texto secundario (5.7:1)
    public static readonly Color Accent = Color.FromArgb(34, 184, 207);    // #22B8CF acento: relleno con texto Bg (8.2:1), lineas
    public static readonly Color AccentHi = Color.FromArgb(103, 216, 232); // #67D8E8 acento para texto pequeno
    public static readonly Color AccentSmoke = Color.FromArgb(12, 38, 44); // #0C262C fondo de interruptor activo
    public static readonly Color Green = Color.FromArgb(74, 222, 128);     // #4ADE80 en linea / conocido
    public static readonly Color Red = Color.FromArgb(200, 36, 44);        // #C8242C alarma: relleno con texto blanco (5.6:1)
    public static readonly Color SoftRed = Color.FromArgb(255, 110, 110);  // #FF6E6E texto/linea de alarma sobre oscuro
    public static readonly Color RedSmoke = Color.FromArgb(52, 16, 18);    // #341012
    public static readonly Color Amber = Color.FromArgb(245, 166, 35);     // #F5A623 atencion
    public static readonly Color AmberSmoke = Color.FromArgb(46, 33, 10);  // #2E210A
    public const float KeyR = 4, PillR = 3;                                // radios: botones/tarjetas y chips

    static string Family(string preferred, string fallback)
    {
        using (var f = new Font(preferred, 10f)) return f.Name == preferred ? preferred : fallback;
    }
    public static readonly string UiFamily = Family("Segoe UI Variable Text", "Segoe UI");
    public static readonly string UiSemibold = Family("Segoe UI Variable Text Semibold", "Segoe UI Semibold");
    public static readonly string IconFamily = Family("Segoe Fluent Icons", "Segoe MDL2 Assets");
    // estrecha y gruesa, como sans-serif-condensed bold del mando (Bahnschrift viene con Windows 10/11)
    public static readonly string CondFamily = Family("Bahnschrift SemiBold SemiConden", UiSemibold);

    // Tipografia de marca: Michroma (fuentes\Michroma-Regular.ttf, licencia OFL) para la marca, titulos de seccion y
    // botones. Se registra para GDI+ (PrivateFontCollection) y para GDI (AddFontMemResourceEx), porque las etiquetas
    // y TextRenderer pintan con GDI. Sin el fichero, se usa la condensada de siempre.
    [DllImport("gdi32.dll")] static extern IntPtr AddFontMemResourceEx(IntPtr pbFont, uint cbFont, IntPtr pdv, ref uint pcFonts);
    static readonly PrivateFontCollection displayFonts = new PrivateFontCollection();
    static readonly FontFamily DisplayFamily = LoadDisplay();
    static FontFamily LoadDisplay()
    {
        try
        {
            string file = System.IO.Path.Combine(App.Dir, @"fuentes\Michroma-Regular.ttf");
            if (!System.IO.File.Exists(file)) return null;
            byte[] data = System.IO.File.ReadAllBytes(file);
            IntPtr mem = Marshal.AllocCoTaskMem(data.Length); // se queda reservada mientras viva el programa
            Marshal.Copy(data, 0, mem, data.Length);
            uint n = 0;
            AddFontMemResourceEx(mem, (uint)data.Length, IntPtr.Zero, ref n);
            displayFonts.AddMemoryFont(mem, data.Length);
            return displayFonts.Families.Length > 0 ? displayFonts.Families[0] : null;
        }
        catch { return null; }
    }
    public static Font Display(float size) { return DisplayFamily != null ? new Font(DisplayFamily, size) : new Font(CondFamily, size + 1); }
    /// <summary>Texto en la tipografia de marca: mayusculas sin espaciado extra (Michroma ya es ancha).</summary>
    public static string DisplayText(string s) { return DisplayFamily != null ? s.ToUpperInvariant() : Caps(s); }

    // Todo el texto en Michroma (pedido 17/12): es ancha, asi que se escala al 85 % para que quepa donde antes; solo tiene peso normal.
    public static Font Brand(float size, GraphicsUnit unit = GraphicsUnit.Point) { return DisplayFamily != null ? new Font(DisplayFamily, size * 0.85f, FontStyle.Regular, unit) : new Font(UiFamily, size, unit); }
    public static Font Ui(float size) { return Brand(size); }
    public static Font Semi(float size) { return Brand(size); }
    public static Font Cond(float size) { return Brand(size); }
    // cifras (fps, ms, metros, horas) en monoespaciada para que no bailen
    public static readonly string MonoFamily = Family("Cascadia Mono", "Consolas");
    public static Font Mono(float size) { return new Font(MonoFamily, size); }
    // etiqueta de seccion: mayusculas con espaciado (GDI no tiene tracking: se mete un espacio fino entre letras)
    public static string Caps(string s)
    {
        var sb = new System.Text.StringBuilder();
        // U+202F y no U+200A: Bahnschrift pinta el espacio fino tan ancho como uno normal; el 202F queda en 1-2 px
        foreach (char c in s.ToUpperInvariant()) { if (sb.Length > 0) sb.Append('\u202F'); sb.Append(c); }
        return sb.ToString();
    }

    // esquinas de encuadre (solo las cuatro escuadras, no el recuadro entero)
    public static void Corners(Graphics g, Pen pen, RectangleF r, float len)
    {
        len = Math.Min(len, Math.Min(r.Width, r.Height) / 2);
        g.DrawLines(pen, new[] { new PointF(r.X, r.Y + len), new PointF(r.X, r.Y), new PointF(r.X + len, r.Y) });
        g.DrawLines(pen, new[] { new PointF(r.Right - len, r.Y), new PointF(r.Right, r.Y), new PointF(r.Right, r.Y + len) });
        g.DrawLines(pen, new[] { new PointF(r.Right, r.Bottom - len), new PointF(r.Right, r.Bottom), new PointF(r.Right - len, r.Bottom) });
        g.DrawLines(pen, new[] { new PointF(r.X + len, r.Bottom), new PointF(r.X, r.Bottom), new PointF(r.X, r.Bottom - len) });
    }

    // etiqueta sobre el video: placa oscura translucida, raya de color a la izquierda y texto del color
    public static SizeF Tag(Graphics g, string text, Font f, Color c, float x, float y)
    {
        var sz = g.MeasureString(text, f);
        float pad = f.Size * 0.3f, bar = Math.Max(2, f.Size * 0.15f);
        using (var bg = new SolidBrush(Color.FromArgb(200, Video))) g.FillRectangle(bg, x, y, sz.Width + 2 * pad + bar, sz.Height);
        using (var b = new SolidBrush(c)) { g.FillRectangle(b, x, y, bar, sz.Height); g.DrawString(text, f, b, x + bar + pad, y); }
        return new SizeF(sz.Width + 2 * pad + bar, sz.Height);
    }
    // fuente para las etiquetas sobre el video (en pixeles, escalada con k)
    public static Font Overlay(float px) { return Brand(px, GraphicsUnit.Pixel); }

    public static Color Mix(Color a, Color b, float t)
    {
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    public static GraphicsPath Round(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void FillRound(Graphics g, Color c, RectangleF r, float radius)
    {
        using (var p = Round(r, radius)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
    }
    public static void DrawRound(Graphics g, Color c, float width, RectangleF r, float radius)
    {
        using (var p = Round(r, radius)) using (var pen = new Pen(c, width)) g.DrawPath(pen, p);
    }

    // chip con texto (y opcionalmente icono); devuelve su ancho. Si right=true, x es el borde derecho.
    // bg vacio = sin relleno (solo la linea fina del borde).
    public static float Pill(Graphics g, string text, Font f, Color fg, Color bg, float x, float cy, bool right, string icon, Color border = default(Color))
    {
        var sz = TextRenderer.MeasureText(g, text, f, Size.Empty, TextFormatFlags.NoPadding);
        float iconW = icon != null ? 16 : 0;
        float w = sz.Width + 16 + iconW, h = 22;
        float left = right ? x - w : x;
        var r = new RectangleF(left, cy - h / 2, w, h);
        if (!bg.IsEmpty) FillRound(g, bg, r, PillR);
        if (!border.IsEmpty) DrawRound(g, border, 1f, new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f), PillR);
        float tx = left + 8;
        if (icon != null)
        {
            using (var fi = new Font(IconFamily, 8.5f))
                TextRenderer.DrawText(g, icon, fi, new Rectangle((int)tx, (int)r.Y, 14, (int)h), fg,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            tx += iconW;
        }
        TextRenderer.DrawText(g, text, f, new Rectangle((int)tx, (int)r.Y, sz.Width + 2, (int)h), fg,
            TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        return w;
    }

    // ---- barra de titulo oscura (Windows 10/11)
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    public static void DarkTitle(Form f)
    {
        try
        {
            int on = 1; DwmSetWindowAttribute(f.Handle, 20, ref on, 4);
            int cap = ColorTranslator.ToWin32(Panel); DwmSetWindowAttribute(f.Handle, 35, ref cap, 4);
            int txt = ColorTranslator.ToWin32(Text); DwmSetWindowAttribute(f.Handle, 36, ref txt, 4);
        }
        catch { }
    }
}

// ---------------------------------------------------------------- iconos a partir de la fuente de Windows
static class Icons
{
    public const string Add = "", Edit = "", Delete = "", Camera = "", Record = "",
        Stop = "", Grid = "", Bolt = "", Globe = "", Folder = "", Person = "",
        Monitor = "", Video = "", Warning = "", Check = "", Clear = "", Lock = "",
        Cpu = "", Wifi = "", FullScreen = "";

    public const string Contact = "", Map = "", Drone = "", Up = "";

    static readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>();

    public static Bitmap Get(string glyph, Color c, int size)
    {
        string key = glyph + c.ToArgb() + "_" + size;
        Bitmap b;
        if (cache.TryGetValue(key, out b)) return b;
        b = new Bitmap(size, size);
        using (var g = Graphics.FromImage(b))
        using (var f = new Font(Theme.IconFamily, size * 0.72f, GraphicsUnit.Pixel))
        using (var br = new SolidBrush(c))
        {
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(glyph, f, br, new RectangleF(0, 1, size, size), sf);
        }
        cache[key] = b;
        return b;
    }
}

// ---------------------------------------------------------------- render oscuro para barras y menus
class DarkRenderer : ToolStripProfessionalRenderer
{
    class Colors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Theme.Card; } }
        public override Color ImageMarginGradientBegin { get { return Theme.Card; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.Card; } }
        public override Color ImageMarginGradientEnd { get { return Theme.Card; } }
        public override Color MenuBorder { get { return Theme.Border; } }
        public override Color MenuItemBorder { get { return Theme.CardHi; } }
        public override Color MenuItemSelected { get { return Theme.CardHi; } }
        public override Color SeparatorDark { get { return Theme.Border; } }
        public override Color SeparatorLight { get { return Theme.Border; } }
    }

    public DarkRenderer() : base(new Colors()) { RoundedEdges = false; }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        Color c = e.ToolStrip is ToolStripDropDown ? Theme.Card : Theme.Panel;
        using (var b = new SolidBrush(c)) e.Graphics.FillRectangle(b, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        var g = e.Graphics;
        if (e.ToolStrip is ToolStripDropDown)
        {
            using (var p = new Pen(Theme.Border)) g.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            // escuadras cian de la marca en dos esquinas opuestas, como las tarjetas
            using (var p = new Pen(Theme.Accent, 2f)) Hud.Brackets(g, p, new RectangleF(1, 1, e.ToolStrip.Width - 2, e.ToolStrip.Height - 2), 10);
        }
        else
        {
            // linea fina de separacion con el contenido
            int y = e.ToolStrip is StatusStrip ? 0 : e.ToolStrip.Height - 1;
            using (var p = new Pen(Theme.Border)) g.DrawLine(p, 0, y, e.ToolStrip.Width, y);
        }
    }

    void Hover(ToolStripItemRenderEventArgs e, bool isChecked)
    {
        var item = e.Item;
        if (!item.Enabled) return;
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(1.5f, 2.5f, item.Width - 3, item.Height - 5);
        // interruptor activo = fondo cian muy oscuro, linea cian de 1 px y raya inferior; pulsado = linea cian; hover = gris
        if (isChecked)
        {
            Theme.FillRound(g, item.Selected ? Theme.Mix(Theme.AccentSmoke, Color.White, 0.05f) : Theme.AccentSmoke, r, Theme.KeyR);
            Theme.DrawRound(g, Color.FromArgb(140, Theme.Accent), 1f, r, Theme.KeyR);
            using (var p = new Pen(Theme.Accent, 2f)) g.DrawLine(p, r.X + 8, r.Bottom - 1, r.Right - 8, r.Bottom - 1);
        }
        else if (item.Pressed) { Theme.FillRound(g, Theme.Card, r, Theme.KeyR); Theme.DrawRound(g, Theme.Accent, 1f, r, Theme.KeyR); }
        else if (item.Selected) { Theme.FillRound(g, Theme.CardHi, r, Theme.KeyR); Theme.DrawRound(g, Theme.Edge, 1f, r, Theme.KeyR); }
    }

    protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
    {
        var b = e.Item as ToolStripButton;
        Hover(e, b != null && b.Checked);
    }
    protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e) { Hover(e, false); }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        var g = e.Graphics;
        // fila resaltada: fondo CardHi y raya cian de 2 px a la izquierda
        using (var b = new SolidBrush(Theme.CardHi)) g.FillRectangle(b, 4, 1, e.Item.Width - 8, e.Item.Height - 2);
        using (var b = new SolidBrush(Theme.Accent)) g.FillRectangle(b, 4, 4, 2, e.Item.Height - 8);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        var hdr = e.Item.Tag as string[];
        if (hdr != null)
        {
            // cabecera de seccion: numero cian + rotulo pequeno en Michroma apagado
            var r = e.TextRectangle;
            using (var fi = Theme.Brand(7.5f))
            using (var fl = Theme.Display(6.5f))
            {
                var flags = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter;
                int w = TextRenderer.MeasureText(e.Graphics, hdr[0], fi, Size.Empty, flags).Width;
                TextRenderer.DrawText(e.Graphics, hdr[0], fi, new Rectangle(r.X, r.Y, w + 2, r.Height), Theme.Accent, flags);
                TextRenderer.DrawText(e.Graphics, Theme.DisplayText(hdr[1]), fl, new Rectangle(r.X + w + 7, r.Y, r.Width + 40, r.Height), Theme.Dim, flags);
            }
            return;
        }
        e.TextColor = e.Item.Enabled ? e.Item.ForeColor : Theme.Dim;
        base.OnRenderItemText(e);
    }

    /// <summary>Cabecera de seccion de un menu ("01 CÁMARA"): no se puede pulsar.</summary>
    public static ToolStripMenuItem Header(string index, string label)
    {
        return new ToolStripMenuItem(index + "   " + Theme.DisplayText(label)) { Enabled = false, Tag = new[] { index, label },
            Font = Theme.Display(6.5f), Padding = new Padding(0, 6, 0, 0) };
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using (var p = new Pen(Theme.Border))
        {
            if (e.Vertical) { int x = e.Item.Width / 2; e.Graphics.DrawLine(p, x, 10, x, e.Item.Height - 10); }
            else { int y = e.Item.Height / 2; e.Graphics.DrawLine(p, 8, y, e.Item.Width - 8, y); }
        }
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = Theme.Dim; base.OnRenderArrow(e); }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var r = e.ImageRectangle;
        e.Graphics.DrawImage(Icons.Get(Icons.Check, Theme.Accent, 16), r.X + (r.Width - 16) / 2, r.Y + (r.Height - 16) / 2);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        using (var b = new SolidBrush(Theme.Card)) e.Graphics.FillRectangle(b, e.AffectedBounds);
    }
}

// ---------------------------------------------------------------- lista de detecciones
class EventItem
{
    public DateTime Time; public string Cam; public string Text; public bool Human;
}

class EventList : ListBox
{
    readonly Font fName = Theme.Semi(9.5f), fText = Theme.Ui(8.75f), fTime = Theme.Mono(8.5f);
    public EventList()
    {
        DrawMode = DrawMode.OwnerDrawFixed; ItemHeight = 58;
        BorderStyle = BorderStyle.None; BackColor = Theme.Panel; ForeColor = Theme.Text;
        IntegralHeight = false;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        var g = e.Graphics;
        using (var bg = new SolidBrush(Theme.Panel)) g.FillRectangle(bg, e.Bounds);
        if (e.Index < 0 || e.Index >= Items.Count) return;
        var it = Items[e.Index] as EventItem;
        if (it == null) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool sel = (e.State & DrawItemState.Selected) != 0;
        // fila plana: raya de estado a la izquierda, linea fina debajo; seleccionada = fondo algo mas claro
        var r = new RectangleF(e.Bounds.X, e.Bounds.Y, e.Bounds.Width - 4, e.Bounds.Height);
        if (sel) Theme.FillRound(g, Theme.CardHi, new RectangleF(r.X, r.Y + 2, r.Width, r.Height - 4), Theme.KeyR);
        using (var p = new Pen(Theme.Border)) g.DrawLine(p, r.X, r.Bottom - 1, r.Right, r.Bottom - 1);
        Color c = it.Human ? Theme.SoftRed : Theme.Amber;
        using (var b = new SolidBrush(c)) g.FillRectangle(b, r.X, r.Y + 12, 2, r.Height - 24);
        g.DrawImage(Icons.Get(it.Human ? Icons.Person : Icons.Video, c, 16), r.X + 12, r.Y + 10);
        int tx = (int)r.X + 36;
        string time = it.Time.ToString("HH:mm:ss");
        var tsz = TextRenderer.MeasureText(g, time, fTime);
        TextRenderer.DrawText(g, it.Cam, fName, new Rectangle(tx, (int)r.Y + 8, (int)r.Right - tx - tsz.Width - 8, fName.Height + 4), Theme.Text,
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, time, fTime, new Point((int)r.Right - tsz.Width - 6, (int)r.Y + 10), Theme.Dim, TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, it.Text, fText, new Rectangle(tx, (int)r.Y + 31, (int)r.Right - tx - 8, fText.Height + 4), Theme.Dim,
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
    }
}

// ---------------------------------------------------------------- lista de caras (foto + nombre)
class FaceList : ListBox
{
    readonly Font fName = Theme.Semi(10f), fText = Theme.Ui(8.5f), fNum = Theme.Mono(9.5f);
    public FaceList()
    {
        DrawMode = DrawMode.OwnerDrawFixed; ItemHeight = 78;
        BorderStyle = BorderStyle.None; BackColor = Theme.Panel; ForeColor = Theme.Text;
        IntegralHeight = false;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
    }

    public static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        if (d.TotalSeconds < 10) return "ahora";
        if (d.TotalMinutes < 1) return "hace " + (int)d.TotalSeconds + " s";
        if (d.TotalHours < 1) return "hace " + (int)d.TotalMinutes + " min";
        if (d.TotalDays < 1) return "hace " + (int)d.TotalHours + " h";
        return t.ToString("dd/MM HH:mm");
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        var g = e.Graphics;
        using (var bg = new SolidBrush(Theme.Panel)) g.FillRectangle(bg, e.Bounds);
        if (e.Index < 0 || e.Index >= Items.Count) return;
        var id = Items[e.Index] as Identity;
        if (id == null) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        bool sel = (e.State & DrawItemState.Selected) != 0;
        bool now = id.Count > 0 && (DateTime.Now - id.LastSeen).TotalSeconds < 5;
        var r = new RectangleF(e.Bounds.X + 2, e.Bounds.Y + 4, e.Bounds.Width - 6, e.Bounds.Height - 8);
        Theme.FillRound(g, sel ? Theme.CardHi : Theme.Card, r, Theme.KeyR);
        Color c = id.Known ? Theme.Green : Theme.Amber;
        Theme.DrawRound(g, now ? c : Theme.Border, 1f, new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), Theme.KeyR);

        // foto
        var ph = new RectangleF(r.X + 8, r.Y + 7, r.Height - 14, r.Height - 14);
        using (var path = Theme.Round(ph, 2))
        {
            var clip = g.Clip;
            g.SetClip(path);
            if (id.Thumb != null) g.DrawImage(id.Thumb, ph);
            else using (var b = new SolidBrush(Theme.CardHi)) g.FillRectangle(b, ph);
            g.Clip = clip;
        }
        if (id.Thumb == null) g.DrawImage(Icons.Get(Icons.Person, Theme.Dim, 24), ph.X + (ph.Width - 24) / 2, ph.Y + (ph.Height - 24) / 2);

        int tx = (int)ph.Right + 10;
        int tw = (int)r.Right - tx - 8;
        TextRenderer.DrawText(g, id.Label, fName, new Rectangle(tx, (int)r.Y + 7, tw, fName.Height + 4), id.Known ? Theme.Text : Theme.Amber,
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        string l2 = id.Count > 0 ? id.LastCam + " · " + Ago(id.LastSeen) : "Sin ver en esta sesión";
        TextRenderer.DrawText(g, l2, fText, new Rectangle(tx, (int)r.Y + 29, tw, fText.Height + 4), Theme.Dim, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        string alt = double.IsNaN(id.Height) ? "" : id.Height.ToString("0.00") + " m";
        string l3 = id.Known ? (id.Count > 0 ? "Visto " + id.Count + (id.Count == 1 ? " vez" : " veces") : "") : "Clic para ponerle nombre";
        if (alt != "")
        {
            // estatura destacada a la derecha del nombre
            var asz = TextRenderer.MeasureText(alt, fNum);
            TextRenderer.DrawText(g, alt, fNum, new Point((int)r.Right - asz.Width - 10, (int)r.Y + 10), Theme.AccentHi, TextFormatFlags.NoPadding);
            tw -= asz.Width + 8;
        }
        TextRenderer.DrawText(g, l3, fText, new Rectangle(tx, (int)r.Y + 47, tw, fText.Height + 4), id.Known ? Theme.Dim : Color.FromArgb(180, Theme.Amber),
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
    }
}

// ---------------------------------------------------------------- dialogo para poner nombre a una cara
class NameDialog : Form
{
    readonly TextBox tName = new TextBox();
    public string Result;

    public NameDialog(Identity id, string[] names)
    {
        Text = id.Known ? "Cambiar nombre" : "Poner nombre";
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Panel; ForeColor = Theme.Text; Font = Theme.Ui(9.5f);
        ClientSize = new Size(420, 250);

        var pic = new PictureBox { Image = id.Thumb, SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(96, 96), Location = new Point(24, 24), BackColor = Theme.Card };
        Controls.Add(pic);
        Controls.Add(new Label { Text = Text, Font = Theme.Semi(14f), ForeColor = Theme.Text, AutoSize = true, Location = new Point(136, 22) });
        Controls.Add(new Label { Text = "Si escribes un nombre que ya existe,\nse juntan las dos (aprende más variantes).",
            ForeColor = Theme.Dim, AutoSize = true, Location = new Point(137, 56) });
        var box = new Panel { Location = new Point(136, 98), Size = new Size(260, 34), BackColor = Theme.Card, Padding = new Padding(10, 8, 10, 6) };
        tName.BorderStyle = BorderStyle.None; tName.BackColor = Theme.Card; tName.ForeColor = Theme.Text; tName.Dock = DockStyle.Fill; tName.Font = Theme.Ui(10f);
        tName.Text = id.Known ? id.Name : "";
        tName.AutoCompleteMode = AutoCompleteMode.SuggestAppend; tName.AutoCompleteSource = AutoCompleteSource.CustomSource;
        tName.AutoCompleteCustomSource.AddRange(names);
        box.Controls.Add(tName);
        box.Paint += delegate(object s, PaintEventArgs pe)
        {
            pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.DrawRound(pe.Graphics, Theme.Accent, 1f, new RectangleF(0.5f, 0.5f, box.Width - 1.5f, box.Height - 1.5f), Theme.KeyR);
        };
        Controls.Add(box);

        var ok = new FlatBtn("Guardar", true) { Location = new Point(ClientSize.Width - 24 - 110, ClientSize.Height - 58) };
        var cancel = new FlatBtn("Cancelar", false) { Location = new Point(ClientSize.Width - 24 - 230, ClientSize.Height - 58), DialogResult = DialogResult.Cancel };
        ok.Click += delegate
        {
            if (tName.Text.Trim() == "") { tName.Focus(); return; }
            Result = tName.Text.Trim(); DialogResult = DialogResult.OK;
        };
        Controls.Add(ok); Controls.Add(cancel);
        AcceptButton = ok; CancelButton = cancel;
        Shown += delegate { tName.Focus(); tName.SelectAll(); };
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.DarkTitle(this); }
}

// ---------------------------------------------------------------- boton plano
class FlatBtn : Button
{
    public bool Primary;
    public string Glyph;
    bool hover, down;
    public FlatBtn(string text, bool primary)
    {
        Text = text; Primary = primary;
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
        Height = 36; Width = 110; Cursor = Cursors.Hand;
        Font = Theme.Display(8f);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    // principal: relleno cian con texto oscuro; secundario: sin relleno, linea fina gris. Hover aclara, pulsado
    // oscurece; foco = linea cian; desactivado = solo linea fina y texto apagado. Texto en mayusculas espaciadas.
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        Color back = Parent != null ? Parent.BackColor : Theme.Panel;
        using (var b = new SolidBrush(back)) g.FillRectangle(b, ClientRectangle);
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        Color fg;
        if (!Enabled)
        {
            Theme.DrawRound(g, Theme.Border, 1f, r, Theme.KeyR);
            fg = Theme.Dim;
        }
        else if (Primary)
        {
            Color fill = down ? Theme.Mix(Theme.Accent, Color.Black, 0.25f) : (hover ? Theme.Mix(Theme.Accent, Color.White, 0.15f) : Theme.Accent);
            Theme.FillRound(g, fill, r, Theme.KeyR);
            if (Focused) Theme.DrawRound(g, Theme.AccentHi, 1f, r, Theme.KeyR);
            fg = Theme.Bg;
        }
        else
        {
            if (down) Theme.FillRound(g, Theme.Card, r, Theme.KeyR);
            else if (hover) Theme.FillRound(g, Theme.CardHi, r, Theme.KeyR);
            Theme.DrawRound(g, down || Focused ? Theme.Accent : (hover ? Theme.Dim : Theme.Edge), 1f, r, Theme.KeyR);
            fg = Theme.Text;
        }
        string text = Theme.DisplayText(Text);
        var rect = ClientRectangle;
        if (Glyph != null)
        {
            var sz = TextRenderer.MeasureText(g, text, Font);
            int total = text == "" ? 16 : 18 + sz.Width;
            int x = (Width - total) / 2;
            g.DrawImage(Icons.Get(Glyph, fg, 16), x, (Height - 16) / 2);
            rect = new Rectangle(x + 20, 0, sz.Width, Height);
            if (text != "") TextRenderer.DrawText(g, text, Font, rect, fg, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        }
        else
            TextRenderer.DrawText(g, text, Font, rect, fg, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
    }
}

// ---------------------------------------------------------------- dialogo alta/edicion (oscuro)
class CamDialog : Form
{
    TextBox tName = new TextBox(), tIp = new TextBox(), tPort = new TextBox(), tCh = new TextBox(),
            tUser = new TextBox(), tPass = new TextBox();
    CheckBox cAuto = new CheckBox();
    public Cam Result;
    Cam orig;

    public CamDialog(Cam c)
    {
        orig = c;
        Text = c == null ? "Añadir cámara" : "Editar cámara";
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Panel; ForeColor = Theme.Text; Font = Theme.Ui(9.5f);
        ClientSize = new Size(460, 480);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        var title = new Label { Text = Text, Font = Theme.Semi(15f), ForeColor = Theme.Text, AutoSize = true, Location = new Point(24, 18) };
        var sub = new Label { Text = c == null ? "Introduce los datos de acceso de la cámara." : "Cambia los datos de \"" + c.Name + "\".",
            ForeColor = Theme.Dim, AutoSize = true, Location = new Point(25, 52) };
        Controls.Add(title); Controls.Add(sub);

        int y = 86;
        Field("Nombre", tName, 24, y, 412); y += 62;
        Field("Dirección IP", tIp, 24, y, 260); Field("Puerto HTTP", tPort, 296, y, 140); y += 62;
        Field("Canal de vista (101 = calidad · 102 = ligero)", tCh, 24, y, 412); y += 62;
        Field("Usuario", tUser, 24, y, 200); Field("Contraseña", tPass, 236, y, 200); y += 62;
        tPass.UseSystemPasswordChar = true;

        cAuto.Text = "Grabar 20 s automáticamente al detectar una persona";
        cAuto.AutoSize = true; cAuto.ForeColor = Theme.Text; cAuto.FlatStyle = FlatStyle.Flat;
        cAuto.FlatAppearance.BorderColor = Theme.Edge; cAuto.FlatAppearance.CheckedBackColor = Theme.Accent;
        cAuto.Location = new Point(26, y + 18);
        Controls.Add(cAuto);

        if (c != null)
        {
            tName.Text = c.Name; tIp.Text = c.Ip; tPort.Text = c.Port.ToString(); tCh.Text = c.Channel;
            tUser.Text = c.User; cAuto.Checked = c.AutoRecord;
            if (c.Pass != "")
            {
                var hint = new Label { Text = "Vacío = mantener la actual", ForeColor = Theme.Dim, Font = Theme.Ui(8f), AutoSize = true,
                    Location = new Point(237, y - 4) };
                Controls.Add(hint);
            }
        }
        else { tPort.Text = "80"; tCh.Text = "101"; tUser.Text = "admin"; cAuto.Checked = true; }

        var ok = new FlatBtn("Guardar", true) { Location = new Point(ClientSize.Width - 24 - 110, ClientSize.Height - 58) };
        var cancel = new FlatBtn("Cancelar", false) { Location = new Point(ClientSize.Width - 24 - 230, ClientSize.Height - 58), DialogResult = DialogResult.Cancel };
        ok.Click += delegate { Accept(); };
        Controls.Add(ok); Controls.Add(cancel);
        AcceptButton = ok; CancelButton = cancel;
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.DarkTitle(this); }

    void Field(string label, TextBox tb, int x, int y, int w)
    {
        Controls.Add(new Label { Text = Theme.Caps(label), ForeColor = Theme.Dim, Font = Theme.Cond(8f), AutoSize = true, Location = new Point(x, y + 2) });
        var box = new Panel { Location = new Point(x, y + 20), Size = new Size(w, 34), BackColor = Theme.Card, Padding = new Padding(10, 8, 10, 6) };
        tb.BorderStyle = BorderStyle.None; tb.BackColor = Theme.Card; tb.ForeColor = Theme.Text; tb.Dock = DockStyle.Fill;
        tb.Font = Theme.Ui(10f);
        box.Controls.Add(tb);
        box.Paint += delegate(object s, PaintEventArgs pe)
        {
            pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.DrawRound(pe.Graphics, tb.Focused ? Theme.Accent : Theme.Edge, 1f, new RectangleF(0.5f, 0.5f, box.Width - 1.5f, box.Height - 1.5f), Theme.KeyR);
        };
        tb.GotFocus += delegate { box.Invalidate(); };
        tb.LostFocus += delegate { box.Invalidate(); };
        Controls.Add(box);
    }

    void Accept()
    {
        int port;
        if (tIp.Text.Trim() == "") { MessageBox.Show(this, "Falta la IP."); return; }
        if (!int.TryParse(tPort.Text.Trim(), out port) || port <= 0) { MessageBox.Show(this, "Puerto no válido."); return; }
        Result = new Cam
        {
            Name = tName.Text.Trim() == "" ? tIp.Text.Trim() : tName.Text.Trim(),
            Ip = tIp.Text.Trim(), Port = port,
            Channel = tCh.Text.Trim() == "" ? "101" : tCh.Text.Trim(),
            User = tUser.Text.Trim(),
            Pass = tPass.Text != "" ? tPass.Text : (orig != null ? orig.Pass : ""),
            AutoRecord = cAuto.Checked
        };
        DialogResult = DialogResult.OK;
    }
}

// ---------------------------------------------------------------- estilo de tarjeta de la marca sobre el video y el plano
// Como la hoja de tipografias: escuadras cian en dos esquinas opuestas y placa oscura con [numero cian] ROTULO (Michroma) valor.
static class Hud
{
    // la familia se saca una vez por hilo: el video de cada camara se dibuja en su propio hilo
    [ThreadStatic] static FontFamily display;
    /// <summary>Michroma (o la condensada si falta) en pixeles, para escalar con el video.</summary>
    public static Font Display(float px)
    {
        if (display == null) display = Theme.Display(10f).FontFamily;
        return new Font(display, px, GraphicsUnit.Pixel);
    }

    /// <summary>Escuadras arriba-izquierda y abajo-derecha.</summary>
    public static void Brackets(Graphics g, Pen pen, RectangleF r, float len)
    {
        len = Math.Min(len, Math.Min(r.Width, r.Height) / 2);
        g.DrawLines(pen, new[] { new PointF(r.X, r.Y + len), new PointF(r.X, r.Y), new PointF(r.X + len, r.Y) });
        g.DrawLines(pen, new[] { new PointF(r.Right - len, r.Bottom), new PointF(r.Right, r.Bottom), new PointF(r.Right, r.Bottom - len) });
    }

    /// <summary>
    /// Placa de rotulo en (x, y) (si above, y es su borde de abajo). Partes opcionales (null = no va): numero en cian,
    /// rotulo en Michroma mayusculas, valor en mono (o en Segoe si valueMono=false). bar = raya de estado a la izquierda;
    /// fill = placa solida (alarma) en vez de la oscura translucida con linea fina.
    /// </summary>
    public static RectangleF Plate(Graphics g, float x, float y, float k, bool above, string idx, string label, Color labelColor,
        string value, Color valueColor, bool valueMono = true, Color bar = default(Color), Color fill = default(Color))
    {
        var oldHint = g.TextRenderingHint;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        float h = 19 * k, pad = 6 * k, gap = 6 * k, barW = bar.IsEmpty ? 0 : 2 * k;
        using (var sf = new StringFormat(StringFormat.GenericTypographic))
        using (var fi = Theme.Brand(11.5f * k, GraphicsUnit.Pixel))
        using (var fl = Display(9.5f * k))
        using (var fv = valueMono ? new Font(Theme.MonoFamily, 11.5f * k, GraphicsUnit.Pixel) : Theme.Brand(12 * k, GraphicsUnit.Pixel))
        {
            if (label != null) label = Theme.DisplayText(label);
            float wi = idx != null ? g.MeasureString(idx, fi, PointF.Empty, sf).Width : 0;
            float wl = label != null ? g.MeasureString(label, fl, PointF.Empty, sf).Width : 0;
            float wv = value != null ? g.MeasureString(value, fv, PointF.Empty, sf).Width : 0;
            int parts = (idx != null ? 1 : 0) + (label != null ? 1 : 0) + (value != null ? 1 : 0);
            float w = barW + 2 * pad + wi + wl + wv + Math.Max(0, parts - 1) * gap + parts * k;   // + 1 px por trozo: la medida tipografica de Michroma se queda corta
            if (above) y -= h;
            y = Math.Max(0, y);
            var r = new RectangleF(x, y, w, h);
            if (fill.IsEmpty)
            {
                using (var b = new SolidBrush(Color.FromArgb(200, Theme.Video))) g.FillRectangle(b, r);
                using (var p = new Pen(Theme.Border, 1)) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
            }
            else using (var b = new SolidBrush(fill)) g.FillRectangle(b, r);
            if (barW > 0) using (var b = new SolidBrush(bar)) g.FillRectangle(b, r.X, r.Y, barW, h);
            float tx = r.X + barW + pad;
            Action<string, Font, Color, float> put = delegate(string s, Font f, Color c, float wd)
            {
                using (var b = new SolidBrush(c)) g.DrawString(s, f, b, tx, r.Y + (h - f.GetHeight(g)) / 2, sf);
                tx += wd + gap;
            };
            if (idx != null) put(idx, fi, fill.IsEmpty ? Theme.Accent : Color.White, wi);
            if (label != null) put(label, fl, labelColor, wl);
            if (value != null) put(value, fv, valueColor, wv);
            g.TextRenderingHint = oldHint;
            return r;
        }
    }
}
