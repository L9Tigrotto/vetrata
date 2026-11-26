using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CleanHome.Core.Abstractions;
using CleanHome.Core.Logic;
using CleanHome.Core.Models;
using CleanHome.Tizen.Diagnostics;
using CleanHome.Tizen.Platform;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using NuiTimer = Tizen.NUI.Timer;

namespace CleanHome.Tizen.UI
{
    public sealed class StageController : IDisposable
    {
        private readonly View _stage;
        private readonly TizenFileStorage _storage;
        private readonly IAppPlatform _platform;
        private readonly IChannelBridge _bridge;
        private readonly INetworkStatus _network;
        private readonly IClock _clock;
        private readonly UnsplashService _unsplash;
        private readonly PerfLog _perf;
        private readonly Action<Action> _postToUi;

        private readonly NavigationState _nav;
        private StoreState _store;

        // Visible Home stage (built in OnCreate)
        private WallpaperLayer _wallpaper;
        private View _glow;
        private ClockHeaderView _header;
        private DockView _dockView;
        private ChannelStripView _channelStrip;
        private View _emptyBox;
        private TextLabel _emptyText;
        private ToastView _toast;

        // Lazily constructed secondary views
        private AllAppsGridView _gridView;
        private ChannelEditView _chEditView;
        private ControlsPopoverView _controlsView;
        private WallpaperPickerView _wallPickerView;

        // Runtime state
        private List<AppEntry> _allApps = new List<AppEntry>();
        private List<AppEntry> _dockApps = new List<AppEntry>();
        private List<AppEntry> _gridApps = new List<AppEntry>();
        private List<ChannelEntry> _savedChannels = new List<ChannelEntry>();
        private List<ChannelEntry> _allChannels;
        private List<ControlMenuItem> _visibleControls = new List<ControlMenuItem>();
        private List<string> _reorderOriginalDock;
        private List<ChannelEntry> _reorderOriginalChannels;

        private NavView _renderedView = NavView.Home;
        private NetworkSnapshot _lastNetwork;
        private string _liveTvIconPath = string.Empty;
        private bool _appsInFlight;
        private bool _appsDirty;
        private bool _channelsLoading;
        private bool _bridgeDown;
        private bool _bridgeWarnedThisSession;
        private bool _isPaused;
        private bool _disposed;
        private long _lastKeyAtMs;
        private long _appsCacheTimestampMs;

        private NuiTimer _clockTimer;
        private NuiTimer _dockIdleTimer;
        private NuiTimer _rescanTimer;
        private readonly List<NuiTimer> _deferredTimers = new List<NuiTimer>();
        private CancellationTokenSource _sessionCts;

        public NavigationState Navigation => _nav;

        public StageController(
            View stage,
            NavigationState nav,
            TizenFileStorage storage,
            IAppPlatform platform,
            IChannelBridge bridge,
            INetworkStatus network,
            IClock clock,
            UnsplashService unsplash,
            PerfLog perf,
            Action<Action> postToUi)
        {
            _stage = stage;
            _nav = nav;
            _storage = storage;
            _platform = platform;
            _bridge = bridge;
            _network = network;
            _clock = clock;
            _unsplash = unsplash;
            _perf = perf;
            _postToUi = postToUi;
            _lastKeyAtMs = _clock.UtcNowMs;
        }

