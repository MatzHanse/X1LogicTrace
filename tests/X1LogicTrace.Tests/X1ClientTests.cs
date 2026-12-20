using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using X1LogicTrace.Core;

namespace X1LogicTrace.Tests
{
    /// <summary>Gira X1: Anmeldung (Hash/Token), Parser der Logikseite, Maskierung, Änderungen, Befehls-Sperre.</summary>
    public class X1LiveTests
    {
        // Erwartungswerte unabhängig (Python hashlib) berechnet
        [Test]
        public void Hash_Version1_wie_Geraeteseite()
        {
            var h = X1Auth.PasswordHash("1", "geheim", "abc123");
            Assert.Equal("783da1a95badca0ab741364b0e2edc4aee0864bf3c1e7211ae42d1765a29018d", h);
            Assert.Equal("9DD1D4ADE4046F67AB0F68DB117F602FFFF5C555657C0C0803B2EB2E39BA85D8", X1Auth.AuthToken(h, "SESS"));
        }

        [Test]
        public void Hash_GDS1_wie_Geraeteseite()
        {
            var h = X1Auth.PasswordHash("GDS_1", "geheim", "abc123");
            Assert.Equal("ww4Sv84UoYtphVBZwluGOxlwfzVt5buA8H2QMDOWSZY", h);
            Assert.Equal("412512F4B3EBCB08DBAE557E9BF373BE1FFA9AD401BCE489BADAC117C1A48194", X1Auth.AuthToken(h, "SESS"));
        }

        internal static string SampleJson()
        {
            Func<string, object> cell = v => new Dictionary<string, object> { { "value", v } };
            Func<string, string, object> entry = (l, v) => new Dictionary<string, object> { { "label", l }, { "value", v } };
            var inputs = new Dictionary<string, object>
            {
                { "type", "table" },
                { "header", new object[] { cell("logic.input-name"), cell("logic.value"), cell("logic.connections") } },
                { "body", new object[]
                    {
                        new object[] { cell("Input1"), cell("true"), cell("Tür: HWR - Output") },
                        new object[] { cell("FritzBoxPassword"), cell("SuperGeheim123"), cell("") },
                    } }
            };
            var outputs = new Dictionary<string, object>
            {
                { "type", "table" },
                { "header", new object[] { cell("logic.output-name"), cell("logic.value"), cell("logic.connections") } },
                { "body", new object[] { new object[] { cell("Output"), new Dictionary<string, object> { { "value", false } }, cell("Und-Gatter - Input1") } } }
            };
            var sheet = new Dictionary<string, object>
            {
                { "type", "panel" }, { "title", "STATUS: Fenster Türen" },
                { "children", new object[]
                    {
                        new Dictionary<string, object> { { "type", "title" }, { "title", "Und-Gatter" } },
                        new Dictionary<string, object> { { "type", "data-table" }, { "entries", new object[]
                            { entry("logic.node-type", "LogicModule.Nodes.AndGate"), entry("logic.version", "1.2.107"), entry("logic.executed", "2026-12-18T19:22:05Z") } } },
                        inputs, outputs,
                        new Dictionary<string, object> { { "type", "title" }, { "title", "Tür: HWR" } },
                        new Dictionary<string, object> { { "type", "data-table" }, { "entries", new object[] { entry("Bausteintyp", "LogicModule.Nodes.DatapointEvent") } } },
                    } }
            };
            var status = new Dictionary<string, object>
            {
                { "type", "panel" }, { "title", "logic.general-status" },
                { "children", new object[] { new Dictionary<string, object> { { "type", "data-table" }, { "entries", new object[] { entry("logic.num-pages", "23"), entry("logic.num-nodes", "372") } } } } }
            };
            var root = new Dictionary<string, object> { { "data", new Dictionary<string, object> { { "content", new object[] { status, new Dictionary<string, object> { { "type", "separator" } }, sheet } } } } };
            return new JavaScriptSerializer().Serialize(root);
        }

        [Test]
        public void Parser_Blaetter_Bausteine_Anschluesse()
        {
            var s = X1LogicParser.Parse(SampleJson());
            Assert.Equal(1, s.Sheets.Count);
            Assert.Equal("STATUS: Fenster Türen", s.Sheets[0].Name);
            Assert.Equal(2, s.Sheets[0].Nodes.Count);
            var and = s.Sheets[0].Nodes[0];
            Assert.Equal("Und-Gatter", and.Name);
            Assert.Equal("AndGate", and.ShortType);
            Assert.Equal("1.2.107", and.Version);
            Assert.True(!string.IsNullOrEmpty(and.LastRun) && and.LastRun.Contains("18.12.2026"), "Zeitpunkt lokal formatiert: " + and.LastRun);
            Assert.Equal(3, and.Ports.Count);
            Assert.True(and.Ports[0].IsInput && and.Ports[0].Name == "Input1" && and.Ports[0].Value == "true");
            Assert.Equal("Tür: HWR - Output", and.Ports[0].Connections);
            Assert.False(and.Ports[2].IsInput);
            Assert.Equal("false", and.Ports[2].Value);   // bool → Text
            Assert.Equal("DatapointEvent", s.Sheets[0].Nodes[1].ShortType);   // deutsches Label statt Schlüssel
            Assert.Equal(0, s.Sheets[0].Nodes[0].Index);
            Assert.Equal(1, s.Sheets[0].Nodes[1].Index);   // Position auf dem Blatt – Schlüssel bleibt über Abfragen gleich
            Assert.Equal(2, s.Status.Count);
            Assert.Equal("Anzahl der Blätter", s.Status[0].Key);
        }

