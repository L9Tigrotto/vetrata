#if PERF_BENCH
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using CleanHome.Core.Logic;
using CleanHome.Tizen.UI;
using NuiTimer = Tizen.NUI.Timer;

namespace CleanHome.Tizen.Diagnostics
{
    public sealed class PerfBenchRunner : IDisposable
    {
        private const double LongFrameMs = 20.0;
        private const double DropFrameMs = 30.0;
        private const uint TimelineDurationMs = 12000;
        private const uint ControlsTimelineMs = 4000;
        private const uint ControlsOpenDelayMs = 15000; // Matches web boot.js controls delay.
        private const uint ControlsNavSettleMs = 600;
        private const uint FocusDelayMs = 4000;
        private const uint OpenSettleMs = 1500; // Matches web diag.js grid/ctrl open settle.
        private const uint StepIntervalMs = 120; // Matches the web launcher's bench cadence.

        private readonly StageController _stage;
        private readonly PerfLog _perf;
        private readonly string _mode;

        private NuiTimer _sampleTimer;
        private NuiTimer _driverTimer;
        private System.Threading.Timer _hideRssTimer;

        private readonly List<double> _deltas = new List<double>(1024);
        private readonly List<string> _longTimeline = new List<string>(128);
        private double _longThresholdMs = DropFrameMs;
        private long _windowStartTicks;
        private long _lastTickTicks;
        private bool _sampling;
        private bool _disposed;

        public PerfBenchRunner(StageController stage, PerfLog perf)
        {
            _stage = stage;
            _perf = perf;
            _mode = ResolveMode();
            _perf.Mark("benchMode", _mode);
        }

        private static string ResolveMode()
        {
#if PERF_MODE_PAINT
            return "paint";
#elif PERF_MODE_GRID
            return "grid";
#elif PERF_MODE_CTRL
            return "ctrl";
#elif PERF_MODE_CONTROLS
            return "controls";
#elif PERF_MODE_RESUME
            return "resume";
#else
            return "startup";
#endif
        }

        public void OnFirstFrame()
        {
            if (_disposed) return;
            if (_mode == "startup")
            {
                RunTimeline("startup", TimelineDurationMs);
            }
            else if (_mode == "controls")
            {
                ScheduleDriver(ControlsOpenDelayMs, RunControlsOpenScenario);
            }
            else if (_mode == "paint" || _mode == "grid" || _mode == "ctrl")
            {
                ScheduleDriver(FocusDelayMs, () => StartInteractiveScenario(_mode));
            }
        }

        public void OnPause()
        {
            StopSampling();
            UiKit.StopAndDispose(ref _driverTimer);

            // Sample process RSS 10 s after hide to verify background texture release.
            StopHideTimer();
            _hideRssTimer = new System.Threading.Timer(_ =>
            {
                if (_disposed) return;
                _perf.RecordRss("afterHide10s");
                _perf.FlushToDisk();
                _ = _perf.PostBenchReportAsync("hide");
            }, null, 10000, Timeout.Infinite);
        }

        public void OnResume()
        {
            StopHideTimer();
            if (_disposed) return;
            if (_mode == "resume" || _mode == "startup")
            {
                RunTimeline("resume", TimelineDurationMs);
            }
        }

        private void RunTimeline(string label, uint durationMs)
        {
            // Match web diag.js timeline(): long frames are > 30 ms at 50 Hz.
            StartSampling(DropFrameMs);
            ScheduleDriver(durationMs, () =>
            {
                var stats = StopSampling();
                PostBench(label, stats, timeline: BuildTimelinePayload(label, durationMs, stats));
            });
        }

        private void RunControlsOpenScenario()
        {
            if (_disposed) return;
            // Pre-position focus on the Settings gear and let header animations settle before sampling Controls open.
            _stage.InjectBenchKey(RemoteKey.Up);
            _stage.InjectBenchKey(RemoteKey.Right);
            _stage.InjectBenchKey(RemoteKey.Right);
            ScheduleDriver(ControlsNavSettleMs, () =>
            {
                StartSampling(DropFrameMs);
                _perf.Mark("controlsOpenStart");
                _stage.InjectBenchKey(RemoteKey.Ok);

                ScheduleDriver(ControlsTimelineMs, () =>
                {
                    var stats = StopSampling();
                    _stage.InjectBenchKey(RemoteKey.Back);
                    PostBench("controls", stats, timeline: BuildTimelinePayload("controls", ControlsTimelineMs, stats));
                });
            });
        }