        public void InitializeFastHome()
        {
            _store = StoreSanitizer.Load(_storage.ReadText(AppConstants.StoreFileName));
            var theme = ThemePresets.ForId(_store.Theme);
            _nav.Columns = theme.Columns;

            // 1. Backdrop + Wallpaper (own root container behind all launcher UI)
            _wallpaper = new WallpaperLayer(_stage, _storage, _clock, _unsplash, _perf, _postToUi);
            _wallpaper.ApplyTheme(theme);
            // Start the photo request now, not after the first frame: it runs off the UI thread and was ~0.9 s late (TV bench 1).
            _wallpaper.StartSaved(_store.WallpaperId, _store.FamilyCarousel);

            // 2. Static glow under dock (never re-tinted per focus: repaints cost ~15 fps on the TV)
            _glow = new View
            {
                Position = new Position(510f, 680f),
                Size = new Size(900f, 340f),
                Opacity = 0.9f
            };
            using (var glowGrad = UiKit.MakeRadialGradient(
                UiKit.Hex(0x5A, 0x7C, 0xFF, 0.14f),
                new Vector2(0.0f, 0.5f),
                0.75f,
                0.66f))
            {
                _glow.Background = glowGrad;
            }
            _stage.Add(_glow);

            // 3. Header (clock, top buttons, shelf)
            _header = new ClockHeaderView(_stage, _storage.ResourceDirectory);
            _header.Tick(_clock.Now);

            // 4. Dock + Channel strip
            _dockView = new DockView(_stage, _storage.ResourceDirectory);
            _channelStrip = new ChannelStripView(_stage);

            if (_store.Channels != null && _store.Channels.Count > 0)
            {
                _savedChannels = new List<ChannelEntry>(_store.Channels);
                _channelStrip.SetChannels(_savedChannels);
            }

            // 5. Empty state placeholder
            _emptyBox = new View
            {
                Position = new Position(96f, 360f),
                Size = new Size(1728f, 120f)
            };
            _emptyText = UiKit.MakeLabel(32f, UiKit.TextMuted, medium: false, shadow: true,
                HorizontalAlignment.Center, VerticalAlignment.Center);
            _emptyText.Size = new Size(1728f, 44f);
            _emptyText.Text = ItalianStrings.EmptyAppsText;
            var emptyHint = UiKit.MakeLabel(24f, UiKit.TextSubtle, medium: false, shadow: true,
                HorizontalAlignment.Center, VerticalAlignment.Center);
            emptyHint.Position = new Position(0f, 54f);
            emptyHint.Size = new Size(1728f, 34f);
            emptyHint.Text = ItalianStrings.RetryOkHint;
            _emptyBox.Add(_emptyText);
            _emptyBox.Add(emptyHint);
            _emptyBox.Hide();
            _stage.Add(_emptyBox);

            // 6. Toast (always on top)
            _toast = new ToastView(_stage);

            // Render dock immediately from disk cache (no getAppsInfo IPC before first frame).
            var cache = AppsCache.Parse(_storage.ReadText(AppConstants.AppsCacheFileName));
            if (cache != null && cache.Apps.Count > 0)
            {
                _appsCacheTimestampMs = cache.TimestampMs;
                AdoptApps(cache.Apps);
            }
            else
            {
                ShowEmpty(ItalianStrings.LoadingAppsText);
                SyncNavCounts();
                PaintAll();
            }

            _perf.Mark("dockReady", "count=" + _dockApps.Count);
            _perf.RecordRss("dockReady");
        }

        public void RunDeferredBoot()
        {
            if (_disposed || _isPaused) return;
            _perf.Mark("firstFrame");

            ArmClockTimer();
            ArmDockIdleTimer();
            _platform.PackageChanged += OnPackageChanged;

            // Resolve TV system icon off the UI thread so OnCreate stays IPC-free.
            _ = Task.Run(() =>
            {
                var path = _platform.GetSystemIconPath(AppConstants.LiveTvApp);
                if (string.IsNullOrEmpty(path)) path = _platform.GetSystemIconPath(AppConstants.LiveTvLaunchTarget);
                if (!string.IsNullOrEmpty(path))
                {
                    _postToUi(() =>
                    {
                        if (_disposed) return;
                        _liveTvIconPath = path;
                    });
                }
            });

            // Cold install: fetch apps right away; stale cache: wait 20 s of remote idle.
            if (_allApps.Count == 0)
            {
                ScheduleDeferred(120, () => FetchAppsAsync(showToastOnFail: false));
            }
            else if (!AppsCache.IsFresh(_appsCacheTimestampMs, _clock.UtcNowMs, AppConstants.AppsCacheMaxAgeMs))
            {
                ScheduleIdleRescan();
            }

            // Seed channels on first run after 3 s.
            if (_store.Channels == null)
            {
                ScheduleDeferred(3000, () => LoadAllChannelsAsync(openEditorWhenReady: false));
            }
        }

        public void OnUserActivity()
        {
            _lastKeyAtMs = _clock.UtcNowMs;
            ArmDockIdleTimer();
        }

#if PERF_BENCH
        public void InjectBenchKey(RemoteKey key)
        {
            if (_disposed || _isPaused) return;
            OnUserActivity();
            var down = _nav.OnKeyDown(key, isRepeat: false);
            if (down.Kind != NavActionKind.None) HandleNavAction(down);
            var up = _nav.OnKeyUp(key);
            if (up.Kind != NavActionKind.None) HandleNavAction(up);
        }
#endif

