using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using X1LogicTrace.Core;

namespace X1LogicTrace.Tests
{
    /// <summary>GPA-Leser (nur Logikblätter), Geometrie, Zuordnung GPA ↔ X1 und automatische Anordnung ohne GPA.</summary>
    public class LayoutTests
    {
        private const string Ns = "http://service.schema.gira.de/configuration";

        private static string NodeXml(string id, string name, string type, int x, int y, string[] ins, string[] outs, string hidden = null, string notes = "")
        {
            var sb = new StringBuilder();
            sb.Append("<conf:LogicNode xmlns:conf=\"" + Ns + "\"><conf:EntityId>" + id + "</conf:EntityId><conf:Type>" + type + "</conf:Type>");
            sb.Append("<conf:NodeName>" + name + "</conf:NodeName><conf:Location><conf:X>" + x + "</conf:X><conf:Y>" + y + "</conf:Y></conf:Location><conf:Inputs>");
            foreach (var i in ins) sb.Append("<conf:Parameter Name=\"" + i + "\" IsVisible=\"True\" Value=\"1\" />");
            if (hidden != null) sb.Append("<conf:Parameter Name=\"" + hidden + "\" IsVisible=\"False\" Value=\"GeheimesPasswort\" />");
            sb.Append("</conf:Inputs><conf:Outputs>");
            foreach (var o in outs) sb.Append("<conf:Parameter Name=\"" + o + "\" IsVisible=\"True\" />");
            sb.Append("</conf:Outputs><conf:IsConverter>False</conf:IsConverter><conf:SelectedNodeColor>#FFFFFFFF</conf:SelectedNodeColor><conf:Notes>" + notes + "</conf:Notes></conf:LogicNode>");
            return sb.ToString();
        }

