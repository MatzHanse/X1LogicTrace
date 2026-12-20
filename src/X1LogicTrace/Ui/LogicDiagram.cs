using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using X1LogicTrace.Core;

namespace X1LogicTrace.Ui
{
    /// <summary>
    /// FUP-Zeichnung eines GPA-Logikblatts wie im Gira-Logikeditor (Positionen, Anschlüsse, Linienführung aus dem GPA),
    /// mit Live-Werten vom X1 an jedem Anschluss. Frisch geänderte Werte und ihre Linien leuchten orange.
    /// Mausrad = Zoom, Ziehen = verschieben, Doppelklick auf einen Baustein = Ereignis <see cref="NodeActivated"/>.
    /// </summary>
    internal sealed class LogicDiagram : Control
    {
        private LogicSheetLayout _sheet;
        private Dictionary<string, LogicNodeLayout> _byId = new Dictionary<string, LogicNodeLayout>();
        private Dictionary<string, X1Node> _match = new Dictionary<string, X1Node>();
        private float _scale = 1f;
        private PointF _offset;
        private Point _dragFrom;
        private PointF _dragOffset;
        private bool _dragging, _fitPending = true;
        private readonly ToolTip _tip = new ToolTip { InitialDelay = 250, ReshowDelay = 100, AutoPopDelay = 15000 };
        private string _tipText;

        /// <summary>Hinweis oben links (z. B. „inaktiv / Entwurf“), null = keiner.</summary>
        public string Banner;

        /// <summary>Wie lange eine Änderung leuchtet.</summary>
        public TimeSpan Highlight = TimeSpan.FromSeconds(6);

        /// <summary>Zeitpunkt der letzten Wertänderung eines Anschlusses (null = nie).</summary>
        public Func<X1Node, X1Port, DateTime?> ChangedAt;

        /// <summary>Zeitpunkt, zu dem sich „Letzte Ausführung“ des Bausteins zuletzt geändert hat.</summary>
        public Func<X1Node, DateTime?> RunAt;

        /// <summary>Doppelklick auf einen Baustein (GPA-Baustein, zugeordneter X1-Baustein oder null).</summary>
        public event Action<LogicNodeLayout, X1Node> NodeActivated;

        public LogicDiagram()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Cursor = Cursors.Hand;
        }

        public LogicSheetLayout Sheet { get { return _sheet; } }

        /// <summary>Anzahl zugeordneter Bausteine (für die Statuszeile).</summary>
        public int Matched { get { return _sheet == null ? 0 : _sheet.Nodes.Count(n => !n.IsNote && !n.IsConverter && n.Id != null && _match.ContainsKey(n.Id)); } }

        public int NodeCount { get { return _sheet == null ? 0 : _sheet.Nodes.Count(n => !n.IsNote && !n.IsConverter); } }

        public void SetSheet(LogicSheetLayout sheet, X1Sheet live)
        {
            var other = !ReferenceEquals(sheet, _sheet);
            _sheet = sheet;
            _byId = sheet == null ? new Dictionary<string, LogicNodeLayout>() : sheet.Nodes.Where(n => n.Id != null).GroupBy(n => n.Id).ToDictionary(g => g.Key, g => g.First());
            _match = LiveMatch.Match(sheet, live);
            if (other) _fitPending = true;
            Invalidate();
        }

        public void SetLive(X1Sheet live)
        {
            _match = LiveMatch.Match(_sheet, live);
            Invalidate();
        }

        public void Fit()
        {
            _fitPending = false;
            var b = Bounds2();
            if (b.Width <= 0 || Width <= 0) return;
            _scale = Math.Max(0.15f, Math.Min(1.5f, Math.Min((Width - 40) / b.Width, (Height - 40) / b.Height)));
            _offset = new PointF(20 - b.X * _scale + (Width - 40 - b.Width * _scale) / 2, 20 - b.Y * _scale);
            Invalidate();
        }

