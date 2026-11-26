using System;
using System.Collections.Generic;
using CleanHome.Core.Logic;
using CleanHome.Core.Models;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace CleanHome.Tizen.UI
{
    public sealed class ControlsPopoverView : IDisposable
    {
        private const float PanelW = 380f;
        private const float Pad = 18f;
        private const float RowW = PanelW - Pad * 2f; // 344
        private const float RowH = 56f;
        private const float HeaderH = 44f;
        private const float MaxListH = 780f;

        private sealed class RowSlot
        {
            public ControlMenuItem Item;
            public View Root;
            public ImageView Icon;
            public TextLabel Label;
            public TextLabel Sub;
            public bool Connected;
        }

        private readonly string _resDir;
        private readonly View _panel;
        private readonly View _viewport;
        private readonly View _listInner;
        private readonly View _focusPill;
        private readonly List<RowSlot> _rows = new List<RowSlot>();

        private int _focusedIndex = -1;
        private bool _open;
        private Animation _focusAnim;
        private Animation _scrollAnim;
        private bool _disposed;

        public ControlsPopoverView(View stage, string resDir)
        {
            _resDir = resDir;

            _panel = new View
            {
                Position = new Position(UiKit.StageWidth - 96f - PanelW, 150f),
                Size = new Size(PanelW, 300f),
                BackgroundColor = UiKit.PopoverBg
            };
            UiKit.SetCornerRadius(_panel, 24f);

            var head = UiKit.MakeLabel(20f, UiKit.TextMuted, medium: false);
            head.Position = new Position(30f, 20f);
            head.Size = new Size(RowW, 28f);
            head.Text = ItalianStrings.ControlsHeader;
            _panel.Add(head);

            _viewport = new View
            {
                Position = new Position(Pad, Pad + HeaderH),
                Size = new Size(RowW, MaxListH),
                ClippingMode = ClippingModeType.ClipChildren
            };

            _listInner = new View
            {
                Position = new Position(0f, 0f),
                Size = new Size(RowW, MaxListH)
            };

            _focusPill = new View
            {
                Position = new Position(0f, 0f),
                Size = new Size(RowW, RowH),
                BackgroundColor = UiKit.PureWhite
            };
            UiKit.SetCornerRadius(_focusPill, 14f);
            _listInner.Add(_focusPill);

            _viewport.Add(_listInner);
            _panel.Add(_viewport);
            _panel.Hide();
            stage.Add(_panel);
        }

        public void Open(
            IReadOnlyList<ControlMenuItem> items,
            int focusedIndex,
            NetworkSnapshot net,
            bool familyCarouselOn)
        {
            if (items == null) return;
            if (!MatchesItems(items))
            {
                RebuildRows(items);
            }

            _open = true;
            _focusedIndex = -1;
            UpdateStatuses(net, familyCarouselOn);
            SetFocus(focusedIndex, instant: true);
            _panel.RaiseToTop();
            _panel.Show();
        }

        public void Close()
        {
            _open = false;
            UiKit.StopAndDispose(ref _focusAnim);
            UiKit.StopAndDispose(ref _scrollAnim);
            _panel.Hide();
        }

        public void SetFocus(int index, bool instant = false)
        {
            if (!_open || _rows.Count == 0) return;
            var next = Math.Max(0, Math.Min(index, _rows.Count - 1));
            var prev = _focusedIndex;
            _focusedIndex = next;

            if (prev >= 0 && prev < _rows.Count && prev != next)
            {
                ApplyRowStyle(_rows[prev], focused: false);
            }
            ApplyRowStyle(_rows[next], focused: true);

            var targetY = next * RowH;
            UiKit.StopAndDispose(ref _focusAnim);
            if (instant)
            {
                _focusPill.PositionY = targetY;
            }
            else
            {
                _focusAnim = new Animation(120);
                _focusAnim.AnimateTo(_focusPill, "PositionY", targetY, 0, 120, UiKit.EaseFocus());
                _focusAnim.Play();
            }

            // Scroll inner list only when taller than viewport
            var listH = _rows.Count * RowH;
            if (listH > MaxListH)
            {
                var scrollY = Math.Max(0f, Math.Min(listH - MaxListH, targetY - MaxListH / 2f));
                UiKit.StopAndDispose(ref _scrollAnim);
                _scrollAnim = new Animation(140);
                _scrollAnim.AnimateTo(_listInner, "PositionY", -scrollY, 0, 140, UiKit.EaseFocus());
                _scrollAnim.Play();
            }
            else
            {
                _listInner.PositionY = 0f;
            }
        }

        public void UpdateStatuses(NetworkSnapshot net, bool familyCarouselOn)
        {
            for (var i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                row.Connected = row.Item.Key == "wifi" && net != null && net.IsWifiConnected;
                var subText = ItalianStrings.ControlSubtitle(row.Item, net, familyCarouselOn);
                UiKit.SetTextIfChanged(row.Sub, subText);
                if (string.IsNullOrEmpty(subText)) row.Sub.Hide();
                else row.Sub.Show();
                ApplyRowStyle(row, focused: i == _focusedIndex);
            }
        }

        private void ApplyRowStyle(RowSlot row, bool focused)
        {
            if (focused)
            {
                row.Label.TextColor = UiKit.TextDark;
                row.Sub.TextColor = UiKit.TextDarkSub;
                // Darken white PNG icon against the white focus pill.
                if (row.Icon != null) row.Icon.Color = UiKit.TextDark;
                return;
            }

            row.Label.TextColor = row.Connected ? UiKit.ConnectedText : UiKit.TextHigh;
            row.Sub.TextColor = row.Connected ? UiKit.ConnectedSub : UiKit.TextMuted;
            if (row.Icon != null) row.Icon.Color = UiKit.PureWhite;
        }

        private bool MatchesItems(IReadOnlyList<ControlMenuItem> items)
        {
            if (_rows.Count != items.Count) return false;
            for (var i = 0; i < items.Count; i++)
            {
                if (!string.Equals(_rows[i].Item.Key, items[i].Key, StringComparison.Ordinal)) return false;
            }
            return true;
        }

        private void RebuildRows(IReadOnlyList<ControlMenuItem> items)
        {
            for (var i = 0; i < _rows.Count; i++)
            {
                _rows[i].Root.Unparent();
                _rows[i].Root.Dispose();
            }
            _rows.Clear();

            var listH = items.Count * RowH;
            var viewH = Math.Min(MaxListH, listH);
            _viewport.Size = new Size(RowW, viewH);
            _listInner.Size = new Size(RowW, listH);
            _panel.Size = new Size(PanelW, viewH + HeaderH + Pad * 2f);

            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var row = new View
                {
                    Position = new Position(0f, i * RowH),
                    Size = new Size(RowW, RowH)
                };

                ImageView icon = null;
                if (!string.IsNullOrEmpty(item.IconResource))
                {
                    icon = UiKit.MakeAsyncImage();
                    icon.Position = new Position(14f, (RowH - 30f) / 2f);
                    icon.Size = new Size(30f, 30f);
                    icon.ReleasePolicy = ReleasePolicyType.Destroyed;
                    icon.ResourceUrl = UiKit.ResPath(_resDir, item.IconResource);
                    row.Add(icon);
                }

                var hasSub = item.Key == "tv" || item.Key == "wifi" || item.Key == "family-carousel";
                var labelW = !hasSub ? (RowW - 70f) : (item.Key == "family-carousel" ? 156f : 104f);

                var label = UiKit.MakeLabel(24f, UiKit.TextHigh, medium: false);
                label.Position = new Position(58f, 0f);
                label.Size = new Size(labelW, RowH);
                label.Text = item.Label;

                var subX = 58f + labelW + 8f;
                var sub = UiKit.MakeLabel(20f, UiKit.TextMuted, medium: false, shadow: false,
                    HorizontalAlignment.End, VerticalAlignment.Center);
                sub.Position = new Position(subX, 0f);
                sub.Size = new Size(Math.Max(0f, RowW - subX - 12f), RowH);

                row.Add(label);
                row.Add(sub);
                _listInner.Add(row);

                _rows.Add(new RowSlot { Item = item, Root = row, Icon = icon, Label = label, Sub = sub });
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            UiKit.StopAndDispose(ref _focusAnim);
            UiKit.StopAndDispose(ref _scrollAnim);
            _panel.Unparent();
            _panel.Dispose();
        }
    }
}
