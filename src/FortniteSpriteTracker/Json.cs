using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;

namespace SpriteTracker
{
    /// <summary>Loose JSON: objects are Dictionary&lt;string, object&gt;, arrays object[] (JavaScriptSerializer).</summary>
    public static class J
    {
        static readonly JavaScriptSerializer Ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 512 };

        public static object Parse(string s) => string.IsNullOrWhiteSpace(s) ? null : Ser.DeserializeObject(s);
        public static string Write(object o) => Ser.Serialize(o);

        public static Dictionary<string, object> D(object o) => o as Dictionary<string, object>;
        public static Dictionary<string, object> NewD() => new Dictionary<string, object>();

        public static object Get(object o, string key)
        {
            var d = D(o);
            return d != null && d.TryGetValue(key, out var v) ? v : null;
        }

        public static Dictionary<string, object> GetD(object o, string key) => D(Get(o, key));
        public static string Str(object o) => o as string ?? (o == null ? null : Convert.ToString(o, CultureInfo.InvariantCulture));

        public static long? Long(object o)
        {
            switch (o)
            {
                case null: return null;
                case int i: return i;
                case long l: return l;
                case decimal m: return (long)m;
                case double d: return (long)d;
                case string s when long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var r): return r;
                default: return null;
            }
        }

        public static double? Dbl(object o)
        {
            switch (o)
            {
                case null: return null;
                case int i: return i;
                case long l: return l;
                case decimal m: return (double)m;
                case double d: return d;
                default: return null;
            }
        }

        /// <summary>Python truthiness for the values this app stores (bool, numbers, strings).</summary>
        public static bool Truthy(object o)
        {
            switch (o)
            {
                case null: return false;
                case bool b: return b;
                case string s: return s.Length > 0;
                default: return (Dbl(o) ?? 1) != 0;
            }
        }

        public static object[] Arr(object o) => o as object[] ?? (o as ArrayList)?.ToArray();
    }

    /// <summary>Files embedded in the exe (sprites.json, app.ico, icons/*.png).</summary>
    public static class Res
    {
        static readonly Assembly Asm = typeof(Res).Assembly;
        public static Stream Open(string name) => Asm.GetManifestResourceStream(name);

        public static string Text(string name)
        {
            using (var s = Open(name))
            using (var r = new StreamReader(s, Encoding.UTF8))
                return r.ReadToEnd();
        }
    }
}
