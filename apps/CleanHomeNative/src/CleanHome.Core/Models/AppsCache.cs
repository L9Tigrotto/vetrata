using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using CleanHome.Core.Json;

namespace CleanHome.Core.Models
{
    public sealed class AppsCache
    {
        public long TimestampMs { get; }
        public IReadOnlyList<AppEntry> Apps { get; }

        public AppsCache(long timestampMs, IReadOnlyList<AppEntry> apps)
        {
            TimestampMs = timestampMs;
            Apps = apps ?? new List<AppEntry>();
        }

        public static bool IsFresh(long timestampMs, long nowMs, long maxAgeMs)
        {
            return timestampMs > 0 && nowMs >= timestampMs && (nowMs - timestampMs) < maxAgeMs;
        }

        public bool IsFresh(long nowMs, long maxAgeMs) => IsFresh(TimestampMs, nowMs, maxAgeMs);

        public static AppsCache Parse(string json)
        {
            using (var doc = JsonRead.Parse(json))
            {
                if (doc == null) return null;
                var ts = doc.RootElement.Long("t");
                var rawList = doc.RootElement.Arr("apps");
                if (ts == null || rawList == null) return null;

                var apps = new List<AppEntry>();
                foreach (var item in rawList.Value.EnumerateArray())
                {
                    var id = item.Str("id");
                    var name = item.Str("name");
                    if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name)) continue;
                    apps.Add(new AppEntry(id, name, item.Str("iconPath") ?? string.Empty));
                }
                return apps.Count > 0 ? new AppsCache(ts.Value, apps) : null;
            }
        }

        public string ToJson()
        {
            return JsonSerializer.Serialize(new
            {
                t = TimestampMs,
                apps = Apps.Select(a => new { id = a.Id, name = a.Name, iconPath = a.IconPath })
            });
        }
    }
}