        /// <summary>Kleiner GPA-Export im Speicher: ein aktives und ein Entwurfs-Blatt.</summary>
        internal static MemoryStream SampleGpa()
        {
            var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            {
                Action<string, string> add = (path, text) =>
                {
                    using (var w = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false))) w.Write(text);
                };
                const string root = "projects/$p1/applications/$a1/logic/$l1/logicpages/";
                add("projects/$p1.xml", "<conf:Project xmlns:conf=\"" + Ns + "\" />");
                add(root + "$s1.xml", "<conf:LogicPage xmlns:conf=\"" + Ns + "\"><conf:EntityId>s1</conf:EntityId><conf:LogicPageName>STATUS: Fenster  Türen</conf:LogicPageName><conf:IsActive>True</conf:IsActive><conf:DeviceId>11111111-0000-0000-0000-000000000001</conf:DeviceId></conf:LogicPage>");
                add(root + "$s1/logicnodes/$a.xml", NodeXml("a", "Tür: HWR", "LogicModule.Nodes.DatapointEvent", 0, 0, new string[0], new[] { "Output" }, "FritzBoxPassword"));
                add(root + "$s1/logicnodes/$b.xml", NodeXml("b", "Kontakt: Tor", "LogicModule.Nodes.DatapointEvent", 0, 100, new string[0], new[] { "Output" }));
                add(root + "$s1/logicnodes/$g1.xml", NodeXml("g1", "Und-Gatter", "LogicModule.Nodes.AndGate", 400, 0, new[] { "Input1", "Input2" }, new[] { "Output" }));
                add(root + "$s1/logicnodes/$g2.xml", NodeXml("g2", "Und-Gatter", "LogicModule.Nodes.AndGate", 400, 200, new[] { "Input1", "Input2" }, new[] { "Output" }));
                add(root + "$s1/logicnodes/$n.xml", NodeXml("n", "Notiz", "Gira.Logic.NoteNodes.NoteNode", -50, -80, new string[0], new string[0], null, "Hinweis\n"));
                add(root + "$s1/logicconnections/$c1.xml", "<conf:LogicConnection xmlns:conf=\"" + Ns + "\"><conf:From>a</conf:From><conf:To>g1</conf:To><conf:FromName>Output</conf:FromName><conf:ToName>Input1</conf:ToName><conf:Segments><conf:Segment EndPoint=\"310,47\" /><conf:Segment EndPoint=\"413,47\" /></conf:Segments></conf:LogicConnection>");
                add(root + "$s1/logicconnections/$c2.xml", "<conf:LogicConnection xmlns:conf=\"" + Ns + "\"><conf:From>b</conf:From><conf:To>g2</conf:To><conf:FromName>Output</conf:FromName><conf:ToName>Input2</conf:ToName><conf:Segments><conf:Segment EndPoint=\"310,147\" /><conf:Segment EndPoint=\"350,147\" /><conf:Segment EndPoint=\"350,271\" /><conf:Segment EndPoint=\"413,271\" /></conf:Segments></conf:LogicConnection>");
                add(root + "$s2.xml", "<conf:LogicPage xmlns:conf=\"" + Ns + "\"><conf:EntityId>s2</conf:EntityId><conf:LogicPageName>Entwurf</conf:LogicPageName><conf:IsActive>True</conf:IsActive><conf:DeviceId>00000000-0000-0000-0000-000000000000</conf:DeviceId></conf:LogicPage>");
            }
            ms.Position = 0;
            return ms;
        }

        [Test]
        public void GPA_Logikblaetter_lesen()
        {
            var l = GpaReader.Read(SampleGpa());
            Assert.Equal(2, l.Count);
            var s = l.First(x => x.Id == "s1");
            Assert.True(s.Active);
            Assert.False(l.First(x => x.Id == "s2").Active, "Entwurf ohne Zielgerät = inaktiv");
            Assert.Equal(5, s.Nodes.Count);
            var hwr = s.Nodes.First(n => n.Id == "a");
            Assert.Equal(0, hwr.Inputs.Count);   // unsichtbarer Parameter wird nicht gezeichnet
            Assert.Equal(400.0, s.Nodes.First(n => n.Id == "g2").X);
            Assert.Equal("310,147 350,147 350,271 413,271", s.Connections.First(c => c.From == "b").Points);
            Assert.Equal("Hinweis", s.Nodes.First(n => n.IsNote).Notes);
        }

        [Test]
        public void GPA_Werte_werden_nicht_gelesen()
        {
            var l = GpaReader.Read(SampleGpa());
            var all = string.Join("|", l.SelectMany(s => s.Nodes).SelectMany(n => new[] { n.Name, n.Notes }.Concat(n.Inputs).Concat(n.Outputs)));
            Assert.DoesNotContain("GeheimesPasswort", all);
        }

        [Test]
        public void Kein_GPA_meldet_Fehler()
        {
            var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                using (var w = new StreamWriter(zip.CreateEntry("irgendwas.txt").Open())) w.Write("x");
            ms.Position = 0;
            Assert.Throws<InvalidDataException>(() => GpaReader.Read(ms));
        }

        [Test]
        public void Geometrie_passt_zu_Linienenden()
        {
            var g = GpaReader.Read(SampleGpa()).First(x => x.Id == "s1").Nodes.First(n => n.Id == "g2");
            Assert.Equal(247.0, LogicGeometry.PortY(g, 0));
            Assert.Equal(271.0, LogicGeometry.PortY(g, 1));   // Linienende 413,271 = X 400 + 13
        }

        internal static X1Sheet Live()
        {
            var s = new X1Sheet { Name = "STATUS: Fenster Türen" };
            Func<string, string, X1Node> node = (name, type) => { var n = new X1Node { Sheet = s.Name, Name = name, Type = type, Index = s.Nodes.Count }; s.Nodes.Add(n); return n; };
            var x2 = node("Und-Gatter", "LogicModule.Nodes.AndGate");
            x2.Ports.Add(new X1Port { IsInput = true, Name = "Input2", Value = "false", Connections = "Kontakt: Tor - Output" });
            x2.Ports.Add(new X1Port { IsInput = false, Name = "Output", Value = "false", Connections = "Licht Flur - Input" });
            var x1 = node("Und-Gatter", "LogicModule.Nodes.AndGate");
            x1.Ports.Add(new X1Port { IsInput = true, Name = "Input1", Value = "true", Connections = "Tür: HWR - Output" });
            node("Tür:  HWR", "LogicModule.Nodes.DatapointEvent").Ports.Add(new X1Port { IsInput = false, Name = "Output", Value = "true", Connections = "Und-Gatter - Input1" });
            node("Kontakt: Tor", "LogicModule.Nodes.DatapointEvent").Ports.Add(new X1Port { IsInput = false, Name = "Output", Value = "false", Connections = "Und-Gatter - Input2" });
            node("Licht Flur", "LogicModule.Nodes.DatapointAction").Ports.Add(new X1Port { IsInput = true, Name = "Input", Value = "false", Connections = "Und-Gatter - Output" });
            return s;
        }

        [Test]
        public void Zuordnung_gleichnamiger_Bausteine()
        {
            var layout = GpaReader.Read(SampleGpa()).First(x => x.Id == "s1");
            var live = Live();
            var m = LiveMatch.Match(layout, live);
            Assert.True(m["g1"] == live.Nodes[1], "g1 hängt an Tür: HWR");
            Assert.True(m["g2"] == live.Nodes[0], "g2 hängt an Kontakt: Tor");
            Assert.True(m["a"] == live.Nodes[2], "doppeltes Leerzeichen im Namen egal");
            Assert.False(m.ContainsKey("n"), "Notizen werden nicht zugeordnet");
        }

        [Test]
        public void Verbindungstext_mit_Bindestrich_im_Namen()
        {
            string name, port;
            Assert.True(AutoLayout.Split("1/1/2  1/1/2  Kontakt Tür - Status - Output", out name, out port));
            Assert.Equal("1/1/2  1/1/2  Kontakt Tür - Status", name);
            Assert.Equal("Output", port);
        }

        [Test]
        public void Ohne_GPA_Verbindungen_aus_den_Texten()
        {
            var e = AutoLayout.Edges(Live());
            Assert.Equal(3, e.Count);
            Assert.True(e.Any(x => x.From == 2 && x.To == 1 && x.ToPort == "Input1"), "Tür: HWR → zweites Und-Gatter (über Rückverweis)");
            Assert.True(e.Any(x => x.From == 3 && x.To == 0 && x.ToPort == "Input2"), "Kontakt: Tor → erstes Und-Gatter");
            Assert.True(e.Any(x => x.From == 0 && x.To == 4), "Und-Gatter → Licht Flur");
        }

        [Test]
        public void Ohne_GPA_Spalten_in_Signalrichtung()
        {
            var live = Live();
            var l = AutoLayout.Build(live);
            Func<int, double> x = i => l.Nodes.First(n => n.Id == "n" + i).X;
            Assert.True(x(3) < x(0), "Quelle links vom Gatter");
            Assert.True(x(0) < x(4), "Aktion rechts vom Gatter");
            Assert.Equal(3, l.Connections.Count);
            Assert.True(l.Connections.All(c => c.PointList().Count >= 4), "rechtwinklig geführt");
            // Zuordnung funktioniert auch mit der automatischen Anordnung
            var m = LiveMatch.Match(l, live);
            Assert.Equal(5, m.Count);
            Assert.True(m["n1"] == live.Nodes[1]);
        }

        [Test]
        public void Ohne_GPA_kopierte_Ketten_der_Reihe_nach()
        {
            // drei gleiche Ketten „Hysterese → Verzögerung“: die Texte sind identisch, die Reihenfolge entscheidet
            var s = new X1Sheet { Name = "Geräte" };
            for (int k = 0; k < 3; k++)
            {
                var h = new X1Node { Sheet = s.Name, Name = "Schwellwert mit Hysterese", Type = "LogicModule.Nodes.Hysteresis", Index = s.Nodes.Count };
                h.Ports.Add(new X1Port { IsInput = false, Name = "Output", Connections = "Ein-/Ausschaltverzögerung - Input" });
                s.Nodes.Add(h);
            }
            for (int k = 0; k < 3; k++)
            {
                var d = new X1Node { Sheet = s.Name, Name = "Ein-/Ausschaltverzögerung", Type = "LogicModule.Nodes.OnOffDelay", Index = s.Nodes.Count };
                d.Ports.Add(new X1Port { IsInput = true, Name = "Input", Connections = "Schwellwert mit Hysterese - Output" });
                s.Nodes.Add(d);
            }
            var e = AutoLayout.Edges(s);
            Assert.Equal(3, e.Count);
            Assert.True(e.Any(x => x.From == 0 && x.To == 3) && e.Any(x => x.From == 1 && x.To == 4) && e.Any(x => x.From == 2 && x.To == 5), "k-te zu k-ter");
        }

        [Test]
        public void Ohne_GPA_Anordnung_stabil_bei_gleicher_Struktur()
        {
            var a = AutoLayout.Signature(Live());
            var changed = Live();
            changed.Nodes[0].Ports[0].Value = "true";   // Wert egal …
            Assert.Equal(a, AutoLayout.Signature(changed));
            changed.Nodes[0].Ports.Add(new X1Port { IsInput = true, Name = "Input3" });   // … Struktur nicht
            Assert.False(a == AutoLayout.Signature(changed));
        }

        [Test]
        public void Echtes_GPA_falls_vorhanden()
        {
            var path = Environment.GetEnvironmentVariable("X1_GPA_SAMPLE");
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) throw new SkipTest("X1_GPA_SAMPLE nicht gesetzt");
            var layouts = GpaReader.Read(path);
            int ok = 0, all = 0;
            foreach (var s in layouts)
            {
                var byId = s.Nodes.Where(n => n.Id != null).GroupBy(n => n.Id).ToDictionary(g => g.Key, g => g.First());
                foreach (var c in s.Connections)
                {
                    var pts = c.PointList();
                    LogicNodeLayout to;
                    if (pts.Count < 2 || c.To == null || !byId.TryGetValue(c.To, out to) || to.IsConverter) continue;
                    var i = to.Inputs.IndexOf(c.ToName);
                    if (i < 0) continue;
                    all++;
                    var end = pts[pts.Count - 1];
                    if (Math.Abs(end.Key - (to.X + LogicGeometry.InX)) < 0.5 && Math.Abs(end.Value - LogicGeometry.PortY(to, i)) < 0.5) ok++;
                }
            }
            Assert.True(layouts.Count > 0 && all > 50, "genug Blätter/Verbindungen");
            Assert.True(ok >= all * 0.95, "Linienenden treffen die Eingänge: " + ok + "/" + all);
        }

        // ---------------------------------------------------------------- v1.1: Zuordnung, veraltete GPA-Zeichnung, nicht genannte Verbindungen

        [Test]
        public void Ohne_GPA_gleichnamige_Bausteine_kettenweise()
        {
            // zwei Ketten Ereignis → Inverter → Und-Gatter, je am Stück gelistet
            var s = new X1Sheet { Name = "Licht Automatik" };
            Action<string, string, string, bool, string> add = (name, type, port, input, conn) =>
            {
                var n = new X1Node { Sheet = s.Name, Name = name, Type = "LogicModule.Nodes." + type, Index = s.Nodes.Count };
                n.Ports.Add(new X1Port { IsInput = input, Name = port, Connections = conn });
                s.Nodes.Add(n);
            };
            add("1/1/1 Kontakt Tor", "DatapointEvent", "Output", false, "Inverter - Input");   // 0
            add("Inverter", "NotGate", "Output", false, "Und-Gatter - Input2");                  // 1
            add("Und-Gatter", "AndGate", "Input2", true, "Inverter - Output");                   // 2
            add("1/1/2 Kontakt Tür", "DatapointEvent", "Output", false, "");                     // 3
            add("Inverter", "NotGate", "Output", false, "Und-Gatter - Input2");                  // 4
            add("Und-Gatter", "AndGate", "Input2", true, "Inverter - Output");                   // 5
            s.Nodes[4].Ports.Add(new X1Port { IsInput = true, Name = "Input", Connections = "1/1/2 Kontakt Tür - Output" });
            var e = AutoLayout.Edges(s);
            Assert.True(e.Any(x => x.From == 1 && x.To == 2), "erster Inverter → erstes Und-Gatter");
            Assert.True(e.Any(x => x.From == 4 && x.To == 5), "zweiter Inverter → zweites Und-Gatter");
            Assert.False(e.Any(x => x.From == 4 && x.To == 2), "nicht über Kreuz");
            Assert.True(e.Any(x => x.From == 3 && x.To == 4), "Kontakt Tür → zweiter Inverter (nur Rückverweis)");
        }


        [Test]
        public void Ohne_GPA_nicht_genannte_Verbindungen_markiert()
        {
            var s = new X1Sheet { Name = "Blatt" };
            var f = new X1Node { Sheet = s.Name, Name = "Flankendetektor", Type = "LogicModule.Nodes.EdgeDetector", Index = 0 };
            f.Ports.Add(new X1Port { IsInput = false, Name = "RisingEdge", Connections = "Ausgangsname" });   // zwei Ziele → X1 nennt keins
            s.Nodes.Add(f);
            var inv = new X1Node { Sheet = s.Name, Name = "Inverter", Type = "LogicModule.Nodes.NotGate", Index = 1 };
            inv.Ports.Add(new X1Port { IsInput = true, Name = "Input", Connections = "Flankendetektor - FallingEdge" });   // Port beim Flankendetektor nicht gelistet
            inv.Ports.Add(new X1Port { IsInput = false, Name = "Output", Connections = "" });
            s.Nodes.Add(inv);
            var act = new X1Node { Sheet = s.Name, Name = "1/2/1 Licht", Type = "LogicModule.Nodes.DatapointAction", Index = 2 };
            act.Ports.Add(new X1Port { IsInput = true, Name = "Input", Connections = "" });
            s.Nodes.Add(act);
            var l = AutoLayout.Build(s);
            var nf = l.Nodes.First(n => n.Id == "n0");
            Assert.True(nf.Outputs.Contains("FallingEdge"), "Anschluss aus dem Rückverweis ergänzt");
            Assert.True(nf.Unreported.Contains("A:RisingEdge"));
            Assert.False(nf.Unreported.Contains("A:FallingEdge"));   // die Verbindung ist bekannt
            Assert.True(l.Nodes.First(n => n.Id == "n1").Unreported.Contains("A:Output"));
            Assert.True(l.Nodes.First(n => n.Id == "n2").Unreported.Contains("E:Input"));
            Assert.Equal(1, l.Connections.Count);
        }


        [Test]
        public void Ohne_GPA_Aktion_direkt_hinter_ihrer_Quelle()
        {
            // kurze Kette A → Aktion, lange Kette B → C → D → E: die Aktion steht hinter A, nicht ganz rechts (sonst Linie quer durch C/D)
            var s = new X1Sheet { Name = "Blatt" };
            Action<string, string, string, string> add = (name, type, inConn, outConn) =>
            {
                var n = new X1Node { Sheet = s.Name, Name = name, Type = "LogicModule.Nodes." + type, Index = s.Nodes.Count };
                if (inConn != null) n.Ports.Add(new X1Port { IsInput = true, Name = "Input", Connections = inConn });
                if (outConn != null) n.Ports.Add(new X1Port { IsInput = false, Name = "Output", Connections = outConn });
                s.Nodes.Add(n);
            };
            add("A", "DatapointEvent", null, "Aktion - Input");
            add("Aktion", "DatapointAction", "A - Output", null);
            add("B", "DatapointEvent", null, "C - Input");
            add("C", "AndGate", "B - Output", "D - Input");
            add("D", "AndGate", "C - Output", "E - Input");
            add("E", "DatapointAction", "D - Output", null);
            add("Ohne Quelle", "DatapointAction", "", null);
            var l = AutoLayout.Build(s);
            Func<string, double> x = name => l.Nodes.First(n => n.Name == name).X;
            Assert.True(x("Aktion") > x("A") && x("Aktion") < x("D"), "Aktion direkt hinter A");
            Assert.True(x("E") > x("D"));
            Assert.Equal(l.Nodes.Max(n => n.X), x("Ohne Quelle"));   // ohne bekannte Quelle ganz rechts
        }


        private static LogicSheetLayout Gpa(params string[] typeAndName)
        {
            var l = new LogicSheetLayout { Name = "Blatt" };
            for (int i = 0; i + 1 < typeAndName.Length; i += 2)
                l.Nodes.Add(new LogicNodeLayout { Id = "g" + i, Type = "LogicModule.Nodes." + typeAndName[i], Name = typeAndName[i + 1] });
            return l;
        }

        private static X1Sheet Live(params string[] typeAndName)
        {
            var s = new X1Sheet { Name = "Blatt" };
            for (int i = 0; i + 1 < typeAndName.Length; i += 2)
                s.Nodes.Add(new X1Node { Sheet = "Blatt", Index = i / 2, Type = (typeAndName[i] == "NoteNode" ? "Gira.Logic.NoteNodes." : "LogicModule.Nodes.") + typeAndName[i], Name = typeAndName[i + 1] });
            return s;
        }

        [Test]
        public void Veraltet_nur_bei_echter_Aenderung()
        {
            var gpa = Gpa("DatapointEvent", "1/1/1  1/1/1  Kontakt Tor Status", "AndGate", "Und-Gatter", "DatapointAction", "1/2/2  Signal");
            // gleich + Notiz auf dem X1 + umbenannte Gruppenadresse → passt
            var same = Live("DatapointEvent", "1/1/1  1/1/1  Kontakt Tor - Status", "AndGate", "Und-Gatter", "DatapointAction", "1/2/2  Signal", "NoteNode", "Kommentar");
            Assert.False(LiveMatch.IsStale(gpa, same));
            Assert.Equal(3, LiveMatch.Match(gpa, same).Count);   // umbenannter Baustein wird zugeordnet (Live-Werte)
            // Baustein dazugekommen → veraltet
            var more = Live("DatapointEvent", "1/1/1  1/1/1  Kontakt Tor Status", "AndGate", "Und-Gatter", "DatapointAction", "1/2/2  Signal", "Oscillator", "Oszillator");
            Assert.True(LiveMatch.IsStale(gpa, more));
            // Baustein entfernt → veraltet
            var less = Live("DatapointEvent", "1/1/1  1/1/1  Kontakt Tor Status", "DatapointAction", "1/2/2  Signal");
            Assert.True(LiveMatch.IsStale(gpa, less));
            // anderer Typ statt gleichem → veraltet
            var other = Live("DatapointEvent", "1/1/1  1/1/1  Kontakt Tor Status", "OrGate", "Oder-Gatter", "DatapointAction", "1/2/2  Signal");
            Assert.True(LiveMatch.IsStale(gpa, other));
            Assert.False(LiveMatch.IsStale(gpa, null));
        }
    }
}
