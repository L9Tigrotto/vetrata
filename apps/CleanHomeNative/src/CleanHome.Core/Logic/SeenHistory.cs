using System;
using System.Collections.Generic;
using System.Text.Json;
using CleanHome.Core.Json;

namespace CleanHome.Core.Logic
{
    public sealed class SeenHistory
    {
        private readonly Dictionary<string, long> _entries;

        public SeenHistory()
        {
            _entries = new Dictionary<string, long>(StringComparer.Ordinal);
        }

        private SeenHistory(Dictionary<string, long> entries)
        {
            _entries = entries;
        }

        public int Count => _entries.Count;

        public static SeenHistory Parse(string json)
        {
            var map = new Dictionary<string, long>(StringComparer.Ordinal);
            using (var doc = JsonRead.Parse(json))
            {
                if (doc != null && doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (var kv in doc.RootElement.EnumerateObject())
                    {
                        if (kv.Name.Length > 0 && kv.Value.ValueKind == JsonValueKind.Number &&
                            kv.Value.TryGetInt64(out var ts) && ts > 0)
                        {
                            map[kv.Name] = ts;
                        }
                    }
                }
            }
            return new SeenHistory(map);
        }

        public string ToJson() => JsonSerializer.Serialize(_entries);

        public SeenHistory Snapshot() =>
            new SeenHistory(new Dictionary<string, long>(_entries, StringComparer.Ordinal));

        public bool IsSeenRecently(string photoId, long nowMs)
        {
            if (string.IsNullOrEmpty(photoId)) return false;
            return _entries.TryGetValue(photoId, out var ts) && (nowMs - ts) < AppConstants.SeenWindowMs;
        }

        public long GetLastSeenMs(string photoId)
        {
            if (string.IsNullOrEmpty(photoId)) return 0;
            return _entries.TryGetValue(photoId, out var ts) ? ts : 0;
        }

        public void MarkSeen(string photoId, long nowMs)
        {
            if (string.IsNullOrEmpty(photoId)) return;
            var toRemove = new List<string>();
            foreach (var kv in _entries)
            {
                if (nowMs - kv.Value >= AppConstants.SeenWindowMs)
                {
                    toRemove.Add(kv.Key);
                }
            }
            for (var i = 0; i < toRemove.Count; i++)
            {
                _entries.Remove(toRemove[i]);
            }
            _entries[photoId] = nowMs;
        }
    }
}
