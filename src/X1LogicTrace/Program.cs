using System;
using System.Windows.Forms;

namespace X1LogicTrace
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            ToolStripManager.Renderer = new Ui.DarkMenuRenderer();
            Application.ThreadException += (s, e) => Crash(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Crash(e.ExceptionObject as Exception);
            // Sprache vor dem Aufbau des Fensters festlegen (alle Texte werden beim Aufbau gesetzt)
            var lang = new Ui.Settings().Get("Lang", "");
            Core.L.En = lang.Length == 0 ? Core.L.DefaultEn : lang == "en";
            Application.Run(new Ui.MainForm());
        }

        private static void Crash(Exception ex)
        {
            MessageBox.Show(Core.L.T("Unerwarteter Fehler:\n\n", "Unexpected error:\n\n") + (ex != null ? ex.Message : "?"), "X1 Logik Trace", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
