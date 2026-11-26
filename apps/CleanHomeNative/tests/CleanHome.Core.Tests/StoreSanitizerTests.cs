using System.Collections.Generic;
using CleanHome.Core.Logic;
using CleanHome.Core.Models;
using Xunit;

namespace CleanHome.Core.Tests
{
    public sealed class StoreSanitizerTests
    {
        [Fact]
        public void Load_FiltersCorruptDockAndChannelEntriesWithoutThrowing()
        {
            const string json = "{\"dock\":[1,\"a\",\"\",\"a\"],\"channels\":[null,{\"major\":\"x\"},{\"major\":0,\"name\":\"Zero\"},{\"major\":1,\"minor\":2,\"name\":\"Rai 1\"}]}";

            var st = StoreSanitizer.Load(json);

            Assert.Equal(new[] { "a" }, st.Dock);
            Assert.True(st.Seeded);
            Assert.NotNull(st.Channels);
            Assert.Single(st.Channels);
            Assert.Equal(1, st.Channels[0].Major);
            Assert.Equal(2, st.Channels[0].Minor);
            Assert.Equal("Rai 1", st.Channels[0].Name);
        }

        [Fact]
        public void Load_ReturnsCleanDefaultsWhenJsonIsCorrupt()
        {
            var st = StoreSanitizer.Load("not json");

            Assert.Empty(st.Dock);
            Assert.False(st.Seeded);
            Assert.Null(st.Channels);
            Assert.Equal("obsidian", st.Theme);
            Assert.Equal("seasonal", st.WallpaperId);
        }

        [Fact]
        public void Load_CapsDockAtNineAndChannelsAtEightAndNormalizesUnknownTheme()
        {
            var dock = new List<string>();
            for (var i = 0; i < 12; i++) dock.Add("app." + i);
            var channels = new List<ChannelEntry>();
            for (var i = 1; i <= 11; i++) channels.Add(new ChannelEntry(i, 0, "Ch " + i));

            var raw = StoreSanitizer.Serialize(new StoreState
            {
                Dock = dock,
                Seeded = true,
                Theme = "unknown-theme",
                WallpaperId = "off",
                FamilyCarousel = true,
                Channels = channels
            });

            var loaded = StoreSanitizer.Load(raw);
            Assert.Equal(AppConstants.MaxDock, loaded.Dock.Count);
            Assert.Equal(AppConstants.MaxChannels, loaded.Channels.Count);
            Assert.Equal("obsidian", loaded.Theme);
            Assert.Equal("off", loaded.WallpaperId);
            Assert.True(loaded.FamilyCarousel);
        }

        [Fact]
        public void AppsCache_RoundTripsAndChecksSevenDayFreshness()
        {
            var now = 1_000_000_000L;
            var cache = new AppsCache(now, new[] { new AppEntry("kIciSQlYEM.plex", "Plex", "/icons/plex.png") });
            var parsed = AppsCache.Parse(cache.ToJson());

            Assert.NotNull(parsed);
            Assert.Single(parsed.Apps);
            Assert.True(parsed.IsFresh(now + 1000, AppConstants.AppsCacheMaxAgeMs));
            Assert.False(parsed.IsFresh(now + AppConstants.AppsCacheMaxAgeMs, AppConstants.AppsCacheMaxAgeMs));
            Assert.Null(AppsCache.Parse("corrupt"));
        }
    }
}
