// Enrolado de mandos (app Hugin) en Munin. Nada pasa entre un mando y Munin hasta que el piloto lo pide desde
// Hugin (menu -> Munin -> Enrolar) y aqui se acepta (Dron -> Drones enrolados...). Se pueden enrolar los que se
// quieran: cada uno tiene su id, su puerto de video en el PC y su camara "Dron ...".
// Transporte: USB/adb. Cada 5 s, a cada mando conectado se le abre la API del PC (reverse 8095), se le
// pregunta quien es (GET /id en su 8096) y, si esta enrolado, se le lleva el video a su puerto (forward).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

class Enrolled { public string Id, Name; public int Port; }

static class Fleet
{
    const int VideoPortOnRc = 8096;
    static readonly object gate = new object();
    static readonly List<Enrolled> enrolled = new List<Enrolled>();
    static readonly Dictionary<string, string> pending = new Dictionary<string, string>();       // id -> nombre
    static readonly Dictionary<string, DateTime> pendingSeen = new Dictionary<string, DateTime>();
    static readonly HashSet<string> rejected = new HashSet<string>();
    static readonly Dictionary<string, Dictionary<string, string>> tele = new Dictionary<string, Dictionary<string, string>>();
    static readonly Dictionary<string, DateTime> teleTime = new Dictionary<string, DateTime>();
    public static string AdbStatus = "";
    /// <summary>Se acepta o quita un mando: la ventana anade o quita su camara (se llama desde la UI).</summary>
    public static event Action<Enrolled, bool> Changed;

    static string FilePath { get { return Path.Combine(App.Dir, "drones.txt"); } }

    public static void Load()
    {
        lock (gate)
        {
            enrolled.Clear();
            if (!File.Exists(FilePath)) return;
            foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
            {
                var p = line.Split('\t');
                int port;
                if (p.Length >= 3 && int.TryParse(p[2], out port)) enrolled.Add(new Enrolled { Id = p[0], Name = p[1], Port = port });
            }
        }
    }

    static void Save()
    {
        File.WriteAllLines(FilePath, enrolled.Select(e => e.Id + "\t" + e.Name + "\t" + e.Port).ToArray(), Encoding.UTF8);
    }

    static Enrolled Find(string id) { return enrolled.FirstOrDefault(e => e.Id == id); }

    public static bool IsEnrolled(string id) { lock (gate) return id != null && Find(id) != null; }

    public static bool PortEnrolled(int port) { lock (gate) return enrolled.Any(e => e.Port == port); }

    // ---- API: GET /enlace?id=..&nombre=..&bat=..&mando=..&alt=..&estado=..&conectado=..
    public static string Enlace(Dictionary<string, string> q)
    {
        string id, name;
        if (!q.TryGetValue("id", out id) || !Regex.IsMatch(id, "^[A-Za-z0-9-]{4,40}$")) return "{\"estado\":\"error\"}";
        if (!q.TryGetValue("nombre", out name) || name.Trim() == "") name = "Mando " + id;
        name = name.Length > 40 ? name.Substring(0, 40) : name;
        lock (gate)
        {
            if (Find(id) != null)
            {
                tele[id] = q; teleTime[id] = DateTime.Now;
                return "{\"estado\":\"enrolado\"}";
            }
            if (rejected.Remove(id)) return "{\"estado\":\"rechazado\"}"; // se dice una vez; si vuelve a pedirlo, otra solicitud
            pending[id] = name; pendingSeen[id] = DateTime.Now;
            return "{\"estado\":\"pendiente\"}";
        }
    }

    public static void Unenrol(string id) { Remove(id); lock (gate) { pending.Remove(id); } }

    public static List<KeyValuePair<string, string>> Pending()
    {
        lock (gate)
        {
            // una solicitud que no se repite en 10 s (mando desconectado o lo ha cancelado) caduca
            foreach (var old in pendingSeen.Where(kv => (DateTime.Now - kv.Value).TotalSeconds > 10).Select(kv => kv.Key).ToList())
            { pending.Remove(old); pendingSeen.Remove(old); }
            return pending.ToList();
        }
    }

    public static List<Enrolled> All() { lock (gate) return enrolled.ToList(); }

    public static void Accept(string id)
    {
        Enrolled e;
        lock (gate)
        {
            string name;
            if (!pending.TryGetValue(id, out name)) return;
            pending.Remove(id); pendingSeen.Remove(id);
            int port = VideoPortOnRc;
            while (enrolled.Any(x => x.Port == port)) port++;
            e = new Enrolled { Id = id, Name = name, Port = port };
            enrolled.Add(e); Save();
        }
        if (Changed != null) Changed(e, true);
    }

