using System;
using X1LogicTrace.Core;
using System.Linq;

namespace X1LogicTrace.Tests
{
    /// <summary>Trace – nur Änderungen aufzeichnen, Wert zum Zeitpunkt, Spurart, Lücken, CSV.</summary>
    public class TraceTests
    {
        private static X1LogicSnapshot Snap(DateTime t, string b, string n, string s)
        {
            var snap = new X1LogicSnapshot { FetchedAt = t };
            var sh = new X1Sheet { Name = "Blatt" };
            var node = new X1Node { Sheet = "Blatt", Name = "Zähler" };
            node.Ports.Add(new X1Port { IsInput = true, Name = "Increment", Value = b });
            node.Ports.Add(new X1Port { IsInput = false, Name = "Output", Value = n });
            node.Ports.Add(new X1Port { IsInput = false, Name = "Text", Value = s });
            sh.Nodes.Add(node);
            snap.Sheets.Add(sh);
            return snap;
        }

        private static readonly DateTime T0 = new DateTime(2026, 12, 18, 21, 0, 0);

        private static TraceStore Recorded()
        {
            var tr = new TraceStore();
            tr.Record(Snap(T0, "false", "1049", "aus"));
            tr.Record(Snap(T0.AddSeconds(3), "false", "1049", "aus"));     // keine Änderung → kein Punkt
            tr.Record(Snap(T0.AddSeconds(6), "true", "1050", "aus"));
            tr.Record(Snap(T0.AddSeconds(9), "false", "1050", "an; laut"));
            return tr;
        }

        [Test]
        public void Nur_Aenderungen_werden_gespeichert()
        {
            var tr = Recorded();
            var b = tr.All.First(s => s.Port == "Increment");
            Assert.Equal(3, b.Points.Count);   // false, true, false
            Assert.Equal(2, tr.All.First(s => s.Port == "Output").Points.Count);
            Assert.Equal(4, tr.Samples);
            Assert.Equal(T0, tr.Started.Value);
        }

        [Test]
        public void Wert_zum_Zeitpunkt()
        {
            var o = Recorded().All.First(s => s.Port == "Output");
            Assert.Null(o.ValueAt(T0.AddSeconds(-1)));
            Assert.Equal("1049", o.ValueAt(T0.AddSeconds(5)));
            Assert.Equal("1050", o.ValueAt(T0.AddSeconds(6)));
            Assert.Equal("1050", o.ValueAt(T0.AddHours(1)));
        }

        [Test]
        public void Spurart_Bool_Zahl_Text()
        {
            var tr = Recorded();
            Assert.Equal(TraceKind.Bool, tr.All.First(s => s.Port == "Increment").Kind);
            Assert.Equal(TraceKind.Number, tr.All.First(s => s.Port == "Output").Kind);
            Assert.Equal(TraceKind.Text, tr.All.First(s => s.Port == "Text").Kind);
        }

        [Test]
        public void Schluessel_gleich_wie_Aenderungsmarkierung()
        {
            var snap = Snap(T0, "false", "1", "x");
            var n = snap.Sheets[0].Nodes[0];
            Assert.Equal(X1LogicDiff.PortKey(n, 0, n.Ports[1]), TraceStore.Key(n, 0, n.Ports[1]));
            var tr = new TraceStore();
            tr.Record(snap);
            Assert.NotNull(tr.Get(TraceStore.Key(n, 0, n.Ports[1])));
        }

        [Test]
        public void Luecken_bei_Stopp()
        {
            var tr = Recorded();
            tr.MarkGap(T0.AddSeconds(9));
            tr.MarkGap(T0.AddSeconds(10));   // doppelt → nur eine offene Lücke
            Assert.Equal(1, tr.Gaps.Count);
            tr.CloseGap(T0.AddSeconds(60));
            Assert.Equal(T0.AddSeconds(60), tr.Gaps[0].Value);
        }

        [Test]
        public void Punkte_begrenzt()
        {
            var tr = new TraceStore { MaxPointsPerSeries = 10 };
            for (int i = 0; i < 50; i++) tr.Record(Snap(T0.AddSeconds(i), i % 2 == 0 ? "true" : "false", i.ToString(), "x"));
            Assert.Equal(10, tr.All.First(s => s.Port == "Increment").Points.Count);
            Assert.Equal("49", tr.All.First(s => s.Port == "Output").Points.Last().V);
        }

