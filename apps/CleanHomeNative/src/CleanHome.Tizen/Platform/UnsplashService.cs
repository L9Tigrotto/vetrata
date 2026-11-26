using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using CleanHome.Core.Abstractions;
using CleanHome.Core.Json;
using CleanHome.Core.Logic;
using CleanHome.Core.Models;
using CleanHome.Tizen.Diagnostics;

namespace CleanHome.Tizen.Platform
{
    public sealed class UnsplashBatchResult
    {
        public bool IsSuccess { get; }
        public IReadOnlyList<SlidePhoto> Photos { get; }
        public string FailureReason { get; }

        private UnsplashBatchResult(bool isSuccess, IReadOnlyList<SlidePhoto> photos, string failureReason)
        {
            IsSuccess = isSuccess;
            Photos = photos ?? new List<SlidePhoto>();
            FailureReason = failureReason ?? string.Empty;
        }

        public static UnsplashBatchResult Ok(IReadOnlyList<SlidePhoto> photos)
        {
            return new UnsplashBatchResult(true, photos, string.Empty);
        }

        public static UnsplashBatchResult Fail(string reason, IReadOnlyList<SlidePhoto> fallbackPhotos)
        {
            return new UnsplashBatchResult(false, fallbackPhotos, reason);
        }
    }

    public sealed class UnsplashService
    {
        private const long MaxDownloadBytes = 12 * 1024 * 1024;

        // Lazy: created on the first request (worker thread), not by the constructor on the UI thread.
        private static readonly Lazy<HttpClient> SharedHttpLazy = new Lazy<HttpClient>(() => new HttpClient
        {
            Timeout = TimeSpan.FromMilliseconds(AppConstants.SlideRequestTimeoutMs)
        });
        private static HttpClient SharedHttp => SharedHttpLazy.Value;

        private readonly IStorage _storage;
        private readonly IClock _clock;
        private readonly PerfLog _perf;
        private readonly string _apiKey;
        private readonly Random _rng = new Random();
        private readonly object _gate = new object();

        private string _backoffThemeId = string.Empty;
        private long _retryAfterMs;

        public bool HasApiKey => !string.IsNullOrEmpty(_apiKey);

        public UnsplashService(TizenFileStorage storage, IClock clock, PerfLog perf = null)
            : this(storage, clock, ReadApiKey(storage), perf)
        {
        }

        public UnsplashService(IStorage storage, IClock clock, string apiKey, PerfLog perf = null)
        {
            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _perf = perf;
            _apiKey = NormalizeApiKey(apiKey);
        }

        public void TriggerBackoff(string themeId)
        {
            var now = _clock.UtcNowMs;
            lock (_gate)
            {
                _backoffThemeId = themeId ?? string.Empty;
                _retryAfterMs = now + AppConstants.SlideRetryBackoffMs;
            }
        }

        public void ClearBackoff()
        {
            lock (_gate)
            {
                _backoffThemeId = string.Empty;
                _retryAfterMs = 0;
            }
        }

        public async Task<UnsplashBatchResult> FetchBatchAsync(
            PhotoTheme theme,
            SeenHistory seen,
            CancellationToken ct = default)
        {
            if (theme == null)
            {
                return UnsplashBatchResult.Fail("notheme", new List<SlidePhoto>());
            }

            var fallback = PhotoThemeSelector.BundledPhotos(theme);
            var nowMs = _clock.UtcNowMs;

            if (!HasApiKey)
            {
                TriggerBackoff(theme.Id);
                _perf?.Mark("unsplashFail", "nokey");
                return UnsplashBatchResult.Fail("nokey", fallback);
            }

            if (IsInBackoff(theme.Id, nowMs))
            {
                return UnsplashBatchResult.Fail("backoff", fallback);
            }

            if (theme.Queries == null || theme.Queries.Count == 0)
            {
                TriggerBackoff(theme.Id);
                return UnsplashBatchResult.Fail("noqueries", fallback);
            }

            string query;
            int page;
            lock (_gate)
            {
                query = theme.Queries[_rng.Next(theme.Queries.Count)];
                page = 1 + _rng.Next(AppConstants.SlidePages);
            }

            var url = UnsplashFilter.BuildSearchUrl(query, page);
            _perf?.Mark("unsplashFetch", query + " p" + page);

            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Client-ID", _apiKey);
                    req.Headers.TryAddWithoutValidation("Accept-Version", "v1");

                    using (var resp = await SharedHttp.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false))
                    {
                        if (!resp.IsSuccessStatusCode)
                        {
                            var reason = "http:" + (int)resp.StatusCode;
                            TriggerBackoff(theme.Id);
                            _perf?.Mark("unsplashFail", reason);
                            return UnsplashBatchResult.Fail(reason, fallback);
                        }

                        var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                        var raw = UnsplashFilter.ParseSearchResponse(body);

                        List<SlidePhoto> selected;
                        lock (_gate)
                        {
                            selected = UnsplashFilter.SelectBatch(raw, seen, _clock.UtcNowMs, _rng);
                        }

                        if (selected.Count == 0)
                        {
                            TriggerBackoff(theme.Id);
                            _perf?.Mark("unsplashFail", "empty");
                            return UnsplashBatchResult.Fail("empty", fallback);
                        }

                        ClearBackoff();
                        _perf?.Mark("unsplashOk", selected.Count.ToString());
                        return UnsplashBatchResult.Ok(selected);
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                TriggerBackoff(theme.Id);
                _perf?.Mark("unsplashFail", "timeout");
                return UnsplashBatchResult.Fail("timeout", fallback);
            }
            catch (Exception ex)
            {
                TriggerBackoff(theme.Id);
                _perf?.Mark("unsplashFail", ex.GetType().Name);
                return UnsplashBatchResult.Fail(ex.Message, fallback);
            }
        }

