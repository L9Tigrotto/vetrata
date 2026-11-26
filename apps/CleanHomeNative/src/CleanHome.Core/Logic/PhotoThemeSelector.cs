using System;
using System.Collections.Generic;
using CleanHome.Core.Models;

namespace CleanHome.Core.Logic
{
    public static class PhotoThemeSelector
    {
        private sealed class SeasonalEvent
        {
            public string Id { get; }
            public int FromMd { get; }
            public int ToMd { get; }
            public PhotoTheme Theme { get; }

            public SeasonalEvent(string id, int fromMonth, int fromDay, int toMonth, int toDay, string[] fallback, string[] queries)
            {
                Id = id;
                FromMd = fromMonth * 100 + fromDay;
                ToMd = toMonth * 100 + toDay;
                Theme = new PhotoTheme(id, queries, fallback);
            }

            public bool Matches(int md)
            {
                return FromMd <= ToMd ? (md >= FromMd && md <= ToMd) : (md >= FromMd || md <= ToMd);
            }
        }

        private static readonly SeasonalEvent[] Events =
        {
            new SeasonalEvent(
                "halloween", 10, 25, 11, 1,
                new[] { "fallback/autumn.jpg" },
                new[] { "halloween pumpkins", "jack o lantern", "pumpkins autumn", "spooky forest fog", "autumn candles" }),
            new SeasonalEvent(
                "christmas", 12, 8, 1, 6,
                new[] { "fallback/christmas.jpg" },
                new[] { "christmas tree lights", "christmas decorations", "snowy village christmas", "christmas market lights", "cozy christmas fireplace" })
        };

        private static readonly string[][] Months =
        {
            new[] { "snowy mountains", "winter forest snow", "frozen lake", "snowy alpine village", "winter sunrise mountains" },
            new[] { "snow covered trees", "winter fog landscape", "frosty morning field", "snowy pine forest", "winter sea coast" },
            new[] { "almond blossom", "early spring meadow", "spring forest stream", "misty spring hills", "cherry blossom" },
            new[] { "tulip field", "spring rolling hills", "blooming orchard", "wildflower meadow", "spring waterfall" },
            new[] { "poppy field", "lush green valley", "wisteria", "mountain lake spring", "green hills spring" },
            new[] { "lavender field", "alpine lake summer", "summer meadow mountains", "wheat field golden hour", "summer coast cliffs" },
            new[] { "sunflower field", "mediterranean sea", "turquoise beach", "alpine meadow summer", "summer sunset sea" },
            new[] { "turquoise bay", "starry night sky", "dolomites summer", "sunset coast", "vineyard summer" },
            new[] { "vineyard harvest", "late summer hills", "golden field sunset", "early autumn mountains", "lake at dusk" },
            new[] { "autumn forest colors", "autumn vineyard", "fall foliage mountains", "autumn lake reflection", "autumn village" },
            new[] { "foggy autumn forest", "misty hills autumn", "foggy lake morning", "fallen leaves path", "late autumn mountains" },
            new[] { "first snow mountains", "frosty forest", "winter cabin snow", "snowy village night", "winter lake mist" }
        };

        private static readonly string[] AutumnFallback = { "fallback/autumn.jpg" };
        private static readonly string[] DefaultFallback = { "fallback/landscape-1.jpg", "fallback/landscape-2.jpg" };

        public static readonly IReadOnlyList<IReadOnlyList<string>> MonthQueries = Months;

        public static PhotoTheme SelectForDate(DateTime date)
        {
            var m = date.Month;
            var md = m * 100 + date.Day;
            for (var i = 0; i < Events.Length; i++)
            {
                if (Events[i].Matches(md)) return Events[i].Theme;
            }
            var fallback = (m >= 9 && m <= 11) ? AutumnFallback : DefaultFallback;
            return new PhotoTheme("m" + m, Months[m - 1], fallback);
        }

        public static List<SlidePhoto> BundledPhotos(PhotoTheme theme)
        {
            var list = new List<SlidePhoto>();
            if (theme == null || theme.FallbackResources == null) return list;
            for (var i = 0; i < theme.FallbackResources.Count; i++)
            {
                list.Add(new SlidePhoto(string.Empty, theme.FallbackResources[i], isBundled: true));
            }
            return list;
        }
    }
}