        public void HandleNavAction(NavAction action)
        {
            if (_disposed || action == null || action.Kind == NavActionKind.None) return;

            switch (action.Kind)
            {
                case NavActionKind.Repaint:
                    if (_nav.View != _renderedView) SyncViewTransitions();
                    PaintAll();
                    break;

                case NavActionKind.LaunchApp:
                    LaunchFocusedApp(action.Index);
                    break;

                case NavActionKind.LaunchStore:
                    var storeRes = _platform.LaunchStore();
                    if (!storeRes.IsSuccess) _toast.Show(ItalianStrings.StoreLaunchFailedToast);
                    break;

                case NavActionKind.OpenControls:
                    OpenControlsPopover();
                    break;

                case NavActionKind.CloseControls:
                    _controlsView?.Close();
                    break;

                case NavActionKind.ActivateControl:
                    ActivateControl(action.Index);
                    break;

                case NavActionKind.CloseWallPicker:
                    _wallPickerView?.Close();
                    break;

                case NavActionKind.SelectWallpaper:
                    SelectWallpaper(action.Index);
                    break;

                case NavActionKind.CycleWallpaper:
                    var cycled = _wallpaper.CycleWallpaper(action.Direction);
                    if (cycled != null)
                    {
                        _store.WallpaperId = cycled.Id;
                        _store.FamilyCarousel = _wallpaper.FamilyCarouselEnabled;
                        SaveStore();
                        _toast.Show(ItalianStrings.WallpaperChangedToast(cycled.Name));
                    }
                    break;

                case NavActionKind.TuneChannel:
                    TuneChannel(action.Index);
                    break;

                case NavActionKind.ToggleChannel:
                    ToggleChannel(action.Index);
                    break;

                case NavActionKind.ToggleHomeApp:
                    ToggleHomeApp(action.Index);
                    break;

                case NavActionKind.RefreshApps:
                    _toast.Show(ItalianStrings.RefreshingAppsToast);
                    FetchAppsAsync(showToastOnFail: true);
                    break;

                case NavActionKind.EnterReorder:
                    if (action.IsChannelsRow)
                        _reorderOriginalChannels = new List<ChannelEntry>(_savedChannels);
                    else
                        _reorderOriginalDock = new List<string>(_store.Dock);
                    PaintAll();
                    break;

                case NavActionKind.SwapReorderItem:
                    SwapReorderItem(action.FromIndex, action.ToIndex, action.IsChannelsRow);
                    break;

                case NavActionKind.LockReorder:
                    SaveReorder(action.IsChannelsRow);
                    _toast.Show(ItalianStrings.OrderSavedToast);
                    PaintAll();
                    break;

                case NavActionKind.CancelReorder:
                    CancelReorder(action.IsChannelsRow);
                    PaintAll();
                    break;

                case NavActionKind.ShowSmartHubHint:
                    _toast.Show(ItalianStrings.SmartHubBackToast);
                    break;
            }
        }

        public void OnPause()
        {
            _isPaused = true;
            UiKit.StopAndDispose(ref _clockTimer);
            UiKit.StopAndDispose(ref _dockIdleTimer);
            UiKit.StopAndDispose(ref _rescanTimer);
            ClearDeferredTimers();
            CancelSessionHttp();

            var pauseAction = _nav.ResetOnPause();
            if (pauseAction.Kind == NavActionKind.CancelReorder)
            {
                CancelReorder(pauseAction.IsChannelsRow);
            }

            _controlsView?.Close();
            _wallPickerView?.HideImmediate();
            _gridView?.ReleaseTextures();
            _toast.Pause();
            _wallpaper.OnPause();
        }

        public void OnResume()
        {
            _isPaused = false;
            _lastKeyAtMs = _clock.UtcNowMs; // Rescan waits 20 s of remote idle after resume.

            _header.Tick(_clock.Now);
            ArmClockTimer();
            _nav.WakeDock();
            ArmDockIdleTimer();
            _dockView.RestoreIcons();
            _wallpaper.OnResume();

            SyncViewTransitions();
            PaintAll();

            if (_allApps.Count == 0)
            {
                ScheduleDeferred(120, () => FetchAppsAsync(showToastOnFail: false));
            }
            else if (_appsDirty || !AppsCache.IsFresh(_appsCacheTimestampMs, _clock.UtcNowMs, AppConstants.AppsCacheMaxAgeMs))
            {
                ScheduleIdleRescan();
            }

            // Respect the 4 s resume quiet window before probing the bridge again.
            if (_store.Channels == null || _bridgeDown)
            {
                ScheduleDeferred(AppConstants.ResumeMinSlideDelayMs, () => LoadAllChannelsAsync(openEditorWhenReady: false));
            }
        }

        public void OnLowMemory()
        {
            _gridView?.ReleaseTextures();
            _wallPickerView?.ReleaseTextures();
            _wallpaper.ReleaseMemory(includeActive: _isPaused);
            if (_isPaused) _dockView.ReleaseIcons();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, false);
        }

        private void AdoptApps(IReadOnlyList<AppEntry> apps)
        {
            _allApps = new List<AppEntry>(apps);
            _gridApps = AppCurator.VisibleApps(_allApps);

            _dockApps = AppCurator.AdoptDock(_allApps, _store, out var storeChanged);
            if (storeChanged) SaveStore();

            if (_allApps.Count == 0)
            {
                ShowEmpty(ItalianStrings.EmptyAppsFromTvText);
            }
            else
            {
                _emptyBox.Hide();
                _nav.IsEmptyAppListShown = false;
            }

            _dockView.SetApps(_dockApps, _liveTvIconPath);
            SyncNavCounts();

            if (_nav.View == NavView.Grid)
            {
                RebuildGridListForCurrentMode();
                ShowGridView();
            }
            PaintAll();
        }

