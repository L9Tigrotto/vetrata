using System;
using System.Collections.Generic;
using System.Globalization;
using CleanHome.Core.Models;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace CleanHome.Tizen.UI
{
    public sealed class ChannelStripView : IDisposable
    {
        private const float CardW = 190f;
        private const float CardH = 84f;
        private const float Gap = 14f;
        private const float Pad = 16f;
        private const float StripH = CardH + Pad * 2f; // 116
        private const float OpenY = UiKit.StageHeight - 56f - StripH; // 908
        private const float ClosedY = OpenY + 200f; // 1108

        private sealed class CardSlot
        {
            public View Root;
            public TextLabel Num;
            public TextLabel Name;
        }

        private readonly View _container;
        private readonly View _plate;
        private readonly View _ring;
        private readonly View _reorderRing;
        private readonly TextLabel _reorderArrows;
        private readonly List<CardSlot> _slots = new List<CardSlot>();

        private bool _open;
        private bool _platePlaced;
        private bool _wasReordering;
        private int _focusedIndex = -1;
        private Animation _openAnim;
        private Animation _focusAnim;
        private Animation _swapAnim;
        private bool _disposed;

        public ChannelStripView(View stage)
        {
            _container = new View
            {
                Position = new Position(135f, ClosedY),
                Size = new Size(1650f, StripH),
                Opacity = 0f
            };
            UiKit.ApplyGlassDockBackground(_container, 34f);

            _plate = UiKit.MakeFocusPlate(CardW, CardH, 18f);
            _ring = UiKit.MakeFocusRing(CardW, CardH, 18f);
            _reorderRing = UiKit.MakeFocusRing(CardW, CardH, 18f);
            _reorderArrows = UiKit.MakeLabel(22f, UiKit.PureWhite, medium: true, shadow: true,
                HorizontalAlignment.Center, VerticalAlignment.Center);
            _reorderArrows.Size = new Size(CardW, 34f);
            _reorderArrows.Opacity = 0f;

            _container.Add(_plate);
            _container.Add(_ring);
            _container.Add(_reorderRing);
            _container.Add(_reorderArrows);
            _container.Hide();
            stage.Add(_container);
        }

        public void SetChannels(IReadOnlyList<ChannelEntry> channels)
        {
            UiKit.StopAndDispose(ref _focusAnim);
            UiKit.StopAndDispose(ref _swapAnim);
            ClearSlots();

            var count = channels != null ? channels.Count : 0;
            if (count == 0)
            {
                SetOpen(false);
                return;
            }

            var width = count * CardW + (count - 1) * Gap + Pad * 2f;
            _container.Size = new Size(width, StripH);
            _container.PositionX = (UiKit.StageWidth - width) / 2f;

            for (var i = 0; i < count; i++)
            {
                var c = channels[i];
                var card = new View
                {
                    Position = new Position(SlotX(i), Pad),
                    Size = new Size(CardW, CardH),
                    BackgroundColor = UiKit.ChannelCardBg
                };
                UiKit.SetCornerRadius(card, 18f);
                UiKit.SetCenteredScalePivot(card);
                card.Add(UiKit.MakeBorderOverlay(CardW, CardH, UiKit.SubtleBorder, 1f, 18f));

                var num = UiKit.MakeLabel(20f, UiKit.TextMuted, medium: true);
                num.Position = new Position(18f, 12f);
                num.Size = new Size(CardW - 36f, 28f);
                num.Text = c.Major.ToString(CultureInfo.InvariantCulture);

                var name = UiKit.MakeLabel(24f, UiKit.TextPrimary, medium: false);
                name.Position = new Position(18f, 41f);
                name.Size = new Size(CardW - 36f, 32f);
                name.Text = c.Name;

                card.Add(num);
                card.Add(name);
                _container.Add(card);
                _slots.Add(new CardSlot { Root = card, Num = num, Name = name });
            }

            _ring.RaiseToTop();
            _reorderRing.RaiseToTop();
            _reorderArrows.RaiseToTop();
            _platePlaced = false;
            _focusedIndex = -1;
            _wasReordering = false;
        }

        public void SetOpen(bool open)
        {
            var effective = open && _slots.Count > 0;
            if (_open == effective) return;
            _open = effective;

            UiKit.StopAndDispose(ref _openAnim);
            if (_open) _container.Show();

            _openAnim = new Animation(420);
            _openAnim.AnimateTo(_container, "PositionY", _open ? OpenY : ClosedY, 0, 420, UiKit.EaseOutCubic());
            _openAnim.AnimateTo(_container, "Opacity", _open ? 1f : 0f, 0, 300);
            _openAnim.Finished += (s, e) =>
            {
                if (!_disposed && !_open) _container.Hide();
            };
            _openAnim.Play();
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

            var slot = _slots[_focusedIndex];
            var x = SlotX(_focusedIndex);
            var liftY = reordering ? (Pad - 22f) : (Pad - 8f);
            // Cards carry text: lift only on normal focus, scale only during reorder.
            var scale = reordering ? new Vector3(1.1f, 1.1f, 1f) : Vector3.One;

            slot.Root.RaiseToTop();
            _ring.RaiseToTop();
            _reorderRing.RaiseToTop();
            _reorderArrows.RaiseToTop();

            _focusAnim.AnimateTo(slot.Root, "PositionY", liftY, 0, 180, UiKit.EaseFocus());
            _focusAnim.AnimateTo(slot.Root, "Scale", scale, 0, 180, UiKit.EaseFocus());

            if (!_platePlaced)
            {
                _platePlaced = true;
                _plate.Position = new Position(x, Pad - 8f);
                _ring.Position = new Position(x, Pad - 8f);
            }
            else
            {
                _focusAnim.AnimateTo(_plate, "Position", new Position(x, liftY), 0, 180, UiKit.EaseFocus());
                _focusAnim.AnimateTo(_ring, "Position", new Position(x, liftY), 0, 180, UiKit.EaseFocus());
            }

            if (reordering)
            {
                // Avoid snapping during SwapTiles, which animates the ring and arrows smoothly with the card.
                if (!wasReordering || prev != _focusedIndex)
                {
                    _reorderRing.Position = new Position(x, liftY);
                    // Arrows go under the card because the lifted dock sits directly above.
                    _reorderArrows.Position = new Position(x, Pad + CardH + 8f);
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

        private static float SlotX(int index) => Pad + index * (CardW + Gap);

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
            UiKit.StopAndDispose(ref _openAnim);
            UiKit.StopAndDispose(ref _focusAnim);
            UiKit.StopAndDispose(ref _swapAnim);
            ClearSlots();
            _container.Unparent();
            _container.Dispose();
        }
    }
}
