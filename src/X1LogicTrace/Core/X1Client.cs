using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace X1LogicTrace.Core
{
    // Gira X1: Logikübersicht lesen (nur lesend).
    // POST /webservice  {"command":"…","data":{…},"keepAlive":true}  →  {"data":{…}} bzw. {"error":…,"id":"Code"}
    // Anmeldung: getPasswordSalt → Hash (Version "1" oder "GDS_1") → Token → doAuthenticateSession (Sitzung per Cookie).
    // Logik: getLogicEnginePage → data.content = panel/title/data-table/table-Elemente.

    /// <summary>Hash- und Token-Bildung wie in der Geräte-Webseite.</summary>
    public static class X1Auth
    {
        public static string PasswordHash(string version, string password, string salt)
        {
            password = password ?? "";
            salt = salt ?? "";
            if (version == "GDS_1")
            {
                using (var sha = SHA256.Create())
                {
                    var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(password + salt));
                    var b64 = Convert.ToBase64String(bytes);
                    return b64.Substring(0, Math.Min(43, b64.Length));
                }
            }
            // Version "1" (X1)
            return Sha256Hex(Sha256Hex(password) + "+" + salt);
        }

        public static string AuthToken(string passwordHash, string sessionSalt)
        {
            return Sha256Hex(passwordHash + "+" + (sessionSalt ?? "")).ToUpperInvariant();
        }

        public static string Sha256Hex(string s)
        {
            using (var sha = SHA256.Create())
            {
                var b = sha.ComputeHash(Encoding.UTF8.GetBytes(s ?? ""));
                var sb = new StringBuilder(b.Length * 2);
                foreach (var x in b) sb.Append(x.ToString("x2"));
                return sb.ToString();
            }
        }
    }

    public sealed class X1Port
    {
        public bool IsInput;
        public string Name;
        public string Value;
        public string Connections;
    }

    public sealed class X1Node
    {
        public string Sheet;

        /// <summary>Position auf dem Blatt (0-basiert) – Teil des Schlüssels für Änderungen/Trace, stabil über Abfragen hinweg.</summary>
        public int Index;
        public string Name;
        public string Type;
        public string Version;
        public string LastRun;
        public readonly List<X1Port> Ports = new List<X1Port>();

        /// <summary>Kurzer Typname (letzter Teil, z. B. „AndGate“).</summary>
        public string ShortType
        {
            get
            {
                if (string.IsNullOrEmpty(Type)) return "";
                var i = Type.LastIndexOf('.');
                return i >= 0 ? Type.Substring(i + 1) : Type;
            }
        }
    }

    public sealed class X1Sheet
    {
        public string Name;
        public readonly List<X1Node> Nodes = new List<X1Node>();
    }

    public sealed class X1LogicSnapshot
    {
        public DateTime FetchedAt;
        public readonly List<KeyValuePair<string, string>> Status = new List<KeyValuePair<string, string>>();
        public readonly List<X1Sheet> Sheets = new List<X1Sheet>();
        public readonly List<string> Alerts = new List<string>();

        public IEnumerable<X1Node> Nodes { get { return Sheets.SelectMany(s => s.Nodes); } }
        public int PortCount { get { return Nodes.Sum(n => n.Ports.Count); } }
    }

    /// <summary>Wertet die generische Antwort von getLogicEnginePage aus. Geheime Eingänge (Passwort, Token …) werden maskiert.</summary>
    public static class X1LogicParser
    {
        public static X1LogicSnapshot Parse(string json)
        {
            var root = Deserialize(json);
            return Parse(root);
        }

        public static object Deserialize(string json)
        {
            return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 512 }.DeserializeObject(json ?? "");
        }

        public static X1LogicSnapshot Parse(object root)
        {
            var snap = new X1LogicSnapshot { FetchedAt = DateTime.Now };
            var content = FindContent(root);
            if (content == null) throw new FormatException(L.T("Antwort enthält kein „content“ – unbekanntes Format.", "Response contains no “content” – unknown format."));
            foreach (var el in content.OfType<Dictionary<string, object>>())
                Top(el, snap);
            return snap;
        }

        /// <summary>{"data":{"content":[…]}} oder {"content":[…]} oder gleich das Array.</summary>
        private static IList FindContent(object root)
        {
            var list = root as IList;
            if (list != null) return list;
            var d = root as Dictionary<string, object>;
            if (d == null) return null;
            object v;
            if (d.TryGetValue("content", out v) && v is IList) return (IList)v;
            if (d.TryGetValue("data", out v)) return FindContent(v);
            return null;
        }

        private static string Type(Dictionary<string, object> el) { return Str(el, "type"); }

        private static void Top(Dictionary<string, object> el, X1LogicSnapshot snap)
        {
            var type = Type(el);
            if (type == "alert") { snap.Alerts.Add(Label(Str(el, "title")) + (Str(el, "detail") != null ? ": " + Str(el, "detail") : "")); return; }
            if (type != "panel") { if (type == "data-table") AddStatus(el, snap); return; }
            var children = (el.ContainsKey("children") ? el["children"] as IList : null) ?? new ArrayList();
            var items = children.OfType<Dictionary<string, object>>().ToList();
            // ein Logikblatt enthält Baustein-Titel; sonst ist es Status/Pakete
            if (!items.Any(c => Type(c) == "title"))
            {
                foreach (var c in items.Where(c => Type(c) == "data-table")) AddStatus(c, snap);
                foreach (var c in items.Where(c => Type(c) == "panel")) Top(c, snap);
                return;
            }
            var sheet = new X1Sheet { Name = Label(Str(el, "title")) ?? "" };
            X1Node node = null;
            foreach (var c in items)
            {
                switch (Type(c))
                {
                    case "title":
                        node = new X1Node { Sheet = sheet.Name, Name = Label(Str(c, "title")) ?? "", Index = sheet.Nodes.Count };
                        sheet.Nodes.Add(node);
                        break;
                    case "data-table":
                        if (node == null) break;
                        foreach (var e in Entries(c))
                        {
                            var k = Key(e.Key);
                            if (k == "node-type") node.Type = e.Value;
                            else if (k == "version") node.Version = e.Value;
                            else if (k == "executed") node.LastRun = e.Value;
                        }
                        break;
                    case "table":
                        if (node == null) break;
                        AddPorts(c, node);
                        break;
                }
            }
            snap.Sheets.Add(sheet);
        }

        private static void AddStatus(Dictionary<string, object> el, X1LogicSnapshot snap)
        {
            foreach (var e in Entries(el))
            {
                var k = Key(e.Key);
                if (k == "started-at" || k == "config-at" || k == "num-pages" || k == "num-nodes")
                    snap.Status.Add(new KeyValuePair<string, string>(StatusLabel(k), e.Value));
            }
        }

        private static string StatusLabel(string k)
        {
            switch (k)
            {
                case "started-at": return L.T("Dienst gestartet am", "Service started");
                case "config-at": return L.T("Konfiguration geladen am", "Configuration loaded");
                case "num-pages": return L.T("Anzahl der Blätter", "Number of sheets");
                case "num-nodes": return L.T("Anzahl der Bausteine", "Number of blocks");
                default: return k;
            }
        }

        private static IEnumerable<KeyValuePair<string, string>> Entries(Dictionary<string, object> el)
        {
            var list = el.ContainsKey("entries") ? el["entries"] as IList : null;
            if (list == null) yield break;
            foreach (var e in list.OfType<Dictionary<string, object>>())
                yield return new KeyValuePair<string, string>(Str(e, "label"), Val(e.ContainsKey("value") ? e["value"] : null));
        }

        private static void AddPorts(Dictionary<string, object> table, X1Node node)
        {
            var header = table.ContainsKey("header") ? table["header"] as IList : null;
            var body = table.ContainsKey("body") ? table["body"] as IList : null;
            if (body == null) return;
            var cols = header == null ? new List<string>() : header.OfType<Dictionary<string, object>>().Select(h => Key(Str(h, "value"))).ToList();
            int iName = cols.FindIndex(c => c == "input-name" || c == "output-name");
            int iVal = cols.IndexOf("value"), iCon = cols.IndexOf("connections");
            if (iName < 0) iName = 0;
            if (iVal < 0) iVal = 1;
            if (iCon < 0) iCon = 2;
            var isInput = cols.Contains("input-name");
            foreach (var row in body.OfType<IList>())
            {
                var cells = row.Cast<object>().Select(c => c as Dictionary<string, object>).Select(c => c == null ? null : Val(c.ContainsKey("value") ? c["value"] : null)).ToList();
                Func<int, string> at = i => i >= 0 && i < cells.Count ? cells[i] : null;
                var name = at(iName) ?? "";
                node.Ports.Add(new X1Port
                {
                    IsInput = isInput,
                    Name = name,
                    Value = Secrets.Mask(name, at(iVal) ?? ""),
                    Connections = at(iCon) ?? ""
                });
            }
        }

        /// <summary>„logic.node-type“ → „node-type“; deutsche/englische Klartexte auf dieselben Schlüssel abbilden.</summary>
        public static string Key(string label)
        {
            if (string.IsNullOrEmpty(label)) return "";
            var l = label.Trim();
            if (l.StartsWith("logic.", StringComparison.OrdinalIgnoreCase)) return l.Substring(6).ToLowerInvariant();
            switch (l.ToLowerInvariant())
            {
                case "bausteintyp": case "node type": return "node-type";
                case "version": return "version";
                case "letzte ausführung": case "last execution": case "executed": return "executed";
                case "eingangsname": case "input name": return "input-name";
                case "ausgangsname": case "output name": return "output-name";
                case "wert": case "value": return "value";
                case "verbindungen": case "connections": return "connections";
                case "dienst gestartet am": return "started-at";
                case "konfiguration geladen am": return "config-at";
                case "anzahl der blätter": return "num-pages";
                case "anzahl der bausteine": return "num-nodes";
                default: return l.ToLowerInvariant();
            }
        }

        private static string Label(string s) { return s; }

        private static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) && v != null ? Val(v) : null;
        }

        /// <summary>Wert als Text: Zahlen invariant, Listen zeilenweise, Datumsangaben (ISO) lokal.</summary>
        public static string Val(object v)
        {
            if (v == null) return "";
            var s = v as string;
            if (s != null)
            {
                DateTime dt;
                if (s.Length >= 19 && s[4] == '-' && s[10] == 'T' &&
                    DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out dt))
                    return dt.ToLocalTime().ToString(L.En ? "yyyy-MM-dd HH:mm:ss" : "dd.MM.yyyy, HH:mm:ss", L.Culture);
                return s;
            }
            if (v is bool) return (bool)v ? "true" : "false";
            if (v is IList) return string.Join("\n", ((IList)v).Cast<object>().Select(Val));
            var d = v as Dictionary<string, object>;
            if (d != null)
            {
                object x;
                if (d.TryGetValue("value", out x)) return Val(x);
                return string.Join(", ", d.Select(p => p.Key + "=" + Val(p.Value)));
            }
            var f = v as IFormattable;
            return f != null ? f.ToString(null, CultureInfo.InvariantCulture) : v.ToString();
        }

        /// <summary>Rohantwort mit maskierten geheimen Eingängen (für die Fehlersuche; nie mit Klartext-Passwörtern speichern).</summary>
        public static string MaskedJson(string json)
        {
            var root = Deserialize(json);
            MaskTree(root);
            return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 512 }.Serialize(root);
        }

        private static void MaskTree(object o)
        {
            var d = o as Dictionary<string, object>;
            if (d != null)
            {
                object body;
                if (d.TryGetValue("body", out body) && body is IList)
                {
                    foreach (var row in ((IList)body).OfType<IList>())
                    {
                        var cells = row.OfType<Dictionary<string, object>>().ToList();
                        if (cells.Count < 2) continue;
                        var name = Val(cells[0].ContainsKey("value") ? cells[0]["value"] : null);
                        if (Secrets.IsSecret(name))
                            foreach (var c in cells.Skip(1).Take(1)) if (c.ContainsKey("value")) c["value"] = Secrets.MaskText;
                    }
                }
                foreach (var k in d.Keys.ToList())
                {
                    if (Secrets.IsSecret(k) && d[k] is string) d[k] = Secrets.MaskText;
                    else MaskTree(d[k]);
                }
                return;
            }
            var l = o as IList;
            if (l != null) foreach (var x in l) MaskTree(x);
        }
    }

    /// <summary>Wertänderungen zwischen zwei Abfragen (Schlüssel: Blatt / Baustein-Nr. / E|A / Anschluss).</summary>
    public static class X1LogicDiff
    {
        public static string PortKey(X1Node n, int nodeIndex, X1Port p)
        {
            return n.Sheet + "\u001f" + nodeIndex + "\u001f" + n.Name + "\u001f" + (p.IsInput ? "E" : "A") + "\u001f" + p.Name;
        }

        public static Dictionary<string, string> Values(X1LogicSnapshot s)
        {
            var d = new Dictionary<string, string>();
            foreach (var sh in s.Sheets)
                for (int i = 0; i < sh.Nodes.Count; i++)
                    foreach (var p in sh.Nodes[i].Ports)
                        d[PortKey(sh.Nodes[i], i, p)] = p.Value;
            return d;
        }

        /// <summary>Schlüssel aller Anschlüsse, deren Wert sich geändert hat (neue zählen nicht).</summary>
        public static HashSet<string> Changed(X1LogicSnapshot before, X1LogicSnapshot after)
        {
            var res = new HashSet<string>();
            if (before == null || after == null) return res;
            var a = Values(before);
            foreach (var kv in Values(after))
            {
                string old;
                if (a.TryGetValue(kv.Key, out old) && old != kv.Value) res.Add(kv.Key);
            }
            return res;
        }
    }

    /// <summary>Webservice des Gira X1 (nur lesende Befehle + Anmeldung).</summary>
    public sealed class X1Client : IDisposable
    {
        private HttpClient _http;
        private readonly bool _ownHandler;
        private readonly Uri _url;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 512 };

        /// <summary>Befehle, die dieser Client senden darf – alles andere wird abgewiesen (kein Neustart, kein Schreiben).</summary>
        public static readonly string[] AllowedCommands = { "getPasswordSalt", "doAuthenticateSession", "getLogicEnginePage", "doCloseSession", "getDeviceInfo" };

        public X1Client(string host, HttpMessageHandler handler = null)
        {
            if (string.IsNullOrWhiteSpace(host)) throw new ArgumentException(L.T("Host des Gira X1 fehlt.", "Host of the Gira X1 missing."));
            var h = host.Trim().TrimEnd('/');
            if (!h.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !h.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) h = "http://" + h;
            _url = new Uri(h + "/webservice");
            _ownHandler = handler == null;
            _http = handler != null ? new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) } : NewHttp();
        }

        private static HttpClient NewHttp()
        {
            return new HttpClient(new HttpClientHandler { CookieContainer = new CookieContainer(), UseCookies = true }) { Timeout = TimeSpan.FromSeconds(30) };
        }

        /// <summary>
        /// Verbindung komplett neu aufbauen (nach einem Ausfall, z. B. Neustart des X1 oder Projektübertragung aus dem GPA):
        /// sonst nutzt der HTTP-Client unter Umständen weiter eine abgebrochene Verbindung. Danach neu anmelden.
        /// </summary>
        public void Reset()
        {
            LoggedIn = false;
            if (!_ownHandler) return;
            var old = _http;
            _http = NewHttp();
            old.Dispose();
        }

        public bool LoggedIn { get; private set; }

        /// <summary>Letzte Rohantwort von getLogicEnginePage (für „Rohdaten speichern“, dann maskiert).</summary>
        public string LastRaw { get; private set; }

        public async Task LoginAsync(string user, string password, CancellationToken ct)
        {
            var salt = await RequestAsync("getPasswordSalt", new Dictionary<string, object> { { "username", user ?? "" } }, ct).ConfigureAwait(false) as Dictionary<string, object>;
            if (salt == null) throw new InvalidOperationException(L.T("Gira X1: keine Antwort auf getPasswordSalt.", "Gira X1: no response to getPasswordSalt."));
            var version = X1LogicParser.Val(Get(salt, "version"));
            var hash = X1Auth.PasswordHash(version, password, X1LogicParser.Val(Get(salt, "salt")));
            var token = X1Auth.AuthToken(hash, X1LogicParser.Val(Get(salt, "sessionSalt")));
            await RequestAsync("doAuthenticateSession", new Dictionary<string, object> { { "username", user ?? "" }, { "token", token } }, ct).ConfigureAwait(false);
            LoggedIn = true;
        }

        public async Task<X1LogicSnapshot> GetLogicAsync(CancellationToken ct)
        {
            var raw = await RawAsync("getLogicEnginePage", null, ct).ConfigureAwait(false);
            LastRaw = raw;
            var root = _json.DeserializeObject(raw);
            ThrowIfError(root, "getLogicEnginePage");
            return X1LogicParser.Parse(root);
        }

        public async Task LogoutAsync()
        {
            if (!LoggedIn) return;
            LoggedIn = false;
            try { using (var cts = new CancellationTokenSource(3000)) await RequestAsync("doCloseSession", null, cts.Token).ConfigureAwait(false); }
            catch (Exception) { }
        }

        private static object Get(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) ? v : null; }

        private async Task<object> RequestAsync(string command, object data, CancellationToken ct)
        {
            var raw = await RawAsync(command, data, ct).ConfigureAwait(false);
            var root = _json.DeserializeObject(raw);
            ThrowIfError(root, command);
            var d = root as Dictionary<string, object>;
            object v;
            return d != null && d.TryGetValue("data", out v) ? v : root;
        }

        private async Task<string> RawAsync(string command, object data, CancellationToken ct)
        {
            if (Array.IndexOf(AllowedCommands, command) < 0) throw new InvalidOperationException(L.T("Befehl nicht erlaubt: ", "Command not allowed: ") + command);
            var payload = new Dictionary<string, object> { { "command", command }, { "keepAlive", true } };
            if (data != null) payload["data"] = data;
            using (var content = new StringContent(_json.Serialize(payload), Encoding.UTF8, "text/plain"))
            using (var resp = await _http.PostAsync(_url, content, ct).ConfigureAwait(false))
            {
                if (!resp.IsSuccessStatusCode) throw new HttpRequestException("Gira X1: HTTP " + (int)resp.StatusCode + L.T(" bei ", " on ") + command);
                return await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
        }

        private static void ThrowIfError(object root, string command)
        {
            var d = root as Dictionary<string, object>;
            if (d == null || d.ContainsKey("data") && d["data"] is Dictionary<string, object>) return;
            object id, err;
            if (d.TryGetValue("id", out id) && d.TryGetValue("error", out err))
                throw new X1Exception(X1LogicParser.Val(id), command);
        }

        public void Dispose() { _http.Dispose(); }
    }

    public sealed class X1Exception : Exception
    {
        public X1Exception(string code, string command) : base(Describe(code, command)) { Code = code; }

        public string Code { get; private set; }

        /// <summary>Sitzung abgelaufen → neu anmelden.</summary>
        public bool SessionExpired { get { return Code == "215"; } }

        /// <summary>Anmeldung abgelehnt (falscher Benutzer/Passwort) oder Verschlüsselung nicht unterstützt – Weiterversuchen ist sinnlos.</summary>
        public bool Fatal { get { return Code == "220" || Code == "237"; } }

        private static string Describe(string code, string command)
        {
            switch (code)
            {
                case "215": return L.T("Gira X1: Sitzung abgelaufen (215) – neu anmelden.", "Gira X1: session expired (215) – signing in again.");
                case "216": case "220": return L.T("Gira X1: Anmeldung fehlgeschlagen (", "Gira X1: sign-in failed (") + code + L.T(") – Benutzer/Passwort prüfen.", ") – check user/password.");
                case "219": return L.T("Gira X1: zu viele Anmeldeversuche (219) – kurz warten.", "Gira X1: too many sign-in attempts (219) – wait a moment.");
                case "237": return L.T("Gira X1: verschlüsselte Verbindung verlangt (237) – wird noch nicht unterstützt.", "Gira X1: encrypted connection required (237) – not supported yet.");
                default: return L.T("Gira X1: Fehler ", "Gira X1: error ") + code + L.T(" bei ", " on ") + command + ".";
            }
        }
    }
}
