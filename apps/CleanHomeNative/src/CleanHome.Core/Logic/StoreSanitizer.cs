using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using CleanHome.Core.Json;
using CleanHome.Core.Models;

namespace CleanHome.Core.Logic
{
    public static class StoreSanitizer
    {
        public static StoreState Load(string json)
        {
            var result = new StoreState();
            using (var doc = JsonRead.Parse(json))
            {
                if (doc == null) return result;
                var root = doc.RootElement;

                var rawDock = root.Arr("dock");
                if (rawDock != null)
                {
                    var seen = new HashSet<string>();
                    foreach (var item in rawDock.Value.EnumerateArray())
                    {
                        if (result.Dock.Count >= AppConstants.MaxDock) break;
                        if (item.ValueKind != JsonValueKind.String) continue;
                        var id = item.GetString();
                        if (id.Length > 0 && seen.Add(id)) result.Dock.Add(id);
                    }
                }

                result.Seeded = root.Bool("seeded") == true || result.Dock.Count > 0;

                var theme = root.Str("theme");
                if (theme != null) result.Theme = ThemePresets.ForId(theme).Id;

                var wallpaperId = root.Str("wallpaperId");
                if (!string.IsNullOrEmpty(wallpaperId)) result.WallpaperId = wallpaperId;

                result.FamilyCarousel = root.Bool("familyCarousel") ?? result.FamilyCarousel;

                var rawChannels = root.Arr("channels");
                if (rawChannels != null)
                {
                    var channels = new List<ChannelEntry>();
                    foreach (var ch in rawChannels.Value.EnumerateArray())
                    {
                        if (channels.Count >= AppConstants.MaxChannels) break;
                        var major = ch.Int("major");
                        var name = ch.Str("name");
                        if (major == null || major < 1 || major > 9999 || string.IsNullOrWhiteSpace(name)) continue;
                        var minor = ch.Int("minor");
                        channels.Add(new ChannelEntry(major.Value, minor >= 0 && minor <= 65535 ? minor.Value : 0, name));
                    }
                    result.Channels = channels;
                }
            }
            return result;
        }

        public static string Serialize(StoreState state)
        {
            var s = state ?? new StoreState();
            var dock = (s.Dock ?? new List<string>()).Where(id => !string.IsNullOrEmpty(id)).Take(AppConstants.MaxDock).ToList();

            var channels = s.Channels?.Where(c => c != null).Take(AppConstants.MaxChannels)
                .Select(c => new { major = c.Major, minor = c.Minor, name = c.Name ?? string.Empty });

            return JsonSerializer.Serialize(new
            {
                dock,
                seeded = s.Seeded || dock.Count > 0,
                theme = ThemePresets.ForId(s.Theme).Id,
                wallpaperId = string.IsNullOrEmpty(s.WallpaperId) ? "seasonal" : s.WallpaperId,
                familyCarousel = s.FamilyCarousel,
                channels
            });
        }
    }
}