        /// <summary>Baustein in die Mitte holen (z. B. aus der Tabelle).</summary>
        public void CenterOn(string nodeId)
        {
            LogicNodeLayout n;
            if (nodeId == null || !_byId.TryGetValue(nodeId, out n)) return;
            if (_fitPending) Fit();
            if (_scale < 0.8f) _scale = 0.8f;
            _offset = new PointF(Width / 2f - (float)(n.X + 160) * _scale, Height / 2f - (float)(n.Y + LogicGeometry.Height(n) / 2) * _scale);
            _flashId = nodeId;
            _flashAt = DateTime.Now;
            Invalidate();
        }

        private string _flashId;
        private DateTime _flashAt;

        private RectangleF Bounds2()
        {
            if (_sheet == null || _sheet.Nodes.Count == 0) return RectangleF.Empty;
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            foreach (var n in _sheet.Nodes)
            {
                var r = NodeRect(n);
                x0 = Math.Min(x0, r.Left); y0 = Math.Min(y0, r.Top); x1 = Math.Max(x1, r.Right); y1 = Math.Max(y1, r.Bottom);
            }
            return RectangleF.FromLTRB(x0 - 10, y0 - 10, x1 + 30, y1 + 10);
        }

        private static RectangleF NodeRect(LogicNodeLayout n)
        {
            if (n.IsNote) return new RectangleF((float)n.X, (float)n.Y, 300, NoteHeight(n));
            return new RectangleF((float)(n.X + LogicGeometry.InX), (float)n.Y, (float)(LogicGeometry.OutX - LogicGeometry.InX), (float)LogicGeometry.Height(n));
        }

        private static float NoteHeight(LogicNodeLayout n)
        {
            var lines = (n.Notes ?? "").Split('\n').Sum(l => Math.Max(1, (int)Math.Ceiling(l.Length / 42.0)));
            return 34 + Math.Max(1, lines) * 16;
        }

