using System;
using System.IO;
using Path = System.IO.Path; // Tizen.NUI also has a Path type.
using System.Threading;
using CleanHome.Core.Logic;
using CleanHome.Tizen.Diagnostics;
using CleanHome.Tizen.Input;
using CleanHome.Tizen.Platform;
using CleanHome.Tizen.UI;
using Tizen.Applications;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using NuiTimer = Tizen.NUI.Timer;

namespace CleanHome.Tizen
{
    public sealed class Program : NUIApplication
    {
        private SynchronizationContext _uiSync;
        private int _uiThreadId;
        private bool _terminated;
        private bool _firstFrameRan;
        private bool _paused;
#if PERF_BENCH
        private Window.FrameCallbackType _framePresented; // kept alive: native code holds the callback
        private DateTime _launchedAt;
#endif

        private TizenFileStorage _storage;
        private PerfLog _perf;
        private SystemClock _clock;
        private TizenAppPlatform _platform;
        private TizenNetworkStatus _network;
        private VetroChannelBridge _bridge;
        private UnsplashService _unsplash;
        private View _stage;
        private StageController _controller;
        private RemoteInputController _input;
        private NuiTimer _firstFrameTimer;
#if PERF_BENCH
        private PerfBenchRunner _bench;
#endif
#if SCREENSHOT
        private ScreenshotRunner _shots;
#endif

        protected override void OnCreate()
        {
            base.OnCreate();

            _uiThreadId = Environment.CurrentManagedThreadId;
            if (SynchronizationContext.Current == null)
            {
                // VERIFY: TizenSynchronizationContext.Initialize() if NUIApplication does not install one automatically on API 8.
                try { TizenSynchronizationContext.Initialize(); } catch { }
            }
            _uiSync = SynchronizationContext.Current;

            _storage = new TizenFileStorage();
            // dlog is off on retail TVs: keep the last crash in data/crash.log, where sdb pull can read it.
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                try { _storage.WriteTextAtomic("crash.log", DateTime.UtcNow.ToString("o") + "\n" + e.ExceptionObject); } catch { }
            };
            _perf = new PerfLog(_storage);
            _perf.Mark("launch");
#if PERF_BENCH
            _launchedAt = DateTime.Now;
#endif

            LoadCustomFonts(_storage.ResourceDirectory);
            UiKit.ResDir = _storage.ResourceDirectory;

            var window = Window.Instance;
            window.BackgroundColor = UiKit.StageBg;

            _stage = new View
            {
                Position = new Position(0f, 0f),
                Size = new Size(UiKit.StageWidth, UiKit.StageHeight),
                BackgroundColor = UiKit.StageBg,
                ClippingMode = ClippingModeType.ClipChildren
            };
            window.Add(_stage);

            _clock = new SystemClock();
            _platform = new TizenAppPlatform(_perf);
            _network = new TizenNetworkStatus();
            _bridge = new VetroChannelBridge(_perf);
            _unsplash = new UnsplashService(_storage, _clock, _perf);

            var nav = new NavigationState();
            _controller = new StageController(
                _stage,
                nav,
                _storage,
                _platform,
                _bridge,
                _network,
                _clock,
                _unsplash,
                _perf,
                PostToUi);

            // Build only the visible Home stage from disk cache before the first frame.
            _controller.InitializeFastHome();

            _input = new RemoteInputController(
                nav,
                action => _controller.HandleNavAction(action),
                () => _controller.OnUserActivity());

#if PERF_BENCH
            _bench = new PerfBenchRunner(_controller, _perf);
#endif
#if SCREENSHOT
            _shots = new ScreenshotRunner(_storage.DataDirectory);
#endif

            LowMemory += OnLowMemoryEvent;

