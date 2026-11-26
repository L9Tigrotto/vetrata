using System;
using System.Collections.Generic;
using CleanHome.Core.Logic;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace CleanHome.Tizen.UI
{
    public sealed class ClockHeaderView : IDisposable
    {
        private const float UtilHeight = 64f;
        private const float UtilGap = 14f;
        private const float UtilRightEdge = 1824f; // 1920 - 96

        private readonly View _clockBox;
        private readonly TextLabel _greeting;
        private readonly TextLabel _time;
        private readonly TextLabel _date;

        private readonly View _utilsBox;
        private readonly View[] _utilChips;

        private readonly View _shelfBox;
        private readonly Dictionary<string, TextLabel> _eyebrows = new Dictionary<string, TextLabel>(StringComparer.Ordinal);
        private readonly View _titleStack;
        private readonly List<TextLabel> _titleLabels = new List<TextLabel>();

        private int _clockDay = -1;
        private int _focusedUtil = -1;
        private string _activeEyebrow = string.Empty;
        private string _titleSig = string.Empty;
        private int _focusedTitle = -1;
        private bool _shelfAway;
        private bool _shelfCovered;

        private Animation _shelfAnim;
        private Animation _chipAnim;
        private Animation _eyebrowAnim;
        private Animation _titleAnim;
        private bool _disposed;

        public ClockHeaderView(View stage, string resDir)
        {
            // Top-left clock (left: 96, top: 64)
            _clockBox = new View
            {
                Position = new Position(96f, 64f),
                Size = new Size(760f, 160f)
            };

            _greeting = UiKit.MakeLabel(20f, UiKit.TextMuted, medium: false, shadow: true);
            _greeting.Position = new Position(0f, 0f);
            _greeting.Size = new Size(760f, 28f);

            // Outfit's line is 1.26x the pixel size; a shorter box makes NUI draw only "...".
            _time = UiKit.MakeLabel(68f, UiKit.TextPrimary, medium: true, shadow: true);
            _time.Position = new Position(0f, 30f);
            _time.Size = new Size(400f, 90f);

            _date = UiKit.MakeLabel(24f, UiKit.TextDate, medium: false, shadow: true);
            _date.Position = new Position(0f, 120f);
            _date.Size = new Size(760f, 32f);

            _clockBox.Add(_greeting);
            _clockBox.Add(_time);
            _clockBox.Add(_date);
            stage.Add(_clockBox);

            // Top-right utility pills (right: 96, top: 64)
            _utilsBox = new View
            {
                Position = new Position(0f, 64f),
                Size = new Size(UiKit.StageWidth, UtilHeight)
            };

            var utils = ItalianStrings.UtilButtons;
            var widths = new[] { 196f, 168f, 78f };
            _utilChips = new View[utils.Count];

            var totalW = 0f;
            for (var i = 0; i < widths.Length; i++) totalW += widths[i];
            totalW += UtilGap * (widths.Length - 1);
            var cursorX = UtilRightEdge - totalW;

            for (var i = 0; i < utils.Count; i++)
            {
                var w = widths[i];
                var pill = new View
                {
                    Position = new Position(cursorX, 0f),
                    Size = new Size(w, UtilHeight)
                };

                var chip = new View
                {
                    Position = new Position(0f, 0f),
                    Size = new Size(w, UtilHeight),
                    BackgroundColor = UiKit.ChipBg,
                    Opacity = 0f
                };
                UiKit.SetCornerRadius(chip, 32f);
                var border = UiKit.MakeBorderOverlay(w, UtilHeight, new Color(1f, 1f, 1f, 0.36f), 1f, 32f);
                chip.Add(border);
                pill.Add(chip);

                if (utils[i].Key == "controls")
                {
                    var gear = UiKit.MakeAsyncImage();
                    gear.Size = new Size(26f, 26f);
                    gear.Position = new Position((w - 26f) / 2f, (UtilHeight - 26f) / 2f);
                    gear.ResourceUrl = UiKit.ResPath(resDir, "icons/gear.png");
                    gear.ReleasePolicy = ReleasePolicyType.Destroyed;
                    pill.Add(gear);
                }
                else
                {
                    var label = UiKit.MakeLabel(24f, UiKit.TextHigh, medium: false, shadow: true,
                        HorizontalAlignment.Center, VerticalAlignment.Center);
                    label.Size = new Size(w, UtilHeight);
                    label.Text = utils[i].Label;
                    pill.Add(label);
                }

                _utilChips[i] = chip;
                _utilsBox.Add(pill);
                cursorX += w + UtilGap;
            }
            stage.Add(_utilsBox);

            // Shelf caption (left: 96, top: 300, width: 1200)
            _shelfBox = new View
            {
                Position = new Position(96f, 300f),
                Size = new Size(1200f, 128f)
            };

            AddEyebrow("apps", ItalianStrings.EyebrowApps);
            AddEyebrow("controls", ItalianStrings.EyebrowControls);
            AddEyebrow("channels", ItalianStrings.EyebrowChannels);
            AddEyebrow("reorder", ItalianStrings.EyebrowReorder);

            _titleStack = new View
            {
                Position = new Position(0f, 42f),
                Size = new Size(1200f, 84f)
            };
            _shelfBox.Add(_titleStack);
            stage.Add(_shelfBox);
        }

        private void AddEyebrow(string key, string text)
        {
            var label = UiKit.MakeLabel(20f, UiKit.TextMuted, medium: false, shadow: true);
            label.Position = new Position(0f, 0f);
            label.Size = new Size(600f, 28f);
            label.Text = text;
            label.Opacity = 0f;
            _eyebrows[key] = label;
            _shelfBox.Add(label);
        }

        public void Tick(DateTime now)
        {
            UiKit.SetTextIfChanged(_time, ItalianStrings.FormatTime(now));
            UiKit.SetTextIfChanged(_greeting, ItalianStrings.GreetingForHour(now.Hour).ToUpperInvariant());
            if (now.Day != _clockDay)
            {
                _clockDay = now.Day;
                UiKit.SetTextIfChanged(_date, ItalianStrings.FormatDate(now));
            }
        }

        public void SetUtilFocus(int index)
        {
            if (_focusedUtil == index) return;
            var prev = _focusedUtil;
            _focusedUtil = index;

            UiKit.StopAndDispose(ref _chipAnim);
            _chipAnim = new Animation(80);
            if (prev >= 0 && prev < _utilChips.Length)
            {
                _chipAnim.AnimateTo(_utilChips[prev], "Opacity", 0f);
            }
            if (index >= 0 && index < _utilChips.Length)
            {
                _chipAnim.AnimateTo(_utilChips[index], "Opacity", 1f);
            }
            _chipAnim.Play();
        }

        public void SetShelf(string eyebrowKey, IReadOnlyList<string> labels, int index)
        {
            if (!string.Equals(_activeEyebrow, eyebrowKey, StringComparison.Ordinal))
            {
                var prevKey = _activeEyebrow;
                _activeEyebrow = eyebrowKey ?? string.Empty;
                UiKit.StopAndDispose(ref _eyebrowAnim);
                _eyebrowAnim = new Animation(80);
                if (!string.IsNullOrEmpty(prevKey) && _eyebrows.TryGetValue(prevKey, out var prevLabel))
                {
                    _eyebrowAnim.AnimateTo(prevLabel, "Opacity", 0f);
                }
                if (_eyebrows.TryGetValue(_activeEyebrow, out var nextLabel))
                {
                    _eyebrowAnim.AnimateTo(nextLabel, "Opacity", 1f);
                }
                _eyebrowAnim.Play();
            }

            var sig = labels != null ? string.Join("\n", labels) : string.Empty;
            if (!string.Equals(_titleSig, sig, StringComparison.Ordinal))
            {
                _titleSig = sig;
                _focusedTitle = -1;
                RebuildTitles(labels);
            }

            if (_focusedTitle == index) return;
            var prevIdx = _focusedTitle;
            _focusedTitle = index;

            UiKit.StopAndDispose(ref _titleAnim);
            _titleAnim = new Animation(80);
            if (prevIdx >= 0 && prevIdx < _titleLabels.Count)
            {
                _titleAnim.AnimateTo(_titleLabels[prevIdx], "Opacity", 0f);
            }
            if (index >= 0 && index < _titleLabels.Count)
            {
                _titleAnim.AnimateTo(_titleLabels[index], "Opacity", 1f);
            }
            _titleAnim.Play();
        }

        public void SetShelfAway(bool away)
        {
            if (_shelfAway == away) return;
            _shelfAway = away;
            UiKit.StopAndDispose(ref _shelfAnim);
            _shelfAnim = new Animation(400);
            _shelfAnim.AnimateTo(_shelfBox, "Opacity", away ? 0f : 1f);
            _shelfAnim.Play();
        }

        public void SetShelfCovered(bool covered)
        {
            if (_shelfCovered == covered) return;
            _shelfCovered = covered;
            if (covered) _shelfBox.Hide();
            else _shelfBox.Show();
        }

        private void RebuildTitles(IReadOnlyList<string> labels)
        {
            UiKit.StopAndDispose(ref _titleAnim);
            for (var i = 0; i < _titleLabels.Count; i++)
            {
                _titleLabels[i].Unparent();
                _titleLabels[i].Dispose();
            }
            _titleLabels.Clear();

            if (labels == null) return;
            for (var i = 0; i < labels.Count; i++)
            {
                var node = UiKit.MakeLabel(64f, UiKit.TextPrimary, medium: true, shadow: true);
                node.Position = new Position(0f, 0f);
                node.Size = new Size(1200f, 84f);
                node.Text = labels[i] ?? string.Empty;
                node.Opacity = 0f;
                _titleLabels.Add(node);
                _titleStack.Add(node);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            UiKit.StopAndDispose(ref _shelfAnim);
            UiKit.StopAndDispose(ref _chipAnim);
            UiKit.StopAndDispose(ref _eyebrowAnim);
            UiKit.StopAndDispose(ref _titleAnim);
            RebuildTitles(null);
            _clockBox.Unparent();
            _clockBox.Dispose();
            _utilsBox.Unparent();
            _utilsBox.Dispose();
            _shelfBox.Unparent();
            _shelfBox.Dispose();
        }
    }
}
