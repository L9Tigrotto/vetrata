using System;
using System.Collections.Generic;
using System.Linq;
using CleanHome.Core.Logic;
using CleanHome.Core.Models;
using Xunit;

namespace CleanHome.Core.Tests
{
    public sealed class UnsplashFilterTests
    {
        private static UnsplashRawPhoto MakePhoto(
            string id,
            int likes = 50,
            int width = 3840,
            int height = 2160,
            string rawUrl = null,
            bool sponsored = false,
            string assetType = "photo")
        {
            return new UnsplashRawPhoto
            {
                Id = id,
                Likes = likes,
                Width = width,
                Height = height,
                RawUrl = rawUrl ?? ("https://images.unsplash.com/photo-" + id + "?ixid=x"),
                HasSponsorship = sponsored,
                AssetType = assetType
            };
        }

        [Fact]
        public void SelectBatch_RejectsWrongHostSponsorshipNonPhotoSmallAndBadAspect()
        {
            var raw = new[]
            {
                MakePhoto("good", likes: 40),
                MakePhoto("wrongHost", rawUrl: "https://plus.unsplash.com/photo-1?ixid=x"),
                MakePhoto("sponsored", sponsored: true),
                MakePhoto("illustration", likes: 999, assetType: "illustration"),
                MakePhoto("tooNarrow", width: 1600, height: 1080),
                MakePhoto("tooShort", width: 1920, height: 1000),
                MakePhoto("tooSquare", width: 2000, height: 1500),  // 1.33 < 1.45
                MakePhoto("tooWide", width: 4000, height: 1800)     // 2.22 > 1.98
            };

            var batch = UnsplashFilter.SelectBatch(raw, new SeenHistory(), 1_000_000L, new Random(1));

            Assert.Single(batch);
            Assert.Equal("good", batch[0].Id);
        }

        [Fact]
        public void SelectBatch_ExcludesUnderTenLikesWhenAtLeastEightLikedExist()
        {
            var raw = Enumerable.Range(1, 10).Select(i => MakePhoto("hi" + i, likes: 10 + i))
                .Concat(Enumerable.Range(1, 4).Select(i => MakePhoto("lo" + i, likes: 9)))
                .ToList();

            var batch = UnsplashFilter.SelectBatch(raw, new SeenHistory(), 1_000_000L, new Random(1));

            Assert.Equal(10, batch.Count);
            Assert.All(batch, p => Assert.StartsWith("hi", p.Id, StringComparison.Ordinal));
        }

        [Fact]
        public void SelectBatch_TopsUpByLikesToEightWhenFewerThanEightMeetLikesFloor()
        {
            var raw = Enumerable.Range(1, 12)
                .Select(i => MakePhoto("p" + i, likes: i <= 3 ? 20 + i : i)) // only 3 have >= 10 likes
                .ToList();

            var batch = UnsplashFilter.SelectBatch(raw, new SeenHistory(), 1_000_000L, new Random(2));

            Assert.Equal(AppConstants.SlideMinBatch, batch.Count);
            var ids = batch.Select(p => p.Id).OrderBy(x => x).ToArray();
            Assert.Contains("p1", ids);
            Assert.Contains("p2", ids);
            Assert.Contains("p3", ids);
            Assert.Contains("p12", ids);
            Assert.Contains("p8", ids);
            Assert.DoesNotContain("p4", ids);
        }

        [Fact]
        public void SelectBatch_WhenAllLikedPhotosSeenThisWeek_TopsUpWithOldestSeenToEightAndUsesHttp()
        {
            var now = 10_000_000_000L;
            var raw = new List<UnsplashRawPhoto>();
            var seen = new SeenHistory();
            for (var i = 0; i < 12; i++)
            {
                raw.Add(MakePhoto("p" + i, likes: 50 + i));
                seen.MarkSeen("p" + i, now - i * 1000L); // p11 seen longest ago
            }
            raw.Add(MakePhoto("ill", likes: 999, assetType: "illustration"));

            var batch = UnsplashFilter.SelectBatch(raw, seen, now, new Random(3));

            Assert.Equal(AppConstants.SlideMinBatch, batch.Count);
            var ids = batch.Select(p => p.Id).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            Assert.Equal(new[] { "p10", "p11", "p4", "p5", "p6", "p7", "p8", "p9" }, ids);
            Assert.All(batch, p =>
            {
                Assert.StartsWith("http://images.unsplash.com/", p.Source, StringComparison.Ordinal);
                Assert.EndsWith(UnsplashFilter.ImageParams, p.Source, StringComparison.Ordinal);
            });
        }

