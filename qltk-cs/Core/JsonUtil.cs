using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Web.Script.Serialization;

namespace ModX.AutoSkh.Core
{
    public static class JsonUtil
    {
        public static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        private static DataContractJsonSerializer CreateSerializer<T>()
        {
            var settings = new DataContractJsonSerializerSettings
            {
                UseSimpleDictionaryFormat = true
            };
            return new DataContractJsonSerializer(typeof(T), settings);
        }

        public static string Serialize<T>(T obj)
        {
            var ser = CreateSerializer<T>();
            using (var ms = new MemoryStream())
            {
                ser.WriteObject(ms, obj);
                return Utf8NoBom.GetString(ms.ToArray());
            }
        }

        public static T Deserialize<T>(string json) where T : class
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            string clean = json.Trim().TrimStart('\uFEFF');
            if (clean.Length == 0) return null;
            var ser = CreateSerializer<T>();
            using (var ms = new MemoryStream(Utf8NoBom.GetBytes(clean)))
            {
                return ser.ReadObject(ms) as T;
            }
        }

        public static string SerializeDynamic(object obj)
        {
            var js = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
            return js.Serialize(obj);
        }

        public static object DeserializeObject(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            var js = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
            return js.DeserializeObject(json.Trim().TrimStart('\uFEFF'));
        }

        public static Dictionary<string, object> DeserializeDict(string json)
        {
            return DeserializeObject(json) as Dictionary<string, object>;
        }

        public static T ReadFile<T>(string path) where T : class
        {
            if (!File.Exists(path)) return null;
            try
            {
                string raw = File.ReadAllText(path, Utf8NoBom);
                return Deserialize<T>(raw);
            }
            catch
            {
                return null;
            }
        }

        public static void WriteFileAtomic<T>(string path, T obj)
        {
            WriteBytesAtomic(path, Utf8NoBom.GetBytes(Serialize(obj)));
        }

        public static void WriteTextAtomic(string path, string text)
        {
            WriteBytesAtomic(path, Utf8NoBom.GetBytes(text ?? ""));
        }

        public static void WriteBytesAtomic(string path, byte[] data)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string tmp = path + ".tmp." + Guid.NewGuid().ToString("N").Substring(0, 8);
            File.WriteAllBytes(tmp, data);
            if (File.Exists(path))
            {
                try
                {
                    File.Replace(tmp, path, null, true);
                    return;
                }
                catch
                {
                    File.Delete(path);
                }
            }
            File.Move(tmp, path);
        }

        public static string GetStr(Dictionary<string, object> d, string key, string def = "")
        {
            if (d == null || !d.ContainsKey(key) || d[key] == null) return def;
            return Convert.ToString(d[key]) ?? def;
        }

        public static int GetInt(Dictionary<string, object> d, string key, int def = 0)
        {
            if (d == null || !d.ContainsKey(key) || d[key] == null) return def;
            try { return Convert.ToInt32(d[key]); } catch { return def; }
        }

        public static long GetLong(Dictionary<string, object> d, string key, long def = 0)
        {
            if (d == null || !d.ContainsKey(key) || d[key] == null) return def;
            try { return Convert.ToInt64(d[key]); } catch { return def; }
        }

        public static bool GetBool(Dictionary<string, object> d, string key, bool def = false)
        {
            if (d == null || !d.ContainsKey(key) || d[key] == null) return def;
            if (d[key] is bool) return (bool)d[key];
            string s = Convert.ToString(d[key]).Trim().ToLowerInvariant();
            if (s == "true" || s == "1") return true;
            if (s == "false" || s == "0") return false;
            return def;
        }

        public static Dictionary<string, object> GetObj(Dictionary<string, object> d, string key)
        {
            if (d == null || !d.ContainsKey(key)) return null;
            return d[key] as Dictionary<string, object>;
        }

        public static object[] GetArr(Dictionary<string, object> d, string key)
        {
            if (d == null || !d.ContainsKey(key) || d[key] == null) return null;
            var arr = d[key] as object[];
            if (arr != null) return arr;
            var list = d[key] as ArrayList;
            if (list != null) return list.ToArray();
            return null;
        }
    }
}
