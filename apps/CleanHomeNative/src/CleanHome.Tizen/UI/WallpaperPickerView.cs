using System;
using System.Collections.Generic;
using CleanHome.Core.Logic;
using CleanHome.Core.Models;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace CleanHome.Tizen.UI
{
    public sealed class WallpaperPickerView : IDisposable
    {
        private const int VisibleRows = 3;
        private const int PoolSize = VisibleRows * AppConstants.WallCols; // 18 recycled slots
        private const float SheetH = 640f;
        private const float SheetRadius = 36f;
        private const float OpenY = UiKit.StageHeight - SheetH; // 440
        private const float ClosedY = UiKit.StageHeight + 60f; // 1140
        private const float TileW = 277f;
        private const float TileH = 156f;
        private const float Gap = 22f;
        private const float GridPad = 12f;

        private sealed class PickerSlot
        {
            public View Root;
            public ImageView Thumb;
            public View Scrim;
            public TextLabel Name;
            public TextLabel OffLabel;
            public TextLabel Check;
            public string BoundUrl = string.Empty;
        }

        private readonly View _sheet;
        private readonly View _viewport;
        private readonly View _ring;
        private readonly PickerSlot[] _pool = new PickerSlot[PoolSize];

        private IReadOnlyList<WallpaperEntry> _items = new List<WallpaperEntry>();
        private int _selectedIndex;
        private int _firstRow = -1;
        private int _focusedSlot = -1;
        private bool _open;
        private Animation _sheetAnim;
        private Animation _focusAnim;
        private bool _disposed;

        public WallpaperPickerView(View stage)
        {
            // Extra SheetRadius height pushes the uniform rounded bottom corners below the 1080p edge.
            _sheet = new View
            {
                Position = new Position(0f, ClosedY),
                Size = new Size(UiKit.StageWidth, SheetH + SheetRadius)
            };
            using (var bg = UiKit.MakeVerticalGradient(
                UiKit.Hex(0x0E, 0x12, 0x1A, 0.97f),
                UiKit.Hex(0x06, 0x08, 0x0C, 0.99f)))
            {
                _sheet.Background = bg;
            }
            UiKit.SetCornerRadius(_sheet, SheetRadius);

            var topLine = new View
            {
                Position = new Position(0f, 0f),
                Size = new Size(UiKit.StageWidth, 1f),
                BackgroundColor = UiKit.GlassBorder
            };
            _sheet.Add(topLine);

            var title = UiKit.MakeLabel(34f, UiKit.TextPrimary, medium: true);
            title.Position = new Position(72f, 32f);
            title.Size = new Size(400f, 48f);
            title.Text = ItalianStrings.WallpapersTitle;
            _sheet.Add(title);

            var hint = UiKit.MakeLabel(20f, UiKit.TextMuted, medium: false, shadow: false,
                HorizontalAlignment.End, VerticalAlignment.Center);
            hint.Position = new Position(1048f, 40f);
            hint.Size = new Size(800f, 32f);
            hint.Text = ItalianStrings.WallpaperPickerHint;
            _sheet.Add(hint);

            _viewport = new View
            {
                Position = new Position(72f - GridPad, 92f),
                Size = new Size(1776f + GridPad * 2f, 524f),
                ClippingMode = ClippingModeType.ClipChildren
            };

            for (var i = 0; i < PoolSize; i++)
            {
                _pool[i] = CreateSlot(i);
                _pool[i].Root.Hide();
                _viewport.Add(_pool[i].Root);
            }

            _ring = UiKit.MakeFocusRing(TileW, TileH, 18f);
            _viewport.Add(_ring);
            _sheet.Add(_viewport);
            _sheet.Hide();
            stage.Add(_sheet);
        }

        public void Open(IReadOnlyList<WallpaperEntry> items, int selectedIndex, int focusedIndex)
        {
            _items = items ?? new List<WallpaperEntry>();
            _selectedIndex = selectedIndex;
            _firstRow = -1;
            _focusedSlot = -1;
            _open = true;

            _sheet.RaiseToTop();
            _sheet.Show();

            SetFocus(focusedIndex, instant: true);

            UiKit.StopAndDispose(ref _sheetAnim);
            _sheetAnim = new Animation(320);
            _sheetAnim.AnimateTo(_sheet, "PositionY", OpenY, 0, 320, UiKit.EaseOutCubic());
            _sheetAnim.Play();
        }

        public void SetFocus(int focusedIndex, bool instant = false)
        {
            if (!_open || _items.Count == 0) return;
            var clamped = Math.Max(0, Math.Min(focusedIndex, _items.Count - 1));
            var row = clamped / AppConstants.WallCols;

            var targetFirstRow = _firstRow < 0 ? Math.Max(0, row - 1) : _firstRow;
            if (row < targetFirstRow) targetFirstRow = row;
            else if (row >= targetFirstRow + VisibleRows) targetFirstRow = row - VisibleRows + 1;

            if (targetFirstRow != _firstRow)
            {
                BindWindow(targetFirstRow);
            }

            var slotIdx = clamped - (_firstRow * AppConstants.WallCols);
            var prev = _focusedSlot;
            _focusedSlot = (slotIdx >= 0 && slotIdx < PoolSize) ? slotIdx : -1;

            UiKit.StopAndDispose(ref _focusAnim);
            _focusAnim = new Animation(160);

            if (prev >= 0 && prev < PoolSize && prev != _focusedSlot)
            {
                _focusAnim.AnimateTo(_pool[prev].Root, "Scale", Vector3.One, 0, 160, UiKit.EaseFocus());
            }

            if (_focusedSlot < 0)
            {
                _ring.Opacity = 0f;
                _focusAnim.Play();
                return;
            }

            var target = _pool[_focusedSlot];
            var x = SlotX(_focusedSlot);
            var y = SlotY(_focusedSlot);
            var scale = new Vector3(1.04f, 1.04f, 1f);

            target.Root.RaiseToTop();
            _ring.RaiseToTop();

            if (instant)
            {
                target.Root.Scale = scale;
                _ring.Position = new Position(x, y);
                _ring.Scale = scale;
                _ring.Opacity = 1f;
            }
            else
            {
                _focusAnim.AnimateTo(target.Root, "Scale", scale, 0, 160, UiKit.EaseFocus());
                _focusAnim.AnimateTo(_ring, "Position", new Position(x, y), 0, 160, UiKit.EaseFocus());
                _focusAnim.AnimateTo(_ring, "Scale", scale, 0, 160, UiKit.EaseFocus());
                _focusAnim.AnimateTo(_ring, "Opacity", 1f, 0, 100);
                _focusAnim.Play();
            }
        }

        public void Close()
        {
            if (!_open) return;
            _open = false;
            UiKit.StopAndDispose(ref _focusAnim);
            UiKit.StopAndDispose(ref _sheetAnim);
            _sheetAnim = new Animation(320);
            _sheetAnim.AnimateTo(_sheet, "PositionY", ClosedY, 0, 320, UiKit.EaseOutCubic());
            _sheetAnim.Finished += (s, e) =>
            {
                if (_disposed || _open) return;
                _sheet.Hide();
                ReleaseTextures();
            };
            _sheetAnim.Play();
        }

        public void HideImmediate()
        {
            _open = false;
            UiKit.StopAndDispose(ref _focusAnim);
            UiKit.StopAndDispose(ref _sheetAnim);
            _sheet.PositionY = ClosedY;
            _sheet.Hide();
            ReleaseTextures();
        }

        public void ReleaseTextures()
        {
            for (var i = 0; i < _pool.Length; i++)
            {
                UiKit.ClearImage(_pool[i].Thumb);
                _pool[i].BoundUrl = string.Empty;
            }
            _firstRow = -1;
        }

        private void BindWindow(int firstRow)
        {
            _firstRow = firstRow;
            var start = firstRow * AppConstants.WallCols;
            for (var i = 0; i < PoolSize; i++)
            {
                var slot = _pool[i];
                var itemIdx = start + i;
                if (itemIdx >= _items.Count)
                {
                    slot.Root.Hide();
                    continue;
                }

                var wp = _items[itemIdx];
                slot.Root.Scale = Vector3.One;
                slot.Root.Show();

                if (itemIdx == _selectedIndex) slot.Check.Show();
                else slot.Check.Hide();

                if (wp.IsOff)
                {
                    UiKit.ClearImage(slot.Thumb);
                    slot.BoundUrl = string.Empty;
                    slot.Thumb.Hide();
                    slot.Scrim.Hide();
                    slot.Name.Hide();
                    UiKit.SetTextIfChanged(slot.OffLabel, wp.Name);
                    slot.OffLabel.Show();
                    slot.Root.BackgroundColor = new Color(1f, 1f, 1f, 0.04f);
                }
                else
                {
                    slot.OffLabel.Hide();
                    slot.Scrim.Show();
                    slot.Name.Show();
                    UiKit.SetTextIfChanged(slot.Name, wp.Name);
                    slot.Root.BackgroundColor = new Color(1f, 1f, 1f, 0.06f);

                    var thumb = !string.IsNullOrEmpty(wp.ThumbPath) ? wp.ThumbPath : wp.FilePath;
                    if (!string.IsNullOrEmpty(thumb))
                    {
                        slot.Thumb.Show();
                        if (!string.Equals(slot.BoundUrl, thumb, StringComparison.Ordinal))
                        {
                            slot.BoundUrl = thumb;
                            UiKit.SetScaledImageUrl(slot.Thumb, thumb, (int)TileW, (int)TileH); // family photos are full 1920x1080 files
                        }
                    }
                    else
                    {
                        UiKit.ClearImage(slot.Thumb);
                        slot.BoundUrl = string.Empty;
                        slot.Thumb.Hide();
                    }
                }
            }
        }

        private static PickerSlot CreateSlot(int index)
        {
            var root = new View
            {
                Position = new Position(SlotX(index), SlotY(index)),
                Size = new Size(TileW, TileH),
                BackgroundColor = new Color(1f, 1f, 1f, 0.06f),
                ClippingMode = ClippingModeType.ClipChildren
            };
            UiKit.SetCornerRadius(root, 18f);
            UiKit.SetCenteredScalePivot(root);

            var thumb = UiKit.MakeAsyncImage();
            thumb.Size = new Size(TileW, TileH);
            UiKit.SetCornerRadius(thumb, 18f);

            var scrim = new View
            {
                Position = new Position(0f, TileH - 50f),
                Size = new Size(TileW, 50f)
            };
            using (var grad = UiKit.MakeVerticalGradient(new Color(0f, 0f, 0f, 0f), new Color(0f, 0f, 0f, 0.82f)))
            {
                scrim.Background = grad;
            }
            UiKit.SetCornerRadius(scrim, 18f);

            var name = UiKit.MakeLabel(20f, UiKit.TextPrimary, medium: false);
            name.Position = new Position(14f, TileH - 36f);
            name.Size = new Size(TileW - 28f, 28f);

            var offLabel = UiKit.MakeLabel(20f, UiKit.TextMuted, medium: false, shadow: false,
                HorizontalAlignment.Center, VerticalAlignment.Center);
            offLabel.Size = new Size(TileW, TileH);
            offLabel.Hide();

            var check = UiKit.MakeLabel(22f, UiKit.PureWhite, medium: true, shadow: true,
                HorizontalAlignment.End, VerticalAlignment.Top);
            check.Position = new Position(TileW - 46f, 8f);
            check.Size = new Size(34f, 34f);
            check.Text = "\u2713";
            check.Hide();

            root.Add(thumb);
            root.Add(scrim);
            root.Add(name);
            root.Add(offLabel);
            root.Add(check);

            return new PickerSlot
            {
                Root = root,
                Thumb = thumb,
                Scrim = scrim,
                Name = name,
                OffLabel = offLabel,
                Check = check
            };
        }

        private static float SlotX(int slotIdx) => GridPad + (slotIdx % AppConstants.WallCols) * (TileW + Gap);
        private static float SlotY(int slotIdx) => GridPad + (slotIdx / AppConstants.WallCols) * (TileH + Gap);

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            UiKit.StopAndDispose(ref _sheetAnim);
            UiKit.StopAndDispose(ref _focusAnim);
            _sheet.Unparent();
            _sheet.Dispose();
        }
    }
}
