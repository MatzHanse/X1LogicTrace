using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;

namespace X1LogicTrace.Core
{
    /// <summary>
    /// Liest aus einem GPA-Projektexport (.gpa = ZIP) nur die Logikblätter: Bausteine mit Position und sichtbaren
    /// Anschlüssen, Verbindungen mit Linienführung, Notizen. Parameterwerte werden nicht gelesen.
    ///   projects/$Projekt/applications/$App/logic/$Logik/logicpages/$Blatt.xml
    ///   …/logicpages/$Blatt/logicnodes/*.xml   und   …/logicpages/$Blatt/logicconnections/*.xml
    /// </summary>
    public static class GpaReader
    {
        private static readonly XNamespace Conf = "http://service.schema.gira.de/configuration";

        public static List<LogicSheetLayout> Read(string path)
        {
            using (var fs = File.OpenRead(path))
                return Read(fs);
        }

        public static List<LogicSheetLayout> Read(Stream stream)
        {
            var result = new List<LogicSheetLayout>();
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
                foreach (var e in zip.Entries) entries[e.FullName.Replace('\\', '/')] = e;
                var pages = entries.Keys.Where(IsPage).ToList();
                if (pages.Count == 0 && !entries.Keys.Any(k => k.StartsWith("projects/", StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException(L.T("Das ist kein GPA-Projektexport (keine Ordnerstruktur „projects/…“ gefunden).", "This is not a GPA project export (no “projects/…” folder structure found)."));
                foreach (var pf in pages)
                {
                    var x = Load(entries[pf]);
                    var deviceId = Text(x, "DeviceId");
                    Guid g;
                    var draft = string.IsNullOrWhiteSpace(deviceId) || (Guid.TryParse(deviceId, out g) && g == Guid.Empty);
                    var sheet = new LogicSheetLayout
                    {
                        Id = Text(x, "EntityId"),
                        Name = (Text(x, "LogicPageName") ?? Text(x, "EntityName") ?? "").Trim(),
                        Active = !draft && !string.Equals(Text(x, "IsActive"), "False", StringComparison.OrdinalIgnoreCase)
                    };
                    var dir = pf.Substring(0, pf.Length - 4) + "/";
                    foreach (var nf in Children(entries, dir + "logicnodes/"))
                        sheet.Nodes.Add(Node(Load(nf)));
                    foreach (var cf in Children(entries, dir + "logicconnections/"))
                        sheet.Connections.Add(Connection(Load(cf)));
                    result.Add(sheet);
                }
            }
            result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return result;
        }

        private static bool IsPage(string k)
        {
            var parts = k.Split('/');
            // projects/$p/applications/$a/logic/$l/logicpages/$s.xml
            return parts.Length == 8 && parts[0].Equals("projects", StringComparison.OrdinalIgnoreCase)
                   && parts[4].Equals("logic", StringComparison.OrdinalIgnoreCase)
                   && parts[6].Equals("logicpages", StringComparison.OrdinalIgnoreCase)
                   && parts[7].EndsWith(".xml", StringComparison.OrdinalIgnoreCase);
        }

        private static IEnumerable<ZipArchiveEntry> Children(Dictionary<string, ZipArchiveEntry> entries, string prefix)
        {
            return entries.Where(kv => kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                                       && kv.Key.IndexOf('/', prefix.Length) < 0
                                       && kv.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                .OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Value);
        }

        private static XElement Load(ZipArchiveEntry e)
        {
            using (var s = e.Open())
                return XDocument.Load(s).Root;
        }

        private static string Text(XElement x, string name)
        {
            var e = x.Element(Conf + name);
            return e == null ? null : e.Value;
        }

        private static double Num(string s)
        {
            double v;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        private static LogicNodeLayout Node(XElement x)
        {
            var isConverter = string.Equals(Text(x, "IsConverter"), "True", StringComparison.OrdinalIgnoreCase);
            var n = new LogicNodeLayout
            {
                Id = Text(x, "EntityId"),
                Name = (Text(x, "NodeName") ?? Text(x, "EntityName") ?? "").Trim(),
                Type = Text(x, "Type"),
                Color = Text(x, "SelectedNodeColor"),
                IsConverter = isConverter,
                ParentId = isConverter ? Text(x, "ParentNode") : null,
                PortName = isConverter ? Text(x, "PortName") : null
            };
            var notes = Text(x, "Notes");
            n.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
            var loc = x.Element(Conf + "Location");
            if (loc != null)
            {
                n.X = Num((string)loc.Element(Conf + "X"));
                n.Y = Num((string)loc.Element(Conf + "Y"));
            }
            n.Inputs.AddRange(Visible(x.Element(Conf + "Inputs")));
            n.Outputs.AddRange(Visible(x.Element(Conf + "Outputs")));
            return n;
        }

        private static IEnumerable<string> Visible(XElement list)
        {
            if (list == null) return Enumerable.Empty<string>();
            return list.Elements(Conf + "Parameter")
                .Where(p => string.Equals((string)p.Attribute("IsVisible"), "True", StringComparison.OrdinalIgnoreCase))
                .Select(p => (string)p.Attribute("Name"));
        }

        private static LogicConnectionLayout Connection(XElement c)
        {
            var points = new List<string>();
            var segs = c.Element(Conf + "Segments");
            if (segs != null)
                foreach (var s in segs.Elements(Conf + "Segment"))
                {
                    var xy = ((string)s.Attribute("EndPoint") ?? "").Split(',');
                    if (xy.Length == 2) points.Add(Num(xy[0]).ToString(CultureInfo.InvariantCulture) + "," + Num(xy[1]).ToString(CultureInfo.InvariantCulture));
                }
            return new LogicConnectionLayout
            {
                From = Text(c, "From"),
                To = Text(c, "To"),
                FromName = Text(c, "FromName"),
                ToName = Text(c, "ToName"),
                Points = points.Count == 0 ? null : string.Join(" ", points)
            };
        }
    }
}
