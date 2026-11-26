using System;
using System.Collections.Generic;
using CleanHome.Core.Logic;
using CleanHome.Core.Models;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace CleanHome.Tizen.UI
{
    public sealed class AllAppsGridView : IDisposable
    {
        private const int MaxCols = 6;
        private const int PoolSize = AppConstants.GridRows * MaxCols; // 24 recycled tiles
        private const float TileSize = 170f;
        private const float Gap = 18f;
        private const float Stride = TileSize + Gap; // 188

        private sealed class GridSlot
        {
            public View Root;
            public ImageView Icon;
            public TextLabel Monogram;
            public TextLabel Name;
            public View OnHomeDot;
            public string BoundAppId = string.Empty;
            public string BoundUrl = string.Empty;
            public string FallbackUrl = string.Empty;
            public string MonogramText = string.Empty;
            public Color MonogramColor = UiKit.TextPrimary;
            public float BaseY;
        }

        private readonly string _resDir;
        private readonly View _container;
        private readonly View _plate;
        private readonly View _ring;
        private readonly TextLabel _hint;
        private readonly GridSlot[] _pool = new GridSlot[PoolSize];

        private IReadOnlyList<AppEntry> _apps = new List<AppEntry>();
        private string _liveTvFallbackIcon = string.Empty;
        private int _columns = 5;
        private int _firstRow = -1;
        private int _focusedSlot = -1;
        private bool _platePlaced;
        private bool _visible;
        private Animation _focusAnim;
        private bool _disposed;

        public AllAppsGridView(View stage, string resDir)
        {
            _resDir = resDir;

            _container = new View
            {
                Position = new Position(96f, 248f),
                Size = new Size(1728f, 734f)
            };

            _plate = UiKit.MakeFocusPlate(TileSize, TileSize, 18f);
            _ring = UiKit.MakeFocusRing(TileSize, TileSize, 18f);
            _container.Add(_plate);

            for (var i = 0; i < PoolSize; i++)
            {
                _pool[i] = CreatePoolSlot();
                _pool[i].Root.Hide();
                _container.Add(_pool[i].Root);
            }

            _container.Add(_ring);
            _container.Hide();
            stage.Add(_container);

            _hint = UiKit.MakeLabel(24f, UiKit.TextMuted, medium: false, shadow: true);
            _hint.Position = new Position(96f, 1000f);
            _hint.Size = new Size(1728f, 34f);
            _hint.Hide();
            stage.Add(_hint);
        }

        public void Show(
            IReadOnlyList<AppEntry> apps,
            HashSet<string> dockIds,
            int columns,
            int focusedIndex,
            int firstRow,
            string hintText,
            string liveTvFallbackIcon)
        {
            _apps = apps ?? new List<AppEntry>();
            _liveTvFallbackIcon = liveTvFallbackIcon ?? string.Empty;
            _columns = columns == 6 ? 6 : 5;
            _firstRow = -1;
            _focusedSlot = -1;
            _platePlaced = false;
            _visible = true;

            UiKit.SetTextIfChanged(_hint, hintText);
            _container.Show();
            _hint.Show();

            BindWindow(firstRow, dockIds, forceRebind: true);
            UpdateFocusSlot(focusedIndex, firstRow);
        }

        public void Update(int focusedIndex, int firstRow, HashSet<string> dockIds, string hintText, bool forceDots = false)
        {
            if (!_visible) return;
            UiKit.SetTextIfChanged(_hint, hintText);
            if (firstRow != _firstRow || forceDots)
            {
                BindWindow(firstRow, dockIds, forceRebind: forceDots);
            }
            UpdateFocusSlot(focusedIndex, firstRow);
        }

        public void Hide()
        {
            _visible = false;
            UiKit.StopAndDispose(ref _focusAnim);
            _container.Hide();
            _hint.Hide();
            ReleaseTextures();
        }

        public void ReleaseTextures()
        {
            for (var i = 0; i < _pool.Length; i++)
            {
                UiKit.ClearImage(_pool[i].Icon);
                _pool[i].BoundUrl = string.Empty;
                _pool[i].BoundAppId = string.Empty;
            }
            _firstRow = -1;
        }

        private void BindWindow(int firstRow, HashSet<string> dockIds, bool forceRebind)
        {
            _firstRow = firstRow;
            var visibleCount = AppConstants.GridRows * _columns;
            var startIndex = firstRow * _columns;

            for (var i = 0; i < PoolSize; i++)
            {
                var slot = _pool[i];
                var appIndex = startIndex + i;
                if (i >= visibleCount || appIndex >= _apps.Count)
                {
                    slot.Root.Hide();
                    slot.BoundAppId = string.Empty;
                    continue;
                }

                var row = i / _columns;
                var col = i % _columns;
                slot.BaseY = row * Stride;
                slot.Root.Position = new Position(col * Stride, slot.BaseY);
                slot.Root.Show();

                var app = _apps[appIndex];
                var onHome = dockIds != null && dockIds.Contains(app.Id);
                if (onHome) slot.OnHomeDot.Show();
                else slot.OnHomeDot.Hide();

                if (!forceRebind && string.Equals(slot.BoundAppId, app.Id, StringComparison.Ordinal))
                {
                    continue;
                }

                slot.BoundAppId = app.Id;
                UiKit.SetTextIfChanged(slot.Name, AppCurator.LabelFor(app));

                UiKit.ResolveAppTileArtwork(app, _resDir, _liveTvFallbackIcon,
                    out var imagePath, out var isFullCard, out var isDark,
                    out var fallbackPath, out var monogram, out var monoColor);

                slot.Root.BackgroundColor = isDark ? UiKit.PureBlack : UiKit.GridTileBg;
                slot.FallbackUrl = fallbackPath;
                slot.MonogramText = monogram;
                slot.MonogramColor = monoColor;

                if (!string.IsNullOrEmpty(imagePath))
                {
                    slot.Monogram.Hide();
                    slot.Icon.Show();
                    if (isFullCard)
                    {
                        slot.Icon.Size = new Size(TileSize, TileSize);
                        slot.Icon.Position = new Position(0f, 0f);
                        UiKit.SetCornerRadius(slot.Icon, 18f);
                    }
                    else
                    {
                        // Non-card logos sit 10px higher to clear the bottom label.
                        slot.Icon.Size = new Size(76f, 76f);
                        slot.Icon.Position = new Position((TileSize - 76f) / 2f, (TileSize - 76f) / 2f - 10f);
                        slot.Icon.CornerRadius = 0f;
                    }

                    if (!string.Equals(slot.BoundUrl, imagePath, StringComparison.Ordinal))
                    {
                        slot.BoundUrl = imagePath;
                        slot.Icon.ResourceUrl = imagePath;
                    }
                }
                else
                {
                    UiKit.ClearImage(slot.Icon);
                    slot.BoundUrl = string.Empty;
                    slot.Icon.Hide();
                    UiKit.SetTextIfChanged(slot.Monogram, monogram);
                    slot.Monogram.TextColor = monoColor;
                    slot.Monogram.Show();
                }
            }
        }

        private void UpdateFocusSlot(int focusedIndex, int firstRow)
        {
            var slotIdx = focusedIndex - (firstRow * _columns);
            var visibleCount = AppConstants.GridRows * _columns;
            if (slotIdx < 0 || slotIdx >= visibleCount || focusedIndex >= _apps.Count)
            {
                slotIdx = -1;
            }

            var prev = _focusedSlot;
            _focusedSlot = slotIdx;

            UiKit.StopAndDispose(ref _focusAnim);
            _focusAnim = new Animation(180);

            if (prev >= 0 && prev < PoolSize)
            {
                _pool[prev].Name.TextColor = UiKit.TextHigh;
                _focusAnim.AnimateTo(_pool[prev].Root, "PositionY", _pool[prev].BaseY, 0, 180, UiKit.EaseFocus());
            }

            if (_focusedSlot < 0)
            {
                _focusAnim.AnimateTo(_plate, "Opacity", 0f, 0, 120);
                _focusAnim.AnimateTo(_ring, "Opacity", 0f, 0, 120);
                _focusAnim.Play();
                return;
            }

            var target = _pool[_focusedSlot];
            var col = _focusedSlot % _columns;
            var x = col * Stride;
            var liftY = target.BaseY - 8f;

            target.Name.TextColor = UiKit.TextPrimary;
            target.Root.RaiseToTop();
            _ring.RaiseToTop();

            _focusAnim.AnimateTo(target.Root, "PositionY", liftY, 0, 180, UiKit.EaseFocus());

            if (!_platePlaced)
            {
                _platePlaced = true;
                _plate.Position = new Position(x, liftY);
                _ring.Position = new Position(x, liftY);
            }
            else
            {
                _focusAnim.AnimateTo(_plate, "Position", new Position(x, liftY), 0, 180, UiKit.EaseFocus());
                _focusAnim.AnimateTo(_ring, "Position", new Position(x, liftY), 0, 180, UiKit.EaseFocus());
            }
            _focusAnim.AnimateTo(_plate, "Opacity", 1f, 0, 120);
            _focusAnim.AnimateTo(_ring, "Opacity", 1f, 0, 120);
            _focusAnim.Play();
        }

        private GridSlot CreatePoolSlot()
        {
            var root = new View
            {
                Size = new Size(TileSize, TileSize),
                BackgroundColor = UiKit.GridTileBg,
                ClippingMode = ClippingModeType.ClipChildren
            };
            UiKit.SetCornerRadius(root, 18f);

            var icon = UiKit.MakeAsyncImage();
            icon.Size = new Size(TileSize, TileSize);

            var monogram = UiKit.MakeLabel(48f, UiKit.TextPrimary, medium: true, shadow: false,
                HorizontalAlignment.Center, VerticalAlignment.Center);
            monogram.Size = new Size(TileSize, TileSize - 20f);
            monogram.Position = new Position(0f, 0f);
            monogram.Hide();

            var scrim = new View
            {
                Position = new Position(0f, TileSize - 56f),
                Size = new Size(TileSize, 56f)
            };
            using (var grad = UiKit.MakeVerticalGradient(new Color(0f, 0f, 0f, 0f), new Color(0f, 0f, 0f, 0.80f)))
            {
                scrim.Background = grad;
            }
            UiKit.SetCornerRadius(scrim, 18f);

            var name = UiKit.MakeLabel(22f, UiKit.TextHigh, medium: true, shadow: false,
                HorizontalAlignment.Center, VerticalAlignment.Center);
            name.Position = new Position(8f, TileSize - 38f);
            name.Size = new Size(TileSize - 16f, 30f);

            var dot = new View
            {
                Position = new Position(TileSize - 26f, 12f),
                Size = new Size(14f, 14f),
                BackgroundColor = UiKit.GreenDot
            };
            UiKit.SetCornerRadius(dot, 7f);
            dot.Hide();

            root.Add(icon);
            root.Add(monogram);
            root.Add(scrim);
            root.Add(name);
            root.Add(dot);

            var slot = new GridSlot
            {
                Root = root,
                Icon = icon,
                Monogram = monogram,
                Name = name,
                OnHomeDot = dot
            };

            icon.ResourceReady += (s, e) =>
            {
                if (_disposed || icon.LoadingStatus != ImageView.LoadingStatusType.Failed) return;
                if (string.IsNullOrEmpty(slot.BoundUrl) || !string.Equals(icon.ResourceUrl, slot.BoundUrl, StringComparison.Ordinal)) return;
                if (!string.IsNullOrEmpty(slot.FallbackUrl) && !string.Equals(slot.BoundUrl, slot.FallbackUrl, StringComparison.Ordinal))
                {
                    slot.BoundUrl = slot.FallbackUrl;
                    slot.FallbackUrl = string.Empty;
                    root.BackgroundColor = UiKit.PureBlack;
                    icon.Size = new Size(76f, 76f);
                    icon.Position = new Position((TileSize - 76f) / 2f, (TileSize - 76f) / 2f - 10f);
                    icon.CornerRadius = 0f;
                    icon.ResourceUrl = slot.BoundUrl;
                    return;
                }
                icon.Hide();
                UiKit.SetTextIfChanged(monogram, string.IsNullOrEmpty(slot.MonogramText) ? AppCurator.Initial(name.Text) : slot.MonogramText);
                monogram.TextColor = slot.MonogramColor ?? UiKit.TextPrimary;
                monogram.Show();
            };

            return slot;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            UiKit.StopAndDispose(ref _focusAnim);
            _container.Unparent();
            _container.Dispose();
            _hint.Unparent();
            _hint.Dispose();
        }
    }
}
