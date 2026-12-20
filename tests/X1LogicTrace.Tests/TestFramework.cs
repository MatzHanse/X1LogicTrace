using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;

namespace X1LogicTrace.Tests
{
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class TestAttribute : Attribute { }

    public class AssertFailed : Exception
    {
        public AssertFailed(string message) : base(message) { }
    }

    /// <summary>Test übersprungen (z.B. Integrationstest ohne Beispieldatei).</summary>
    public class SkipTest : Exception
    {
        public SkipTest(string message) : base(message) { }
    }

    public static class Assert
    {
        public static void True(bool condition, string message = null)
        {
            if (!condition) throw new AssertFailed(message ?? "Erwartet: true");
        }

        public static void False(bool condition, string message = null)
        {
            if (condition) throw new AssertFailed(message ?? "Erwartet: false");
        }

        public static void Equal<T>(T expected, T actual, string message = null)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new AssertFailed((message != null ? message + ": " : "") + "erwartet <" + expected + ">, ist <" + actual + ">");
        }

        public static void NotNull(object o, string message = null)
        {
            if (o == null) throw new AssertFailed(message ?? "Erwartet: nicht null");
        }

        public static void Null(object o, string message = null)
        {
            if (o != null) throw new AssertFailed((message ?? "Erwartet: null") + " (ist <" + o + ">)");
        }

        public static void Contains(string expectedPart, string actual, string message = null)
        {
            if (actual == null || actual.IndexOf(expectedPart, StringComparison.Ordinal) < 0)
                throw new AssertFailed((message != null ? message + ": " : "") + "'" + expectedPart + "' nicht enthalten in '" + Short(actual) + "'");
        }

        public static void DoesNotContain(string part, string actual, string message = null)
        {
            if (actual != null && actual.IndexOf(part, StringComparison.Ordinal) >= 0)
                throw new AssertFailed((message != null ? message + ": " : "") + "'" + part + "' darf nicht enthalten sein");
        }

        public static T Throws<T>(Action a) where T : Exception
        {
            try { a(); }
            catch (T ex) { return ex; }
            catch (Exception ex) { throw new AssertFailed("Erwartet " + typeof(T).Name + ", bekommen " + ex.GetType().Name + ": " + ex.Message); }
            throw new AssertFailed("Erwartet " + typeof(T).Name + ", aber keine Exception");
        }

        private static string Short(string s)
        {
            if (s == null) return "null";
            return s.Length > 300 ? s.Substring(0, 300) + "…" : s;
        }
    }

    /// <summary>
    /// Minimaler Testrunner (keine NuGet-Pakete nötig). Aufruf: X1LogicTrace.Tests.exe [Filter]
    /// Umgebungsvariable X1_GPA_SAMPLE = Pfad zu einem echten GPA-Export für den Integrationstest.
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            var filter = args.Length > 0 ? args[0] : null;
            var tests = typeof(Program).Assembly.GetTypes()
                .Where(t => t.IsClass && t.IsPublic)
                .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                    .Where(m => m.GetCustomAttribute<TestAttribute>() != null)
                    .Select(m => new { Type = t, Method = m }))
                .Where(x => filter == null || (x.Type.Name + "." + x.Method.Name).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(x => x.Type.Name).ThenBy(x => x.Method.Name)
                .ToList();

            int passed = 0, failed = 0, skipped = 0;
            var sw = Stopwatch.StartNew();
            foreach (var t in tests)
            {
                var name = t.Type.Name + "." + t.Method.Name;
                try
                {
                    var instance = t.Method.IsStatic ? null : Activator.CreateInstance(t.Type);
                    t.Method.Invoke(instance, null);
                    passed++;
                    Console.WriteLine("  OK    " + name);
                }
                catch (TargetInvocationException tie)
                {
                    var ex = tie.InnerException;
                    if (ex is SkipTest)
                    {
                        skipped++;
                        Console.WriteLine("  SKIP  " + name + " – " + ex.Message);
                    }
                    else
                    {
                        failed++;
                        Console.WriteLine("  FAIL  " + name + " – " + (ex is AssertFailed ? ex.Message : ex.ToString()));
                    }
                }
            }
            Console.WriteLine();
            Console.WriteLine(passed + " bestanden, " + failed + " fehlgeschlagen, " + skipped + " übersprungen (" + sw.ElapsedMilliseconds + " ms)");
            return failed == 0 ? 0 : 1;
        }
    }
}
