using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using CleanHome.Core.Models;

namespace CleanHome.Core.Logic
{
    public static class AppCurator
    {
        private static readonly HashSet<string> InternalIds = new HashSet<string>(StringComparer.Ordinal)
        {
            AppConstants.SelfAppId,
            AppConstants.LegacyWebAppId,
            AppConstants.TunerAppId,
            "adplatform.ADPlayer",
            "WykOS4t4F0.cmsWebApp",
            "25emanual3.emanual",
            "ZODRT12q2l.WebAccountExtension",
            "ByJlgt0XeD.CastSettingsApp",
            "tv6pbVMQFF.PrivacyChoices",
            "com.samsung.tv.cobalt-yt"
        };

        // Seed order decided for the native port: Plex, RaiPlay, YouTube, Prime Video, Twitch, Live TV first.
        private static readonly (string Id, string Name)[] DefaultSeedSpec =
        {
            ("kIciSQlYEM.plex", "Plex"),
            (null, "RaiPlay"),
            ("9Ur5IzDKqV.TizenYouTube", "YouTube"),
            ("org.tizen.primevideo", "Prime Video"),
            (null, "Twitch"),
            (AppConstants.LiveTvApp, "LiveTV")
        };

        public static readonly IReadOnlyList<BrandInfo> Brands = new[]
        {
            new BrandInfo("netflix", "icons/netflix.png", null, "#E50914"),
            new BrandInfo("youtube", "icons/youtube-card.png", null, "#FF0000", isCard: true),
            new BrandInfo("plex", "icons/plex.png", null, "#E5A00D"),
            new BrandInfo("apple tv", "icons/appletv.png", null, "#FFFFFF", isDark: true),
            new BrandInfo("prime video", "icons/primevideo-card.png", null, "#00A8E1", isCard: true),
            new BrandInfo("disney", null, "D+", "#6C8CFF")
        };

        private static readonly string[] KnownNames =
        {
            "netflix", "youtube", "prime video", "disney", "apple tv",
            "plex", "raiplay", "hulu", "max", "twitch", "paramount", "britbox",
            "hayu", "showmax", "viu", "hotstar", "now", "sky"
        };

        private static readonly string[] HomeBlocklist =
        {
            "emanual", "e-manual", "e manual"
        };

        private static readonly Dictionary<string, string> PreferredIds = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["netflix"] = "org.tizen.netflix-app",
            ["youtube"] = "9Ur5IzDKqV.TizenYouTube",
            ["prime video"] = "org.tizen.primevideo",
            ["plex"] = "kIciSQlYEM.plex",
            ["globoplay"] = "org.tizen.globoplayapp"
        };

        private static readonly string[] BrandPrefixes =
        {
            "netflix", "youtube", "prime video", "plex"
        };

        private static readonly HashSet<string> SamsungKeep = new HashSet<string>(StringComparer.Ordinal)
        {
            "com.samsung.tv.gallery",
            AppConstants.AmbientApp,
            AppConstants.LiveTvApp
        };

        private static readonly HashSet<string> HideIds = new HashSet<string>(StringComparer.Ordinal)
        {
            "adplatform.ADPlayer",
            "aQjWjLsPaO.MultiScreenWebLauncher",
            "NRi6kdBYJ0.AirPlayWebApp",
            "XPkceUl3N4.UsbCamApp",
            "WykOS4t4F0.cmsWebApp",
            "jPPp4KCHp4.emanual",
            "Oxv5Tb6i2d.SmartTV",
            "tv6pbVMQFF.PrivacyChoices",
            "yL49PNFmjW.service",
            "yL49PNFmjW.PromotionApp",
            "J9fZJDMi1v.SecurityCenter",
            "ZODRT12q2l.WebAccountExtension",
            "org.volt.apps"
        };

        // Interpreted, not RegexOptions.Compiled: compiling these at runtime cost ~70 ms of TV startup (emitted IL gets no AOT).
        private static readonly Regex TaglineSplitRegex = new Regex(@"\s+[-\u2013\u2014]\s+", RegexOptions.None);
        private static readonly Regex LeadingSamsungRegex = new Regex(@"^samsung\s+", RegexOptions.IgnoreCase);
        private static readonly Regex DottedIdRegex = new Regex(@"^[A-Za-z0-9_]+(\.[A-Za-z0-9_-]+)+$", RegexOptions.None);
        private static readonly Regex ConsumerNoiseRegex = new Regex(
            @"(?:service|worker|plugin|preview|promotion|launcher|test|sdk|daemon|factory|sample)",
            RegexOptions.IgnoreCase);
        private static readonly Regex CuratedTestRegex = new Regex(
            @"(test|suite|sample|demo)",
            RegexOptions.IgnoreCase);
        private static readonly Regex CuratedComponentRegex = new Regex(
            @"(daemon|framework|protocol|manager|support|hotel|preview|continuewatching|ep-|ewbs|p2p-|csapi|ug-|tvs-lite|agent|provider|panel|service)",
            RegexOptions.IgnoreCase);