        [Fact]
        public void ParseSearchResponse_HandlesNullAndObjectSponsorshipAndMissingUrls()
        {
            const string json =
                "{\"results\":[" +
                "{\"id\":\"a\",\"width\":1920,\"height\":1080,\"likes\":12,\"asset_type\":\"photo\",\"sponsorship\":null,\"urls\":{\"raw\":\"https://images.unsplash.com/a\"}}," +
                "{\"id\":\"b\",\"width\":1920,\"height\":1080,\"likes\":99,\"sponsorship\":{\"tagline\":\"ad\"},\"urls\":{\"raw\":\"https://images.unsplash.com/b\"}}," +
                "{\"id\":\"c\",\"width\":1920,\"height\":1080,\"likes\":50}" +
                "]}";

            var parsed = UnsplashFilter.ParseSearchResponse(json);

            Assert.Equal(3, parsed.Count);
            Assert.False(parsed[0].HasSponsorship);
            Assert.Equal("https://images.unsplash.com/a", parsed[0].RawUrl);
            Assert.True(parsed[1].HasSponsorship);
            Assert.Equal(string.Empty, parsed[2].RawUrl);
            Assert.Empty(UnsplashFilter.ParseSearchResponse("not json"));
        }

        [Fact]
        public void SeenHistory_PrunesEntriesOlderThanSevenDaysAndSurvivesCorruptJson()
        {
            var now = 20_000_000_000L;
            var seen = new SeenHistory();
            seen.MarkSeen("old", now - AppConstants.SeenWindowMs - 1);
            seen.MarkSeen("fresh", now - 1000);
            // Adding a new entry prunes expired ones.
            seen.MarkSeen("newest", now);

            Assert.False(seen.IsSeenRecently("old", now));
            Assert.True(seen.IsSeenRecently("fresh", now));
            Assert.True(seen.IsSeenRecently("newest", now));

            var roundTripped = SeenHistory.Parse(seen.ToJson());
            Assert.Equal(2, roundTripped.Count);
            Assert.True(roundTripped.IsSeenRecently("fresh", now));

            Assert.Equal(0, SeenHistory.Parse("{not json").Count);
        }

        [Fact]
        public void SeenHistory_SnapshotIsIsolatedFromLaterMutations()
        {
            var now = 20_000_000_000L;
            var seen = new SeenHistory();
            seen.MarkSeen("a", now);

            var snap = seen.Snapshot();
            seen.MarkSeen("b", now + 1000);
            seen.MarkSeen("a", now + 2000);

            Assert.Equal(1, snap.Count);
            Assert.True(snap.IsSeenRecently("a", now + 2000));
            Assert.Equal(now, snap.GetLastSeenMs("a"));
            Assert.False(snap.IsSeenRecently("b", now + 2000));

            snap.MarkSeen("c", now + 3000);
            Assert.False(seen.IsSeenRecently("c", now + 3000));
        }

        [Fact]
        public void BuildSearchUrl_ClampsPageAndFormatsExpectedQueryParameters()
        {
            var urlLow = UnsplashFilter.BuildSearchUrl("snowy mountains", 0);
            var urlHigh = UnsplashFilter.BuildSearchUrl("snowy mountains", 99);

            Assert.Contains("orientation=landscape", urlLow);
            Assert.Contains("content_filter=high", urlLow);
            Assert.Contains("per_page=30", urlLow);
            Assert.Contains("page=1", urlLow);
            Assert.Contains("query=snowy%20mountains", urlLow);
            Assert.Contains("page=3", urlHigh);
        }

        [Fact]
        public void ComputeResumeDelayMs_WhenNoPhotoShownYet_ReturnsFourSeconds()
        {
            Assert.Equal(AppConstants.ResumeMinSlideDelayMs, UnsplashFilter.ComputeResumeDelayMs(0, 10_000_000L));
        }

        [Fact]
        public void ComputeResumeDelayMs_NeverSchedulesSoonerThanFourSeconds()
        {
            var now = 10_000_000L;
            Assert.Equal(AppConstants.ResumeMinSlideDelayMs, UnsplashFilter.ComputeResumeDelayMs(now - AppConstants.SlideIntervalMs - 5000, now));
            Assert.Equal(AppConstants.SlideIntervalMs - 60_000, UnsplashFilter.ComputeResumeDelayMs(now - 60_000, now));
        }
    }
}