        private void FetchAppsAsync(bool showToastOnFail)
        {
            if (_appsInFlight || _disposed || _isPaused) return;
            _appsInFlight = true;
            _appsDirty = false;
            var token = SessionToken();

            _ = Task.Run(async () =>
            {
                try
                {
                    var raw = await _platform.GetInstalledApplicationsAsync(token).ConfigureAwait(false);
                    var prepared = AppCurator.PrepareApps(raw);
                    var nowMs = _clock.UtcNowMs;
                    var cache = new AppsCache(nowMs, prepared);
                    _storage.WriteTextAtomic(AppConstants.AppsCacheFileName, cache.ToJson());

                    _postToUi(() =>
                    {
                        _appsInFlight = false;
                        _appsCacheTimestampMs = nowMs;
                        if (_disposed) return;
                        if (_isPaused)
                        {
                            // Never rebuild views or decode icons while another app is in front.
                            _appsDirty = true;
                            return;
                        }
                        if (!string.Equals(AppCurator.ComputeSignature(prepared), AppCurator.ComputeSignature(_allApps), StringComparison.Ordinal))
                        {
                            AdoptApps(prepared);
                        }
                    });
                }
                catch (OperationCanceledException)
                {
                    _postToUi(() =>
                    {
                        _appsInFlight = false;
                        _appsDirty = true;
                    });
                }
                catch (Exception ex)
                {
                    _perf.Error("FetchAppsAsync failed", ex);
                    _postToUi(() =>
                    {
                        _appsInFlight = false;
                        if (_disposed || _isPaused) return;
                        if (_allApps.Count > 0)
                        {
                            if (showToastOnFail) _toast.Show(ItalianStrings.RefreshAppsFailedToast);
                            return;
                        }
                        ShowEmpty(ItalianStrings.RefreshAppsFailedToast);
                    });
                }
            });
        }

        private void OnPackageChanged(object sender, EventArgs e)
        {
            _postToUi(() =>
            {
                if (_disposed) return;
                _appsDirty = true;
                if (_isPaused) return;
                UiKit.StopAndDispose(ref _rescanTimer);
                _rescanTimer = new NuiTimer(AppConstants.AppsRescanDebounceMs);
                _rescanTimer.Tick += (s, args) =>
                {
                    ScheduleIdleRescan();
                    return false;
                };
                _rescanTimer.Start();
            });
        }

        private void ScheduleIdleRescan()
        {
            _appsDirty = true;
            UiKit.StopAndDispose(ref _rescanTimer);
            if (_isPaused || _disposed) return;

            var elapsed = Math.Max(0L, _clock.UtcNowMs - _lastKeyAtMs);
            var wait = AppConstants.AppsRescanIdleMs - elapsed;
            if (wait > 0 || _nav.IsRescanBlocked)
            {
                var delay = (uint)Math.Max(2000, wait > 0 ? wait : AppConstants.AppsRescanDebounceMs);
                _rescanTimer = new NuiTimer(delay);
                _rescanTimer.Tick += (s, e) =>
                {
                    ScheduleIdleRescan();
                    return false;
                };
                _rescanTimer.Start();
                return;
            }

            FetchAppsAsync(showToastOnFail: false);
        }

        private void LoadAllChannelsAsync(bool openEditorWhenReady)
        {
            if (_channelsLoading || _disposed || _isPaused) return;
            _channelsLoading = true;
            var token = SessionToken();

            _ = Task.Run(async () =>
            {
                try
                {
                    var res = await _bridge.GetChannelsAsync(token).ConfigureAwait(false);
                    _postToUi(() =>
                    {
                        _channelsLoading = false;
                        if (_disposed || _isPaused || token.IsCancellationRequested) return;

                        if (!res.IsSuccess)
                        {
                            if (res.IsUnreachable)
                            {
                                HandleBridgeUnreachable(openEditorWhenReady);
                            }
                            else if (openEditorWhenReady)
                            {
                                _toast.Show(ItalianStrings.ChannelReadFailedToast);
                                _nav.ShowHome(HomeZone.Dock);
                                SyncViewTransitions();
                                PaintAll();
                            }
                            return;
                        }

                        _allChannels = new List<ChannelEntry>(res.Value);
                        if (_store.Channels == null && _allChannels.Count > 0)
                        {
                            _savedChannels = ChannelListPager.SeedFromList(_allChannels);
                            _store.Channels = new List<ChannelEntry>(_savedChannels);
                            SaveStore();
                            _bridgeDown = false;
                            _channelStrip.SetChannels(_savedChannels);
                        }
                        else if (_bridgeDown)
                        {
                            _bridgeDown = false;
                            _channelStrip.SetChannels(_savedChannels);
                        }

                        SyncNavCounts();
                        if (_nav.View == NavView.ChEdit)
                        {
                            RenderChannelEditor(forceRefill: true);
                        }
                        PaintAll();
                    });
                }
                catch (OperationCanceledException)
                {
                    _postToUi(() => _channelsLoading = false);
                }
            });
        }

