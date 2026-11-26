using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using CleanHome.Core.Abstractions;
using CleanHome.Core.Logic;
#if PERF_BENCH
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
#endif

namespace CleanHome.Tizen.Diagnostics
{
    public sealed class PerfLog
    {
        private const string LogTag = "CLEANHOME";
        private const int MaxMarks = 128;
#if PERF_BENCH
        public const string PerfPostUrl = "http://192.168.1.2:8792/perf"; // PERF_BENCH builds only: set to your PC's IP
        private static readonly HttpClient PerfHttp = new HttpClient { Timeout = TimeSpan.FromMilliseconds(2500) };
#endif

        private readonly IStorage _storage;
        private readonly Stopwatch _sw;
        private readonly object _gate = new object();
        private readonly List<MarkRecord> _marks = new List<MarkRecord>(MaxMarks);

        private long _rssDockReadyKb = -1;
        private long _rssFirstPhotoKb = -1;
        private long _rssAfterHide10sKb = -1;

        public sealed class MarkRecord
        {
            public long ElapsedMs;
            public string Name;
            public string Detail;
        }

        public PerfLog(IStorage storage)
        {
            _storage = storage;
            _sw = Stopwatch.StartNew();
        }

        public void Mark(string name, string detail = null)
        {
            var ms = _sw.ElapsedMilliseconds;
            lock (_gate)
            {
                if (_marks.Count >= MaxMarks) _marks.RemoveAt(0);
                _marks.Add(new MarkRecord { ElapsedMs = ms, Name = name ?? string.Empty, Detail = detail ?? string.Empty });
            }

            var line = string.IsNullOrEmpty(detail)
                ? "[" + ms + "ms] " + name
                : "[" + ms + "ms] " + name + " " + detail;
            try
            {
                global::Tizen.Log.Info(LogTag, line);
            }
            catch
            {
                // Ignore logging failures outside Tizen runtime.
            }
        }

        public long RecordRss(string checkpoint)
        {
            var rss = ReadRssKb();
            if (checkpoint == "dockReady" && _rssDockReadyKb < 0) _rssDockReadyKb = rss;
            else if (checkpoint == "firstPhoto" && _rssFirstPhotoKb < 0) _rssFirstPhotoKb = rss;
            else if (checkpoint == "afterHide10s") _rssAfterHide10sKb = rss;
            Mark("rss:" + checkpoint, rss.ToString(CultureInfo.InvariantCulture) + "KB");
            return rss;
        }

        public void Error(string message, Exception ex = null)
        {
            var text = ex == null ? message : (message + ": " + ex.Message);
            try
            {
                global::Tizen.Log.Error(LogTag, text ?? string.Empty);
            }
            catch
            {
                // Ignore logging failures outside Tizen runtime.
            }
        }

        public long ReadRssKb()
        {
            try
            {
                var statm = File.ReadAllText("/proc/self/statm");
                var parts = statm.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pages))
                {
                    // Linux ARMv7 / Tizen TV uses 4 KB pages.
                    return pages * 4;
                }
            }
            catch
            {
                // /proc/self/statm may be unreadable under SMACK.
            }
            return -1;
        }

        public List<MarkRecord> SnapshotMarks()
        {
            lock (_gate)
            {
                return new List<MarkRecord>(_marks);
            }
        }

        public void FlushToDisk()
        {
            if (_storage == null) return;
            var sb = new StringBuilder(1024);
            sb.Append("rssKb=").Append(ReadRssKb())
              .Append(" dockReadyKb=").Append(_rssDockReadyKb)
              .Append(" firstPhotoKb=").Append(_rssFirstPhotoKb)
              .Append(" afterHide10sKb=").Append(_rssAfterHide10sKb)
              .Append(" managedKb=").Append(GC.GetTotalMemory(false) / 1024)
              .Append('\n');
            lock (_gate)
            {
                for (var i = 0; i < _marks.Count; i++)
                {
                    var m = _marks[i];
                    sb.Append(m.ElapsedMs).Append('\t').Append(m.Name);
                    if (!string.IsNullOrEmpty(m.Detail)) sb.Append('\t').Append(m.Detail);
                    sb.Append('\n');
                }
            }
            _storage.WriteTextAtomic(AppConstants.PerfLogFileName, sb.ToString());
        }

#if PERF_BENCH
        public object BuildRssObject()
        {
            return new
            {
                now = ReadRssKb(),
                dockReady = _rssDockReadyKb,
                firstPhoto = _rssFirstPhotoKb,
                afterHide10s = _rssAfterHide10sKb
            };
        }

        public Task PostBenchReportAsync(string mode, CancellationToken ct = default)
        {
            var marks = SnapshotMarks().Select(m => new { t = m.ElapsedMs, name = m.Name, detail = m.Detail }).ToArray();
            var json = JsonSerializer.Serialize(new
            {
                app = AppConstants.SelfAppId,
                mode = mode ?? "launch",
                rssKb = BuildRssObject(),
                managedKb = GC.GetTotalMemory(false) / 1024,
                marks
            });
            return PostBenchJsonAsync(json, ct);
        }

        public async Task PostBenchJsonAsync(string json, CancellationToken ct = default)
        {
            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Post, PerfPostUrl))
                {
                    req.Content = new StringContent(json ?? "{}", Encoding.UTF8, "application/json");
                    using (var resp = await PerfHttp.SendAsync(req, ct).ConfigureAwait(false))
                    {
                        _ = resp.StatusCode;
                    }
                }
            }
            catch
            {
                // Bench server is optional and only reachable during PC benchmarks.
            }
        }
#endif
    }
}
