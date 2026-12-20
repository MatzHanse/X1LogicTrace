using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace X1LogicTrace.Core
{
    /// <summary>
    /// Ordnet ein Logikblatt ohne GPA-Projekt automatisch an – nur aus dem, was der X1 meldet:
    /// Bausteine mit ihren Anschlüssen und je Anschluss die Gegenstelle („Und-Gatter - Input1“).
    /// Spalten von links nach rechts in Signalrichtung (Quellen links, Datenpunkt-Aktionen rechts),
    /// innerhalb der Spalte nach den Vorgängern sortiert, rechtwinklige Linien mit eigener Bahn je Verbindung.
    /// </summary>
    public static class AutoLayout
    {
        public const double ColumnGap = 150, NodeGap = 28;

        public sealed class Edge
        {
            public int From, To;
            public string FromPort, ToPort;
        }

        /// <summary>Verbindungen aus den Texten der X1-Seite ermitteln (Ausgang → Eingang).</summary>
        public static List<Edge> Edges(X1Sheet sheet)
        {
            var nodes = sheet.Nodes;
            var byName = new Dictionary<string, List<int>>();
            for (int i = 0; i < nodes.Count; i++)
            {
                List<int> l;
                var k = LiveMatch.Norm(nodes[i].Name);
                if (!byName.TryGetValue(k, out l)) byName[k] = l = new List<int>();
                l.Add(i);
            }
            var edges = new List<Edge>();
            var seen = new HashSet<string>();
            for (int i = 0; i < nodes.Count; i++)
                foreach (var p in nodes[i].Ports.Where(p => !p.IsInput))
                    foreach (var line in Lines(p.Connections))
                    {
                        string name, port;
                        if (!Split(line, out name, out port)) continue;
                        var target = Resolve(nodes, byName, name, port, true, i, p.Name);
                        if (target < 0) continue;
                        var key = i + "|" + p.Name + "|" + target + "|" + port;
                        if (seen.Add(key)) edges.Add(new Edge { From = i, FromPort = p.Name, To = target, ToPort = port });
                    }
            // Eingänge, deren Quelle keinen Ausgang mit Rückverweis hat (sollte selten sein)
            for (int i = 0; i < nodes.Count; i++)
                foreach (var p in nodes[i].Ports.Where(p => p.IsInput))
                    foreach (var line in Lines(p.Connections))
                    {
                        string name, port;
                        if (!Split(line, out name, out port)) continue;
                        var src = Resolve(nodes, byName, name, port, false, i, p.Name);
                        if (src < 0) continue;
                        var key = src + "|" + port + "|" + i + "|" + p.Name;
                        if (seen.Add(key)) edges.Add(new Edge { From = src, FromPort = port, To = i, ToPort = p.Name });
                    }
            return edges;
        }

        private static IEnumerable<string> Lines(string s)
        {
            return (s ?? "").Split('\n').Select(LiveMatch.Norm).Where(x => x.Length > 0);
        }

        /// <summary>„Name - Anschluss“ – der Name kann selbst „ - “ enthalten, der Anschluss nicht.</summary>
        public static bool Split(string line, out string name, out string port)
        {
            var i = line.LastIndexOf(" - ", StringComparison.Ordinal);
            name = i > 0 ? line.Substring(0, i) : null;
            port = i > 0 ? line.Substring(i + 3) : null;
            return i > 0;
        }

        /// <summary>
        /// Gegenstelle finden. Bei gleichnamigen Bausteinen zählt zuerst der Rückverweis („… - Output“ zeigt auf uns),
        /// dann die Nähe in der X1-Reihenfolge; nur bei Gleichstand gehört der k-te zum k-ten.
        /// </summary>
        private static int Resolve(List<X1Node> nodes, Dictionary<string, List<int>> byName, string name, string port, bool targetIsInput, int self, string selfPort)
        {
            List<int> cand;
            if (!byName.TryGetValue(LiveMatch.Norm(name), out cand)) return -1;
            var back = LiveMatch.Norm(nodes[self].Name) + " - " + selfPort;
            var withPort = cand.Where(c => nodes[c].Ports.Any(x => x.IsInput == targetIsInput && x.Name == port)).ToList();
            var withBack = withPort.Where(c => Lines(nodes[c].Ports.First(x => x.IsInput == targetIsInput && x.Name == port).Connections).Contains(back)).ToList();
            var pool = withBack.Count > 0 ? withBack : withPort.Count > 0 ? withPort : cand;
            if (pool.Count == 1) return pool[0];
            List<int> same;
            byName.TryGetValue(LiveMatch.Norm(nodes[self].Name), out same);
            var rank = same != null ? same.IndexOf(self) : 0;
            Func<int> kth = () => pool[Math.Max(0, Math.Min(pool.Count - 1, rank * pool.Count / Math.Max(1, same != null ? same.Count : 1)))];
            // Liste nach Bausteinart gruppiert (alle gleichnamigen jeweils am Stück): k-ter zum k-ten
            if (same != null && same.Count > 1 && Block(same) && Block(pool)) return kth();
            // sonst listet der X1 die Bausteine einer Kette am Stück (wie bei dir): der nächstgelegene gleichnamige gehört dazu
            var best = pool.Min(c => Math.Abs(c - self));
            var near = pool.Where(c => Math.Abs(c - self) == best).ToList();
            return near.Count == 1 ? near[0] : kth();
        }

        private static bool Block(List<int> idx)
        {
            return idx.Count > 0 && idx.Max() - idx.Min() == idx.Count - 1;
        }

        public static LogicSheetLayout Build(X1Sheet sheet)
        {
            var nodes = sheet.Nodes;
            var layout = new LogicSheetLayout { Id = "auto:" + sheet.Name, Name = sheet.Name, Active = true };
            var keep = Enumerable.Range(0, nodes.Count).Where(i => nodes[i].ShortType != "NoteNode").ToList();
            var edges = Edges(sheet).Where(e => keep.Contains(e.From) && keep.Contains(e.To) && e.From != e.To).ToList();

            // Spalte = längster Weg von einer Quelle (Rückkopplungen werden nach n Runden abgeschnitten)
            var col = keep.ToDictionary(i => i, i => 0);
            for (int round = 0; round < keep.Count; round++)
            {
                var changed = false;
                foreach (var e in edges)
                    if (col[e.To] < col[e.From] + 1 && col[e.From] + 1 < keep.Count) { col[e.To] = col[e.From] + 1; changed = true; }
                if (!changed) break;
            }
            // Datenpunkt-Aktionen ohne bekannte Quelle (X1 nennt die Verbindung nicht) ganz nach rechts;
            // mit Quelle bleiben sie direkt dahinter (wie im GPA) – sonst laufen lange Linien quer durch andere Bausteine
            var max = col.Count == 0 ? 0 : col.Values.Max();
            foreach (var i in keep)
                if (nodes[i].ShortType == "DatapointAction" && !edges.Any(e => e.From == i) && !edges.Any(e => e.To == i)) col[i] = Math.Max(col[i], max);
            // Quellen direkt vor ihr erstes Ziel ziehen (sonst lange Linien von ganz links)
            foreach (var i in keep.Where(i => !edges.Any(e => e.To == i)))
            {
                var targets = edges.Where(e => e.From == i).Select(e => col[e.To]).ToList();
                if (targets.Count > 0) col[i] = Math.Max(0, targets.Min() - 1);
            }

            // Reihenfolge in der Spalte: zuerst wie auf dem X1, dann nach dem Mittel der Nachbarn (zwei Durchgänge)
            var columns = keep.GroupBy(i => col[i]).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.OrderBy(i => i).ToList());
            var pos = new Dictionary<int, double>();
            Action number = () => { foreach (var c in columns.Values) for (int k = 0; k < c.Count; k++) pos[c[k]] = k; };
            number();
            for (int sweep = 0; sweep < 4; sweep++)
            {
                var forward = sweep % 2 == 0;
                foreach (var key in forward ? columns.Keys.OrderBy(k => k) : columns.Keys.OrderByDescending(k => k))
                {
                    var list = columns[key];
                    var bary = list.ToDictionary(i => i, i =>
                    {
                        var nb = (forward ? edges.Where(e => e.To == i).Select(e => e.From) : edges.Where(e => e.From == i).Select(e => e.To)).Where(pos.ContainsKey).ToList();
                        return nb.Count == 0 ? pos[i] : nb.Average(n => pos[n]);
                    });
                    columns[key] = list.OrderBy(i => bary[i]).ThenBy(i => i).ToList();
                    for (int k = 0; k < columns[key].Count; k++) pos[columns[key][k]] = k;
                }
            }

            // Positionen
            var width = LogicGeometry.OutX - LogicGeometry.InX + 26;
            var byIndex = new Dictionary<int, LogicNodeLayout>();
            foreach (var c in columns)
            {
                double y = 0;
                foreach (var i in c.Value)
                {
                    var x = nodes[i];
                    var n = new LogicNodeLayout { Id = "n" + i, Name = x.Name, Type = x.Type, X = c.Key * (width + ColumnGap), Y = y };
                    n.Inputs.AddRange(x.Ports.Where(p => p.IsInput).Select(p => p.Name));
                    n.Outputs.AddRange(x.Ports.Where(p => !p.IsInput).Select(p => p.Name));
                    // Anschlüsse, auf die eine Verbindung zeigt, die der X1 aber nicht als Zeile meldet (z. B. FallingEdge)
                    var idx = i;
                    foreach (var e in edges.Where(e => e.From == idx && !n.Outputs.Contains(e.FromPort))) n.Outputs.Add(e.FromPort);
                    foreach (var e in edges.Where(e => e.To == idx && !n.Inputs.Contains(e.ToPort))) n.Inputs.Add(e.ToPort);
                    // Verbindungen, die der X1 nicht nennt (Text leer oder ohne Gegenstelle): markieren statt raten
                    foreach (var p in x.Ports)
                    {
                        var has = p.IsInput ? edges.Any(e => e.To == idx && e.ToPort == p.Name) : edges.Any(e => e.From == idx && e.FromPort == p.Name);
                        if (has) continue;
                        var text = Lines(p.Connections).ToList();
                        var named = text.Any(t => { string a, b; return Split(t, out a, out b); });
                        if (!p.IsInput && !named) n.Unreported.Add("A:" + p.Name);   // Ausgang gelistet, aber kein Ziel genannt
                        else if (p.IsInput && x.ShortType == "DatapointAction" && !named) n.Unreported.Add("E:" + p.Name);   // Aktion ohne Quelle
                    }
                    layout.Nodes.Add(n);
                    byIndex[i] = n;
                    y += LogicGeometry.Height(n) + NodeGap;
                }
            }

            // Linien: rechtwinklig, jede Verbindung bekommt eine eigene senkrechte Bahn im Zwischenraum hinter ihrer Quelle
            var lanes = new Dictionary<int, int>();
            foreach (var e in edges.OrderBy(e => byIndex[e.From].Y).ThenBy(e => byIndex[e.To].Y))
            {
                var a = byIndex[e.From];
                var b = byIndex[e.To];
                var p0x = a.X + LogicGeometry.OutX;
                var p0y = LogicGeometry.PortY(a, Math.Max(0, a.Outputs.IndexOf(e.FromPort)));
                var p3x = b.X + LogicGeometry.InX;
                var p3y = LogicGeometry.PortY(b, Math.Max(0, b.Inputs.IndexOf(e.ToPort)));
                int lane;
                lanes.TryGetValue(col[e.From], out lane);
                lanes[col[e.From]] = lane + 1;
                var mid = p0x + 14 + (lane % 12) * 10;
                var pts = new List<double[]> { new[] { p0x, p0y } };
                if (p3x > p0x + 20)
                {
                    pts.Add(new[] { mid, p0y });
                    pts.Add(new[] { mid, p3y });
                }
                else
                {
                    // Rückführung nach links: oben/unten herum
                    var below = Math.Max(a.Y + LogicGeometry.Height(a), b.Y + LogicGeometry.Height(b)) + 12 + (lane % 6) * 6;
                    pts.Add(new[] { mid, p0y });
                    pts.Add(new[] { mid, below });
                    pts.Add(new[] { p3x - 20, below });
                    pts.Add(new[] { p3x - 20, p3y });
                }
                pts.Add(new[] { p3x, p3y });
                layout.Connections.Add(new LogicConnectionLayout
                {
                    From = a.Id, To = b.Id, FromName = e.FromPort, ToName = e.ToPort,
                    Points = string.Join(" ", pts.Select(p => p[0].ToString(CultureInfo.InvariantCulture) + "," + p[1].ToString(CultureInfo.InvariantCulture)))
                });
            }
            return layout;
        }

        /// <summary>Gleiche Struktur (Bausteine und Anschlüsse) → vorhandene Anordnung weiterverwenden.</summary>
        public static string Signature(X1Sheet sheet)
        {
            return string.Join("|", sheet.Nodes.Select(n => n.Name + ":" + string.Join(",", n.Ports.Select(p => (p.IsInput ? "E" : "A") + p.Name + "=" + p.Connections))));
        }
    }
}
