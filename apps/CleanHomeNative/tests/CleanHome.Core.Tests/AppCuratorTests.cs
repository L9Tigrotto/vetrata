using System.Linq;
using CleanHome.Core.Logic;
using CleanHome.Core.Models;
using Xunit;

namespace CleanHome.Core.Tests
{
    public sealed class AppCuratorTests
    {
        [Fact]
        public void PrepareAppsAndVisibleApps_DropsWrappersAndSamsungInternalsAndKeepsPreferredBrandIds()
        {
            var apps = AppCurator.PrepareApps(new[]
            {
                new RawAppInfo("org.tizen.primevideo", "Prime Video", ""),
                new RawAppInfo("3201910019365-dummy", "Prime Video", ""),
                new RawAppInfo("9Ur5IzDKqV.TizenYouTube", "YouTube", ""),
                new RawAppInfo("com.samsung.tv.cobalt-yt", "YouTube", ""),
                new RawAppInfo("adplatform.ADPlayer", "ADPlayer", ""),
                new RawAppInfo("kIciSQlYEM.plex", "Plex - Free Movies & TV", ""),
                new RawAppInfo("com.samsung.tv.store", "Apps", ""),
                new RawAppInfo("abc.Disney", "disney+", ""),
                new RawAppInfo("tvunlock02.CleanHomeNui", "Clean Home", ""),
                new RawAppInfo("hidden.App", "Hidden", "", isNoDisplay: true)
            });

            var visible = AppCurator.VisibleApps(apps).Select(a => a.Id).ToArray();
            Assert.Equal(
                new[] { "abc.Disney", "kIciSQlYEM.plex", "org.tizen.primevideo", "9Ur5IzDKqV.TizenYouTube" },
                visible);
            Assert.Equal("Plex", AppCurator.LabelFor(AppCurator.FindById(apps, "kIciSQlYEM.plex")));
            Assert.Equal("TV", AppCurator.LabelFor(new AppEntry(AppConstants.LiveTvApp, "LiveTV")));
        }

        [Fact]
        public void DefaultDock_SeedsPreferredAppsFirstAndExcludesBlockedAndSettings()
        {
            var apps = AppCurator.PrepareApps(new[]
            {
                new RawAppInfo("com.samsung.tv.coba.livetv", "LiveTV", ""),
                new RawAppInfo("org.tizen.primevideo", "Prime Video", ""),
                new RawAppInfo("9Ur5IzDKqV.TizenYouTube", "YouTube", ""),
                new RawAppInfo("kIciSQlYEM.plex", "Plex", ""),
                new RawAppInfo("it.rai.raiplay", "RaiPlay", ""),
                new RawAppInfo("tv.twitch.tizen", "Twitch", ""),
                new RawAppInfo("com.samsung.tv.coba.setting", "Settings", ""),
                new RawAppInfo("vendor.emanual", "e-Manual", "")
            });

            var dock = AppCurator.DefaultDock(apps).Select(a => a.Id).ToArray();

            Assert.Equal(new[]
            {
                "kIciSQlYEM.plex",
                "it.rai.raiplay",
                "9Ur5IzDKqV.TizenYouTube",
                "org.tizen.primevideo",
                "tv.twitch.tizen",
                "com.samsung.tv.coba.livetv"
            }, dock);
        }

        [Fact]
        public void ResolveDock_ExcludesSettingsAndEmanualAndCapsAtNine()
        {
            var apps = Enumerable.Range(1, 11)
                .Select(i => new AppEntry("vendor.app" + i, "App " + i))
                .Concat(new[]
                {
                    new AppEntry(AppConstants.SettingsApp, "Settings"),
                    new AppEntry("vendor.emanual", "e-Manual")
                })
                .ToList();

            var ids = new[] { AppConstants.SettingsApp, "vendor.emanual" }
                .Concat(Enumerable.Range(1, 11).Select(i => "vendor.app" + i));

            var resolved = AppCurator.ResolveDock(apps, ids);
            Assert.Equal(AppConstants.MaxDock, resolved.Count);
            Assert.DoesNotContain(resolved, a => a.Id == AppConstants.SettingsApp || a.Id == "vendor.emanual");
        }

        [Fact]
        public void IsConsumer_HidesTheTuner()
        {
            Assert.False(AppCurator.IsConsumer(new RawAppInfo("chtuner001.Tuner", "Clean Home Tuner", "")));
            Assert.False(AppCurator.IsCurated(new AppEntry("chtuner001.Tuner", "Clean Home Tuner")));
        }

        [Fact]
        public void AdoptDock_DoesNotSeedOnEmptyListAndSeedsOnceNonEmpty()
        {
            var store = new StoreState();

            var empty = AppCurator.AdoptDock(System.Array.Empty<AppEntry>(), store, out var changedEmpty);
            Assert.Empty(empty);
            Assert.False(changedEmpty);
            Assert.False(store.Seeded);
            Assert.Empty(store.Dock);

            var apps = new[]
            {
                new AppEntry("kIciSQlYEM.plex", "Plex"),
                new AppEntry("9Ur5IzDKqV.TizenYouTube", "YouTube")
            };
            var seeded = AppCurator.AdoptDock(apps, store, out var changedSeeded);
            Assert.True(changedSeeded);
            Assert.True(store.Seeded);
            Assert.Equal(new[] { "kIciSQlYEM.plex", "9Ur5IzDKqV.TizenYouTube" }, seeded.Select(a => a.Id));
            Assert.Equal(new[] { "kIciSQlYEM.plex", "9Ur5IzDKqV.TizenYouTube" }, store.Dock);
        }

        [Fact]
        public void AdoptDock_KeepsTemporarilyMissingAppsInStoredDock()
        {
            var store = new StoreState
            {
                Seeded = true,
                Dock = new System.Collections.Generic.List<string>
                {
                    "kIciSQlYEM.plex",
                    "9Ur5IzDKqV.TizenYouTube",
                    "org.tizen.primevideo"
                }
            };

            var partial = new[] { new AppEntry("kIciSQlYEM.plex", "Plex") };
            var resolved = AppCurator.AdoptDock(partial, store, out var changedPartial);
            Assert.False(changedPartial);
            Assert.Equal(new[] { "kIciSQlYEM.plex" }, resolved.Select(a => a.Id));
            Assert.Equal(
                new[] { "kIciSQlYEM.plex", "9Ur5IzDKqV.TizenYouTube", "org.tizen.primevideo" },
                store.Dock);

            var emptyResolved = AppCurator.AdoptDock(System.Array.Empty<AppEntry>(), store, out var changedEmpty);
            Assert.False(changedEmpty);
            Assert.Empty(emptyResolved);
            Assert.Equal(
                new[] { "kIciSQlYEM.plex", "9Ur5IzDKqV.TizenYouTube", "org.tizen.primevideo" },
                store.Dock);
        }
    }
}
