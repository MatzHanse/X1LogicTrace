using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace X1LogicTrace.Core
{
    public enum TraceKind { Bool, Number, Text }

    public struct TracePoint
    {
        public DateTime T;
        public string V;

        public TracePoint(DateTime t, string v) { T = t; V = v; }
    }

    /// <summary>Ein aufgezeichneter Anschluss (Blatt / Baustein / Anschluss).</summary>
    public sealed class TraceSeries
    {
        public string Key;
        public string Sheet;
        public string Node;
        public string Port;
        public bool IsInput;
        public readonly List<TracePoint> Points = new List<TracePoint>();

        public string Label { get { return Node + " · " + Port; } }

        /// <summary>Art der Spur: nur true/false → Bool; alles als Zahl lesbar → Number; sonst Text.</summary>
        public TraceKind Kind
        {
            get
            {
                var vals = Points.Select(p => p.V).Where(v => !string.IsNullOrEmpty(v) && v != "null").ToList();
                if (vals.Count == 0) return TraceKind.Bool;
                if (vals.All(v => v == "true" || v == "false")) return TraceKind.Bool;
                double d;
                if (vals.All(v => TraceStore.TryNumber(v, out d))) return TraceKind.Number;
                return TraceKind.Text;
            }
        }

        /// <summary>Wert zum Zeitpunkt t (letzter Stand davor), null = vor Aufzeichnungsbeginn.</summary>
        public string ValueAt(DateTime t)
        {
            // Punkte sind zeitlich sortiert → binäre Suche
            int lo = 0, hi = Points.Count - 1, best = -1;
            while (lo <= hi)
            {
                var mid = (lo + hi) / 2;
                if (Points[mid].T <= t) { best = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return best < 0 ? null : Points[best].V;
        }
    }

    /// <summary>
    /// Trace-Speicher: zeichnet bei jeder Abfrage nur die Wertänderungen ALLER Anschlüsse auf
    /// (so hat ein später hinzugefügtes Signal auch seine Vorgeschichte). Auflösung = Abfrageintervall –
    /// kürzere Impulse zwischen zwei Abfragen sieht man nicht (die X1-Seite liefert nur den aktuellen Stand).
    /// </summary>
    public sealed class TraceStore
    {
        private readonly Dictionary<string, TraceSeries> _series = new Dictionary<string, TraceSeries>();

        /// <summary>Höchstens so viele Punkte je Anschluss (älteste fallen weg).</summary>
        public int MaxPointsPerSeries = 20000;

        public DateTime? Started { get; private set; }
        public DateTime? LastSample { get; private set; }
        public int Samples { get; private set; }

        /// <summary>Lücken: Zeitpunkte, an denen die Abfrage unterbrochen war (Stopp/Fehler).</summary>
        public readonly List<KeyValuePair<DateTime, DateTime>> Gaps = new List<KeyValuePair<DateTime, DateTime>>();

        public IEnumerable<TraceSeries> All { get { return _series.Values; } }

        public TraceSeries Get(string key)
        {
            TraceSeries s;
            return key != null && _series.TryGetValue(key, out s) ? s : null;
        }

        public static string Key(X1Node n, int index, X1Port p) { return X1LogicDiff.PortKey(n, index, p); }

        /// <summary>
        /// Beim letzten <see cref="Record"/> umbenannte Spuren (alter → neuer Schlüssel): Nach einer Änderung der Logik im X1 werden die
        /// Bausteine eines Blatts neu durchnummeriert – die Spur wandert samt Verlauf zum Baustein mit gleichem Namen und Anschluss.
        /// </summary>
        public readonly Dictionary<string, string> Renamed = new Dictionary<string, string>();

        public void Record(X1LogicSnapshot snap)
        {
            var t = snap.FetchedAt;
            if (Started == null) Started = t;
            Samples++;
            Renamed.Clear();
            var seen = new HashSet<string>();
            var created = new List<TraceSeries>();
            foreach (var sh in snap.Sheets)
                for (int i = 0; i < sh.Nodes.Count; i++)
                {
                    var n = sh.Nodes[i];
                    foreach (var p in n.Ports)
                    {
                        var k = Key(n, i, p);
                        seen.Add(k);
                        TraceSeries s;
                        if (!_series.TryGetValue(k, out s))
                        {
                            s = new TraceSeries { Key = k, Sheet = sh.Name, Node = n.Name, Port = p.Name, IsInput = p.IsInput };
                            _series[k] = s;
                            if (Samples > 1) created.Add(s);
                        }
                        if (s.Points.Count > 0 && s.Points[s.Points.Count - 1].V == p.Value) continue;
                        s.Points.Add(new TracePoint(t, p.Value));
                        if (s.Points.Count > MaxPointsPerSeries) s.Points.RemoveRange(0, s.Points.Count - MaxPointsPerSeries);
                    }
                }
            if (created.Count > 0) Migrate(snap, seen, created);
            LastSample = t;
        }

        /// <summary>Spuren, deren Baustein nicht mehr unter seiner Nummer vorkommt, auf die neu angelegte Spur gleichen Namens übertragen.</summary>
        private void Migrate(X1LogicSnapshot snap, HashSet<string> seen, List<TraceSeries> created)
        {
            var sheets = new HashSet<string>(snap.Sheets.Select(s => s.Name));
            var orphans = _series.Values.Where(s => !seen.Contains(s.Key) && s.Sheet != null && sheets.Contains(s.Sheet) && s.Node != null).ToList();
            var free = new List<TraceSeries>(created);
            foreach (var old in orphans.OrderBy(o => IndexOf(o.Key)))
            {
                var cands = free.Where(c => c.Sheet == old.Sheet && c.Node == old.Node && c.Port == old.Port && c.IsInput == old.IsInput).ToList();
                if (cands.Count == 0) continue;
                var target = cands.OrderBy(c => Math.Abs(IndexOf(c.Key) - IndexOf(old.Key))).First();
                free.Remove(target);
                // alter Verlauf + neuer Punkt (gleicher Wert → nicht doppelt)
                var merged = new List<TracePoint>(old.Points);
                foreach (var p in target.Points)
                    if (merged.Count == 0 || merged[merged.Count - 1].V != p.V) merged.Add(p);
                target.Points.Clear();
                target.Points.AddRange(merged);
                if (target.Points.Count > MaxPointsPerSeries) target.Points.RemoveRange(0, target.Points.Count - MaxPointsPerSeries);
                _series.Remove(old.Key);
                Renamed[old.Key] = target.Key;
            }
        }

        /// <summary>
        /// Spur für einen (gemerkten) Schlüssel, dessen Baustein inzwischen eine andere Nummer hat: gleiches Blatt, gleicher Baustein-Name
        /// und Anschluss, nächstliegende Nummer; <paramref name="taken"/> wird übersprungen. Sonst null.
        /// </summary>
        public TraceSeries FindMoved(string key, ICollection<string> taken)
        {
            var p = (key ?? "").Split('\u001f');
            if (p.Length < 5) return null;
            var input = p[3] == "E";
            var idx = IndexOf(key);
            return _series.Values.Where(s => s.Key != key && s.Sheet == p[0] && s.Node == p[2] && s.Port == p[4] && s.IsInput == input && (taken == null || !taken.Contains(s.Key)))
                                 .OrderBy(s => Math.Abs(IndexOf(s.Key) - idx)).FirstOrDefault();
        }

        private static int IndexOf(string key)
        {
            var parts = (key ?? "").Split('\u001f');
            int i;
            return parts.Length > 1 && int.TryParse(parts[1], out i) ? i : 0;
        }

        /// <summary>Leere Spur anlegen (z. B. Gruppenadresse im Filter, die noch kein Telegramm hatte).</summary>
        public TraceSeries Ensure(string key, string group, string name, string port)
        {
            TraceSeries s;
            if (string.IsNullOrEmpty(key)) return null;
            if (!_series.TryGetValue(key, out s))
            {
                s = new TraceSeries { Key = key, Sheet = group, Node = name, Port = port };
                _series[key] = s;
            }
            return s;
        }

        /// <summary>
        /// Einzelner Wert (KNX-Telegramm): <paramref name="everyValue"/> = auch gleiche Werte als Punkt behalten
        /// (jedes Telegramm sichtbar, z. B. zyklisches Senden). Zeitlich nicht sortierte Werte werden einsortiert.
        /// </summary>
        public void Append(string key, string group, string name, string port, DateTime t, string value, bool everyValue)
        {
            if (string.IsNullOrEmpty(key)) return;
            if (Started == null || t < Started.Value) Started = t;
            TraceSeries s;
            if (!_series.TryGetValue(key, out s))
            {
                s = new TraceSeries { Key = key, Sheet = group, Node = name, Port = port };
                _series[key] = s;
            }
            if (!string.IsNullOrEmpty(port)) s.Port = port;
            if (!string.IsNullOrEmpty(group)) s.Sheet = group;
            var last = s.Points.Count > 0 ? s.Points[s.Points.Count - 1] : (TracePoint?)null;
            if (!everyValue && last.HasValue && last.Value.V == value) return;
            if (last.HasValue && t < last.Value.T)
            {
                var i = s.Points.FindIndex(p => p.T > t);
                s.Points.Insert(i < 0 ? s.Points.Count : i, new TracePoint(t, value));
            }
            else s.Points.Add(new TracePoint(t, value));
            if (s.Points.Count > MaxPointsPerSeries) s.Points.RemoveRange(0, s.Points.Count - MaxPointsPerSeries);
            if (!LastSample.HasValue || t > LastSample.Value) LastSample = t;
            Samples++;
        }

        /// <summary>Abfrage beendet/unterbrochen – bis zur nächsten Abfrage ist der Verlauf unbekannt.</summary>
        public void MarkGap(DateTime from)
        {
            if (Gaps.Count > 0 && Gaps[Gaps.Count - 1].Value == DateTime.MaxValue) return;
            Gaps.Add(new KeyValuePair<DateTime, DateTime>(from, DateTime.MaxValue));
        }

        /// <summary>Erste Abfrage nach einer Lücke schließt sie.</summary>
        public void CloseGap(DateTime at)
        {
            if (Gaps.Count == 0 || Gaps[Gaps.Count - 1].Value != DateTime.MaxValue) return;
            var g = Gaps[Gaps.Count - 1];
            Gaps[Gaps.Count - 1] = new KeyValuePair<DateTime, DateTime>(g.Key, at);
        }

        public void Clear()
        {
            _series.Clear();
            Gaps.Clear();
            Started = LastSample = null;
            Samples = 0;
        }

        public static bool TryNumber(string v, out double d)
        {
            d = 0;
            if (string.IsNullOrEmpty(v)) return false;
            if (v == "true") { d = 1; return true; }
            if (v == "false") { d = 0; return true; }
            return double.TryParse(v.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d);
        }

        /// <summary>CSV (Semikolon, deutsches Excel): je Änderung eine Zeile, Spalten = gewählte Signale (Stand zu diesem Zeitpunkt).</summary>
        public string ToCsv(IList<string> keys, DateTime? from = null, DateTime? to = null)
        {
            var series = keys.Select(Get).Where(s => s != null).ToList();
            var times = series.SelectMany(s => s.Points.Select(p => p.T))
                .Where(t => (!from.HasValue || t >= from.Value) && (!to.HasValue || t <= to.Value))
                .Distinct().OrderBy(t => t).ToList();
            var sb = new StringBuilder();
            // Deutsch: „;“ und Dezimalkomma (deutsches Excel), Englisch: „,“ und Dezimalpunkt
            var sep = L.En ? ',' : ';';
            sb.Append(L.T("Zeit", "Time"));
            foreach (var s in series) sb.Append(sep).Append(Csv(s.Sheet + " / " + s.Node + " / " + s.Port));
            sb.Append("\r\n");
            var de = L.Culture;
            foreach (var t in times)
            {
                sb.Append(t.ToString(L.DateTimeFormat, de));
                foreach (var s in series)
                {
                    var v = s.ValueAt(t) ?? "";
                    double d;
                    // Zahlen mit Komma, damit Excel sie als Zahl erkennt
                    if (v != "true" && v != "false" && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) v = d.ToString(de);
                    sb.Append(sep).Append(Csv(v));
                }
                sb.Append("\r\n");
            }
            return sb.ToString();
        }

        private static string Csv(string s)
        {
            if (s == null) return "";
            return s.IndexOfAny(new[] { ';', ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }
    }

    /// <summary>Ergebnis der Messlinien ① und ② für eine Spur.</summary>
    public sealed class TraceMeasurement
    {
        /// <summary>Wert an Linie ① bzw. ② (null = noch kein Wert).</summary>
        public string V1, V2;

        /// <summary>Zahlen: Wert ② − Wert ①; sonst null.</summary>
        public double? Delta;

        /// <summary>Wertwechsel zwischen den Linien (bei Bool: Flanken).</summary>
        public int Changes;

        /// <summary>Zahlen: kleinster/größter Wert zwischen den Linien.</summary>
        public double? Min, Max;
    }

    /// <summary>Messlinien im Trace (wie die Messcursor im TIA-Portal-Trace): Zeit- und Wertdifferenz.</summary>
    public static class TraceMeasure
    {
        public static TraceMeasurement Measure(TraceSeries s, DateTime t1, DateTime t2)
        {
            var m = new TraceMeasurement();
            if (s == null) return m;
            m.V1 = s.ValueAt(t1);
            m.V2 = s.ValueAt(t2);
            double a, b;
            if (TraceStore.TryNumber(m.V1, out a) && TraceStore.TryNumber(m.V2, out b) && s.Kind == TraceKind.Number) m.Delta = b - a;
            var lo = t1 <= t2 ? t1 : t2;
            var hi = t1 <= t2 ? t2 : t1;
            var start = s.ValueAt(lo);
            var prev = start;
            double d;
            if (s.Kind == TraceKind.Number && TraceStore.TryNumber(start, out d)) { m.Min = d; m.Max = d; }
            foreach (var p in s.Points)
            {
                if (p.T <= lo) continue;
                if (p.T > hi) break;
                if (p.V != prev) m.Changes++;
                prev = p.V;
                if (s.Kind == TraceKind.Number && TraceStore.TryNumber(p.V, out d))
                {
                    m.Min = m.Min.HasValue ? Math.Min(m.Min.Value, d) : d;
                    m.Max = m.Max.HasValue ? Math.Max(m.Max.Value, d) : d;
                }
            }
            return m;
        }

        /// <summary>Zeitdifferenz lesbar: „850 ms“, „12,345 s“, „3 min 12,3 s“, „1 h 02 min“.</summary>
        public static string Duration(TimeSpan d)
        {
            var de = L.Culture;
            var t = d.Duration();
            if (t.TotalSeconds < 1) return t.TotalMilliseconds.ToString("0", de) + " ms";
            if (t.TotalSeconds < 60) return t.TotalSeconds.ToString("0.000", de) + " s";
            if (t.TotalMinutes < 60) return (int)t.TotalMinutes + " min " + (t.TotalSeconds % 60).ToString("0.0", de) + " s";
            return (int)t.TotalHours + " h " + t.Minutes.ToString("00") + " min";
        }

        /// <summary>Zeitpunkt der nächsten Wertänderung einer der Spuren in ±tolerance um t (zum Einrasten), sonst null.</summary>
        public static DateTime? Snap(IEnumerable<TraceSeries> series, DateTime t, TimeSpan tolerance)
        {
            DateTime? best = null;
            var bestD = tolerance;
            foreach (var s in series)
            {
                if (s == null) continue;
                foreach (var p in s.Points)
                {
                    var dd = (p.T - t).Duration();
                    if (dd <= bestD) { bestD = dd; best = p.T; }
                    if (p.T > t + tolerance) break;
                }
            }
            return best;
        }
    }
}