        private void StartInteractiveScenario(string mode)
        {
            if (_disposed) return;
            var steps = new Queue<RemoteKey>();

            if (mode == "paint")
            {
                // 16 dock focus moves matching the web focus benchmark.
                var span = Math.Max(1, Math.Min(4, _stage.Navigation.DockCount - 1));
                var remaining = 16;
                var goingRight = true;
                while (remaining > 0)
                {
                    var take = Math.Min(span, remaining);
                    for (var i = 0; i < take; i++) steps.Enqueue(goingRight ? RemoteKey.Right : RemoteKey.Left);
                    remaining -= take;
                    goingRight = !goingRight;
                }
                RunFocusSequence(mode, steps, cleanup: null);
                return;
            }

            if (mode == "grid")
            {
                // Open All Apps (Up to Utils[0] "Tutte le app", then OK).
                _stage.InjectBenchKey(RemoteKey.Up);
                _stage.InjectBenchKey(RemoteKey.Ok);
                ScheduleDriver(OpenSettleMs, () =>
                {
                    var cols = Math.Max(1, _stage.Navigation.Columns);
                    var rows = (_stage.Navigation.GridCount + cols - 1) / cols;
                    var depth = Math.Max(1, Math.Min(4, rows - 1));
                    for (var pass = 0; pass < 2; pass++)
                    {
                        for (var i = 0; i < depth; i++) steps.Enqueue(RemoteKey.Down);
                        for (var i = 0; i < depth; i++) steps.Enqueue(RemoteKey.Up);
                    }
                    RunFocusSequence(mode, steps, cleanup: () => _stage.InjectBenchKey(RemoteKey.Back));
                });
                return;
            }

            if (mode == "ctrl")
            {
                // Open Controls popover (Up to Utils[0], Right twice to Settings gear, OK).
                _stage.InjectBenchKey(RemoteKey.Up);
                _stage.InjectBenchKey(RemoteKey.Right);
                _stage.InjectBenchKey(RemoteKey.Right);
                _stage.InjectBenchKey(RemoteKey.Ok);
                ScheduleDriver(OpenSettleMs, () =>
                {
                    var depth = Math.Max(1, Math.Min(8, _stage.Navigation.ControlsCount - 1));
                    for (var i = 0; i < depth; i++) steps.Enqueue(RemoteKey.Down);
                    for (var i = 0; i < depth; i++) steps.Enqueue(RemoteKey.Up);
                    RunFocusSequence(mode, steps, cleanup: () => _stage.InjectBenchKey(RemoteKey.Back));
                });
            }
        }

        private void RunFocusSequence(string mode, Queue<RemoteKey> steps, Action cleanup)
        {
            var totalMoves = steps.Count;
            StartSampling(LongFrameMs);

            void StepNext()
            {
                if (_disposed) return;
                if (steps.Count == 0)
                {
                    // Allow the last 180 ms transition to finish before stopping sampling.
                    ScheduleDriver(260, () =>
                    {
                        var stats = StopSampling();
                        cleanup?.Invoke();
                        PostBench(mode, stats, focus: BuildFocusPayload(mode, totalMoves, stats));
                    });
                    return;
                }
                _stage.InjectBenchKey(steps.Dequeue());
                ScheduleDriver(StepIntervalMs, StepNext);
            }

            StepNext();
        }

        private void StartSampling(double longThresholdMs)
        {
            StopSampling();
            _deltas.Clear();
            _longTimeline.Clear();
            _longThresholdMs = longThresholdMs;
            _windowStartTicks = Stopwatch.GetTimestamp();
            _lastTickTicks = _windowStartTicks;
            _sampling = true;

            // Main-loop 16 ms timer: every UI stall, GC pause or blocking IPC extends dt.
            _sampleTimer = new NuiTimer(16);
            _sampleTimer.Tick += (s, e) =>
            {
                if (!_sampling || _disposed) return false;
                var now = Stopwatch.GetTimestamp();
                var dtMs = (now - _lastTickTicks) * 1000.0 / Stopwatch.Frequency;
                var startMs = (long)((_lastTickTicks - _windowStartTicks) * 1000.0 / Stopwatch.Frequency);
                _lastTickTicks = now;

                _deltas.Add(dtMs);
                if (dtMs > _longThresholdMs)
                {
                    _longTimeline.Add(
                        startMs.ToString(CultureInfo.InvariantCulture) + ":" +
                        ((long)Math.Round(dtMs)).ToString(CultureInfo.InvariantCulture));
                }
                return true;
            };
            _sampleTimer.Start();
        }