        [Test]
        public void Csv_fuer_Excel()
        {
            var tr = Recorded();
            var keys = tr.All.Select(s => s.Key).ToList();
            var csv = tr.ToCsv(keys);
            var lines = csv.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(4, lines.Length);   // Kopf + 3 Zeitpunkte mit Änderung
            Assert.Contains("Blatt / Zähler / Output", lines[0]);
            Assert.Contains("18.12.2026 21:00:06;true;1050;aus", lines[2]);
            Assert.Contains("\"an; laut\"", lines[3]);   // Semikolon im Text → in Anführungszeichen
        }

        // ---------------------------------------------------------------- v1.2: Sprache DE/EN

        [Test]
        public void Sprache_waehlt_Text()
        {
            var old = L.En;
            try
            {
                L.En = false; Assert.Equal("Wert", L.T("Wert", "Value"));
                L.En = true; Assert.Equal("Value", L.T("Wert", "Value"));
            }
            finally { L.En = old; }
        }

        [Test]
        public void Csv_englisch_mit_Komma_und_Dezimalpunkt()
        {
            var old = L.En;
            try
            {
                L.En = true;
                var tr = Recorded();
                var csv = tr.ToCsv(tr.All.Select(s => s.Key).ToList());
                var lines = csv.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
                Assert.True(lines[0].StartsWith("Time,"), lines[0]);
                Assert.Contains("2026-12-18 21:00:06,true,1050,aus", lines[2]);
                Assert.Contains("\"an; laut\"", lines[3]);
                Assert.Equal("12.345 s", TraceMeasure.Duration(TimeSpan.FromMilliseconds(12345)));
            }
            finally { L.En = old; }
            Assert.Equal("12,345 s", TraceMeasure.Duration(TimeSpan.FromMilliseconds(12345)));
        }

        // ---------------------------------------------------------------- v1.1: Logik im X1 geändert → neue Nummern, Messlinien

        private static readonly DateTime TL = new DateTime(2026, 12, 19, 21, 0, 0);

        private static X1LogicSnapshot Sheet(DateTime t, params string[] nodeAndValue)
        {
            var snap = new X1LogicSnapshot { FetchedAt = t };
            var sh = new X1Sheet { Name = "Blatt" };
            for (int i = 0; i + 1 < nodeAndValue.Length; i += 2)
            {
                var node = new X1Node { Sheet = "Blatt", Name = nodeAndValue[i], Index = i / 2 };
                node.Ports.Add(new X1Port { IsInput = false, Name = "Output", Value = nodeAndValue[i + 1] });
                sh.Nodes.Add(node);
            }
            snap.Sheets.Add(sh);
            return snap;
        }

        [Test]
        public void Spur_wandert_bei_neuer_Nummerierung_mit()
        {
            var tr = new TraceStore();
            tr.Record(Sheet(TL, "Zähler", "1", "Licht", "false"));
            tr.Record(Sheet(TL.AddSeconds(3), "Zähler", "2", "Licht", "true"));
            var oldZ = "Blatt\u001f0\u001fZähler\u001fA\u001fOutput";
            var oldL = "Blatt\u001f1\u001fLicht\u001fA\u001fOutput";
            Assert.Equal(2, tr.Get(oldZ).Points.Count);
            // neuer Baustein vorne eingefügt: Zähler → 1, Licht → 2
            tr.Record(Sheet(TL.AddSeconds(6), "Oszillator", "0", "Zähler", "3", "Licht", "true"));
            var newZ = "Blatt\u001f1\u001fZähler\u001fA\u001fOutput";
            var newL = "Blatt\u001f2\u001fLicht\u001fA\u001fOutput";
            Assert.Equal(newZ, tr.Renamed[oldZ]);
            Assert.Equal(newL, tr.Renamed[oldL]);
            Assert.Null(tr.Get(oldZ));
            Assert.Equal(3, tr.Get(newZ).Points.Count);   // Verlauf 1 → 2 → 3 erhalten
            Assert.Equal(2, tr.Get(newL).Points.Count);   // false → true, kein doppelter Punkt
            Assert.Equal(0, tr.Renamed.ContainsKey("Blatt\u001f0\u001fOszillator\u001fA\u001fOutput") ? 1 : 0);
            // nächste Abfrage ohne Änderung: nichts umbenannt
            tr.Record(Sheet(TL.AddSeconds(9), "Oszillator", "1", "Zähler", "3", "Licht", "true"));
            Assert.Equal(0, tr.Renamed.Count);
        }


