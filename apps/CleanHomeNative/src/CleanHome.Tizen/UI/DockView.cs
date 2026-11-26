using System;
using System.Collections.Generic;
using CleanHome.Core.Models;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace CleanHome.Tizen.UI
{
    public sealed class DockView : IDisposable
    {
        private const float TileSize = 160f;
        private const float TileGap = 14f;
        private const float Pad = 24f;
        private const float DockHeight = TileSize + Pad * 2f; // 208
        private const float RestY = UiKit.StageHeight - 56f - DockHeight; // 816
        private const float AwayY = RestY + 214f; // 1030 (quarter visible)
        private const float LiftedY = RestY - 136f; // 680 (above channel strip)

        private sealed class TileSlot
        {
            public AppEntry App;
            public View Root;
            public ImageView Icon;
            public TextLabel Monogram;
            public string LoadedUrl;
            public string FallbackUrl;
            public bool IsFullCard;
        }

        private readonly string _resDir;
        private readonly View _container;
        private readonly View _plate;
        private readonly View _ring;
        private readonly View _reorderRing;
        private readonly TextLabel _reorderArrows;
        private readonly List<TileSlot> _slots = new List<TileSlot>();

        private int _focusedIndex = -1;
        private bool _wasReordering;
        private bool _platePlaced;
        private bool _away;
        private bool _lifted;
        private bool _visible = true;
        private Animation _dockPosAnim;
        private Animation _focusAnim;
        private Animation _swapAnim;
        private bool _disposed;

        public DockView(View stage, string resDir)
        {
            _resDir = resDir;

            _container = new View
            {
                Position = new Position(160f, RestY),
                Size = new Size(1600f, DockHeight)
            };
            UiKit.ApplyGlassDockBackground(_container, 40f);

            _plate = UiKit.MakeFocusPlate(TileSize, TileSize, 18f);
            _ring = UiKit.MakeFocusRing(TileSize, TileSize, 18f);
            _reorderRing = UiKit.MakeFocusRing(TileSize, TileSize, 18f);
            _reorderArrows = UiKit.MakeLabel(22f, UiKit.PureWhite, medium: true, shadow: true,
                HorizontalAlignment.Center, VerticalAlignment.Center);
            _reorderArrows.Size = new Size(TileSize, 32f);
            _reorderArrows.Opacity = 0f;

            _container.Add(_plate);
            _container.Add(_ring);
            _container.Add(_reorderRing);
            _container.Add(_reorderArrows);
            stage.Add(_container);
        }

        public void SetApps(IReadOnlyList<AppEntry> apps, string liveTvFallbackIcon)
        {
            UiKit.StopAndDispose(ref _focusAnim);
            UiKit.StopAndDispose(ref _swapAnim);
            ClearSlots();

            var count = apps != null ? apps.Count : 0;
            if (count == 0)
            {
                _container.Hide();
                return;
            }

            var width = count * TileSize + (count - 1) * TileGap + Pad * 2f;
            _container.Size = new Size(width, DockHeight);
            _container.PositionX = (UiKit.StageWidth - width) / 2f;

            for (var i = 0; i < count; i++)
            {
                var slot = CreateSlot(apps[i], i, liveTvFallbackIcon);
                _slots.Add(slot);
                _container.Add(slot.Root);
            }

            _ring.RaiseToTop();
            _reorderRing.RaiseToTop();
            _reorderArrows.RaiseToTop();
            _platePlaced = false;
            _focusedIndex = -1;
            _wasReordering = false;

            if (_visible) _container.Show();
        }

        public void SetPositionState(bool away, bool lifted, bool visible)
        {
            _visible = visible;
            if (!visible || _slots.Count == 0)
            {
                _container.Hide();
                return;
            }
            _container.Show();

            if (_away == away && _lifted == lifted) return;
            _away = away;
            _lifted = lifted;

            var targetY = away ? AwayY : (lifted ? LiftedY : RestY);
            UiKit.StopAndDispose(ref _dockPosAnim);
            _dockPosAnim = new Animation(420);
            _dockPosAnim.AnimateTo(_container, "PositionY", targetY, 0, 420, UiKit.EaseOutCubic());
            _dockPosAnim.Play();
        }

        public void SetFocus(int index, bool active, bool reordering)
        {
            var prev = _focusedIndex;
            var wasReordering = _wasReordering;
            _focusedIndex = (active && index >= 0 && index < _slots.Count) ? index : -1;
            _wasReordering = _focusedIndex >= 0 && reordering;

            UiKit.StopAndDispose(ref _focusAnim);
            _focusAnim = new Animation(180);

            if (prev >= 0 && prev < _slots.Count && prev != _focusedIndex)
            {
                _focusAnim.AnimateTo(_slots[prev].Root, "PositionY", Pad, 0, 180, UiKit.EaseFocus());
                _focusAnim.AnimateTo(_slots[prev].Root, "Scale", Vector3.One, 0, 180, UiKit.EaseFocus());
            }

            if (_focusedIndex < 0)
            {
                _focusAnim.AnimateTo(_plate, "Opacity", 0f, 0, 120);
                _focusAnim.AnimateTo(_ring, "Opacity", 0f, 0, 120);
                _focusAnim.AnimateTo(_reorderRing, "Opacity", 0f, 0, 120);
                _focusAnim.AnimateTo(_reorderArrows, "Opacity", 0f, 0, 120);
                _focusAnim.Play();
                return;
            }

            var targetSlot = _slots[_focusedIndex];
            var tileX = SlotX(_focusedIndex);
            var liftY = reordering ? (Pad - 22f) : (Pad - 8f);
            var scale = reordering ? new Vector3(1.1f, 1.1f, 1f) : new Vector3(1.06f, 1.06f, 1f);

            targetSlot.Root.RaiseToTop();
            _ring.RaiseToTop();
            _reorderRing.RaiseToTop();
            _reorderArrows.RaiseToTop();

            _focusAnim.AnimateTo(targetSlot.Root, "PositionY", liftY, 0, 180, UiKit.EaseFocus());
            _focusAnim.AnimateTo(targetSlot.Root, "Scale", scale, 0, 180, UiKit.EaseFocus());

            if (!_platePlaced)
            {
                _platePlaced = true;
                _plate.Position = new Position(tileX, Pad - 8f);
                _plate.Scale = new Vector3(1.06f, 1.06f, 1f);
                _ring.Position = new Position(tileX, Pad - 8f);
                _ring.Scale = new Vector3(1.06f, 1.06f, 1f);
            }
            else
            {
                _focusAnim.AnimateTo(_plate, "Position", new Position(tileX, liftY), 0, 180, UiKit.EaseFocus());
                _focusAnim.AnimateTo(_plate, "Scale", scale, 0, 180, UiKit.EaseFocus());
                _focusAnim.AnimateTo(_ring, "Position", new Position(tileX, liftY), 0, 180, UiKit.EaseFocus());
                _focusAnim.AnimateTo(_ring, "Scale", scale, 0, 180, UiKit.EaseFocus());
            }

            if (reordering)
            {
                // Avoid snapping during SwapTiles, which animates the ring and arrows smoothly with the tile.
                if (!wasReordering || prev != _focusedIndex)
                {
                    _reorderRing.Position = new Position(tileX, liftY);
                    _reorderArrows.Position = new Position(tileX, liftY - 46f);
                }
                _reorderRing.Scale = scale;
                UiKit.SetTextIfChanged(_reorderArrows, UiKit.ReorderArrowsText(_focusedIndex, _slots.Count));
                _focusAnim.AnimateTo(_plate, "Opacity", 0f, 0, 120);
                _focusAnim.AnimateTo(_ring, "Opacity", 0f, 0, 120);
                _focusAnim.AnimateTo(_reorderRing, "Opacity", 1f, 0, 120);
                _focusAnim.AnimateTo(_reorderArrows, "Opacity", 1f, 0, 120);
            }
            else
            {
                _focusAnim.AnimateTo(_plate, "Opacity", 1f, 0, 120);
                _focusAnim.AnimateTo(_ring, "Opacity", 1f, 0, 120);
                _focusAnim.AnimateTo(_reorderRing, "Opacity", 0f, 0, 120);
                _focusAnim.AnimateTo(_reorderArrows, "Opacity", 0f, 0, 120);
            }

            _focusAnim.Play();
        }

        public void SwapTiles(int from, int to)
        {
            if (from < 0 || from >= _slots.Count || to < 0 || to >= _slots.Count || from == to) return;

            var moved = _slots[from];
            _slots[from] = _slots[to];
            _slots[to] = moved;
            _focusedIndex = to;

            UiKit.StopAndDispose(ref _swapAnim);
            _swapAnim = new Animation(180);
            _swapAnim.AnimateTo(_slots[to].Root, "PositionX", SlotX(to), 0, 180, UiKit.EaseFocus());
            _swapAnim.AnimateTo(_slots[from].Root, "PositionX", SlotX(from), 0, 180, UiKit.EaseFocus());
            _swapAnim.AnimateTo(_reorderRing, "PositionX", SlotX(to), 0, 180, UiKit.EaseFocus());
            _swapAnim.AnimateTo(_reorderArrows, "PositionX", SlotX(to), 0, 180, UiKit.EaseFocus());
            UiKit.SetTextIfChanged(_reorderArrows, UiKit.ReorderArrowsText(to, _slots.Count));
            _swapAnim.Play();
        }

        public void ReleaseIcons()
        {
            for (var i = 0; i < _slots.Count; i++)
            {
                UiKit.ClearImage(_slots[i].Icon);
            }
        }

        public void RestoreIcons()
        {
            for (var i = 0; i < _slots.Count; i++)
            {
                var slot = _slots[i];
                if (slot.Icon != null && !string.IsNullOrEmpty(slot.LoadedUrl) && string.IsNullOrEmpty(slot.Icon.ResourceUrl))
                {
                    slot.Icon.ResourceUrl = slot.LoadedUrl;
                }
            }
        }

        private TileSlot CreateSlot(AppEntry app, int index, string liveTvFallbackIcon)
        {
            UiKit.ResolveAppTileArtwork(app, _resDir, liveTvFallbackIcon,
                out var imagePath, out var isFullCard, out var isDark,
                out var fallbackPath, out var monogram, out var monoColor);

            var root = new View
            {
                Position = new Position(SlotX(index), Pad),
                Size = new Size(TileSize, TileSize),
                BackgroundColor = isDark ? UiKit.PureBlack : new Color(0f, 0f, 0f, 0f)
            };
            UiKit.SetCornerRadius(root, 18f);
            UiKit.SetCenteredScalePivot(root);

            var slot = new TileSlot
            {
                App = app,
                Root = root,
                LoadedUrl = imagePath,
                FallbackUrl = fallbackPath,
                IsFullCard = isFullCard
            };

            if (!string.IsNullOrEmpty(imagePath))
            {
                var iconSize = isFullCard ? TileSize : 76f;
                var img = UiKit.MakeAsyncImage();
                img.Size = new Size(iconSize, iconSize);
                img.Position = new Position((TileSize - iconSize) / 2f, (TileSize - iconSize) / 2f);
                img.ReleasePolicy = ReleasePolicyType.Destroyed;
                if (isFullCard) UiKit.SetCornerRadius(img, 18f);

                img.ResourceReady += (s, e) =>
                {
                    if (_disposed || img.LoadingStatus != ImageView.LoadingStatusType.Failed) return;
                    if (!string.IsNullOrEmpty(slot.FallbackUrl) && !string.Equals(slot.LoadedUrl, slot.FallbackUrl, StringComparison.Ordinal))
                    {
                        slot.LoadedUrl = slot.FallbackUrl;
                        slot.FallbackUrl = string.Empty;
                        root.BackgroundColor = UiKit.PureBlack;
                        img.Size = new Size(76f, 76f);
                        img.Position = new Position((TileSize - 76f) / 2f, (TileSize - 76f) / 2f);
                        img.ResourceUrl = slot.LoadedUrl;
                        return;
                    }
                    img.Hide();
                    AddMonogram(slot, monogram, monoColor);
                };

                img.ResourceUrl = imagePath;
                slot.Icon = img;
                root.Add(img);
            }
            else
            {
                AddMonogram(slot, monogram, monoColor);
            }

            return slot;
        }

        private static void AddMonogram(TileSlot slot, string text, Color color)
        {
            if (slot.Monogram != null) return;
            var label = UiKit.MakeLabel(48f, color, medium: true, shadow: false,
                HorizontalAlignment.Center, VerticalAlignment.Center);
            label.Size = new Size(TileSize, TileSize);
            label.Text = text;
            slot.Monogram = label;
            slot.Root.Add(label);
        }

        private static float SlotX(int index) => Pad + index * (TileSize + TileGap);

        private void ClearSlots()
        {
            for (var i = 0; i < _slots.Count; i++)
            {
                _slots[i].Root.Unparent();
                _slots[i].Root.Dispose();
            }
            _slots.Clear();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            UiKit.StopAndDispose(ref _dockPosAnim);
            UiKit.StopAndDispose(ref _focusAnim);
            UiKit.StopAndDispose(ref _swapAnim);
            ClearSlots();
            _container.Unparent();
            _container.Dispose();
        }
    }
}
