using System;
using System.Collections.Generic;
using System.IO;
using Path = System.IO.Path; // Tizen.NUI also has a Path type.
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
    public sealed class WallpaperLayer : IDisposable
    {
        private readonly TizenFileStorage _storage;
        private readonly IClock _clock;
        private readonly UnsplashService _unsplash;
        private readonly PerfLog _perf;
        private readonly Action<Action> _postToUi;
        private readonly List<WallpaperEntry> _catalog = new List<WallpaperEntry>();

        private readonly View _root;
        private readonly View _bgSolid;
        private readonly View _bgAurora;
        private readonly View _bgShade;
        private readonly ImageView _stillA;
        private readonly ImageView _stillB;
        private readonly View _dim;
        private EventHandler<ImageView.ResourceReadyEventArgs> _readyA;
        private EventHandler<ImageView.ResourceReadyEventArgs> _readyB;

        private SeenHistory _seen;
        private int _wallpaperIndex = 1; // default: Foto stagionali
        private bool _stillActiveB;
        private int _stillToken;
        private string _currentDisplayPath = string.Empty;
        private bool _isAurora;
        private bool _isPaused;
        private bool _familyCarousel;
        private bool _disposed;

        // Slideshow state
        private string _slideThemeId = string.Empty;
        private IReadOnlyList<SlidePhoto> _slidePhotos = new List<SlidePhoto>();
        private int _slideIndex;
        private long _slideShownAtMs;
        private bool _slideLoading;
        private int _consecutiveFails;

        private CancellationTokenSource _httpCts;
        private NuiTimer _slideTimer;
        private NuiTimer _familyTimer;
        private Animation _crossfadeAnim;
        private Animation _dimAnim;

        public IReadOnlyList<WallpaperEntry> Catalog => _catalog;
        public int CurrentIndex => _wallpaperIndex;
        public WallpaperEntry CurrentWallpaper => _wallpaperIndex >= 0 && _wallpaperIndex < _catalog.Count ? _catalog[_wallpaperIndex] : null;
        public bool FamilyCarouselEnabled => _familyCarousel;
        public bool HasFamilyPhotos => FamilyIndexes().Count > 0;

        public WallpaperLayer(
            View stage,
            TizenFileStorage storage,
            IClock clock,
            UnsplashService unsplash,
            PerfLog perf,
            Action<Action> postToUi)
        {
            _storage = storage;
            _clock = clock;
            _unsplash = unsplash;
            _perf = perf;
            _postToUi = postToUi;

            _seen = SeenHistory.Parse(_storage.ReadText(AppConstants.SeenHistoryFileName));
            BuildCatalog();

            // Dedicated container keeps RaiseToTop() inside the wallpaper layer, behind the launcher UI.
            _root = new View
            {
                Position = new Position(0f, 0f),
                Size = new Size(UiKit.StageWidth, UiKit.StageHeight)
            };
            stage.Add(_root);

            _bgSolid = new View
            {
                Size = new Size(UiKit.StageWidth, UiKit.StageHeight),
                BackgroundColor = UiKit.PureBlack
            };
            _root.Add(_bgSolid);

            _bgAurora = BuildAuroraBackdrop();
            _bgAurora.Hide();
            _root.Add(_bgAurora);

            _bgShade = new View
            {
                Size = new Size(UiKit.StageWidth, UiKit.StageHeight)
            };
            using (var shade = UiKit.MakeVerticalGradient(
                new Color(0f, 0f, 0f, 0.35f),
                new Color(0f, 0f, 0f, 0.62f),
                new Color(0f, 0f, 0f, 0.05f),
                0.42f))
            {
                _bgShade.Background = shade;
            }
            _root.Add(_bgShade);

            // Dual 1080p ImageViews for crossfade
            _stillA = CreateStillView();
            _stillB = CreateStillView();
            _root.Add(_stillA);
            _root.Add(_stillB);

            _dim = new View
            {
                Size = new Size(UiKit.StageWidth, UiKit.StageHeight),
                Opacity = 0f
            };
            using (var dimGrad = UiKit.MakeVerticalGradient(
                new Color(0f, 0f, 0f, 0.35f),
                new Color(0f, 0f, 0f, 0.62f),
                new Color(0f, 0f, 0f, 0.05f),
                0.42f))
            {
                _dim.Background = dimGrad;
            }
            _dim.Hide();
            _root.Add(_dim);
        }

        private static View BuildAuroraBackdrop()
        {
            var root = new View
            {
                Size = new Size(UiKit.StageWidth, UiKit.StageHeight)
            };
            using (var navy = UiKit.MakeVerticalGradient(
                UiKit.Hex(0x0B, 0x12, 0x20, 1.0f),
                UiKit.Hex(0x04, 0x06, 0x0C, 1.0f),
                UiKit.Hex(0x07, 0x0A, 0x14, 1.0f),
                0.52f))
            {
                root.Background = navy;
            }

            var teal = new View
            {
                Position = new Position(-174f, -298f),
                Size = new Size(1116f, 768f)
            };
            using (var tealGrad = UiKit.MakeRadialGradient(
                UiKit.Hex(0x2D, 0xD4, 0xBF, 0.22f),
                new Vector2(0.0f, 0.0f),
                0.5f))
            {
                teal.Background = tealGrad;
            }

            var violet = new View
            {
                Position = new Position(998f, -367f),
                Size = new Size(1152f, 820f)
            };
            using (var violetGrad = UiKit.MakeRadialGradient(
                UiKit.Hex(0x8B, 0x5C, 0xF6, 0.26f),
                new Vector2(0.0f, 0.0f),
                0.5f))
            {
                violet.Background = violetGrad;
            }

            root.Add(teal);
            root.Add(violet);
            return root;
        }

        private static ImageView CreateStillView()
        {
            var img = UiKit.MakeAsyncImage();
            img.Size = new Size(UiKit.StageWidth, UiKit.StageHeight);
            img.Opacity = 0f;
            img.Hide();
            return img;
        }

        private void BuildCatalog()
        {
            _catalog.Clear();
            _catalog.Add(new WallpaperEntry("off", ItalianStrings.WallpaperOffName, string.Empty, string.Empty, isOff: true));
            _catalog.Add(new WallpaperEntry(
                "seasonal",
                ItalianStrings.WallpaperSeasonalName,
                string.Empty,
                UiKit.ResPath(_storage.ResourceDirectory, "fallback/landscape-1.jpg"),
                isSlideshow: true));

            var familyFiles = _storage.ListResourceFiles("family", ".jpg", ".jpeg", ".png");
            for (var i = 0; i < familyFiles.Count; i++)
            {
                var path = familyFiles[i];
                var baseName = Path.GetFileNameWithoutExtension(path);
                var id = "family-" + (i + 1);
                var display = string.IsNullOrWhiteSpace(baseName) ? ("Foto " + (i + 1)) : baseName.Replace('_', ' ').Replace('-', ' ');
                _catalog.Add(new WallpaperEntry(id, display, path, path, isFamily: true));
            }
        }

        public void ApplyTheme(ThemePreset theme)
        {
            _isAurora = theme != null && theme.IsAurora;
            UpdateBackdropVisibility();
        }

        public void StartSaved(string wallpaperId, bool familyCarousel)
        {
            var idx = FindWallpaperIndex(wallpaperId);
            if (idx < 0) idx = FindWallpaperIndex("seasonal");
            if (idx < 0) idx = 0;

            var wantCarousel = familyCarousel && HasFamilyPhotos;
            if (wantCarousel && !_catalog[idx].IsFamily)
            {
                idx = FamilyIndexes()[0];
            }

            _familyCarousel = wantCarousel;
            SetWallpaper(idx, fromCarousel: wantCarousel);
            if (_familyCarousel) ScheduleFamilyCarousel();
        }

        public WallpaperEntry SetWallpaper(int index, bool fromCarousel = false)
        {
            if (_catalog.Count == 0) return null;
            _wallpaperIndex = ((index % _catalog.Count) + _catalog.Count) % _catalog.Count;
            var wp = _catalog[_wallpaperIndex];

            if (!wp.IsFamily && !fromCarousel)
            {
                StopFamilyCarousel();
            }

            CancelInFlightHttp();
            UiKit.StopAndDispose(ref _slideTimer);

            if (wp.IsOff)
            {
                _stillToken++;
                _currentDisplayPath = string.Empty;
                ClearStill(_stillA);
                ClearStill(_stillB);
                SetDimVisible(false);
                UpdateBackdropVisibility();
                return wp;
            }

            SetDimVisible(true);
            UpdateBackdropVisibility();

            if (wp.IsSlideshow)
            {
                NextSlide();
                return wp;
            }

            // Static / family photo
            if (!string.IsNullOrEmpty(wp.FilePath))
            {
                ShowStillFromFile(wp.FilePath, animate: fromCarousel || wp.IsFamily, onDone: null);
            }
            if (wp.IsFamily && _familyCarousel && !fromCarousel)
            {
                ScheduleFamilyCarousel();
            }
            return wp;
        }

        public WallpaperEntry CycleWallpaper(int direction)
        {
            return SetWallpaper(_wallpaperIndex + (direction == 0 ? 1 : direction), fromCarousel: false);
        }

        public bool ToggleFamilyCarousel(out string toast)
        {
            var family = FamilyIndexes();
            if (family.Count == 0)
            {
                toast = ItalianStrings.NoFamilyPhotosToast;
                return false;
            }

            if (_familyCarousel)
            {
                StopFamilyCarousel();
                toast = ItalianStrings.FamilyCarouselOffToast;
                return false;
            }

            _familyCarousel = true;
            if (CurrentWallpaper == null || !CurrentWallpaper.IsFamily)
            {
                SetWallpaper(family[0], fromCarousel: true);
            }
            ScheduleFamilyCarousel();
            toast = ItalianStrings.FamilyCarouselOnToast;
            return true;
        }

        public void OnPause()
        {
            _isPaused = true;
            CancelInFlightHttp();
            UiKit.StopAndDispose(ref _slideTimer);
            UiKit.StopAndDispose(ref _familyTimer);
            UiKit.StopAndDispose(ref _crossfadeAnim);
            UiKit.StopAndDispose(ref _dimAnim);
            _stillToken++;
            _slideLoading = false;

            // Free 8-16 MB of GPU textures while another app is in front.
            ClearStill(_stillA);
            ClearStill(_stillB);
        }

        public void OnResume()
        {
            _isPaused = false;
            var wp = CurrentWallpaper;
            if (wp == null || wp.IsOff) return;

            SetDimVisible(true);
            UpdateBackdropVisibility();

            var pathToShow = !string.IsNullOrEmpty(_currentDisplayPath)
                ? _currentDisplayPath
                : (!wp.IsSlideshow ? wp.FilePath : string.Empty);
            if (!string.IsNullOrEmpty(pathToShow) && File.Exists(pathToShow))
            {
                ShowStillFromFile(pathToShow, animate: false, onDone: null);
            }

            if (wp.IsSlideshow)
            {
                var delayMs = UnsplashFilter.ComputeResumeDelayMs(_slideShownAtMs, _clock.UtcNowMs);
                ScheduleSlideTimer((uint)Math.Max(AppConstants.ResumeMinSlideDelayMs, delayMs));
            }
            else if (_familyCarousel)
            {
                ScheduleFamilyCarousel();
            }
        }

        public void ReleaseMemory(bool includeActive)
        {
            var inactive = _stillActiveB ? _stillA : _stillB;
            ClearStill(inactive);
            if (includeActive)
            {
                ClearStill(_stillActiveB ? _stillB : _stillA);
            }
        }

        private void NextSlide()
        {
            UiKit.StopAndDispose(ref _slideTimer);
            if (_isPaused || _disposed || CurrentWallpaper == null || !CurrentWallpaper.IsSlideshow || _slideLoading)
            {
                return;
            }

            var theme = PhotoThemeSelector.SelectForDate(_clock.Now);
            if (!string.Equals(theme.Id, _slideThemeId, StringComparison.Ordinal) || _slideIndex >= _slidePhotos.Count)
            {
                _slideThemeId = theme.Id;
                _slideLoading = true;
                var cts = ResetHttpCts();
                var token = cts.Token;
                var seenSnapshot = _seen.Snapshot();

                _ = Task.Run(async () =>
                {
                    try
                    {
                        var result = await _unsplash.FetchBatchAsync(theme, seenSnapshot, token).ConfigureAwait(false);
                        _postToUi(() =>
                        {
                            _slideLoading = false;
                            if (_isPaused || _disposed || token.IsCancellationRequested) return;
                            _slidePhotos = result.Photos;
                            _slideIndex = 0;
                            ShowNextPhotoInBatch(theme);
                        });
                    }
                    catch (OperationCanceledException)
                    {
                        _postToUi(() => _slideLoading = false);
                    }
                });
                return;
            }

            ShowNextPhotoInBatch(theme);
        }

        private void ShowNextPhotoInBatch(PhotoTheme theme)
        {
            if (_isPaused || _disposed || CurrentWallpaper == null || !CurrentWallpaper.IsSlideshow) return;
            if (_slidePhotos == null || _slidePhotos.Count == 0 || _slideIndex >= _slidePhotos.Count)
            {
                ScheduleSlideTimer(AppConstants.SlideIntervalMs);
                return;
            }

            var photo = _slidePhotos[_slideIndex++];
            if (photo.IsBundled)
            {
                var localPath = UiKit.ResPath(_storage.ResourceDirectory, photo.Source);
                ShowStillFromFile(localPath, animate: true, onDone: ok =>
                {
                    if (ok)
                    {
                        _slideShownAtMs = _clock.UtcNowMs;
                        _perf?.Mark("photoLoaded", "bundled");
                        _perf?.RecordRss("firstPhoto");
                    }
                    ScheduleSlideTimer(AppConstants.SlideIntervalMs);
                });
                return;
            }

            var cts = ResetHttpCts();
            var token = cts.Token;
            var cacheFile = _stillActiveB ? "slide_0.jpg" : "slide_1.jpg";

            _ = Task.Run(async () =>
            {
                try
                {
                    var path = await _unsplash.DownloadPhotoToCacheAsync(photo.Source, cacheFile, token).ConfigureAwait(false);
                    _postToUi(() =>
                    {
                        if (_isPaused || _disposed || token.IsCancellationRequested) return;
                        if (string.IsNullOrEmpty(path))
                        {
                            HandleSlidePhotoFailure(theme, photo);
                            return;
                        }

                        ShowStillFromFile(path, animate: true, onDone: ok =>
                        {
                            if (!ok)
                            {
                                HandleSlidePhotoFailure(theme, photo);
                                return;
                            }
                            _consecutiveFails = 0;
                            _slideShownAtMs = _clock.UtcNowMs;
                            if (!string.IsNullOrEmpty(photo.Id))
                            {
                                _seen.MarkSeen(photo.Id, _slideShownAtMs);
                                _storage.WriteTextAtomic(AppConstants.SeenHistoryFileName, _seen.ToJson());
                            }
                            _perf?.Mark("photoLoaded", photo.Id);
                            _perf?.RecordRss("firstPhoto");
                            ScheduleSlideTimer(AppConstants.SlideIntervalMs);
                        });
                    });
                }
                catch (OperationCanceledException)
                {
                    // Cancelled by OnPause or wallpaper change.
                }
            });
        }

        private void HandleSlidePhotoFailure(PhotoTheme theme, SlidePhoto photo)
        {
            _perf?.Mark("photoFail", string.IsNullOrEmpty(photo.Id) ? "local" : photo.Id);
            if (++_consecutiveFails >= AppConstants.SlideMaxConsecutiveFails)
            {
                _consecutiveFails = 0;
                _unsplash.TriggerBackoff(theme.Id);
                _slidePhotos = PhotoThemeSelector.BundledPhotos(theme);
                _slideIndex = 0;
            }

            if (_slideIndex >= _slidePhotos.Count) NextSlide();
            else ShowNextPhotoInBatch(theme);
        }

        private void ShowStillFromFile(string filePath, bool animate, Action<bool> onDone)
        {
            if (_disposed || _isPaused || string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                onDone?.Invoke(false);
                return;
            }

            var current = _stillActiveB ? _stillB : _stillA;
            var incoming = _stillActiveB ? _stillA : _stillB;
            var token = ++_stillToken;
            DetachReadyHandler(incoming);

            EventHandler<ImageView.ResourceReadyEventArgs> onReady = (sender, e) =>
            {
                DetachReadyHandler(incoming);
                if (_disposed || _isPaused || token != _stillToken) return;

                if (incoming.LoadingStatus == ImageView.LoadingStatusType.Failed)
                {
                    ClearStill(incoming);
                    onDone?.Invoke(false);
                    return;
                }

                _currentDisplayPath = filePath;
                var doFade = animate && current.Visibility && current.Opacity > 0.5f;

                incoming.Show();
                incoming.RaiseToTop();
                _dim.RaiseToTop();
                _stillActiveB = !_stillActiveB;

                UiKit.StopAndDispose(ref _crossfadeAnim);
                if (doFade)
                {
                    incoming.Opacity = 0f;
                    _crossfadeAnim = new Animation(1800);
                    _crossfadeAnim.AnimateTo(incoming, "Opacity", 1f, 0, 1800, UiKit.EaseCrossfade());
                    _crossfadeAnim.Finished += (s, args) =>
                    {
                        if (_disposed || token != _stillToken) return;
                        ClearStill(current);
                    };
                    _crossfadeAnim.Play();
                }
                else
                {
                    incoming.Opacity = 1f;
                    ClearStill(current);
                }

                onDone?.Invoke(true);
            };

            if (ReferenceEquals(incoming, _stillA)) _readyA = onReady;
            else _readyB = onReady;

            incoming.Opacity = 0f;
            incoming.Show();
            incoming.ResourceReady += onReady;
            incoming.ResourceUrl = filePath;
        }

        private void ClearStill(ImageView img)
        {
            DetachReadyHandler(img);
            img.Opacity = 0f;
            img.Hide();
            UiKit.ClearImage(img);
        }

        private void DetachReadyHandler(ImageView img)
        {
            if (ReferenceEquals(img, _stillA))
            {
                if (_readyA != null) { _stillA.ResourceReady -= _readyA; _readyA = null; }
            }
            else if (ReferenceEquals(img, _stillB))
            {
                if (_readyB != null) { _stillB.ResourceReady -= _readyB; _readyB = null; }
            }
        }

        private void SetDimVisible(bool visible)
        {
            UiKit.StopAndDispose(ref _dimAnim);
            if (visible)
            {
                _dim.Show();
                _dim.RaiseToTop();
                _dimAnim = new Animation(500);
                _dimAnim.AnimateTo(_dim, "Opacity", 1f);
                _dimAnim.Play();
            }
            else
            {
                _dim.Opacity = 0f;
                _dim.Hide();
            }
        }

        private void UpdateBackdropVisibility()
        {
            var hasWallpaper = CurrentWallpaper != null && !CurrentWallpaper.IsOff;
            if (hasWallpaper)
            {
                _bgSolid.Hide();
                _bgAurora.Hide();
                _bgShade.Hide();
            }
            else
            {
                _bgSolid.Show();
                if (_isAurora) _bgAurora.Show();
                else _bgAurora.Hide();
                _bgShade.Show();
            }
        }

        private void ScheduleSlideTimer(uint delayMs)
        {
            UiKit.StopAndDispose(ref _slideTimer);
            if (_isPaused || _disposed) return;
            _slideTimer = new NuiTimer(delayMs);
            _slideTimer.Tick += (s, e) =>
            {
                NextSlide();
                return false;
            };
            _slideTimer.Start();
        }

        private void StopFamilyCarousel()
        {
            _familyCarousel = false;
            UiKit.StopAndDispose(ref _familyTimer);
        }

        private void ScheduleFamilyCarousel()
        {
            UiKit.StopAndDispose(ref _familyTimer);
            if (_isPaused || _disposed || !_familyCarousel) return;
            _familyTimer = new NuiTimer(AppConstants.FamilyCarouselIntervalMs);
            _familyTimer.Tick += (s, e) =>
            {
                AdvanceFamilyCarousel();
                return false;
            };
            _familyTimer.Start();
        }

        private void AdvanceFamilyCarousel()
        {
            var family = FamilyIndexes();
            if (!_familyCarousel || family.Count == 0 || _isPaused) return;
            var pos = family.IndexOf(_wallpaperIndex);
            var next = family[(pos < 0 ? 0 : pos + 1) % family.Count];
            SetWallpaper(next, fromCarousel: true);
            ScheduleFamilyCarousel();
        }

        private List<int> FamilyIndexes()
        {
            var list = new List<int>();
            for (var i = 0; i < _catalog.Count; i++)
            {
                if (_catalog[i].IsFamily) list.Add(i);
            }
            return list;
        }

        private int FindWallpaperIndex(string id)
        {
            if (string.IsNullOrEmpty(id)) return -1;
            for (var i = 0; i < _catalog.Count; i++)
            {
                if (string.Equals(_catalog[i].Id, id, StringComparison.Ordinal)) return i;
            }
            return -1;
        }

        private CancellationTokenSource ResetHttpCts()
        {
            CancelInFlightHttp();
            _httpCts = new CancellationTokenSource();
            return _httpCts;
        }

        private void CancelInFlightHttp()
        {
            if (_httpCts == null) return;
            try { _httpCts.Cancel(); } catch { }
            _httpCts.Dispose();
            _httpCts = null;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            OnPause();
            _root.Unparent();
            _root.Dispose();
        }
    }
}
