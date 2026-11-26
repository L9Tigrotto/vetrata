using System.Text.Json;

namespace CleanHome.Core.Json
{
    // Tolerant reads over System.Text.Json: a missing or wrong-typed field gives null instead of
    // throwing, so one bad entry in a stored file never throws the whole file away.
    public static class JsonRead
    {
        public static JsonDocument Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try { return JsonDocument.Parse(json); }
            catch (JsonException) { return null; }
        }

        public static JsonElement? Get(this JsonElement e, string name, JsonValueKind kind)
        {
            return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == kind
                ? v : (JsonElement?)null;
        }

        public static string Str(this JsonElement e, string name) => e.Get(name, JsonValueKind.String)?.GetString();

        public static int? Int(this JsonElement e, string name)
        {
            var v = e.Get(name, JsonValueKind.Number);
            return v.HasValue && v.Value.TryGetInt32(out var i) ? i : (int?)null;
        }

        public static long? Long(this JsonElement e, string name)
        {
            var v = e.Get(name, JsonValueKind.Number);
            return v.HasValue && v.Value.TryGetInt64(out var l) ? l : (long?)null;
        }

        public static bool? Bool(this JsonElement e, string name)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return null;
            if (v.ValueKind == JsonValueKind.True) return true;
            if (v.ValueKind == JsonValueKind.False) return false;
            return null;
        }

        public static JsonElement? Arr(this JsonElement e, string name) => e.Get(name, JsonValueKind.Array);
    }
}