    public static void Reject(string id) { lock (gate) { pending.Remove(id); pendingSeen.Remove(id); rejected.Add(id); } }

    public static void Remove(string id)
    {
        Enrolled e;
        lock (gate)
        {
            e = Find(id);
            if (e == null) return;
            enrolled.Remove(e); tele.Remove(id); Save();
        }
        if (Changed != null) Changed(e, false);
    }

    /// <summary>Datos del dron para la cabecera de su camara: "Dron 85 % · Mando 92 % · 1.2 m · En tierra".</summary>
    public static string Telemetry(int port)
    {
        lock (gate)
        {
            var e = enrolled.FirstOrDefault(x => x.Port == port);
            Dictionary<string, string> q;
            if (e == null || !tele.TryGetValue(e.Id, out q)) return null;
            if ((DateTime.Now - teleTime[e.Id]).TotalSeconds > 6) return "Sin datos del mando";
            Func<string, string> v = k => { string s; return q.TryGetValue(k, out s) && s != "" ? s : null; };
            var parts = new List<string>();
            if (v("conectado") == "false") parts.Add("Dron sin conexión");
            else
            {
                if (v("bat") != null) parts.Add("Dron " + v("bat") + " %");
                if (v("alt") != null) parts.Add(v("alt") + " m");
            }
            if (v("mando") != null) parts.Add("Mando " + v("mando") + " %");
            if (v("estado") != null && v("conectado") != "false") parts.Add(v("estado"));
            return string.Join(" · ", parts.ToArray());
        }
    }

    public static Dictionary<string, string> Query(string path)
    {
        var d = new Dictionary<string, string>();
        int i = path.IndexOf('?');
        if (i < 0) return d;
        foreach (string kv in path.Substring(i + 1).Split('&'))
        {
            int e = kv.IndexOf('=');
            if (e > 0) d[Uri.UnescapeDataString(kv.Substring(0, e).Replace('+', ' '))] = Uri.UnescapeDataString(kv.Substring(e + 1).Replace('+', ' '));
        }
        return d;
    }

    // ---- adb: abre el camino a cada mando conectado por USB
    public static void Start()
    {
        Load();
        new Thread(delegate()
        {
            var idOf = new Dictionary<string, string>(); // serie adb -> id Hugin
            while (true)
            {
                try { Pass(idOf); } catch (Exception ex) { AdbStatus = "adb: " + ex.Message; }
                Thread.Sleep(5000);
            }
        }) { IsBackground = true, Name = "Fleet" }.Start();
    }

    static void Pass(Dictionary<string, string> idOf)
    {
        string list = Adb("devices");
        if (list == null) { AdbStatus = "Sin adb: no se pueden enrolar mandos por USB"; return; }
        var serials = list.Split('\n').Skip(1).Select(l => l.Trim().Split('\t')).Where(p => p.Length == 2 && p[1] == "device").Select(p => p[0]).ToList();
        AdbStatus = serials.Count == 0 ? "Ningún mando conectado por USB" : serials.Count + " mando(s) por USB";
        int probe = 18096;
        foreach (string s in serials)
        {
            // la API del PC, para que el mando pueda pedir el enrolado
            Adb("-s " + s + " reverse tcp:" + Settings.ApiPort + " tcp:" + Settings.ApiPort);
            string id;
            if (!idOf.TryGetValue(s, out id))
            {
                // quien es: su /id por un puerto de paso
                int p = probe++;
                Adb("-s " + s + " forward tcp:" + p + " tcp:" + VideoPortOnRc);
                try
                {
                    using (var wc = new WebClient())
                    {
                        var m = Regex.Match(wc.DownloadString("http://127.0.0.1:" + p + "/id"), "\"id\":\"([^\"]+)\"");
                        if (m.Success) idOf[s] = id = m.Groups[1].Value;
                    }
                }
                catch { } // Hugin no abierto todavia: se vuelve a preguntar en 5 s
                Adb("-s " + s + " forward --remove tcp:" + p);
            }
            Enrolled e;
            lock (gate) e = id == null ? null : Find(id);
            if (e != null) Adb("-s " + s + " forward tcp:" + e.Port + " tcp:" + VideoPortOnRc);
        }
        foreach (var gone in idOf.Keys.Where(k => !serials.Contains(k)).ToList()) idOf.Remove(gone);
    }

