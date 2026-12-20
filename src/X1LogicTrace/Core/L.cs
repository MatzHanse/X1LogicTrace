using System.Globalization;

namespace X1LogicTrace.Core
{
    /// <summary>
    /// Sprache der Oberfläche: Deutsch oder Englisch. Jeder sichtbare Text steht als Paar <c>L.T("Deutsch", "English")</c>
    /// direkt im Code – keine Ressourcendateien. Gewählt wird beim Start (Einstellung „Lang“, sonst die Windows-Sprache).
    /// </summary>
    public static class L
    {
        /// <summary>true = Englisch.</summary>
        public static bool En { get; set; }

        public static string T(string de, string en) { return En ? en : de; }

        /// <summary>Zahlen- und Datumsformat zur Sprache (Komma bzw. Punkt als Dezimaltrenner).</summary>
        public static CultureInfo Culture { get { return CultureInfo.GetCultureInfo(En ? "en-US" : "de-DE"); } }

        /// <summary>Datum mit Uhrzeit, wie es in der Sprache üblich ist.</summary>
        public static string DateTimeFormat { get { return En ? "yyyy-MM-dd HH:mm:ss" : "dd.MM.yyyy HH:mm:ss"; } }

        /// <summary>Standard beim ersten Start: Deutsch, wenn Windows auf Deutsch läuft, sonst Englisch.</summary>
        public static bool DefaultEn { get { return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "de"; } }
    }
}