        // ------------------------------------------------------------ Zeichnen

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Pal.MapBack);
            if (_sheet == null)
            {
                TextRenderer.DrawText(g, L.T("Noch kein Logikblatt – „Beobachten“ starten (ohne GPA-Projekt wird das Blatt automatisch aus den Verbindungen angeordnet) oder „GPA-Projekt laden …“.", "No logic sheet yet – start “Observe” (without a GPA project the sheet is laid out automatically from the connections) or “Load GPA project …”."), Pal.Font,
                    ClientRectangle, Pal.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
                return;
            }
            if (_fitPending) Fit();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            DrawGrid(g);
            g.TranslateTransform(_offset.X, _offset.Y);
            g.ScaleTransform(_scale, _scale);

            foreach (var n in _sheet.Nodes.Where(n => n.IsNote)) DrawNote(g, n);
            // erst normale, dann frisch geänderte Linien (oben)
            var hot = new List<LogicConnectionLayout>();
            foreach (var c in _sheet.Connections)
            {
                if (WireHot(c)) { hot.Add(c); continue; }
                DrawWire(g, c, false);
            }
            foreach (var c in hot) DrawWire(g, c, true);
            foreach (var n in _sheet.Nodes.Where(n => !n.IsNote && !n.IsConverter)) DrawNode(g, n);
            foreach (var n in _sheet.Nodes.Where(n => n.IsConverter)) DrawConverter(g, n);
            g.ResetTransform();
            if (!string.IsNullOrEmpty(Banner))
            {
                var text = L.T("⚠  Blatt ", "⚠  Sheet ") + Banner;
                var w = TextRenderer.MeasureText(text, Pal.FontBold).Width + 20;
                var r = new Rectangle(10, 10, w, 26);
                using (var path = Pal.Round(r, 6))
                using (var b = new SolidBrush(Color.FromArgb(220, Pal.Warn)))
                    g.FillPath(b, path);
                TextRenderer.DrawText(g, text, Pal.FontBold, r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }

        private void DrawGrid(Graphics g)
        {
            var step = 24 * _scale;
            if (step < 8) return;
            using (var b = new SolidBrush(Pal.MapDots))
            {
                var ox = _offset.X % step;
                var oy = _offset.Y % step;
                for (var x = ox; x < Width; x += step)
                    for (var y = oy; y < Height; y += step)
                        g.FillRectangle(b, x, y, 1.2f, 1.2f);
            }
        }

        private bool Fresh(DateTime? t) { return t.HasValue && DateTime.Now - t.Value < Highlight; }

        private float Glow(DateTime? t)
        {
            if (!t.HasValue) return 0;
            var age = (DateTime.Now - t.Value).TotalMilliseconds / Highlight.TotalMilliseconds;
            return age >= 1 ? 0 : (float)(1 - age);
        }

        private X1Port LivePort(string nodeId, bool input, string name, out X1Node x)
        {
            x = null;
            if (nodeId == null || !_match.TryGetValue(nodeId, out x)) return null;
            return LiveMatch.Port(x, input, name);
        }

        private DateTime? PortChanged(string nodeId, bool input, string name)
        {
            X1Node x;
            var p = LivePort(nodeId, input, name, out x);
            return p == null || ChangedAt == null ? null : ChangedAt(x, p);
        }

        private bool WireHot(LogicConnectionLayout c) { return Fresh(PortChanged(c.From, false, c.FromName)); }

        /// <summary>
        /// Wert auf der Linie: Ausgang des Quellbausteins – sitzt dort ein Konverter (GPA „NG“ usw.), der Wert danach:
        /// Inverter dreht true/false um, sonst der Live-Wert des Konverters (falls der X1 ihn liefert) bzw. der Ausgang.
        /// </summary>
        private string WireValue(LogicConnectionLayout c)
        {
            X1Node x;
            var src = LivePort(c.From, false, c.FromName, out x);
            var value = src != null ? src.Value : null;
            var conv = _sheet.Nodes.FirstOrDefault(n => n.IsConverter && n.ParentId == c.From && n.PortName == c.FromName);
            if (conv == null || value == null) return value;
            if (conv.ShortType == "NotGate") return value == "true" ? "false" : value == "false" ? "true" : value;
            X1Node cx;
            var cp = conv.Outputs.Count > 0 ? LivePort(conv.Id, false, conv.Outputs[0], out cx) : null;
            return cp != null ? cp.Value : value;
        }

        private void DrawWire(Graphics g, LogicConnectionLayout c, bool hot)
        {
            var pts = WirePoints(c);
            if (pts.Count < 2) return;
            var value = WireValue(c);
            var color = Pal.Muted;
            float width = 1.4f;
            if (value != null)
            {
                if (value == "true") color = Pal.Ok;
                else if (value != "false" && value.Length > 0) color = Pal.Value;
            }
            if (hot)
            {
                var glow = Glow(PortChanged(c.From, false, c.FromName));
                color = Mix(color, Pal.Warn, 0.35f + 0.65f * glow);
                width = 1.6f + 2.2f * glow;
            }
            using (var pen = new Pen(color, width) { LineJoin = LineJoin.Round })
            {
                g.DrawLines(pen, pts.ToArray());
                // Pfeil am Ziel
                var a = pts[pts.Count - 2];
                var b = pts[pts.Count - 1];
                var ang = Math.Atan2(b.Y - a.Y, b.X - a.X);
                var l = 7f;
                using (var br = new SolidBrush(color))
                    g.FillPolygon(br, new[]
                    {
                        b,
                        new PointF((float)(b.X - l * Math.Cos(ang - 0.45)), (float)(b.Y - l * Math.Sin(ang - 0.45))),
                        new PointF((float)(b.X - l * Math.Cos(ang + 0.45)), (float)(b.Y - l * Math.Sin(ang + 0.45)))
                    });
            }
        }

        private List<PointF> WirePoints(LogicConnectionLayout c)
        {
            var list = c.PointList().Select(p => new PointF((float)p.Key, (float)p.Value)).ToList();
            if (list.Count >= 2) return list;
            // keine Linienführung im GPA: selbst rechtwinklig führen
            LogicNodeLayout a, b;
            if (c.From == null || c.To == null || !_byId.TryGetValue(c.From, out a) || !_byId.TryGetValue(c.To, out b)) return list;
            var oi = Math.Max(0, a.Outputs.IndexOf(c.FromName));
            var ii = Math.Max(0, b.Inputs.IndexOf(c.ToName));
            var p0 = new PointF((float)(a.X + LogicGeometry.OutX), (float)LogicGeometry.PortY(a, oi));
            var p3 = new PointF((float)(b.X + LogicGeometry.InX), (float)LogicGeometry.PortY(b, ii));
            var mx = p0.X + Math.Max(20, (p3.X - p0.X) / 2);
            return new List<PointF> { p0, new PointF(mx, p0.Y), new PointF(mx, p3.Y), p3 };
        }

        private void DrawNode(Graphics g, LogicNodeLayout n)
        {
            var r = NodeRect(n);
            X1Node live;
            _match.TryGetValue(n.Id ?? "", out live);
            var runGlow = live != null && RunAt != null ? Glow(RunAt(live)) : 0f;
            if (n.Id == _flashId && DateTime.Now - _flashAt < TimeSpan.FromSeconds(3)) runGlow = Math.Max(runGlow, 1 - (float)((DateTime.Now - _flashAt).TotalSeconds / 3));
            var header = HeaderColor(n);
            using (var path = Pal.Round(r, 6))
            {
                using (var shadow = new SolidBrush(Color.FromArgb(60, 0, 0, 0)))
                {
                    g.TranslateTransform(2, 3);
                    g.FillPath(shadow, path);
                    g.TranslateTransform(-2, -3);
                }
                using (var b = new SolidBrush(Pal.CardBack)) g.FillPath(b, path);
                var hr = new RectangleF(r.X, r.Y, r.Width, (float)LogicGeometry.Header - 6);
                using (var hp = Pal.Round(hr, 6))
                using (var hb = new SolidBrush(header))
                {
                    g.FillPath(hb, hp);
                    g.FillRectangle(hb, hr.X, hr.Bottom - 6, hr.Width, 6);
                }
                var border = live == null && _match.Count > 0 ? Color.FromArgb(120, Pal.Border) : Pal.Border;
                using (var p = new Pen(runGlow > 0 ? Mix(border, Pal.Warn, runGlow) : border, runGlow > 0 ? 1.5f + 2f * runGlow : 1.2f)) g.DrawPath(p, path);
            }
            var titleColor = IsLight(header) ? Color.FromArgb(0x10, 0x2A, 0x43) : Color.White;
            using (var f = new Font(Pal.Font.FontFamily, 9.5f, FontStyle.Bold))
                DrawText(g, n.Name, f, titleColor, new RectangleF(r.X + 8, r.Y + 2, r.Width - 16, 17), false);
            using (var f = new Font(Pal.Font.FontFamily, 7.5f))
                DrawText(g, n.ShortType + (live == null && _match.Count > 0 ? L.T("  · ohne Live-Wert", "  · no live value") : ""), f, Color.FromArgb(170, titleColor), new RectangleF(r.X + 8, r.Y + 17, r.Width - 16, 13), false);

            using (var fName = new Font(Pal.Font.FontFamily, 8.5f))
            using (var fVal = new Font(Pal.Font.FontFamily, 8.5f, FontStyle.Bold))
            {
                for (int i = 0; i < n.Inputs.Count; i++)
                {
                    var y = (float)LogicGeometry.PortY(n, i);
                    PortDot(g, r.X, y);
                    if (n.Unreported != null && n.Unreported.Contains("E:" + n.Inputs[i])) Unreported(g, r.X, y, true);
                    DrawText(g, n.Inputs[i], fName, Pal.Text, new RectangleF(r.X + 8, y - 8, 128, 16), false);
                    X1Node x;
                    var p = LivePort(n.Id, true, n.Inputs[i], out x);
                    if (p != null) Badge(g, p.Value, fVal, new RectangleF(r.X + 8 + Math.Min(126, Measure(g, n.Inputs[i], fName) + 12), y - 8, 0, 16), false, Glow(ChangedAt != null ? ChangedAt(x, p) : null));
                }
                for (int i = 0; i < n.Outputs.Count; i++)
                {
                    var y = (float)LogicGeometry.PortY(n, i);
                    PortDot(g, r.Right, y);
                    if (n.Unreported != null && n.Unreported.Contains("A:" + n.Outputs[i])) Unreported(g, r.Right, y, false);
                    var w = Math.Min(130, Measure(g, n.Outputs[i], fName) + 8);   // DrawString braucht mehr Platz als MeasureText(NoPadding)
                    DrawText(g, n.Outputs[i], fName, Pal.Text, new RectangleF(r.Right - 8 - w, y - 8, w + 2, 16), false);
                    X1Node x;
                    var p = LivePort(n.Id, false, n.Outputs[i], out x);
                    if (p != null) Badge(g, p.Value, fVal, new RectangleF(r.Right - 14 - w, y - 8, 0, 16), true, Glow(ChangedAt != null ? ChangedAt(x, p) : null));
                }
            }
        }

        /// <summary>
        /// Verbindung(en), die der X1 nicht nennt (seine Logikseite lässt den Text bei mehreren Verbindungen leer):
        /// kurzer gestrichelter Stummel mit „⋯“ statt einer geratenen Linie.
        /// </summary>
        private void Unreported(Graphics g, float x, float y, bool input)
        {
            var c = Color.FromArgb(200, Pal.Warn);
            using (var pen = new Pen(c, 1.3f) { DashStyle = DashStyle.Dash })
                g.DrawLine(pen, x, y, input ? x - 26 : x + 26, y);
            using (var f = new Font(Pal.Font.FontFamily, 10f, FontStyle.Bold))
            using (var b = new SolidBrush(c))
                g.DrawString("⋯", f, b, input ? x - 44 : x + 28, y - 10);
        }

        /// <summary>Anzahl Anschlüsse mit nicht genannten Verbindungen auf dem Blatt (für die Statuszeile).</summary>
        public int UnreportedCount { get { return _sheet == null ? 0 : _sheet.Nodes.Sum(n => n.Unreported == null ? 0 : n.Unreported.Count); } }

        private void DrawConverter(Graphics g, LogicNodeLayout n)
        {
            LogicNodeLayout parent;
            if (n.ParentId == null || !_byId.TryGetValue(n.ParentId, out parent)) return;
            var idx = parent.Outputs.IndexOf(n.PortName);
            if (idx < 0) idx = 0;
            var y = (float)LogicGeometry.PortY(parent, idx);
            var r = new RectangleF((float)(parent.X + LogicGeometry.OutX + 1), y - 7, (float)(LogicGeometry.ConverterOutX - LogicGeometry.OutX - 2), 14);
            using (var path = Pal.Round(r, 3))
            using (var b = new SolidBrush(Mix(Pal.CardBack, Pal.Accent, 0.25f)))
            using (var p = new Pen(Pal.Accent, 1f))
            {
                g.FillPath(b, path);
                g.DrawPath(p, path);
            }
            using (var f = new Font(Pal.Font.FontFamily, 6f, FontStyle.Bold))
                DrawText(g, Abbrev(n.ShortType), f, Pal.Text, r, true);
        }

        private static string Abbrev(string t)
        {
            var caps = new string(t.Where(char.IsUpper).ToArray());
            return caps.Length >= 2 ? caps.Substring(0, Math.Min(3, caps.Length)) : t.Substring(0, Math.Min(3, t.Length));
        }

        private void DrawNote(Graphics g, LogicNodeLayout n)
        {
            var r = NodeRect(n);
            var back = Color.FromArgb(0x3A, 0x36, 0x22);
            using (var path = Pal.Round(r, 4))
            using (var b = new SolidBrush(back))
            using (var p = new Pen(Color.FromArgb(0x6A, 0x60, 0x30)))
            {
                g.FillPath(b, path);
                g.DrawPath(p, path);
            }
            using (var f = new Font(Pal.Font.FontFamily, 9f, FontStyle.Bold))
                DrawText(g, n.Name, f, Pal.Text, new RectangleF(r.X + 8, r.Y + 6, r.Width - 16, 18), false);
            if (!string.IsNullOrEmpty(n.Notes))
                using (var f = new Font(Pal.Font.FontFamily, 8.5f))
                using (var br = new SolidBrush(Pal.Text))
                    g.DrawString(n.Notes, f, br, new RectangleF(r.X + 8, r.Y + 26, r.Width - 16, r.Height - 30));
        }

        private static void PortDot(Graphics g, float x, float y)
        {
            using (var b = new SolidBrush(Pal.CardBack))
            using (var p = new Pen(Pal.Muted, 1.2f))
            {
                g.FillEllipse(b, x - 3.5f, y - 3.5f, 7, 7);
                g.DrawEllipse(p, x - 3.5f, y - 3.5f, 7, 7);
            }
        }

        /// <summary>Wert als Plakette; rechts = vom rechten Rand nach links wachsend.</summary>
        private void Badge(Graphics g, string value, Font f, RectangleF at, bool rightAligned, float glow)
        {
            var text = Short(value);
            if (text.Length == 0) text = "–";
            var w = Measure(g, text, f) + 8;
            var r = rightAligned ? new RectangleF(at.X - w, at.Y + 1, w, 14) : new RectangleF(at.X, at.Y + 1, w, 14);
            Color back, fore;
            if (value == "true") { back = Mix(Pal.CardBack, Pal.Ok, 0.22f); fore = Pal.Ok; }
            else if (value == "false") { back = Mix(Pal.CardBack, Pal.Muted, 0.15f); fore = Pal.Muted; }
            else { back = Mix(Pal.CardBack, Pal.Value, 0.15f); fore = Pal.Text; }
            if (glow > 0) { back = Mix(back, Pal.Warn, 0.25f + 0.6f * glow); fore = glow > 0.4f ? Color.White : Pal.Warn; }
            using (var path = Pal.Round(r, 4))
            using (var b = new SolidBrush(back))
                g.FillPath(b, path);
            DrawText(g, text, f, fore, r, true);
        }

        private static string Short(string v)
        {
            if (v == null) return "";
            v = v.Replace("\r", "").Replace("\n", " ");
            return v.Length > 18 ? v.Substring(0, 17) + "…" : v;
        }

        private static float Measure(Graphics g, string s, Font f)
        {
            return TextRenderer.MeasureText(g, s ?? "", f, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
        }

        private static void DrawText(Graphics g, string s, Font f, Color c, RectangleF r, bool center)
        {
            using (var b = new SolidBrush(c))
            using (var sf = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center, Alignment = center ? StringAlignment.Center : StringAlignment.Near })
                g.DrawString(s ?? "", f, b, r, sf);
        }

        private Color HeaderColor(LogicNodeLayout n)
        {
            Color c;
            if (TryColor(n.Color, out c) && !(c.R > 245 && c.G > 245 && c.B > 245)) return Mix(c, Color.Black, 0.35f);
            var t = n.ShortType;
            if (t == "DatapointEvent") return Color.FromArgb(0x1A, 0x47, 0x7A);   // Ereignis: kräftiges Blau
            if (t == "DatapointAction") return Color.FromArgb(0x4A, 0x36, 0x1A);
            return Color.FromArgb(0x26, 0x32, 0x44);   // Logikbausteine: Schieferblau
        }

        private static bool TryColor(string s, out Color c)
        {
            c = Color.Empty;
            if (string.IsNullOrEmpty(s) || s[0] != '#' || s.Length != 9) return false;
            uint v;
            if (!uint.TryParse(s.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) return false;
            c = Color.FromArgb((int)(v | 0xFF000000));
            return true;
        }

        private static bool IsLight(Color c) { return c.R * 0.299 + c.G * 0.587 + c.B * 0.114 > 150; }

        private static Color Mix(Color a, Color b, float t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        /// <summary>Gibt es gerade frische Änderungen (dann muss das Abklingen gezeichnet werden)?</summary>
        public bool Animating
        {
            get
            {
                if (_sheet == null) return false;
                if (_flashId != null && DateTime.Now - _flashAt < TimeSpan.FromSeconds(3)) return true;
                foreach (var kv in _match)
                {
                    if (RunAt != null && Fresh(RunAt(kv.Value))) return true;
                    if (ChangedAt != null && kv.Value.Ports.Any(p => Fresh(ChangedAt(kv.Value, p)))) return true;
                }
                return false;
            }
        }

        // ------------------------------------------------------------ Maus

        private PointF ToWorld(Point p) { return new PointF((p.X - _offset.X) / _scale, (p.Y - _offset.Y) / _scale); }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            var before = ToWorld(e.Location);
            _scale = Math.Max(0.15f, Math.Min(3f, _scale * (e.Delta > 0 ? 1.15f : 1 / 1.15f)));
            _offset = new PointF(e.X - before.X * _scale, e.Y - before.Y * _scale);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button != MouseButtons.Left) return;
            _dragging = true;
            _dragFrom = e.Location;
            _dragOffset = _offset;
            Cursor = Cursors.SizeAll;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _dragging = false;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging)
            {
                _offset = new PointF(_dragOffset.X + e.X - _dragFrom.X, _dragOffset.Y + e.Y - _dragFrom.Y);
                Invalidate();
                return;
            }
            var t = TipAt(ToWorld(e.Location));
            if (t != _tipText)
            {
                _tipText = t;
                if (t == null) _tip.Hide(this);
                else _tip.Show(t, this, e.X + 16, e.Y + 16, 15000);
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            if (!Focused) Focus();   // sonst kommt das Mausrad nicht an
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _tipText = null;
            _tip.Hide(this);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            var n = NodeAt(ToWorld(e.Location));
            if (n == null || NodeActivated == null) return;
            X1Node x;
            _match.TryGetValue(n.Id ?? "", out x);
            NodeActivated(n, x);
        }

        private LogicNodeLayout NodeAt(PointF w)
        {
            if (_sheet == null) return null;
            return _sheet.Nodes.Where(n => !n.IsNote && !n.IsConverter).LastOrDefault(n => RectangleF.Inflate(NodeRect(n), 6, 0).Contains(w));
        }

        /// <summary>Anschluss oder Baustein unter der Maus (Bildschirmpunkt im Control) – für das Kontextmenü.</summary>
        public void HitTest(Point client, out LogicNodeLayout node, out X1Node live, out X1Port port)
        {
            port = null;
            live = null;
            var w = ToWorld(client);
            node = NodeAt(w);
            if (node == null) return;
            _match.TryGetValue(node.Id ?? "", out live);
            var r = NodeRect(node);
            var row = (int)Math.Round((w.Y - node.Y - LogicGeometry.FirstRow) / LogicGeometry.Row);
            if (w.Y < r.Y + LogicGeometry.Header - 6) return;
            var input = w.X < r.X + r.Width / 2;
            var names = input ? node.Inputs : node.Outputs;
            if (row >= 0 && row < names.Count) port = LiveMatch.Port(live, input, names[row]);
        }

        private string TipAt(PointF w)
        {
            var n = NodeAt(w);
            if (n == null) return null;
            X1Node x;
            _match.TryGetValue(n.Id ?? "", out x);
            var r = NodeRect(n);
            if (w.Y < r.Y + LogicGeometry.Header - 6)
                return n.Name + "\n" + n.Type + (x != null ? L.T("\nLetzte Ausführung: ", "\nLast run: ") + x.LastRun : _match.Count > 0 ? L.T("\n(kein Live-Baustein zugeordnet)", "\n(no live block assigned)") : "");
            var row = (int)Math.Round((w.Y - n.Y - LogicGeometry.FirstRow) / LogicGeometry.Row);
            var input = w.X < r.X + r.Width / 2;
            var names = input ? n.Inputs : n.Outputs;
            if (row < 0 || row >= names.Count) return null;
            var p = LiveMatch.Port(x, input, names[row]);
            var s = (input ? L.T("Eingang ", "Input ") : L.T("Ausgang ", "Output ")) + names[row];
            if (p != null)
            {
                s += L.T("\nWert: ", "\nValue: ") + p.Value;
                if (!string.IsNullOrEmpty(p.Connections)) s += L.T("\nVerbindung: ", "\nConnection: ") + p.Connections.Replace("\n", "\n                    ");
                var ch = ChangedAt != null ? ChangedAt(x, p) : null;
                if (ch.HasValue) s += L.T("\nGeändert: ", "\nChanged: ") + ch.Value.ToString("HH:mm:ss");
            }
            return s;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _tip.Dispose();
            base.Dispose(disposing);
        }
    }
}