        [Test]
        public void Gemerkte_Signale_finden_ihren_Baustein_wieder()
        {
            var tr = new TraceStore();
            tr.Record(Sheet(TL, "Oszillator", "0", "Zähler", "3"));
            var saved = "Blatt\u001f0\u001fZähler\u001fA\u001fOutput";   // vor der Änderung gemerkt
            var s = tr.FindMoved(saved, null);
            Assert.NotNull(s);
            Assert.Equal("Blatt\u001f1\u001fZähler\u001fA\u001fOutput", s.Key);
            Assert.Null(tr.FindMoved(saved, new[] { s.Key }));   // schon vergeben
            Assert.Null(tr.FindMoved("Blatt\u001f0\u001fGibtsNicht\u001fA\u001fOutput", null));
        }

        private static TraceSeries Series(params object[] tv)
        {
            var store = new TraceStore();
            var t0 = new DateTime(2026, 12, 18, 12, 0, 0);
            for (int i = 0; i < tv.Length; i += 2)
                store.Append("k", "g", "n", "p", t0.AddSeconds(Convert.ToDouble(tv[i])), (string)tv[i + 1], true);
            return store.Get("k");
        }

        private static DateTime At(double s) { return new DateTime(2026, 12, 18, 12, 0, 0).AddSeconds(s); }

        [Test]
        public void Messlinien_Zahl()
        {
            var s = Series(0, "10", 5, "14.5", 8, "3", 12, "20");
            var m = TraceMeasure.Measure(s, At(1), At(10));
            Assert.Equal("10", m.V1);
            Assert.Equal("3", m.V2);
            Assert.Equal(-7.0, m.Delta.Value);
            Assert.Equal(2, m.Changes);
            Assert.Equal(3.0, m.Min.Value);
            Assert.Equal(14.5, m.Max.Value);
            // Linien vertauscht: Δ = ② − ①, Wechsel gleich
            var r = TraceMeasure.Measure(s, At(10), At(1));
            Assert.Equal(7.0, r.Delta.Value);
            Assert.Equal(2, r.Changes);
        }


        [Test]
        public void Messlinien_Bool_Flanken()
        {
            var s = Series(0, "false", 2, "true", 3, "false", 4, "true", 9, "false");
            var m = TraceMeasure.Measure(s, At(1), At(5));
            Assert.Equal("false", m.V1);
            Assert.Equal("true", m.V2);
            Assert.Null(m.Delta);
            Assert.Equal(3, m.Changes);
            Assert.Null(TraceMeasure.Measure(s, At(-5), At(1)).V1);   // vor Aufzeichnungsbeginn
        }


        [Test]
        public void Messlinien_Dauer_und_Einrasten()
        {
            Assert.Equal("850 ms", TraceMeasure.Duration(TimeSpan.FromMilliseconds(850)));
            Assert.Equal("12,345 s", TraceMeasure.Duration(TimeSpan.FromMilliseconds(12345)));
            Assert.Equal("3 min 12,3 s", TraceMeasure.Duration(TimeSpan.FromSeconds(192.3)));
            Assert.Equal("1 h 02 min", TraceMeasure.Duration(TimeSpan.FromMinutes(62)));
            Assert.Equal("12,345 s", TraceMeasure.Duration(TimeSpan.FromMilliseconds(-12345)));
            var s = Series(0, "1", 5, "2", 8, "3");
            Assert.Equal(At(5), TraceMeasure.Snap(new[] { s, null }, At(5.3), TimeSpan.FromSeconds(0.5)).Value);
            Assert.Null(TraceMeasure.Snap(new[] { s }, At(6.5), TimeSpan.FromSeconds(0.5)));
        }


    }
}