    static string Adb(string args)
    {
        string adb = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "", @"hugin-zain-toolchain\sdk\platform-tools\adb.exe");
        if (!File.Exists(adb)) adb = "adb";
        try
        {
            var p = Process.Start(new ProcessStartInfo(adb, args)
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true });
            string o = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(5000)) { p.Kill(); return null; }
            return o;
        }
        catch { return null; }
    }
}

// ---------------------------------------------------------------- ventana "Drones enrolados"
class FleetDialog : Form
{
    readonly ListView list = new ListView();
    readonly Label info = new Label();
    readonly FlatBtn bAccept = new FlatBtn("Aceptar", true), bReject = new FlatBtn("Rechazar", false), bRemove = new FlatBtn("Quitar", false);
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 1000 };

    public FleetDialog()
    {
        Text = "Drones enrolados";
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Panel; ForeColor = Theme.Text; Font = Theme.Ui(9.5f);
        ClientSize = new Size(640, 380);
        Controls.Add(new Label { Text = "Drones enrolados", Font = Theme.Semi(14f), ForeColor = Theme.Text, AutoSize = true, Location = new Point(24, 18) });
        Controls.Add(new Label { Text = "Un mando solo se une a Zentinel Cámara si lo pide desde Zentinel Drone (Menú → Zentinel Cámara → Enrolar) y lo aceptas aquí.\nHasta entonces no hay vídeo, datos, caras ni cámaras entre los dos.",
            ForeColor = Theme.Dim, AutoSize = true, Location = new Point(25, 50) });
        list.View = View.Details; list.FullRowSelect = true; list.MultiSelect = false; list.HideSelection = false;
        list.BackColor = Theme.Card; list.ForeColor = Theme.Text; list.BorderStyle = BorderStyle.FixedSingle;
        list.Location = new Point(24, 92); list.Size = new Size(592, 200);
        list.Columns.Add("Mando", 150); list.Columns.Add("Estado", 140); list.Columns.Add("Datos", 298);
        Controls.Add(list);
        info.ForeColor = Theme.Dim; info.AutoSize = true; info.Location = new Point(25, 300);
        Controls.Add(info);
        int y = ClientSize.Height - 56;
        bAccept.Location = new Point(24, y); bReject.Location = new Point(144, y); bRemove.Location = new Point(264, y);
        var close = new FlatBtn("Cerrar", false) { Location = new Point(ClientSize.Width - 134, y), DialogResult = DialogResult.Cancel };
        Controls.Add(bAccept); Controls.Add(bReject); Controls.Add(bRemove); Controls.Add(close);
        CancelButton = close;
        bAccept.Click += delegate { string id = Sel(); if (id != null) Fleet.Accept(id); Fill(); };
        bReject.Click += delegate { string id = Sel(); if (id != null) Fleet.Reject(id); Fill(); };
        bRemove.Click += delegate
        {
            string id = Sel();
            if (id == null) return;
            if (MessageBox.Show(this, "¿Quitar este mando de Zentinel Cámara? Se borra su cámara y deja de recibir caras y cámaras.", "Zentinel Cámara",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) Fleet.Remove(id);
            Fill();
        };
        list.SelectedIndexChanged += delegate { Buttons(); };
        timer.Tick += delegate { Fill(); };
        Shown += delegate { Fill(); timer.Start(); };
        FormClosed += delegate { timer.Dispose(); };
    }

    string Sel() { return list.SelectedItems.Count == 1 ? (string)list.SelectedItems[0].Tag : null; }

    void Buttons()
    {
        var it = list.SelectedItems.Count == 1 ? list.SelectedItems[0] : null;
        bool pend = it != null && it.SubItems[1].Text.StartsWith("Pide");
        bAccept.Enabled = pend; bReject.Enabled = pend; bRemove.Enabled = it != null && !pend;
    }

    void Fill()
    {
        string keep = Sel();
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var p in Fleet.Pending())
        {
            var it = new ListViewItem(new[] { p.Value, "Pide enrolarse", "id " + p.Key }) { Tag = p.Key, ForeColor = Theme.Amber };
            list.Items.Add(it);
        }
        foreach (var e in Fleet.All())
        {
            var it = new ListViewItem(new[] { e.Name, "Enrolado · vídeo :" + e.Port, Fleet.Telemetry(e.Port) ?? "Sin datos todavía" }) { Tag = e.Id };
            list.Items.Add(it);
        }
        foreach (ListViewItem it in list.Items) if ((string)it.Tag == keep) it.Selected = true;
        list.EndUpdate();
        info.Text = Fleet.AdbStatus;
        Buttons();
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.DarkTitle(this); }
}