        [Test]
        public void Passwort_Eingaenge_maskiert()
        {
            var s = X1LogicParser.Parse(SampleJson());
            var pw = s.Nodes.SelectMany(n => n.Ports).First(p => p.Name == "FritzBoxPassword");
            Assert.Equal(Secrets.MaskText, pw.Value);
            var masked = X1LogicParser.MaskedJson(SampleJson());
            Assert.False(masked.Contains("SuperGeheim123"), "Rohdaten maskiert");
            Assert.True(masked.Contains("Input1"), "Rest bleibt");
        }

        [Test]
        public void Aenderungen_erkannt()
        {
            var a = X1LogicParser.Parse(SampleJson());
            var b = X1LogicParser.Parse(SampleJson().Replace("\"true\"", "\"false\""));
            var ch = X1LogicDiff.Changed(a, b);
            Assert.Equal(1, ch.Count);
            Assert.True(ch.First().Contains("Input1"));
            Assert.Equal(0, X1LogicDiff.Changed(a, a).Count);
        }

        [Test]
        public void Unbekanntes_Format_meldet_Fehler()
        {
            var ok = false;
            try { X1LogicParser.Parse("{\"data\":{\"foo\":1}}"); }
            catch (FormatException) { ok = true; }
            Assert.True(ok);
        }

        private class X1Fake : HttpMessageHandler
        {
            public readonly List<string> Bodies = new List<string>();

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                var body = request.Content.ReadAsStringAsync().Result;
                Bodies.Add(body);
                string json;
                if (body.Contains("\"getPasswordSalt\"")) json = "{\"data\":{\"salt\":\"abc123\",\"sessionSalt\":\"SESS\",\"version\":\"1\"}}";
                else if (body.Contains("\"doAuthenticateSession\""))
                    json = body.Contains("9DD1D4ADE4046F67AB0F68DB117F602FFFF5C555657C0C0803B2EB2E39BA85D8") ? "{\"data\":{}}" : "{\"error\":\"x\",\"id\":\"220\"}";
                else if (body.Contains("\"getLogicEnginePage\"")) json = SampleJson();
                else json = "{\"data\":{}}";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
            }
        }

        [Test]
        public void Client_Anmeldung_und_Abfrage()
        {
            var fake = new X1Fake();
            using (var c = new X1Client("192.0.2.10", fake))
            {
                c.LoginAsync("admin", "geheim", CancellationToken.None).Wait();
                Assert.True(c.LoggedIn);
                var s = c.GetLogicAsync(CancellationToken.None).Result;
                Assert.Equal(2, s.Sheets[0].Nodes.Count);
            }
            Assert.True(fake.Bodies[0].Contains("\"command\":\"getPasswordSalt\"") && fake.Bodies[0].Contains("\"username\":\"admin\""));
            Assert.True(fake.Bodies[1].Contains("\"token\":\"9DD1D4ADE4046F67AB0F68DB117F602FFFF5C555657C0C0803B2EB2E39BA85D8\""));
            Assert.False(fake.Bodies.Any(b => b.Contains("geheim")), "Passwort geht nie im Klartext raus");
        }

        [Test]
        public void Client_nach_Ausfall_neu_aufbauen()
        {
            var fake = new X1Fake();
            using (var c = new X1Client("192.0.2.10", fake))
            {
                c.LoginAsync("admin", "geheim", CancellationToken.None).Wait();
                c.Reset();   // nach Ausfall: abmelden, Verbindung neu
                Assert.False(c.LoggedIn);
                c.LoginAsync("admin", "geheim", CancellationToken.None).Wait();
                Assert.Equal(2, c.GetLogicAsync(CancellationToken.None).Result.Sheets[0].Nodes.Count);
            }
            using (var own = new X1Client("192.0.2.10")) own.Reset();   // eigener HTTP-Client wird ersetzt, ohne Fehler
            Assert.True(new X1Exception("220", "x").Fatal && new X1Exception("237", "x").Fatal && !new X1Exception("215", "x").Fatal);
        }

        [Test]
        public void Client_falsches_Passwort()
        {
            using (var c = new X1Client("192.0.2.10", new X1Fake()))
            {
                Exception ex = null;
                try { c.LoginAsync("admin", "falsch", CancellationToken.None).Wait(); }
                catch (AggregateException e) { ex = e.InnerException; }
                Assert.True(ex is X1Exception && ((X1Exception)ex).Code == "220", "Fehler 220 erwartet");
                Assert.False(c.LoggedIn);
            }
        }

        [Test]
        public void Nur_lesende_Befehle_erlaubt()
        {
            Assert.False(X1Client.AllowedCommands.Contains("restartLogicEngine"));
            Assert.False(X1Client.AllowedCommands.Contains("reboot"));
            Assert.False(X1Client.AllowedCommands.Any(c => c.StartsWith("set", StringComparison.OrdinalIgnoreCase)));
        }
    }
}
