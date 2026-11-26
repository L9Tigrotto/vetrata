using System;
using System.Collections.Generic;
using System.Text.Json;
using CleanHome.Core.Json;
using CleanHome.Core.Models;

namespace CleanHome.Core.Logic
{
    public static class UnsplashFilter
    {
        public const int MinWidth = 1920;
        public const int MinHeight = 1080;
        public const double MinAspect = 1.45;
        public const double MaxAspect = 1.98;
        public const string ImageParams = "&w=1920&h=1080&fit=crop&fm=jpg&q=92&chromasub=444";

        public static string BuildSearchUrl(string query, int page)
        {
            var clampedPage = page < 1 ? 1 : (page > AppConstants.SlidePages ? AppConstants.SlidePages : page);
            return "https://api.unsplash.com/search/photos?orientation=landscape&content_filter=high&per_page=" +
                   AppConstants.SlidePerPage +
                   "&page=" + clampedPage +
                   "&query=" + Uri.EscapeDataString(query ?? string.Empty);
        }

        public static string BuildImageUrl(string rawUrl)
        {
            if (string.IsNullOrEmpty(rawUrl)) return string.Empty;
            // Plain HTTP is required on the Q60A because it cannot verify images.unsplash.com's GlobalSign R46 chain.
            var httpUrl = rawUrl.StartsWith("https:", StringComparison.Ordinal)
                ? "http:" + rawUrl.Substring(6)
                : rawUrl;
            return httpUrl + ImageParams;
        }

        public static List<UnsplashRawPhoto> ParseSearchResponse(string json)
        {
            var list = new List<UnsplashRawPhoto>();
            using (var doc = JsonRead.Parse(json))
            {
                var results = doc?.RootElement.Arr("results");
                if (results == null) return list;
                foreach (var item in results.Value.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var urls = item.Get("urls", JsonValueKind.Object);
                    list.Add(new UnsplashRawPhoto
                    {
                        Id = item.Str("id") ?? string.Empty,
                        Width = item.Int("width") ?? 0,
                        Height = item.Int("height") ?? 0,
                        Likes = item.Int("likes") ?? 0,
                        AssetType = item.Str("asset_type") ?? string.Empty,
                        HasSponsorship = item.Get("sponsorship", JsonValueKind.Object) != null,
                        RawUrl = urls?.Str("raw") ?? string.Empty
                    });
                }
            }
            return list;
        }

        public static List<SlidePhoto> SelectBatch(
            IEnumerable<UnsplashRawPhoto> rawResults,
            SeenHistory seen,
            long nowMs,
            Random rng = null)
        {
            var history = seen ?? new SeenHistory();
            var fit = new List<UnsplashRawPhoto>();

            if (rawResults != null)
            {
                foreach (var p in rawResults)
                {
                    if (p == null || string.IsNullOrEmpty(p.Id) || string.IsNullOrEmpty(p.RawUrl)) continue;
                    if (!p.RawUrl.StartsWith("https://images.unsplash.com/", StringComparison.Ordinal)) continue;
                    if (p.HasSponsorship) continue;
                    if (!string.IsNullOrEmpty(p.AssetType) && !string.Equals(p.AssetType, "photo", StringComparison.Ordinal)) continue;
                    if (p.Width < MinWidth || p.Height < MinHeight) continue;
                    var ratio = (double)p.Width / p.Height;
                    if (ratio < MinAspect || ratio > MaxAspect) continue;
                    fit.Add(p);
                }
            }

            if (fit.Count == 0) return new List<SlidePhoto>();

            fit.Sort((a, b) => b.Likes.CompareTo(a.Likes));

            var liked = new List<UnsplashRawPhoto>(fit.Count);
            for (var i = 0; i < fit.Count; i++)
            {
                if (fit[i].Likes >= AppConstants.SlideMinLikes) liked.Add(fit[i]);
            }
            if (liked.Count < AppConstants.SlideMinBatch)
            {
                liked.Clear();
                var take = Math.Min(AppConstants.SlideMinBatch, fit.Count);
                for (var i = 0; i < take; i++) liked.Add(fit[i]);
            }

            var fresh = new List<UnsplashRawPhoto>(liked.Count);
            var freshIds = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < liked.Count; i++)
            {
                if (!history.IsSeenRecently(liked[i].Id, nowMs))
                {
                    fresh.Add(liked[i]);
                    freshIds.Add(liked[i].Id);
                }
            }

            if (fresh.Count < AppConstants.SlideMinBatch)
            {
                var remainder = new List<UnsplashRawPhoto>();
                for (var i = 0; i < liked.Count; i++)
                {
                    if (!freshIds.Contains(liked[i].Id)) remainder.Add(liked[i]);
                }
                remainder.Sort((a, b) => history.GetLastSeenMs(a.Id).CompareTo(history.GetLastSeenMs(b.Id)));
                var needed = Math.Min(AppConstants.SlideMinBatch - fresh.Count, remainder.Count);
                for (var i = 0; i < needed; i++) fresh.Add(remainder[i]);
            }

            var photos = new List<SlidePhoto>(fresh.Count);
            for (var i = 0; i < fresh.Count; i++)
            {
                photos.Add(new SlidePhoto(fresh[i].Id, BuildImageUrl(fresh[i].RawUrl), isBundled: false));
            }

            var random = rng ?? new Random();
            for (var i = photos.Count - 1; i > 0; i--)
            {
                var j = random.Next(i + 1);
                var tmp = photos[i];
                photos[i] = photos[j];
                photos[j] = tmp;
            }
            return photos;
        }

        public static long ComputeResumeDelayMs(long shownAtMs, long nowMs)
        {
            if (shownAtMs <= 0 || nowMs < shownAtMs) return AppConstants.ResumeMinSlideDelayMs;
            var remaining = AppConstants.SlideIntervalMs - (nowMs - shownAtMs);
            return remaining > AppConstants.ResumeMinSlideDelayMs ? remaining : AppConstants.ResumeMinSlideDelayMs;
        }
    }
}
