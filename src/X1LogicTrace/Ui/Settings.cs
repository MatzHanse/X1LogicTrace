using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace X1LogicTrace.Ui
{
    /// <summary>
    /// Einstellungen in „X1LogicTrace.ini“ neben der EXE (portabel); ist der Ordner schreibgeschützt,
    /// unter %LocalAppData%\X1LogicTrace. Passwörter werden nie gespeichert.
    /// </summary>
    internal sealed class Settings
    {
        private readonly Dictionary<string, string> _values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly string _file;

        public Settings()
        {
            var exeDir = Path.GetDirectoryName(Application.ExecutablePath) ?? ".";
            _file = Path.Combine(exeDir, "X1LogicTrace.ini");
            if (!File.Exists(_file) && !CanWrite(exeDir))
                _file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "X1LogicTrace", "X1LogicTrace.ini");
            try
            {
                if (File.Exists(_file))
                    foreach (var line in File.ReadAllLines(_file, Encoding.UTF8))
                    {
                        var i = line.IndexOf('=');
                        if (i > 0) _values[line.Substring(0, i).Trim()] = line.Substring(i + 1);
                    }
            }
            catch (Exception) { }
        }

        private static bool CanWrite(string dir)
        {
            try
            {
                var probe = Path.Combine(dir, ".x1logictrace-probe");
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return true;
            }
            catch (Exception) { return false; }
        }

        public string Get(string key, string fallback = "")
        {
            string v;
            return _values.TryGetValue(key, out v) ? v : fallback;
        }

        public int GetInt(string key, int fallback)
        {
            int v;
            return int.TryParse(Get(key), out v) ? v : fallback;
        }

        public void Set(string key, string value)
        {
            _values[key] = (value ?? "").Replace("\r", " ").Replace("\n", " ");
            Save();
        }

        /// <summary>Liste (z. B. Trace-Signale); Einträge Base64, damit Sonderzeichen nichts kaputt machen.</summary>
        public List<string> GetList(string key)
        {
            var v = Get(key);
            if (v.Length == 0) return new List<string>();
            var res = new List<string>();
            foreach (var part in v.Split(';'))
                try { res.Add(Encoding.UTF8.GetString(Convert.FromBase64String(part))); }
                catch (FormatException) { }
            return res;
        }

        public void SetList(string key, IEnumerable<string> items)
        {
            Set(key, string.Join(";", items.Select(i => Convert.ToBase64String(Encoding.UTF8.GetBytes(i ?? "")))));
        }

        private void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file));
                File.WriteAllLines(_file, _values.OrderBy(kv => kv.Key).Select(kv => kv.Key + "=" + kv.Value), new UTF8Encoding(false));
            }
            catch (Exception) { }
        }
    }
}
