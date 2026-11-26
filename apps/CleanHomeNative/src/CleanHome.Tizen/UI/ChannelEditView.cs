using System;
using System.Collections.Generic;
using System.Globalization;
using CleanHome.Core.Logic;
using CleanHome.Core.Models;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace CleanHome.Tizen.UI
{
    public sealed class ChannelEditView : IDisposable
    {
        private const float CellW = 328f;
        private const float CellH = 100f;
        private const float ColGap = 22f;
        private const float RowGap = 20f;

        private sealed class CellSlot
        {
            public View Root;
            public TextLabel Num;
            public TextLabel Name;
            public View Dot;
            public float X;
            public float Y;
        }

        private readonly View _container;
        private readonly View _ring;
        private readonly TextLabel _hint;
        private readonly CellSlot[] _cells = new CellSlot[AppConstants.ChannelPageSize];

        private int _lastPageStart = -1;
        private bool _ringPlaced;
        private Animation _ringAnim;
        private bool _disposed;

        public ChannelEditView(View stage)
        {
            _container = new View
            {
                Position = new Position(96f, 248f),
                Size = new Size(1728f, 716f)
            };

            for (var i = 0; i < _cells.Length; i++)
            {
                var row = i / AppConstants.ChannelCols;
                var col = i % AppConstants.ChannelCols;
                var x = col * (CellW + ColGap);
                var y = row * (CellH + RowGap);

                var cell = new View
                {
                    Position = new Position(x, y),
                    Size = new Size(CellW, CellH),
                    BackgroundColor = UiKit.ChannelCellBg
                };
                UiKit.SetCornerRadius(cell, 18f);
                cell.Add(UiKit.MakeBorderOverlay(CellW, CellH, UiKit.SubtleBorder, 1f, 18f));

                var num = UiKit.MakeLabel(22f, UiKit.TextMuted, medium: true);
                num.Position = new Position(22f, 0f);
                num.Size = new Size(64f, CellH);

                var name = UiKit.MakeLabel(26f, UiKit.TextPrimary, medium: false);
                name.Position = new Position(86f, 0f);
                name.Size = new Size(CellW - 114f, CellH);

                var dot = new View
                {
                    Position = new Position(CellW - 26f, 12f),
                    Size = new Size(14f, 14f),
                    BackgroundColor = UiKit.GreenDot
                };
                UiKit.SetCornerRadius(dot, 7f);
                dot.Hide();

                cell.Add(num);
                cell.Add(name);
                cell.Add(dot);
                cell.Hide();
                _container.Add(cell);

                _cells[i] = new CellSlot { Root = cell, Num = num, Name = name, Dot = dot, X = x, Y = y };
            }

            _ring = UiKit.MakeFocusRing(CellW, CellH, 18f);
            _container.Add(_ring);
            _container.Hide();
            stage.Add(_container);

            _hint = UiKit.MakeLabel(24f, UiKit.TextMuted, medium: false, shadow: true);
            _hint.Position = new Position(96f, 1000f);
            _hint.Size = new Size(1728f, 34f);
            _hint.Hide();
            stage.Add(_hint);
        }

        public void ShowLoading(string hintText)
        {
            _lastPageStart = -1;
            _ringPlaced = false;
            _ring.Opacity = 0f;
            for (var i = 0; i < _cells.Length; i++) _cells[i].Root.Hide();
            UiKit.SetTextIfChanged(_hint, hintText);
            _container.Show();
            _hint.Show();
        }

        public void Render(ChannelPageSlice slice, IReadOnlyList<ChannelEntry> savedChannels, bool forceRefill)
        {
            _container.Show();
            _hint.Show();

            if (slice == null || slice.Items.Count == 0)
            {
                _ring.Opacity = 0f;
                for (var i = 0; i < _cells.Length; i++) _cells[i].Root.Hide();
                UiKit.SetTextIfChanged(_hint, ItalianStrings.NoChannelsFoundHint);
                return;
            }

            if (forceRefill || _lastPageStart != slice.StartIndex)
            {
                _lastPageStart = slice.StartIndex;
                for (var i = 0; i < _cells.Length; i++)
                {
                    var slot = _cells[i];
                    if (i < slice.Items.Count)
                    {
                        var ch = slice.Items[i];
                        UiKit.SetTextIfChanged(slot.Num, ch.Major.ToString(CultureInfo.InvariantCulture));
                        UiKit.SetTextIfChanged(slot.Name, ch.Name);
                        if (ChannelListPager.SavedIndex(savedChannels, ch) >= 0) slot.Dot.Show();
                        else slot.Dot.Hide();
                        slot.Root.Show();
                    }
                    else
                    {
                        slot.Root.Hide();
                    }
                }
                UiKit.SetTextIfChanged(_hint, ItalianStrings.ChannelEditHint(
                    savedChannels != null ? savedChannels.Count : 0,
                    slice.PageNumber,
                    slice.TotalPages));
            }

            var focused = slice.FocusedOffset >= 0 && slice.FocusedOffset < _cells.Length
                ? _cells[slice.FocusedOffset]
                : _cells[0];

            UiKit.StopAndDispose(ref _ringAnim);
            _ring.RaiseToTop();
            if (!_ringPlaced)
            {
                _ringPlaced = true;
                _ring.Position = new Position(focused.X, focused.Y);
                _ring.Opacity = 1f;
            }
            else
            {
                _ring.Opacity = 1f;
                _ringAnim = new Animation(160);
                _ringAnim.AnimateTo(_ring, "Position", new Position(focused.X, focused.Y), 0, 160, UiKit.EaseFocus());
                _ringAnim.Play();
            }
        }

        public void Hide()
        {
            UiKit.StopAndDispose(ref _ringAnim);
            _container.Hide();
            _hint.Hide();
            _lastPageStart = -1;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            UiKit.StopAndDispose(ref _ringAnim);
            _container.Unparent();
            _container.Dispose();
            _hint.Unparent();
            _hint.Dispose();
        }
    }
}