        public async Task<string> DownloadPhotoToCacheAsync(
            string imageUrl,
            string cacheFileName,
            CancellationToken ct = default)
        {
            if (string.IsNullOrEmpty(imageUrl) || string.IsNullOrEmpty(cacheFileName))
            {
                return null;
            }

            if (!imageUrl.StartsWith("http://images.unsplash.com/", StringComparison.Ordinal) &&
                !imageUrl.StartsWith("https://images.unsplash.com/", StringComparison.Ordinal))
            {
                return null;
            }

            var safeName = Path.GetFileName(cacheFileName);
            if (string.IsNullOrEmpty(safeName) || string.IsNullOrEmpty(_storage.CacheDirectory))
            {
                return null;
            }

            var targetPath = Path.Combine(_storage.CacheDirectory, safeName);
            var tmpName = safeName + ".tmp";
            var tmpPath = targetPath + ".tmp";

            // HttpClient.Timeout stops at the headers with ResponseHeadersRead; this deadline covers the body too.
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                deadline.CancelAfter(AppConstants.SlideRequestTimeoutMs);
                try
                {
                    Directory.CreateDirectory(_storage.CacheDirectory);
                    var tooLarge = false;
                    using (var req = new HttpRequestMessage(HttpMethod.Get, imageUrl))
                    using (var resp = await SharedHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false))
                    {
                        if (!resp.IsSuccessStatusCode || resp.Content.Headers.ContentLength > MaxDownloadBytes)
                        {
                            return null;
                        }

                        using (var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var dst = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 32768, useAsync: true))
                        {
                            var buffer = new byte[32768];
                            long total = 0;
                            int read;
                            while ((read = await src.ReadAsync(buffer, 0, buffer.Length, deadline.Token).ConfigureAwait(false)) > 0)
                            {
                                total += read;
                                if (total > MaxDownloadBytes) { tooLarge = true; break; }
                                await dst.WriteAsync(buffer, 0, read, deadline.Token).ConfigureAwait(false);
                            }
                        }
                    }
                    if (tooLarge)
                    {
                        _storage.DeleteCacheFile(tmpName);
                        return null;
                    }

                    TizenFileStorage.MoveIntoPlace(tmpPath, targetPath);
                    return targetPath;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    _storage.DeleteCacheFile(tmpName);
                    throw;
                }
                catch
                {
                    // Timeout, network or disk error: the slideshow moves on to the next photo.
                    _storage.DeleteCacheFile(tmpName);
                    return null;
                }
            }
        }

        private bool IsInBackoff(string themeId, long nowMs)
        {
            lock (_gate)
            {
                return _retryAfterMs > nowMs &&
                       string.Equals(_backoffThemeId, themeId, StringComparison.Ordinal);
            }
        }

        private static string ReadApiKey(TizenFileStorage storage)
        {
            if (storage == null) return string.Empty;
            var raw = storage.ReadResourceText("config.json");
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            using (var doc = JsonRead.Parse(raw))
            {
                return doc?.RootElement.Str("unsplashAccessKey") ?? string.Empty;
            }
        }

        private static string NormalizeApiKey(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return string.Empty;
            var trimmed = key.Trim();
            if (trimmed.StartsWith("YOUR_", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("REPLACE_", StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }
            return trimmed;
        }
    }
}
