using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace X1LogicTrace.Core
{
    /// <summary>
    /// Zeichnung eines Logikblatts (Positionen, Anschlüsse, Linienführung) – aus dem GPA-Projekt oder automatisch
    /// aus den Verbindungen des X1 angeordnet. Enthält keine Parameterwerte; die Werte kommen live vom X1.
    /// </summary>
    public class LogicSheetLayout
    {
        public LogicSheetLayout()
        {
            Nodes = new List<LogicNodeLayout>();
            Connections = new List<LogicConnectionLayout>();
        }

        public string Id { get; set; }
        public string Name { get; set; }
        public bool Active { get; set; }
        public List<LogicNodeLayout> Nodes { get; set; }
        public List<LogicConnectionLayout> Connections { get; set; }
    }

    public class LogicNodeLayout
    {
        public LogicNodeLayout()
        {
            Inputs = new List<string>();
            Outputs = new List<string>();
            Unreported = new List<string>();
        }

        /// <summary>
        /// Nur bei automatischer Anordnung: Anschlüsse mit Verbindung(en), die der X1 nicht nennt („E:Name“ / „A:Name“) –
        /// die Logikseite lässt den Text bei mehreren Verbindungen an einem Anschluss leer. Wird mit „⋯“ markiert.
        /// </summary>
        public List<string> Unreported { get; set; }

        public string Id { get; set; }
        public string Name { get; set; }
        public string Type { get; set; }
        public double X { get; set; }
        public double Y { get; set; }

        /// <summary>Sichtbare Eingänge in Reihenfolge (wie im GPA gezeichnet).</summary>
        public List<string> Inputs { get; set; }

        public List<string> Outputs { get; set; }

        /// <summary>Farbe im GPA (#AARRGGBB), weiß = Standard.</summary>
        public string Color { get; set; }

        /// <summary>Text eines Notiz-Bausteins.</summary>
        public string Notes { get; set; }

        /// <summary>Konverter: sitzt am Ausgang <see cref="PortName"/> des Bausteins <see cref="ParentId"/>.</summary>
        public bool IsConverter { get; set; }
        public string ParentId { get; set; }
        public string PortName { get; set; }

        public bool IsNote { get { return Type != null && Type.EndsWith(".NoteNode", StringComparison.Ordinal); } }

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

    public class LogicConnectionLayout
    {
        public string From { get; set; }
        public string To { get; set; }
        public string FromName { get; set; }
        public string ToName { get; set; }

        /// <summary>Linienpunkte aus dem GPA, „x,y x,y …“ (leer = selbst führen).</summary>
        public string Points { get; set; }

        public List<KeyValuePair<double, double>> PointList()
        {
            var res = new List<KeyValuePair<double, double>>();
            if (string.IsNullOrWhiteSpace(Points)) return res;
            foreach (var p in Points.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var xy = p.Split(',');
                double x, y;
                if (xy.Length == 2 && double.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x)
                    && double.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y))
                    res.Add(new KeyValuePair<double, double>(x, y));
            }
            return res;
        }
    }

    /// <summary>
    /// Geometrie wie im GPA-Logikeditor (aus den Linienenden echter Projekte vermessen):
    /// Eingänge bei X+13, Ausgänge bei X+310 (mit Konverter X+330), erste Zeile Y+47, je Zeile 24.
    /// </summary>
    public static class LogicGeometry
    {
        public const double InX = 13, OutX = 310, ConverterOutX = 330, FirstRow = 47, Row = 24, Header = 35;

        public static int Rows(LogicNodeLayout n) { return Math.Max(1, Math.Max(n.Inputs.Count, n.Outputs.Count)); }

        public static double Height(LogicNodeLayout n) { return Header + Rows(n) * Row + 2; }

        public static double PortY(LogicNodeLayout n, int index) { return n.Y + FirstRow + index * Row; }
    }
}