        private static readonly CompareInfo ItalianCompare = new CultureInfo("it-IT").CompareInfo;

        public static string LabelFor(AppEntry app)
        {
            if (app == null) return string.Empty;
            if (string.Equals(app.Id, AppConstants.LiveTvApp, StringComparison.Ordinal)) return "TV";
            var name = app.Name ?? string.Empty;
            var parts = TaglineSplitRegex.Split(name, 2);
            return parts.Length > 0 ? parts[0] : name;
        }

        public static string Initial(string name)
        {
            var cleaned = LeadingSamsungRegex.Replace(name ?? "?", string.Empty).Trim();
            if (cleaned.Length == 0) return "?";
            return char.ToUpperInvariant(cleaned[0]).ToString();
        }

        public static BrandInfo BrandFor(string name)
        {
            var value = (name ?? string.Empty).ToLowerInvariant();
            return Brands.FirstOrDefault(b => value.Contains(b.Match));
        }

        public static bool IsKnownBrand(string name)
        {
            var value = (name ?? string.Empty).ToLowerInvariant();
            return KnownNames.Any(n => value.Contains(n));
        }

        public static bool IsConsumer(RawAppInfo app)
        {
            if (app == null || string.IsNullOrEmpty(app.Id) || string.IsNullOrEmpty(app.Name)) return false;
            if (InternalIds.Contains(app.Id)) return false;
            if (app.Id.EndsWith("-dummy", StringComparison.Ordinal)) return false;
            if (app.IsNoDisplay) return false;

            if (IsKnownBrand(app.Name)) return true;

            if (!DottedIdRegex.IsMatch(app.Id)) return false;
            if (ConsumerNoiseRegex.IsMatch(app.Name)) return false;
            return true;
        }

        public static bool IsBlockedOnHome(AppEntry app)
        {
            if (app == null) return true;
            var value = ((app.Name ?? string.Empty) + " " + (app.Id ?? string.Empty)).ToLowerInvariant();
            return HomeBlocklist.Any(b => value.Contains(b));
        }

        public static bool IsCurated(AppEntry app)
        {
            if (app == null || string.IsNullOrEmpty(app.Id)) return false;
            if (string.Equals(app.Id, AppConstants.SelfAppId, StringComparison.Ordinal) ||
                string.Equals(app.Id, AppConstants.LegacyWebAppId, StringComparison.Ordinal) ||
                string.Equals(app.Id, AppConstants.TunerAppId, StringComparison.Ordinal) ||
                string.Equals(app.Id, "tvunlock01.Peregrine", StringComparison.Ordinal))
            {
                return false;
            }
            if (app.Id.EndsWith("-dummy", StringComparison.Ordinal)) return false;
            if (HideIds.Contains(app.Id)) return false;
            if (SamsungKeep.Contains(app.Id)) return true;

            var name = (app.Name ?? string.Empty).ToLowerInvariant();
            if (CuratedTestRegex.IsMatch(name)) return false;
            if (CuratedComponentRegex.IsMatch(app.Id + " " + name)) return false;

            for (var i = 0; i < BrandPrefixes.Length; i++)
            {
                if (name.StartsWith(BrandPrefixes[i], StringComparison.Ordinal)) return true;
            }

            if (app.Id.StartsWith("com.samsung.", StringComparison.Ordinal)) return false;
            if (app.Id.StartsWith("org.tizen.", StringComparison.Ordinal)) return false;
            return true;
        }

        public static List<AppEntry> PrepareApps(IEnumerable<RawAppInfo> raw)
        {
            var apps = new List<AppEntry>();
            if (raw != null)
            {
                foreach (var item in raw)
                {
                    if (IsConsumer(item))
                    {
                        apps.Add(new AppEntry(item.Id, item.Name, item.IconPath));
                    }
                }
            }
            apps.Sort((a, b) => ItalianCompare.Compare(
                a.Name, b.Name, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace));
            return apps;
        }

        public static List<AppEntry> DedupeBrands(IReadOnlyList<AppEntry> list)
        {
            var result = new List<AppEntry>();
            if (list == null || list.Count == 0) return result;

            var available = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < list.Count; i++) available.Add(list[i].Id);

