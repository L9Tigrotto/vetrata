using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CleanHome.Core.Abstractions;
using CleanHome.Core.Json;
using CleanHome.Core.Logic;
using CleanHome.Core.Models;
using CleanHome.Tizen.Diagnostics;

namespace CleanHome.Tizen.Platform
{
    public sealed class VetroChannelBridge : IChannelBridge, IDisposable
    {
        public const string DefaultBaseUrl = "http://127.0.0.1:8099/plugins/cleanhome-bridge/api/";

        private const int MaxChannels = 1000;

        // Created on first request (always on a worker thread): the first HttpClient costs ~45 ms on the TV.
        private readonly Lazy<HttpClient> _http;
        private readonly string _baseUrl;
        private readonly PerfLog _perf;
        private bool _disposed;

        public VetroChannelBridge(PerfLog perf = null)
            : this(DefaultBaseUrl, AppConstants.BridgeTimeoutMs, perf)
        {
        }

        public VetroChannelBridge(string baseUrl, int timeoutMs = AppConstants.BridgeTimeoutMs, PerfLog perf = null)
        {
            var normalized = string.IsNullOrWhiteSpace(baseUrl) ? DefaultBaseUrl : baseUrl.Trim();
            if (!normalized.EndsWith("/", StringComparison.Ordinal))
            {
                normalized += "/";
            }
            _baseUrl = normalized;
            _perf = perf;
            var timeout = TimeSpan.FromMilliseconds(timeoutMs > 0 ? timeoutMs : AppConstants.BridgeTimeoutMs);
            _http = new Lazy<HttpClient>(() => new HttpClient { Timeout = timeout });
        }

        public async Task<ChannelBridgeResult<IReadOnlyList<ChannelEntry>>> GetChannelsAsync(CancellationToken ct = default)
        {
            try
            {
                // No Origin header is sent so Vetro's loopback rule permits access without pairing.
                using (var req = new HttpRequestMessage(HttpMethod.Get, _baseUrl + "channels"))
                using (var resp = await _http.Value.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false))
                {
                    if (IsUnreachableStatus(resp.StatusCode))
                    {
                        return ChannelBridgeResult<IReadOnlyList<ChannelEntry>>.Unreachable("HTTP " + (int)resp.StatusCode);
                    }
                    if (!resp.IsSuccessStatusCode)
                    {
                        return ChannelBridgeResult<IReadOnlyList<ChannelEntry>>.Fail("HTTP " + (int)resp.StatusCode);
                    }

                    var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    var channels = ParseChannels(body);
                    _perf?.Mark("bridgeChannels", channels.Count.ToString());
                    return ChannelBridgeResult<IReadOnlyList<ChannelEntry>>.Ok(channels);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                _perf?.Mark("bridgeUnreachable", "timeout");
                return ChannelBridgeResult<IReadOnlyList<ChannelEntry>>.Unreachable("timeout");
            }
            catch (HttpRequestException ex)
            {
                _perf?.Mark("bridgeUnreachable", ex.Message);
                return ChannelBridgeResult<IReadOnlyList<ChannelEntry>>.Unreachable(ex.Message);
            }
            catch (Exception ex)
            {
                return ChannelBridgeResult<IReadOnlyList<ChannelEntry>>.Fail(ex.Message);
            }
        }

        public async Task<ChannelBridgeResult<bool>> TuneAsync(int major, int minor, CancellationToken ct = default)
        {
            if (major < 1 || major > 9999 || minor < 0 || minor > 65535)
            {
                return ChannelBridgeResult<bool>.Fail("Invalid channel number");
            }

            try
            {
                var payload = JsonSerializer.Serialize(new { major, minor });

                using (var req = new HttpRequestMessage(HttpMethod.Post, _baseUrl + "tune"))
                {
                    req.Content = new StringContent(payload, Encoding.UTF8, "application/json");
                    using (var resp = await _http.Value.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false))
                    {
                        if (resp.StatusCode == HttpStatusCode.Accepted || resp.IsSuccessStatusCode)
                        {
                            _perf?.Mark("bridgeTune", major.ToString());
                            return ChannelBridgeResult<bool>.Ok(true);
                        }
                        if (IsUnreachableStatus(resp.StatusCode))
                        {
                            return ChannelBridgeResult<bool>.Unreachable("HTTP " + (int)resp.StatusCode);
                        }
                        return ChannelBridgeResult<bool>.Fail("HTTP " + (int)resp.StatusCode);
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                _perf?.Mark("bridgeTuneUnreachable", "timeout");
                return ChannelBridgeResult<bool>.Unreachable("timeout");
            }
            catch (HttpRequestException ex)
            {
                _perf?.Mark("bridgeTuneUnreachable", ex.Message);
                return ChannelBridgeResult<bool>.Unreachable(ex.Message);
            }
            catch (Exception ex)
            {
                return ChannelBridgeResult<bool>.Fail(ex.Message);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_http.IsValueCreated) _http.Value.Dispose();
        }

        private static bool IsUnreachableStatus(HttpStatusCode code)
        {
            return code == HttpStatusCode.NotFound ||
                   code == HttpStatusCode.BadGateway ||
                   code == HttpStatusCode.ServiceUnavailable ||
                   code == HttpStatusCode.GatewayTimeout;
        }

        // The Shard already validates and sorts what it stores; this only guards against a broken reply.
        private static List<ChannelEntry> ParseChannels(string json)
        {
            var result = new List<ChannelEntry>();
            using (var doc = JsonRead.Parse(json))
            {
                var list = doc?.RootElement.Arr("channels");
                if (list == null) return result;
                foreach (var item in list.Value.EnumerateArray())
                {
                    if (result.Count >= MaxChannels) break;
                    var major = item.Int("major");
                    if (major == null || major < 1 || major > 9999) continue;
                    var name = item.Str("name");
                    var minor = item.Int("minor");
                    result.Add(new ChannelEntry(major.Value, minor >= 0 && minor <= 65535 ? minor.Value : 0,
                        string.IsNullOrWhiteSpace(name) ? "Canale " + major : name));
                }
            }
            return result;
        }
    }
}