        private void HandleBridgeUnreachable(bool forceToast)
        {
            // Keep _savedChannels intact so a temporary Vetro outage cannot wipe saved channels on disk;
            // saved channels tune through the tuner without Vetro, so keep the Home strip when present.
            if (_savedChannels.Count == 0)
            {
                _bridgeDown = true;
                _channelStrip.SetChannels(Array.Empty<ChannelEntry>());
                SyncNavCounts();
            }

            if (_nav.View == NavView.ChEdit)
            {
                _nav.ShowHome(HomeZone.Dock);
                SyncViewTransitions();
                PaintAll();
            }
            else if (_savedChannels.Count == 0)
            {
                if (_nav.Zone == HomeZone.Channels) _nav.ShowHome(HomeZone.Dock);
                PaintAll();
            }

            if (forceToast || !_bridgeWarnedThisSession)
            {
                _bridgeWarnedThisSession = true;
                _toast.Show(ItalianStrings.ChannelBridgeUnreachableToast);
            }
        }

        private void TuneChannel(int index)
        {
            if (index < 0 || index >= _savedChannels.Count) return;
            var ch = _savedChannels[index];
            if (_platform.LaunchTuner(ch.Major, ch.Minor).IsSuccess) return;
            var token = SessionToken();

            _ = Task.Run(async () =>
            {
                try
                {
                    var res = await _bridge.TuneAsync(ch.Major, ch.Minor, token).ConfigureAwait(false);
                    _postToUi(() =>
                    {
                        if (_disposed || _isPaused || token.IsCancellationRequested || res.IsSuccess) return;
                        if (res.IsUnreachable) HandleBridgeUnreachable(forceToast: true);
                        else _toast.Show(ItalianStrings.TuneFailedToast(ch.Name));
                    });
                }
                catch (OperationCanceledException) { }
            });
        }

        private void ToggleChannel(int index)
        {
            if (_allChannels == null || index < 0 || index >= _allChannels.Count) return;
            var ch = _allChannels[index];
            var outcome = ChannelListPager.ToggleChannel(_savedChannels, ch);
            if (outcome == ToggleChannelOutcome.AtCapacity)
            {
                _toast.Show(ItalianStrings.MaxChannelsToast);
                return;
            }
            if (outcome == ToggleChannelOutcome.Added) _toast.Show(ItalianStrings.AddedToChannelsToast);
            else if (outcome == ToggleChannelOutcome.Removed) _toast.Show(ItalianStrings.RemovedFromChannelsToast);

            _bridgeDown = false;
            _store.Channels = new List<ChannelEntry>(_savedChannels);
            SaveStore();
            _channelStrip.SetChannels(_savedChannels);
            SyncNavCounts();
            RenderChannelEditor(forceRefill: true);
        }

        private void LaunchFocusedApp(int index)
        {
            var list = _nav.View == NavView.Grid ? _gridApps : _dockApps;
            if (index < 0 || index >= list.Count) return;
            var app = list[index];
            var res = _platform.LaunchApp(app.Id);
            if (!res.IsSuccess)
            {
                _toast.Show(ItalianStrings.LaunchFailedToast(AppCurator.LabelFor(app), res.ErrorMessage));
            }
        }

        private void ToggleHomeApp(int index)
        {
            if (index < 0 || index >= _gridApps.Count) return;
            var app = _gridApps[index];
            if (AppCurator.IsBlockedOnHome(app))
            {
                _toast.Show(ItalianStrings.BlockedOnHomeToast);
                return;
            }

            var ids = new List<string>(_store.Dock);
            var existing = ids.IndexOf(app.Id);
            if (existing >= 0)
            {
                ids.RemoveAt(existing);
                _toast.Show(ItalianStrings.RemovedFromHomeToast);
            }
            else
            {
                if (ids.Count >= AppConstants.MaxDock)
                {
                    _toast.Show(ItalianStrings.MaxHomeAppsToast);
                    return;
                }
                ids.Add(app.Id);
                _toast.Show(ItalianStrings.AddedToHomeToast);
            }

            _store.Dock = ids;
            _store.Seeded = true;
            SaveStore();

            _dockApps = AppCurator.ResolveDock(_allApps, ids);
            _dockView.SetApps(_dockApps, _liveTvIconPath);
            SyncNavCounts();
            _gridView?.Update(_nav.GridIndex, _nav.GridFirstVisibleRow, new HashSet<string>(_store.Dock),
                ItalianStrings.EditHomeHint(_store.Dock.Count), forceDots: true);
        }

        private void SwapReorderItem(int from, int to, bool isChannelsRow)
        {
            if (isChannelsRow)
            {
                if (from < 0 || from >= _savedChannels.Count || to < 0 || to >= _savedChannels.Count) return;
                var tmp = _savedChannels[from];
                _savedChannels[from] = _savedChannels[to];
                _savedChannels[to] = tmp;
                _store.Channels = new List<ChannelEntry>(_savedChannels);
                SaveStore();
                _channelStrip.SwapTiles(from, to);
            }
            else
            {
                if (from < 0 || from >= _dockApps.Count || to < 0 || to >= _dockApps.Count) return;
                var tmp = _dockApps[from];
                _dockApps[from] = _dockApps[to];
                _dockApps[to] = tmp;
                _store.Dock = DockIdList();
                SaveStore();
                _dockView.SwapTiles(from, to);
            }
            PaintAll();
        }