            // Defer non-critical boot work until after the first NUI frame paints.
            ArmFirstFrameTimer();
            _perf.Mark("onCreateEnd");
#if PERF_BENCH
            // When the first frame really reaches the screen, and when the first layout pass reaches the stage.
            _framePresented = id => _perf.Mark("framePresented");
            window.AddFramePresentedCallback(_framePresented, 0);
            EventHandler firstLayout = null;
            firstLayout = (s, e) => { _stage.Relayout -= firstLayout; _perf.Mark("firstLayout"); };
            _stage.Relayout += firstLayout;
#endif
        }

        private void ArmFirstFrameTimer()
        {
            if (_firstFrameRan || _firstFrameTimer != null || _terminated) return;
            _firstFrameTimer = new NuiTimer(16);
            _firstFrameTimer.Tick += (s, e) =>
            {
                _firstFrameRan = true;
                UiKit.StopAndDispose(ref _firstFrameTimer);
#if PERF_BENCH
                // Start sampling before RunDeferredBoot so startup work is included in the timeline.
                _bench?.OnFirstFrame();
                // Time spent before OnCreate (runtime start), read on a worker: Process costs ~70 ms on first use.
                System.Threading.Tasks.Task.Run(() => _perf?.Mark("processStart", ((long)(_launchedAt - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds).ToString()));
#endif
                _controller?.RunDeferredBoot();
                return false;
            };
            _firstFrameTimer.Start();
        }

        protected override void OnPause()
        {
            base.OnPause();
            _paused = true;
            _perf?.Mark("hide");
            UiKit.StopAndDispose(ref _firstFrameTimer);
            _input?.ResetOnPause();
            _controller?.OnPause();
#if PERF_BENCH
            _bench?.OnPause();
#endif
            _perf?.FlushToDisk();
        }

        protected override void OnResume()
        {
            base.OnResume();
            // Tizen also calls OnResume once at launch (after the first frame on the Q60A); only a return from the background counts.
            if (!_paused) return;
            _paused = false;
            _perf?.Mark("resume");
            _controller?.OnResume();
            // Re-arm deferred boot if OnPause fired before the initial first-frame tick.
            if (!_firstFrameRan)
            {
                ArmFirstFrameTimer();
                return;
            }
#if PERF_BENCH
            _bench?.OnResume();
#endif
        }

        protected override void OnTerminate()
        {
            _terminated = true;
            LowMemory -= OnLowMemoryEvent;
            UiKit.StopAndDispose(ref _firstFrameTimer);
#if PERF_BENCH
            _bench?.Dispose();
#endif
            _input?.Dispose();
            _controller?.Dispose();
            _bridge?.Dispose();
            _platform?.Dispose();
            _stage?.Unparent();
            _stage?.Dispose();
            _perf?.FlushToDisk();
            base.OnTerminate();
        }

        private void OnLowMemoryEvent(object sender, LowMemoryEventArgs e)
        {
            _perf?.Mark("lowMemory", e != null ? e.LowMemoryStatus.ToString() : string.Empty);
            PostToUi(() => _controller?.OnLowMemory());
        }

        private void PostToUi(Action action)
        {
            if (_terminated || action == null) return;
            if (Environment.CurrentManagedThreadId == _uiThreadId)
            {
                action();
                return;
            }
            if (_uiSync != null)
            {
                _uiSync.Post(_ =>
                {
                    if (!_terminated) action();
                }, null);
                return;
            }
            action();
        }

        private void LoadCustomFonts(string resDir)
        {
            if (string.IsNullOrEmpty(resDir)) return;
            var fontsDir = Path.Combine(resDir, "fonts");
            if (!Directory.Exists(fontsDir)) return;
            try
            {
                // VERIFY: FontClient.Instance.AddCustomFontDirectory signature on Tizen.NET.API8.
                FontClient.Instance.AddCustomFontDirectory(fontsDir);
            }
            catch (Exception ex)
            {
                _perf?.Error("Failed to register custom fonts directory", ex);
            }
        }

        public static void Main(string[] args)
        {
            var app = new Program();
            app.Run(args);
        }
    }
}