            var chosen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < list.Count; i++)
            {
                var app = list[i];
                var key = BrandKey(app.Name);
                if (key == null)
                {
                    result.Add(app);
                    continue;
                }
                if (PreferredIds.TryGetValue(key, out var preferred) && available.Contains(preferred))
                {
                    if (string.Equals(app.Id, preferred, StringComparison.Ordinal)) result.Add(app);
                    continue;
                }
                if (chosen.Add(key)) result.Add(app);
            }
            return result;
        }

        public static List<AppEntry> VisibleApps(IReadOnlyList<AppEntry> allApps)
        {
            return allApps == null ? new List<AppEntry>() : DedupeBrands(allApps.Where(IsCurated).ToList());
        }

        public static List<AppEntry> ResolveDock(IReadOnlyList<AppEntry> apps, IEnumerable<string> ids)
        {
            var picked = new List<AppEntry>();
            if (apps == null || ids == null) return picked;

            var byId = new Dictionary<string, AppEntry>(StringComparer.Ordinal);
            for (var i = 0; i < apps.Count; i++) byId[apps[i].Id] = apps[i];

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in ids)
            {
                if (string.IsNullOrEmpty(id)) continue;
                if (string.Equals(id, AppConstants.SettingsApp, StringComparison.Ordinal)) continue;
                if (byId.TryGetValue(id, out var app) && !IsBlockedOnHome(app) && seen.Add(app.Id))
                {
                    picked.Add(app);
                    if (picked.Count >= AppConstants.MaxDock) break;
                }
            }
            return picked;
        }

        public static List<AppEntry> AdoptDock(IReadOnlyList<AppEntry> apps, StoreState store, out bool storeChanged)
        {
            storeChanged = false;
            if (store == null) return new List<AppEntry>();
            if (store.Seeded)
            {
                return ResolveDock(apps, store.Dock);
            }
            if (apps == null || apps.Count == 0)
            {
                return new List<AppEntry>();
            }
            var seeded = DefaultDock(apps);
            var ids = new List<string>(seeded.Count);
            for (var i = 0; i < seeded.Count; i++) ids.Add(seeded[i].Id);
            store.Dock = ids;
            store.Seeded = true;
            storeChanged = true;
            return seeded;
        }

        public static List<AppEntry> DefaultDock(IReadOnlyList<AppEntry> apps)
        {
            var chosen = new List<AppEntry>();
            if (apps == null || apps.Count == 0) return chosen;

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < DefaultSeedSpec.Length; i++)
            {
                var spec = DefaultSeedSpec[i];
                AppEntry hit = null;
                if (!string.IsNullOrEmpty(spec.Id)) hit = FindById(apps, spec.Id);
                if (hit == null && !string.IsNullOrEmpty(spec.Name)) hit = FindByExactName(apps, spec.Name);
                if (hit != null && !IsBlockedOnHome(hit) && seen.Add(hit.Id))
                {
                    chosen.Add(hit);
                    if (chosen.Count >= AppConstants.MaxDock) return chosen;
                }
            }

            // Fill remaining gap with curated apps up to 8 tiles (leaving room for user additions).
            var curated = VisibleApps(apps);
            for (var i = 0; i < curated.Count && chosen.Count < AppConstants.MaxDock - 1; i++)
            {
                var app = curated[i];
                if (!IsBlockedOnHome(app) &&
                    !string.Equals(app.Id, AppConstants.SettingsApp, StringComparison.Ordinal) &&
                    seen.Add(app.Id))
                {
                    chosen.Add(app);
                }
            }
            return chosen;
        }

        public static AppEntry FindById(IReadOnlyList<AppEntry> apps, string id) =>
            string.IsNullOrEmpty(id) ? null : apps?.FirstOrDefault(a => a.Id == id);

        public static AppEntry FindByExactName(IReadOnlyList<AppEntry> apps, string name)
        {
            if (apps == null || string.IsNullOrEmpty(name)) return null;
            var wanted = name.ToLowerInvariant();
            for (var i = 0; i < apps.Count; i++)
            {
                if (string.Equals(apps[i].Name.ToLowerInvariant(), wanted, StringComparison.Ordinal))
                    return apps[i];
            }
            for (var i = 0; i < apps.Count; i++)
            {
                if (apps[i].Name.ToLowerInvariant().StartsWith(wanted, StringComparison.Ordinal))
                    return apps[i];
            }
            return null;
        }

        public static string ComputeSignature(IReadOnlyList<AppEntry> apps)
        {
            return apps == null ? string.Empty : string.Join("|", apps.Select(a => a.Id + "|" + a.Name + "|" + a.IconPath));
        }

        private static string BrandKey(string name)
        {
            var value = (name ?? string.Empty).ToLowerInvariant();
            for (var i = 0; i < BrandPrefixes.Length; i++)
            {
                if (value.StartsWith(BrandPrefixes[i], StringComparison.Ordinal)) return BrandPrefixes[i];
            }
            return null;
        }
    }
}