        private void SaveReorder(bool isChannelsRow)
        {
            if (isChannelsRow) _store.Channels = new List<ChannelEntry>(_savedChannels);
            else _store.Dock = DockIdList();
            SaveStore();
        }

        private void CancelReorder(bool isChannelsRow)
        {
            if (isChannelsRow && _reorderOriginalChannels != null)
            {
                _savedChannels = new List<ChannelEntry>(_reorderOriginalChannels);
                _store.Channels = new List<ChannelEntry>(_savedChannels);
                SaveStore();
                if (!_bridgeDown) _channelStrip.SetChannels(_savedChannels);
                _reorderOriginalChannels = null;
            }
            else if (!isChannelsRow && _reorderOriginalDock != null)
            {
                _store.Dock = new List<string>(_reorderOriginalDock);
                SaveStore();
                _dockApps = AppCurator.ResolveDock(_allApps, _store.Dock);
                _dockView.SetApps(_dockApps, _liveTvIconPath);
                _reorderOriginalDock = null;
            }
            SyncNavCounts();
        }

        private void OpenControlsPopover()
        {
            _visibleControls = ItalianStrings.VisibleControlItems(_wallpaper.HasFamilyPhotos);
            _nav.ControlsCount = _visibleControls.Count;
            _nav.ClampIndexes();
            _lastNetwork = null;

            if (_controlsView == null)
            {
                _controlsView = new ControlsPopoverView(_stage, _storage.ResourceDirectory);
            }
            _controlsView.Open(_visibleControls, _nav.ControlsIndex, net: null, _wallpaper.FamilyCarouselEnabled);

            // Probe network status off the UI thread only while Controls is open.
            var token = SessionToken();
            _ = Task.Run(async () =>
            {
                try
                {
                    var snap = await _network.ReadStatusAsync(token).ConfigureAwait(false);
                    _postToUi(() =>
                    {
                        if (_disposed || !_nav.ControlsOpen || token.IsCancellationRequested) return;
                        _lastNetwork = snap;
                        _controlsView.UpdateStatuses(snap, _wallpaper.FamilyCarouselEnabled);
                    });
                }
                catch (OperationCanceledException) { }
            });
        }

        private void ActivateControl(int index)
        {
            if (index < 0 || index >= _visibleControls.Count) return;
            var item = _visibleControls[index];

            if (item.Key != "family-carousel")
            {
                _nav.CloseControls();
                _controlsView?.Close();
            }

            switch (item.Key)
            {
                case "tv":
                    LaunchOrToast(AppConstants.LiveTvApp, "TV");
                    break;
                case "ambient":
                    LaunchOrToast(AppConstants.AmbientApp, "Ambient");
                    break;
                case "wifi":
                    LaunchOrToast(AppConstants.NetworkSettings, "Wi-Fi");
                    break;
                case "settings":
                    LaunchOrToast(AppConstants.SettingsApp, "Impostazioni TV");
                    break;
                case "home":
                    LaunchOrToast(AppConstants.SamsungHome, "Samsung Home");
                    break;
                case "edit":
                    _nav.ShowGrid(editing: true);
                    SyncViewTransitions();
                    PaintAll();
                    break;
                case "channels":
                    _nav.ShowChannelEdit();
                    SyncViewTransitions();
                    PaintAll();
                    break;
                case "wall":
                    OpenWallpaperPicker();
                    break;
                case "theme":
                    CycleTheme();
                    break;
                case "refresh":
                    _toast.Show(ItalianStrings.RefreshingAppsToast);
                    FetchAppsAsync(showToastOnFail: true);
                    break;
                case "family-carousel":
                    var enabled = _wallpaper.ToggleFamilyCarousel(out var msg);
                    _store.FamilyCarousel = enabled;
                    if (_wallpaper.CurrentWallpaper != null) _store.WallpaperId = _wallpaper.CurrentWallpaper.Id;
                    SaveStore();
                    _controlsView?.UpdateStatuses(_lastNetwork, enabled);
                    _toast.Show(msg);
                    break;
            }
        }

        private void OpenWallpaperPicker()
        {
            _nav.WallCount = _wallpaper.Catalog.Count;
            _nav.OpenWallPicker(_wallpaper.CurrentIndex);
            if (_wallPickerView == null)
            {
                _wallPickerView = new WallpaperPickerView(_stage);
            }
            _wallPickerView.Open(_wallpaper.Catalog, _wallpaper.CurrentIndex, _nav.WallIndex);
        }

        private void SelectWallpaper(int index)
        {
            _wallPickerView?.Close();
            var wp = _wallpaper.SetWallpaper(index, fromCarousel: false);
            if (wp != null)
            {
                _store.WallpaperId = wp.Id;
                _store.FamilyCarousel = _wallpaper.FamilyCarouselEnabled;
                SaveStore();
                _toast.Show(ItalianStrings.WallpaperChangedToast(wp.Name));
            }
        }

