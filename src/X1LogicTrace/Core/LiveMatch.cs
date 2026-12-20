using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace X1LogicTrace.Core
{
    /// <summary>
    /// Ordnet die Bausteine eines GPA-Logikblatts (Zeichnung) den Bausteinen der X1-Logikübersicht (Live-Werte) zu.
    /// Gleicher Name (z. B. drei „Und-Gatter“) → Unterscheidung über die Verbindungen: die X1-Seite nennt je Anschluss
    /// den Gegenpart („Tür: HWR - Output“), das GPA hat From/To mit Anschlussnamen.
    /// </summary>
    public static class LiveMatch
    {
        private static readonly Regex Spaces = new Regex(@"\s+", RegexOptions.Compiled);

        public static string Norm(string s) { return Spaces.Replace((s ?? "").Trim(), " "); }

        /// <summary>X1-Blatt zum GPA-Blatt (gleicher Name, Leerzeichen egal).</summary>
        public static X1Sheet FindSheet(X1LogicSnapshot live, string name)
        {
            if (live == null) return null;
            var n = Norm(name);
            return live.Sheets.FirstOrDefault(s => Norm(s.Name) == n);
        }

        /// <summary>Baustein-ID (GPA) → X1-Baustein.</summary>
        public static Dictionary<string, X1Node> Match(LogicSheetLayout layout, X1Sheet live)
        {
            var res = new Dictionary<string, X1Node>();
            if (layout == null || live == null) return res;
            var byId = layout.Nodes.ToDictionary(n => n.Id ?? "", n => n);
            Func<string, string> nameOf = id => { LogicNodeLayout n; return id != null && byId.TryGetValue(id, out n) ? Norm(n.Name) : ""; };

            // Signaturen aus dem GPA
            var sigGpa = layout.Nodes.ToDictionary(n => n.Id ?? "", n => new HashSet<string>());
            foreach (var c in layout.Connections)
            {
                HashSet<string> s;
                if (c.To != null && sigGpa.TryGetValue(c.To, out s)) s.Add("E|" + c.ToName + "|" + nameOf(c.From) + " - " + c.FromName);
                if (c.From != null && sigGpa.TryGetValue(c.From, out s)) s.Add("A|" + c.FromName + "|" + nameOf(c.To) + " - " + c.ToName);
            }

            var used = new HashSet<X1Node>();
            foreach (var group in layout.Nodes.Where(n => !n.IsNote).GroupBy(n => Norm(n.Name)))
            {
                var cands = live.Nodes.Where(x => Norm(x.Name) == group.Key && !used.Contains(x)).ToList();
                if (cands.Count == 0) continue;
                var mine = group.ToList();
                if (mine.Count == 1 && cands.Count == 1) { res[mine[0].Id] = cands[0]; used.Add(cands[0]); continue; }

                // alle Paare bewerten (gemeinsame Verbindungen; gleicher Typ zählt wenig), dann gierig die besten
                var pairs = new List<Tuple<int, LogicNodeLayout, X1Node>>();
                foreach (var g in mine)
                    foreach (var x in cands)
                    {
                        var sx = Signature(x);
                        var score = sigGpa[g.Id ?? ""].Count(sx.Contains) * 10;
                        if (string.Equals(g.ShortType, x.ShortType, StringComparison.Ordinal)) score += 1;
                        pairs.Add(Tuple.Create(score, g, x));
                    }
                foreach (var p in pairs.OrderByDescending(p => p.Item1))
                {
                    if (res.ContainsKey(p.Item2.Id) || used.Contains(p.Item3)) continue;
                    res[p.Item2.Id] = p.Item3;
                    used.Add(p.Item3);
                }
            }
            // Nachlauf: umbenannte Bausteine (z. B. Gruppenadresse in der ETS umbenannt) – gleicher Typ und gleiche
            // Gruppenadresse vorne im Namen, sonst wenn je Typ genau einer übrig ist
            var restGpa = layout.Nodes.Where(n => !n.IsNote && n.Id != null && !res.ContainsKey(n.Id)).ToList();
            var restX1 = live.Nodes.Where(x => !IsNote(x) && !used.Contains(x)).ToList();
            foreach (var g in restGpa.ToList())
            {
                var ga = Ga(g.Name);
                if (ga == null) continue;
                var x = restX1.Where(c => string.Equals(c.ShortType, g.ShortType, StringComparison.Ordinal) && Ga(c.Name) == ga).ToList();
                if (x.Count != 1) continue;
                res[g.Id] = x[0];
                used.Add(x[0]);
                restGpa.Remove(g);
                restX1.Remove(x[0]);
            }
            foreach (var type in restGpa.Select(n => n.ShortType).Distinct().ToList())
            {
                var gs = restGpa.Where(n => n.ShortType == type).ToList();
                var xs = restX1.Where(c => string.Equals(c.ShortType, type, StringComparison.Ordinal)).ToList();
                if (gs.Count != 1 || xs.Count != 1) continue;
                res[gs[0].Id] = xs[0];
                used.Add(xs[0]);
            }
            return res;
        }

        private static bool IsNote(X1Node x)
        {
            return x.Type != null && x.Type.EndsWith(".NoteNode", StringComparison.Ordinal);
        }

        private static readonly System.Text.RegularExpressions.Regex GaPrefix = new System.Text.RegularExpressions.Regex(@"^\s*(\d{1,2}/\d{1,2}/\d{1,3})\b");

        private static string Ga(string name)
        {
            var m = GaPrefix.Match(name ?? "");
            return m.Success ? m.Groups[1].Value : null;
        }

        /// <summary>
        /// Passt die GPA-Zeichnung nicht mehr zum Blatt auf dem X1? (Logik dort geändert, GPA noch nicht neu importiert.)
        /// Zählt Bausteine, die nur auf einer Seite vorkommen – Notizen ausgenommen, umbenannte Bausteine gelten als gleich.
        /// </summary>
        public static bool IsStale(LogicSheetLayout layout, X1Sheet live)
        {
            if (layout == null || live == null) return false;
            var m = Match(layout, live);
            var onlyGpa = layout.Nodes.Count(n => !n.IsNote && (n.Id == null || !m.ContainsKey(n.Id)));
            var matched = new HashSet<X1Node>(m.Values);
            var onlyX1 = live.Nodes.Count(x => !IsNote(x) && !matched.Contains(x));
            return onlyGpa + onlyX1 > 0;
        }


        public static HashSet<string> Signature(X1Node x)
        {
            var s = new HashSet<string>();
            foreach (var p in x.Ports)
                foreach (var c in (p.Connections ?? "").Split('\n').Select(Norm).Where(c => c.Length > 0))
                    s.Add((p.IsInput ? "E|" : "A|") + p.Name + "|" + c);
            return s;
        }

        /// <summary>Anschluss eines X1-Bausteins (null, wenn es ihn dort nicht gibt).</summary>
        public static X1Port Port(X1Node x, bool input, string name)
        {
            return x == null ? null : x.Ports.FirstOrDefault(p => p.IsInput == input && p.Name == name);
        }
    }
}
