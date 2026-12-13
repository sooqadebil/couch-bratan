using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CouchBratan.Core
{
    public static class JsonStore
    {
        public static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        public static T Load<T>(string path) where T : class, new()
        {
            try
            {
                if (File.Exists(path))
                {
                    var json = File.ReadAllText(path);
                    var v = JsonSerializer.Deserialize<T>(json, Options);
                    if (v != null) return v;
                }
            }
            catch (Exception ex)
            {
                Log.Error("Не удалось прочитать " + path, ex);
                try { File.Copy(path, path + ".broken", true); } catch { }
            }
            return new T();
        }

        public static void Save<T>(string path, T value)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var tmp = path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options));
                File.Move(tmp, path, true);
            }
            catch (Exception ex) { Log.Error("Не удалось сохранить " + path, ex); }
        }

        public static T Clone<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Options), Options);
    }
}