        private void CycleTheme()
        {
            var next = ThemePresets.Next(_store.Theme);
            _store.Theme = next.Id;
            _nav.Columns = next.Columns;
            SaveStore();

            _wallpaper.ApplyTheme(next);
            if (_nav.View == NavView.Grid) ShowGridView();
            PaintAll();
            _toast.Show(ItalianStrings.ThemeChangedToast(next.Name));
        }

        private void SyncViewTransitions()
        {
            _renderedView = _nav.View;

            if (_nav.View == NavView.Grid)
            {
                _chEditView?.Hide();
                _header.SetShelfCovered(true);
                RebuildGridListForCurrentMode();
                ShowGridView();
                return;
            }

            if (_nav.View == NavView.ChEdit)
            {
                _gridView?.Hide();
                _header.SetShelfCovered(true);
                if (_chEditView == null) _chEditView = new ChannelEditView(_stage);
                if (_allChannels == null || _allChannels.Count == 0)
                {
                    _chEditView.ShowLoading(ItalianStrings.LoadingChannelsHint);
                    LoadAllChannelsAsync(openEditorWhenReady: true);
                }
                else
                {
                    RenderChannelEditor(forceRefill: true);
                }
                return;
            }

            // Home
            _gridView?.Hide();
            _chEditView?.Hide();
            _header.SetShelfCovered(false);
        }

        private void PaintAll()
        {
            SyncNavCounts();
            _nav.ClampIndexes();

            if (_nav.ControlsOpen)
            {
                _controlsView?.SetFocus(_nav.ControlsIndex);
                return;
            }

            if (_nav.WallOpen)
            {
                _wallPickerView?.SetFocus(_nav.WallIndex);
                return;
            }

            var isHome = _nav.View == NavView.Home;
            var stripOpen = isHome && _nav.Zone == HomeZone.Channels && !_bridgeDown && _savedChannels.Count > 0;

            _dockView.SetPositionState(away: _nav.DockAway, lifted: stripOpen, visible: isHome && _dockApps.Count > 0);
            _channelStrip.SetOpen(stripOpen);
            _header.SetShelfAway(_nav.DockAway && _nav.Zone == HomeZone.Dock);

            if (_nav.View == NavView.ChEdit)
            {
                _dockView.SetFocus(-1, active: false, reordering: false);
                _channelStrip.SetFocus(-1, active: false, reordering: false);
                _header.SetUtilFocus(-1);
                RenderChannelEditor(forceRefill: false);
                return;
            }

            if (_nav.View == NavView.Grid)
            {
                _dockView.SetFocus(-1, active: false, reordering: false);
                _channelStrip.SetFocus(-1, active: false, reordering: false);
                _header.SetUtilFocus(-1);
                _gridView?.Update(_nav.GridIndex, _nav.GridFirstVisibleRow, new HashSet<string>(_store.Dock), CurrentGridHint());
                return;
            }

            if (_nav.Zone == HomeZone.Channels)
            {
                _dockView.SetFocus(-1, active: false, reordering: false);
                _header.SetUtilFocus(-1);
                _channelStrip.SetFocus(_nav.ChannelIndex, active: true, reordering: _nav.Reordering);
                var names = new List<string>(_savedChannels.Count);
                for (var i = 0; i < _savedChannels.Count; i++) names.Add(_savedChannels[i].Name);
                _header.SetShelf(_nav.Reordering ? "reorder" : "channels", names, _nav.ChannelIndex);
                return;
            }

            if (_nav.Zone == HomeZone.Utils)
            {
                _dockView.SetFocus(-1, active: false, reordering: false);
                _channelStrip.SetFocus(-1, active: false, reordering: false);
                _header.SetUtilFocus(_nav.UtilIndex);
                var utilLabels = new List<string>(ItalianStrings.UtilButtons.Count);
                for (var i = 0; i < ItalianStrings.UtilButtons.Count; i++) utilLabels.Add(ItalianStrings.UtilButtons[i].Label);
                _header.SetShelf("controls", utilLabels, _nav.UtilIndex);
                return;
            }

            // Home Dock
            _header.SetUtilFocus(-1);
            _channelStrip.SetFocus(-1, active: false, reordering: false);
            _dockView.SetFocus(_nav.DockIndex, active: true, reordering: _nav.Reordering);

            if (_dockApps.Count == 0)
            {
                _header.SetShelf("apps", new[] { ItalianStrings.NoDockAppsTitle }, 0);
            }
            else
            {
                var dockLabels = new List<string>(_dockApps.Count);
                for (var i = 0; i < _dockApps.Count; i++) dockLabels.Add(AppCurator.LabelFor(_dockApps[i]));
                _header.SetShelf(_nav.Reordering ? "reorder" : "apps", dockLabels, _nav.DockIndex);
            }
        }

        private void RebuildGridListForCurrentMode()
        {
            _gridApps = AppCurator.VisibleApps(_allApps);
            if (_nav.EditingHome)
            {
                // Dock apps hidden by curation must remain removable in Edit Home.
                var present = new HashSet<string>(StringComparer.Ordinal);
                for (var i = 0; i < _gridApps.Count; i++) present.Add(_gridApps[i].Id);
                for (var i = 0; i < _dockApps.Count; i++)
                {
                    if (present.Add(_dockApps[i].Id)) _gridApps.Add(_dockApps[i]);
                }
            }
            _nav.GridCount = _gridApps.Count;
            _nav.ClampIndexes();
        }

