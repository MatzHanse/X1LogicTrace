using System.Linq;

namespace X1LogicTrace.Core
{
    /// <summary>Werte von Eingängen mit Passwort/Token/Schlüssel im Namen werden nie angezeigt oder gespeichert.</summary>
    public static class Secrets
    {
        public const string MaskText = "••••••";

        private static readonly string[] Words = { "passw", "pwd", "kennwort", "secret", "token", "apikey", "api_key", "api-key", "credential" };

        public static bool IsSecret(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            var n = name.ToLowerInvariant();
            return Words.Any(n.Contains) || n.EndsWith("key");
        }

        public static string Mask(string name, string value)
        {
            if (value == null) return null;
            return IsSecret(name) && value.Length > 0 ? MaskText : value;
        }
    }
}