        private FrameStats StopSampling()
        {
            _sampling = false;
            UiKit.StopAndDispose(ref _sampleTimer);

            var drops = 0;
            var longCount = 0;
            var jankMs = 0.0;
            var worstMs = 0.0;

            for (var i = 0; i < _deltas.Count; i++)
            {
                var d = _deltas[i];
                if (d > worstMs) worstMs = d;
                if (d > _longThresholdMs) longCount++;
                if (d > DropFrameMs)
                {
                    drops++;
                    // Matches web diag.js: jankMs = sum(d > 30 ? d - 20 : 0).
                    jankMs += (d - LongFrameMs);
                }
            }

            var medianMs = 0.0;
            if (_deltas.Count > 0)
            {
                var sorted = new List<double>(_deltas);
                sorted.Sort();
                medianMs = sorted[sorted.Count / 2];
            }

            return new FrameStats
            {
                Samples = _deltas.Count,
                Drops = drops,
                JankMs = (int)Math.Round(jankMs),
                LongCount = longCount,
                LongEvents = new List<string>(_longTimeline),
                MedianMs = Math.Round(medianMs, 1),
                WorstMs = (int)Math.Round(worstMs)
            };
        }

        private static object BuildTimelinePayload(string mode, uint durationMs, FrameStats stats) => new
        {
            mode,
            durationMs,
            samples = stats.Samples,
            drops = stats.Drops,
            jankMs = stats.JankMs,
            @long = stats.LongEvents,
            longCount = stats.LongCount,
            medianMs = stats.MedianMs,
            worstMs = stats.WorstMs
        };

        private static object BuildFocusPayload(string mode, int moves, FrameStats stats) => new
        {
            mode,
            moves,
            samples = stats.Samples,
            drops = stats.Drops,
            jankMs = stats.JankMs,
            @long = stats.LongCount,
            medianMs = stats.MedianMs,
            worstMs = stats.WorstMs
        };

        private void PostBench(string mode, FrameStats stats, object timeline = null, object focus = null)
        {
            _perf.FlushToDisk();
            var marks = _perf.SnapshotMarks().Select(m => new { t = m.ElapsedMs, name = m.Name, detail = m.Detail }).ToArray();
            var json = JsonSerializer.Serialize(new
            {
                app = AppConstants.SelfAppId,
                mode,
                drops = stats.Drops,
                jankMs = stats.JankMs,
                @long = stats.LongCount,
                medianMs = stats.MedianMs,
                rssKb = _perf.BuildRssObject(),
                managedKb = GC.GetTotalMemory(false) / 1024,
                timeline,
                focus,
                marks
            });
            _ = _perf.PostBenchJsonAsync(json);
        }

        private void ScheduleDriver(uint delayMs, Action action)
        {
            UiKit.StopAndDispose(ref _driverTimer);
            if (_disposed) return;
            _driverTimer = new NuiTimer(delayMs);
            _driverTimer.Tick += (s, e) =>
            {
                UiKit.StopAndDispose(ref _driverTimer);
                if (!_disposed) action();
                return false;
            };
            _driverTimer.Start();
        }

        private void StopHideTimer()
        {
            if (_hideRssTimer == null) return;
            try { _hideRssTimer.Dispose(); } catch { }
            _hideRssTimer = null;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            StopSampling();
            UiKit.StopAndDispose(ref _driverTimer);
            StopHideTimer();
        }

        private sealed class FrameStats
        {
            public int Samples;
            public int Drops;
            public int JankMs;
            public int LongCount;
            public List<string> LongEvents;
            public double MedianMs;
            public int WorstMs;
        }
    }
}
#endif