        private void ShowGridView()
        {
            if (_gridView == null)
            {
                _gridView = new AllAppsGridView(_stage, _storage.ResourceDirectory);
            }
            _gridView.Show(_gridApps, new HashSet<string>(_store.Dock), _nav.Columns,
                _nav.GridIndex, _nav.GridFirstVisibleRow, CurrentGridHint(), _liveTvIconPath);
        }

        private void RenderChannelEditor(bool forceRefill)
        {
            if (_chEditView == null || _allChannels == null) return;
            var slice = ChannelListPager.GetPageSlice(_allChannels, _nav.ChannelEditIndex);
            _chEditView.Render(slice, _savedChannels, forceRefill);
        }

        private string CurrentGridHint() =>
            _nav.EditingHome ? ItalianStrings.EditHomeHint(_store.Dock.Count) : ItalianStrings.AllAppsHint;

        private void ShowEmpty(string text)
        {
            UiKit.SetTextIfChanged(_emptyText, text);
            _emptyBox.Show();
            _nav.IsEmptyAppListShown = true;
        }

        private void LaunchOrToast(string appId, string label)
        {
            var res = _platform.LaunchApp(appId);
            if (!res.IsSuccess) _toast.Show(ItalianStrings.LaunchFailedToast(label, res.ErrorMessage));
        }

        private void SyncNavCounts()
        {
            _nav.DockCount = _dockApps.Count;
            _nav.ChannelCount = _bridgeDown ? 0 : _savedChannels.Count;
            _nav.GridCount = _gridApps.Count;
            _nav.AllChannelsCount = _allChannels != null ? _allChannels.Count : 0;
            _nav.ControlsCount = _visibleControls.Count;
            _nav.WallCount = _wallpaper.Catalog.Count;
        }

        private List<string> DockIdList()
        {
            var ids = new List<string>(_dockApps.Count);
            for (var i = 0; i < _dockApps.Count; i++) ids.Add(_dockApps[i].Id);
            return ids;
        }

        private void SaveStore()
        {
            _storage.WriteTextAtomic(AppConstants.StoreFileName, StoreSanitizer.Serialize(_store));
        }

        private void ArmClockTimer()
        {
            UiKit.StopAndDispose(ref _clockTimer);
            if (_isPaused || _disposed) return;
            var now = _clock.Now;
            var delayMs = (uint)((60 - now.Second) * 1000 + 250);
            _clockTimer = new NuiTimer(delayMs);
            _clockTimer.Tick += (s, e) =>
            {
                _header.Tick(_clock.Now);
                ArmClockTimer();
                return false;
            };
            _clockTimer.Start();
        }

        private void ArmDockIdleTimer()
        {
            UiKit.StopAndDispose(ref _dockIdleTimer);
            if (_isPaused || _disposed) return;
            _dockIdleTimer = new NuiTimer(AppConstants.DockIdleMs);
            _dockIdleTimer.Tick += (s, e) =>
            {
                if (_nav.TryHideDockOnIdle()) PaintAll();
                return false;
            };
            _dockIdleTimer.Start();
        }

        private void ScheduleDeferred(uint delayMs, Action action)
        {
            if (_disposed || _isPaused) return;
            NuiTimer timer = null;
            timer = new NuiTimer(delayMs);
            _deferredTimers.Add(timer);
            timer.Tick += (s, e) =>
            {
                _deferredTimers.Remove(timer);
                UiKit.StopAndDispose(ref timer);
                if (!_disposed && !_isPaused) action();
                return false;
            };
            timer.Start();
        }

        private void ClearDeferredTimers()
        {
            for (var i = 0; i < _deferredTimers.Count; i++)
            {
                var t = _deferredTimers[i];
                UiKit.StopAndDispose(ref t);
            }
            _deferredTimers.Clear();
        }

        private CancellationToken SessionToken()
        {
            if (_sessionCts == null) _sessionCts = new CancellationTokenSource();
            return _sessionCts.Token;
        }

        private void CancelSessionHttp()
        {
            if (_sessionCts == null) return;
            try { _sessionCts.Cancel(); } catch { }
            _sessionCts.Dispose();
            _sessionCts = null;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _platform.PackageChanged -= OnPackageChanged;
            OnPause();
            _wallpaper?.Dispose();
            _glow?.Unparent(); _glow?.Dispose();
            _header?.Dispose();
            _dockView?.Dispose();
            _channelStrip?.Dispose();
            _gridView?.Dispose();
            _chEditView?.Dispose();
            _controlsView?.Dispose();
            _wallPickerView?.Dispose();
            _emptyBox?.Unparent(); _emptyBox?.Dispose();
            _toast?.Dispose();
        }
    }
}
