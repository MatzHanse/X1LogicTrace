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
    /// Trace wie im TIA Portal: Bool-Signale als Rechteckspur, Zahlen als Treppenkurve mit eigener Skalierung,
    /// Text als Spur mit Wertwechseln. Links die Legende mit Wert am Cursor. Mausrad = Zeitfenster zoomen,
    /// Ziehen = zurückblättern (Pause), <see cref="Live"/> = mitlaufen.
    /// Messlinien ① und ② (Doppelklick oder Rechtsklick, verschiebbar, rasten an Wertwechseln ein – Alt = frei):
    /// Δt oben im Diagramm, je Spur Werte an beiden Linien und Δ bzw. Anzahl Wechsel in der Legende.
    /// </summary>
    internal sealed class TraceView : Control
    {
        private const int LegendW = 250, AxisH = 22, BoolH = 30, NumH = 78, TextH = 30, Gap = 4;
        private static readonly Color[] Palette =
        {
            Color.FromArgb(0x2E, 0x9C, 0xF0), Color.FromArgb(0x3C, 0xC0, 0x5A), Color.FromArgb(0xF0, 0x9A, 0x2E), Color.FromArgb(0xD8, 0x5C, 0xD0),
            Color.FromArgb(0xE5, 0x4B, 0x4B), Color.FromArgb(0x2E, 0xC4, 0xC4), Color.FromArgb(0xC8, 0xC0, 0x3A), Color.FromArgb(0x9A, 0x7C, 0xF0)
        };

        private readonly List<Signal> _signals = new List<Signal>();
        private TraceStore _trace;
        private TimeSpan _window = TimeSpan.FromMinutes(5);
        private DateTime _end = DateTime.Now;
        private bool _live = true;
        private int? _cursorX;
        private Point _dragFrom;
        private DateTime _dragEnd;
        private bool _dragging;
        private int _scroll;
        private DateTime? _m1, _m2;
        private int _dragMeasure;   // 0 = keine, 1/2 = Messlinie wird gezogen
        private static readonly Color M1Color = Color.FromArgb(0x1F, 0xB5, 0xAD), M2Color = Color.FromArgb(0xB0, 0x5C, 0xE8);

        private sealed class Signal
        {
            public string Key;
            public Color Color;
        }

        /// <summary>Signale geändert (z. B. zum Merken im Projekt).</summary>
        public event EventHandler SignalsChanged;

        /// <summary>Live-Modus geändert (Knopf in der Werkzeugleiste).</summary>
        public event EventHandler LiveChanged;

        public TraceView()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            var menu = new ContextMenuStrip();
            menu.Opening += (s, e) => BuildMenu(menu, e);
            ContextMenuStrip = menu;
        }

        public TraceStore Trace { get { return _trace; } set { _trace = value; Invalidate(); } }

        /// <summary>Hinweis, solange keine Signale gewählt sind.</summary>
        public string EmptyText = L.T("Trace: Rechtsklick auf einen Anschluss im Logikblatt oder eine Zeile in der Tabelle → „Zum Trace hinzufügen“.\r\n", "Trace: right-click a port in the logic sheet or a row in the table → “Add to trace”.\r\n")
                                  + L.T("Aufgezeichnet wird ab „Beobachten“ jede Wertänderung aller Anschlüsse – auch später hinzugefügte Signale zeigen ihren Verlauf seit dem Start.", "From “Observe” on, every value change of all ports is recorded – signals added later also show their history since the start.");

        /// <summary>Jeden gespeicherten Wert als Punkt markieren.</summary>
        public bool ShowPoints { get; set; }

        /// <summary>Signale auf einmal ersetzen (z. B. „Trace folgt Filter“).</summary>
        public void SetSignals(IEnumerable<string> keys)
        {
            var list = keys.Where(k => !string.IsNullOrEmpty(k)).Distinct().ToList();
            if (list.SequenceEqual(_signals.Select(s => s.Key))) return;
            var old = _signals.ToDictionary(s => s.Key, s => s.Color);
            _signals.Clear();
            foreach (var k in list)
            {
                Color c;
                if (old.TryGetValue(k, out c) && !_signals.Any(s => s.Color == c)) _signals.Add(new Signal { Key = k, Color = c });
                else
                {
                    var used = new HashSet<Color>(_signals.Select(s => s.Color));
                    var p = Palette.FirstOrDefault(x => !used.Contains(x));
                    _signals.Add(new Signal { Key = k, Color = p.IsEmpty ? Palette[_signals.Count % Palette.Length] : p });
                }
            }
            Changed();
        }

        public IList<string> Keys { get { return _signals.Select(s => s.Key).ToList(); } }

        public int Count { get { return _signals.Count; } }

        public TimeSpan Window
        {
            get { return _window; }
            set { _window = value < TimeSpan.FromSeconds(10) ? TimeSpan.FromSeconds(10) : value; Invalidate(); }
        }

        public bool Live
        {
            get { return _live; }
            set
            {
                if (_live == value) return;
                _live = value;
                if (_live) _end = DateTime.Now;
                if (LiveChanged != null) LiveChanged(this, EventArgs.Empty);
                Invalidate();
            }
        }

        public bool Contains(string key) { return _signals.Any(s => s.Key == key); }

        /// <summary>Höhe, bei der alle Spuren ohne Scrollen hineinpassen (Spuren + Zeitachse).</summary>
        public int PreferredHeight { get { return TotalHeight() + AxisH + 4; } }

        public void Add(string key)
        {
            if (string.IsNullOrEmpty(key) || Contains(key)) return;
            var used = new HashSet<Color>(_signals.Select(s => s.Color));
            var c = Palette.FirstOrDefault(p => !used.Contains(p));
            if (c.IsEmpty) c = Palette[_signals.Count % Palette.Length];
            _signals.Add(new Signal { Key = key, Color = c });
            Changed();
        }

        /// <summary>Signal unter neuem Schlüssel weiterführen (Farbe und Position bleiben), z. B. nach neuer Nummerierung im X1.</summary>
        public void RenameSignal(string oldKey, string newKey)
        {
            if (oldKey == newKey || Contains(newKey)) return;
            var s = _signals.FirstOrDefault(x => x.Key == oldKey);
            if (s == null) return;
            s.Key = newKey;
            Changed();
        }

        public void Remove(string key)
        {
            _signals.RemoveAll(s => s.Key == key);
            Changed();
        }

        public void ClearSignals()
        {
            _signals.Clear();
            Changed();
        }

        private void Changed()
        {
            Invalidate();
            if (SignalsChanged != null) SignalsChanged(this, EventArgs.Empty);
        }

        /// <summary>Messlinie ① bzw. ② (null = nicht gesetzt).</summary>
        public DateTime? Measure1 { get { return _m1; } set { _m1 = value; Invalidate(); } }

        public DateTime? Measure2 { get { return _m2; } set { _m2 = value; Invalidate(); } }

        public void ClearMeasure()
        {
            _m1 = _m2 = null;
            Invalidate();
        }

        private bool Measuring { get { return _m1.HasValue && _m2.HasValue; } }

        /// <summary>Zeitpunkt unter der Maus – rastet an der nächsten Wertänderung einer angezeigten Spur ein (6 px), Alt = frei.</summary>
        private DateTime MeasureAt(int x)
        {
            var t = T(x);
            if ((ModifierKeys & System.Windows.Forms.Keys.Alt) != 0 || _trace == null) return t;
            var tol = TimeSpan.FromMilliseconds(6 / Plot.Width * Span.TotalMilliseconds);
            var snap = TraceMeasure.Snap(_signals.Select(sg => _trace.Get(sg.Key)), t, tol);
            return snap ?? t;
        }

        /// <summary>Messlinie in der Nähe von x (±5 px): 1, 2 oder 0.</summary>
        private int MeasureNear(int x)
        {
            if (_m2.HasValue && Math.Abs(X(_m2.Value) - x) <= 5) return 2;
            if (_m1.HasValue && Math.Abs(X(_m1.Value) - x) <= 5) return 1;
            return 0;
        }

        /// <summary>Bei Live: Zeitachse auf „jetzt“ nachziehen (vom Abfrage-Takt bzw. Timer aufgerufen).</summary>
        public void Tick()
        {
            if (!_live) return;
            _end = DateTime.Now;
            Invalidate();
        }

        /// <summary>
        /// Angezeigte Zeitspanne: das eingestellte Fenster – im Live-Modus kurz nach dem Start aber nur so breit wie die Aufzeichnung
        /// (mind. 6 s, wächst mit), damit nicht erst eine große schraffierte Fläche „vor Aufzeichnungsbeginn“ zu sehen ist.
        /// </summary>
        private TimeSpan Span
        {
            get
            {
                if (!_live || _trace == null || !_trace.Started.HasValue) return _window;
                var run = _end - _trace.Started.Value;
                var grow = TimeSpan.FromMilliseconds(run.TotalMilliseconds * 1.05 + 1000);
                if (grow < TimeSpan.FromSeconds(6)) grow = TimeSpan.FromSeconds(6);
                return grow < _window ? grow : _window;
            }
        }

        private DateTime Start { get { return _end - Span; } }

        private RectangleF Plot { get { return new RectangleF(LegendW, 0, Math.Max(10, Width - LegendW - 8), Math.Max(10, Height - AxisH)); } }

        private float X(DateTime t)
        {
            var p = Plot;
            return p.Left + (float)((t - Start).TotalMilliseconds / Span.TotalMilliseconds) * p.Width;
        }

        private DateTime T(float x)
        {
            var p = Plot;
            return Start + TimeSpan.FromMilliseconds((x - p.Left) / p.Width * Span.TotalMilliseconds);
        }

        private int LaneHeight(TraceSeries s)
        {
            var k = s == null ? TraceKind.Bool : s.Kind;
            return k == TraceKind.Number ? NumH : k == TraceKind.Text ? TextH : BoolH;
        }

        // ------------------------------------------------------------ Zeichnen

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Pal.MapBack);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var plot = Plot;
            using (var b = new SolidBrush(Pal.CardBack)) g.FillRectangle(b, 0, 0, LegendW - 6, Height);
            if (_signals.Count == 0)
            {
                TextRenderer.DrawText(g, EmptyText,
                    Pal.Font, new Rectangle(LegendW, 0, Width - LegendW - 10, Height), Pal.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.HorizontalCenter);
                return;
            }
            DrawTimeGrid(g, plot);
            var cursorT = _cursorX.HasValue ? T(_cursorX.Value) : (DateTime?)null;
            var y = (float)Gap - _scroll;
            foreach (var sig in _signals)
            {
                var s = _trace != null ? _trace.Get(sig.Key) : null;
                var h = LaneHeight(s);
                var lane = new RectangleF(plot.Left, y, plot.Width, h);
                if (lane.Bottom > 0 && lane.Top < plot.Bottom)
                {
                    using (var lb = new SolidBrush(Color.FromArgb(14, sig.Color))) g.FillRectangle(lb, lane);
                    DrawLegend(g, sig, s, new RectangleF(4, y, LegendW - 14, h), cursorT);
                    g.SetClip(new RectangleF(plot.Left, 0, plot.Width, plot.Bottom));
                    if (s != null) DrawLane(g, sig, s, lane);
                    g.ResetClip();
                }
                y += h + Gap;
            }
            DrawGaps(g, plot);
            DrawMeasure(g, plot);
            if (_cursorX.HasValue && _cursorX.Value >= plot.Left && _dragMeasure == 0 && MeasureNear(_cursorX.Value) == 0)
                using (var p = new Pen(Pal.Warn, 1f) { DashStyle = DashStyle.Dash })
                {
                    g.DrawLine(p, _cursorX.Value, 0, _cursorX.Value, plot.Bottom);
                    var label = cursorT.Value.ToString("HH:mm:ss");
                    var w = TextRenderer.MeasureText(label, Pal.Small).Width + 8;
                    var r = new Rectangle(Math.Min(_cursorX.Value - w / 2, Width - w - 2), (int)plot.Bottom + 3, w, 16);
                    using (var b = new SolidBrush(Pal.Warn)) g.FillRectangle(b, r);
                    TextRenderer.DrawText(g, label, Pal.Small, r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
            if (!_live)
                TextRenderer.DrawText(g, L.T("⏸ angehalten – „Live“ läuft wieder mit", "⏸ paused – “Live” follows again"), Pal.Small, new Rectangle((int)plot.Left + 6, (int)plot.Bottom - 18, 300, 16), Pal.Warn, TextFormatFlags.Left);
        }

        private void DrawTimeGrid(Graphics g, RectangleF plot)
        {
            var steps = new[] { 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200, 21600 };
            var target = Span.TotalSeconds / Math.Max(2, plot.Width / 110);
            var step = steps.FirstOrDefault(s => s >= target);
            if (step == 0) step = 43200;
            var t0 = new DateTime(Start.Ticks - Start.Ticks % TimeSpan.FromSeconds(step).Ticks);
            using (var pen = new Pen(Pal.MapDots, 1f))
            using (var axis = new Pen(Pal.Border, 1f))
            {
                g.DrawLine(axis, plot.Left, plot.Bottom, plot.Right, plot.Bottom);
                for (var t = t0; t <= _end; t = t.AddSeconds(step))
                {
                    var x = X(t);
                    if (x < plot.Left) continue;
                    g.DrawLine(pen, x, 0, x, plot.Bottom);
                    var label = step >= 60 ? t.ToString("HH:mm") : t.ToString("HH:mm:ss");
                    TextRenderer.DrawText(g, label, Pal.Small, new Point((int)x - 22, (int)plot.Bottom + 4), Pal.Muted);
                }
            }
        }

        private void DrawGaps(Graphics g, RectangleF plot)
        {
            if (_trace == null) return;
            using (var hatch = new HatchBrush(HatchStyle.BackwardDiagonal, Color.FromArgb(70, Pal.Muted), Color.Transparent))
            {
                foreach (var gap in _trace.Gaps)
                {
                    var x0 = Math.Max(plot.Left, X(gap.Key));
                    var x1 = Math.Min(plot.Right, X(gap.Value == DateTime.MaxValue ? _end : gap.Value));
                    if (x1 > x0) g.FillRectangle(hatch, x0, 0, x1 - x0, plot.Bottom);
                }
                // vor dem Aufzeichnungsbeginn
                if (_trace.Started.HasValue)
                {
                    var xs = Math.Min(plot.Right, X(_trace.Started.Value));
                    if (xs > plot.Left) g.FillRectangle(hatch, plot.Left, 0, xs - plot.Left, plot.Bottom);
                }
            }
        }

        private void DrawLegend(Graphics g, Signal sig, TraceSeries s, RectangleF r, DateTime? at)
        {
            using (var b = new SolidBrush(sig.Color)) g.FillRectangle(b, r.X, r.Y + 3, 4, r.Height - 6);
            var name = s != null ? s.Label : sig.Key.Replace("\u001f", " / ");
            var sheet = s != null ? s.Sheet : "";
            var value = s == null ? "" : at.HasValue ? s.ValueAt(at.Value) ?? "–" : s.Points.Count > 0 ? s.Points[s.Points.Count - 1].V : "–";
            value = Fmt(value);
            Color valueColor = at.HasValue ? Pal.Warn : sig.Color;
            if (Measuring && s != null)
            {
                // Messung: zweite Zeile „① Wert → ② Wert“, rechts Δ bzw. Anzahl Wechsel
                var m = TraceMeasure.Measure(s, _m1.Value, _m2.Value);
                sheet = "① " + Short(Fmt(m.V1), 9) + "  →  ② " + Short(Fmt(m.V2), 9) + (m.Min.HasValue && (m.Min != Math.Min(Val(m.V1), Val(m.V2)) || m.Max != Math.Max(Val(m.V1), Val(m.V2)))
                        ? "   (min " + Num(m.Min.Value) + " · max " + Num(m.Max.Value) + ")" : "");
                value = m.Delta.HasValue ? "Δ " + (m.Delta.Value >= 0 ? "+" : "") + Num(m.Delta.Value)
                      : s.Kind == TraceKind.Bool ? m.Changes + (m.Changes == 1 ? L.T(" Flanke", " edge") : L.T(" Flanken", " edges")) : m.Changes + L.T(" Wechs.", " chg.");
                valueColor = M2Color;
            }
            using (var f = new Font(Pal.Font, FontStyle.Bold))
                TextRenderer.DrawText(g, name, f, new Rectangle((int)r.X + 9, (int)r.Y + 1, (int)r.Width - 70, 16), Pal.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, sheet, Pal.Small, new Rectangle((int)r.X + 9, (int)r.Y + 15, (int)r.Width - (Measuring ? 9 : 70), 14), Measuring ? Pal.Text : Pal.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            using (var f = new Font(Pal.Font, FontStyle.Bold))
                TextRenderer.DrawText(g, Short(value, 12), f, new Rectangle((int)r.Right - 76, (int)r.Y + 1, 76, 16), valueColor, TextFormatFlags.Right | TextFormatFlags.NoPrefix);
        }

        private void DrawLane(Graphics g, Signal sig, TraceSeries s, RectangleF lane)
        {
            var kind = s.Kind;
            var pts = s.Points;
            if (pts.Count == 0) return;
            var endT = _trace != null && _trace.LastSample.HasValue && _live ? (_trace.LastSample.Value > _end ? _end : _trace.LastSample.Value) : _end;
            if (_trace != null && _trace.LastSample.HasValue && _trace.LastSample.Value < endT) endT = _trace.LastSample.Value;
            using (var pen = new Pen(sig.Color, 1.8f) { LineJoin = LineJoin.Miter })
            {
                if (kind == TraceKind.Bool)
                {
                    var hi = lane.Top + 6;
                    var lo = lane.Bottom - 6;
                    var path = new List<PointF>();
                    for (int i = 0; i < pts.Count; i++)
                    {
                        var t0 = pts[i].T;
                        var t1 = i + 1 < pts.Count ? pts[i + 1].T : endT;
                        if (t1 < Start) continue;
                        var yv = pts[i].V == "true" ? hi : lo;
                        var x0 = Math.Max(lane.Left - 2, X(t0));
                        var x1 = Math.Min(lane.Right + 2, X(t1));
                        if (path.Count > 0) path.Add(new PointF(x0, path[path.Count - 1].Y));
                        path.Add(new PointF(x0, yv));
                        path.Add(new PointF(x1, yv));
                        if (pts[i].V == "true")
                            using (var fill = new SolidBrush(Color.FromArgb(50, sig.Color))) g.FillRectangle(fill, x0, hi, Math.Max(0, x1 - x0), lo - hi);
                        if (t1 > _end) break;
                    }
                    if (path.Count > 1) g.DrawLines(pen, path.ToArray());
                    if (ShowPoints) Dots(g, sig, pts, lane, p => p.V == "true" ? hi : lo);
                    TextRenderer.DrawText(g, "1", Pal.Small, new Point((int)lane.Left + 2, (int)hi - 6), Pal.Muted);
                    TextRenderer.DrawText(g, "0", Pal.Small, new Point((int)lane.Left + 2, (int)lo - 9), Pal.Muted);
                }
                else if (kind == TraceKind.Number)
                {
                    double min = double.MaxValue, max = double.MinValue, d;
                    foreach (var p in pts)
                        if (TraceStore.TryNumber(p.V, out d)) { min = Math.Min(min, d); max = Math.Max(max, d); }
                    if (min == double.MaxValue) return;
                    if (max - min < 1e-9) { min -= 1; max += 1; }
                    var pad = (max - min) * 0.08;
                    min -= pad; max += pad;
                    Func<double, float> yOf = v => (float)(lane.Bottom - 4 - (v - min) / (max - min) * (lane.Height - 8));
                    var path = new List<PointF>();
                    for (int i = 0; i < pts.Count; i++)
                    {
                        if (!TraceStore.TryNumber(pts[i].V, out d)) continue;
                        var t1 = i + 1 < pts.Count ? pts[i + 1].T : endT;
                        if (t1 < Start) continue;
                        var x0 = Math.Max(lane.Left - 2, X(pts[i].T));
                        var x1 = Math.Min(lane.Right + 2, X(t1));
                        var yv = yOf(d);
                        if (path.Count > 0) path.Add(new PointF(x0, path[path.Count - 1].Y));   // Treppe: Wert gilt bis zur nächsten Änderung
                        path.Add(new PointF(x0, yv));
                        path.Add(new PointF(x1, yv));
                        if (t1 > _end) break;
                    }
                    if (path.Count > 1) g.DrawLines(pen, path.ToArray());
                    if (ShowPoints) Dots(g, sig, pts, lane, p => { double v; return X1TraceNum(p.V, out v) ? yOf(v) : float.NaN; });
                    TextRenderer.DrawText(g, Num(max - pad), Pal.Small, new Point((int)lane.Left + 2, (int)lane.Top + 1), Pal.Muted);
                    TextRenderer.DrawText(g, Num(min + pad), Pal.Small, new Point((int)lane.Left + 2, (int)lane.Bottom - 14), Pal.Muted);
                }
                else
                {
                    // Text: Balken je Wert mit Wechselmarken
                    for (int i = 0; i < pts.Count; i++)
                    {
                        var t1 = i + 1 < pts.Count ? pts[i + 1].T : endT;
                        if (t1 < Start) continue;
                        var x0 = Math.Max(lane.Left, X(pts[i].T));
                        var x1 = Math.Min(lane.Right, X(t1));
                        var r = new RectangleF(x0, lane.Top + 6, Math.Max(1, x1 - x0), lane.Height - 12);
                        using (var b = new SolidBrush(Color.FromArgb(i % 2 == 0 ? 60 : 35, sig.Color))) g.FillRectangle(b, r);
                        g.DrawLine(pen, x0, lane.Top + 4, x0, lane.Bottom - 4);
                        if (r.Width > 30)
                            TextRenderer.DrawText(g, pts[i].V, Pal.Small, Rectangle.Round(r), Pal.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                        if (t1 > _end) break;
                    }
                }
            }
        }

        /// <summary>Zahlen deutsch formatieren (Komma), sonst unverändert.</summary>
        private static string Fmt(string v) { double d; return v != null && v != "true" && v != "false" && TraceStore.TryNumber(v, out d) ? Num(d) : v; }

        private static double Val(string v) { double d; return TraceStore.TryNumber(v, out d) ? d : double.NaN; }

        private void DrawMeasure(Graphics g, RectangleF plot)
        {
            if (!_m1.HasValue && !_m2.HasValue) return;
            var lines = new[] { Tuple.Create(_m1, M1Color, "①"), Tuple.Create(_m2, M2Color, "②") };
            foreach (var l in lines)
            {
                if (!l.Item1.HasValue) continue;
                var x = X(l.Item1.Value);
                if (x < plot.Left || x > plot.Right) continue;
                using (var p = new Pen(l.Item2, 1.6f)) g.DrawLine(p, x, 0, x, plot.Bottom);
                var label = l.Item3 + " " + l.Item1.Value.ToString("HH:mm:ss.fff");
                var w = TextRenderer.MeasureText(label, Pal.Small).Width + 8;
                var r = new Rectangle((int)Math.Max(plot.Left, Math.Min(x - w / 2, Width - w - 2)), (int)plot.Bottom + 3, w, 16);
                using (var b = new SolidBrush(l.Item2)) g.FillRectangle(b, r);
                TextRenderer.DrawText(g, label, Pal.Small, r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            if (!Measuring) return;
            // Δt-Pfeil oben zwischen den Linien
            var x1 = Math.Max(plot.Left, Math.Min(plot.Right, X(_m1.Value)));
            var x2 = Math.Max(plot.Left, Math.Min(plot.Right, X(_m2.Value)));
            var text = "Δt = " + TraceMeasure.Duration(_m2.Value - _m1.Value) + (_m2.Value < _m1.Value ? L.T(" (② vor ①)", " (② before ①)") : "");
            var tw = TextRenderer.MeasureText(text, Pal.Font).Width + 12;
            var lo = Math.Min(x1, x2);
            var hi = Math.Max(x1, x2);
            const float y = 10;
            using (var p = new Pen(M2Color, 1.2f) { CustomStartCap = new AdjustableArrowCap(3, 4), CustomEndCap = new AdjustableArrowCap(3, 4) })
                if (hi - lo > 10) g.DrawLine(p, lo + 1, y, hi - 1, y);
            var cx = (lo + hi) / 2;
            var box = new Rectangle((int)Math.Max(plot.Left + 2, Math.Min(plot.Right - tw - 2, cx - tw / 2f)), (int)y + 4, tw, 20);
            using (var b = new SolidBrush(Pal.CardBack)) g.FillRectangle(b, box);
            using (var p = new Pen(M2Color)) g.DrawRectangle(p, box);
            using (var f = new Font(Pal.Font, FontStyle.Bold))
                TextRenderer.DrawText(g, text, f, box, Pal.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        private static bool X1TraceNum(string v, out double d) { return TraceStore.TryNumber(v, out d); }

        /// <summary>Punkt je gespeichertem Wert im sichtbaren Bereich – nur, wenn sie nicht zu dicht liegen.</summary>
        private void Dots(Graphics g, Signal sig, List<TracePoint> pts, RectangleF lane, Func<TracePoint, float> y)
        {
            var visible = pts.Where(p => p.T >= Start && p.T <= _end).ToList();
            if (visible.Count == 0 || visible.Count > lane.Width / 4) return;
            using (var b = new SolidBrush(sig.Color))
                foreach (var p in visible)
                {
                    var yy = y(p);
                    if (float.IsNaN(yy)) continue;
                    g.FillEllipse(b, X(p.T) - 2.5f, yy - 2.5f, 5, 5);
                }
        }

        private static string Num(double v)
        {
            return Math.Abs(v) >= 1000 ? v.ToString("0", L.Culture) : v.ToString("0.##", L.Culture);
        }

        private static string Short(string s, int n)
        {
            if (string.IsNullOrEmpty(s)) return "–";
            return s.Length > n ? s.Substring(0, n - 1) + "…" : s;
        }

        // ------------------------------------------------------------ Maus

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (e.X < LegendW || ModifierKeys == System.Windows.Forms.Keys.Shift)
            {
                // Spuren blättern
                _scroll = Math.Max(0, Math.Min(Math.Max(0, TotalHeight() - (Height - AxisH)), _scroll - Math.Sign(e.Delta) * 40));
                Invalidate();
                return;
            }
            // Zeitfenster um die Mausposition zoomen
            var at = T(e.X);
            var factor = e.Delta > 0 ? 1 / 1.4 : 1.4;
            var newWin = TimeSpan.FromMilliseconds(Math.Max(10000, Math.Min(TimeSpan.FromHours(24).TotalMilliseconds, Span.TotalMilliseconds * factor)));
            var frac = (at - Start).TotalMilliseconds / Span.TotalMilliseconds;
            _window = newWin;
            if (!_live) _end = at + TimeSpan.FromMilliseconds((1 - frac) * _window.TotalMilliseconds);
            Invalidate();
        }

        private int TotalHeight()
        {
            return _signals.Sum(s => LaneHeight(_trace != null ? _trace.Get(s.Key) : null) + Gap) + Gap;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            if (!Focused) Focus();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || e.X < LegendW) return;
            _dragMeasure = MeasureNear(e.X);
            if (_dragMeasure != 0) return;
            _dragging = true;
            _dragFrom = e.Location;
            _dragEnd = _end;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _dragging = false;
            _dragMeasure = 0;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragMeasure != 0)
            {
                var t = MeasureAt(Math.Max((int)Plot.Left, Math.Min((int)Plot.Right, e.X)));
                if (_dragMeasure == 1) _m1 = t; else _m2 = t;
            }
            Cursor = _dragMeasure != 0 || (e.X >= LegendW && MeasureNear(e.X) != 0) ? Cursors.SizeWE : Cursors.Default;
            if (_dragging && Math.Abs(e.X - _dragFrom.X) > 3)
            {
                Live = false;
                var ms = (e.X - _dragFrom.X) / Plot.Width * Span.TotalMilliseconds;
                _end = _dragEnd - TimeSpan.FromMilliseconds(ms);
                if (_end > DateTime.Now) _end = DateTime.Now;
            }
            _cursorX = e.X >= LegendW ? e.X : (int?)null;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _cursorX = null;
            Invalidate();
        }

        /// <summary>Doppelklick: Messlinie setzen – erst ①, dann ②, danach die nähere der beiden versetzen.</summary>
        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left || e.X < LegendW || e.Y > Plot.Bottom) return;
            var t = MeasureAt(e.X);
            if (!_m1.HasValue) _m1 = t;
            else if (!_m2.HasValue) _m2 = t;
            else if (Math.Abs(X(_m1.Value) - e.X) <= Math.Abs(X(_m2.Value) - e.X)) _m1 = t;
            else _m2 = t;
            Invalidate();
        }

        protected override bool IsInputKey(System.Windows.Forms.Keys keyData)
        {
            return keyData == System.Windows.Forms.Keys.Escape || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == System.Windows.Forms.Keys.Escape && (_m1.HasValue || _m2.HasValue)) { ClearMeasure(); e.Handled = true; }
        }

        private string SignalAt(int y)
        {
            var top = Gap - _scroll;
            foreach (var sig in _signals)
            {
                var h = LaneHeight(_trace != null ? _trace.Get(sig.Key) : null);
                if (y >= top && y < top + h + Gap) return sig.Key;
                top += h + Gap;
            }
            return null;
        }

        private void BuildMenu(ContextMenuStrip menu, System.ComponentModel.CancelEventArgs e)
        {
            menu.Items.Clear();
            var p = PointToClient(Cursor.Position);
            var key = SignalAt(p.Y);
            if (key != null)
            {
                var s = _trace != null ? _trace.Get(key) : null;
                var rm = new ToolStripMenuItem(L.T("„", "Remove “") + (s != null ? s.Label : "Signal") + L.T("“ entfernen", "”"));
                rm.Click += (o, a) => Remove(key);
                menu.Items.Add(rm);
                var up = new ToolStripMenuItem(L.T("nach oben", "move up"));
                up.Click += (o, a) => MoveSignal(key, -1);
                var down = new ToolStripMenuItem(L.T("nach unten", "move down"));
                down.Click += (o, a) => MoveSignal(key, 1);
                menu.Items.Add(up);
                menu.Items.Add(down);
                menu.Items.Add(new ToolStripSeparator());
            }
            if (p.X >= LegendW)
            {
                var at = MeasureAt(p.X);
                var m1 = new ToolStripMenuItem(L.T("Messlinie ① hier setzen", "Set cursor ① here"));
                m1.Click += (o, a) => Measure1 = at;
                var m2 = new ToolStripMenuItem(L.T("Messlinie ② hier setzen", "Set cursor ② here"));
                m2.Click += (o, a) => Measure2 = at;
                menu.Items.Add(m1);
                menu.Items.Add(m2);
            }
            if (_m1.HasValue || _m2.HasValue)
            {
                var clr = new ToolStripMenuItem(L.T("Messlinien entfernen (Esc)", "Remove cursors (Esc)"));
                clr.Click += (o, a) => ClearMeasure();
                menu.Items.Add(clr);
            }
            if (p.X >= LegendW || _m1.HasValue || _m2.HasValue) menu.Items.Add(new ToolStripSeparator());
            var all = new ToolStripMenuItem(L.T("Alle Signale entfernen", "Remove all signals")) { Enabled = _signals.Count > 0 };
            all.Click += (o, a) => ClearSignals();
            menu.Items.Add(all);
            e.Cancel = false;
        }

        private void MoveSignal(string key, int dir)
        {
            var i = _signals.FindIndex(s => s.Key == key);
            var j = i + dir;
            if (i < 0 || j < 0 || j >= _signals.Count) return;
            var tmp = _signals[i];
            _signals[i] = _signals[j];
            _signals[j] = tmp;
            Changed();
        }
    }
}
