using System;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using NuiTimer = Tizen.NUI.Timer;

namespace CleanHome.Tizen.UI
{
    public sealed class ToastView : IDisposable
    {
        private const float RestY = 594f;
        private const float HiddenY = 610f;
        private const float Height = 66f;
        private const float MinWidth = 260f;
        private const float MaxWidth = 960f;

        private readonly View _root;
        private readonly TextLabel _label;
        private Animation _anim;
        private NuiTimer _timer;
        private bool _disposed;

        public ToastView(View stage)
        {
            _root = new View
            {
                Size = new Size(480f, Height),
                Position = new Position((UiKit.StageWidth - 480f) / 2f, HiddenY),
                BackgroundColor = UiKit.ToastBg,
                Opacity = 0f
            };
            UiKit.SetCornerRadius(_root, 20f);

            _label = UiKit.MakeLabel(24f, UiKit.TextPrimary, medium: false, shadow: false,
                HorizontalAlignment.Center, VerticalAlignment.Center);
            _label.Size = new Size(424f, Height);
            _label.Position = new Position(28f, 0f);
            _root.Add(_label);
            _root.Hide();

            stage.Add(_root);
        }

        public void Show(string message, uint durationMs = 2200)
        {
            if (_disposed || string.IsNullOrEmpty(message)) return;

            var approxWidth = Math.Max(MinWidth, Math.Min(MaxWidth, message.Length * 13.5f + 72f));
            _root.Size = new Size(approxWidth, Height);
            _root.PositionX = (UiKit.StageWidth - approxWidth) / 2f;
            _label.Size = new Size(approxWidth - 56f, Height);
            UiKit.SetTextIfChanged(_label, message);

            _root.RaiseToTop();
            _root.Show();

            UiKit.StopAndDispose(ref _anim);
            _anim = new Animation(180);
            _anim.AnimateTo(_root, "Opacity", 1.0f);
            _anim.AnimateTo(_root, "PositionY", RestY, 0, 180, UiKit.EaseFocus());
            _anim.Play();

            UiKit.StopAndDispose(ref _timer);
            _timer = new NuiTimer(durationMs);
            _timer.Tick += (s, e) =>
            {
                HideAnimated();
                return false;
            };
            _timer.Start();
        }

        public void Pause()
        {
            UiKit.StopAndDispose(ref _timer);
            UiKit.StopAndDispose(ref _anim);
            _root.Opacity = 0f;
            _root.PositionY = HiddenY;
            _root.Hide();
        }

        private void HideAnimated()
        {
            UiKit.StopAndDispose(ref _timer);
            UiKit.StopAndDispose(ref _anim);
            _anim = new Animation(180);
            _anim.AnimateTo(_root, "Opacity", 0.0f);
            _anim.AnimateTo(_root, "PositionY", HiddenY, 0, 180, UiKit.EaseFocus());
            _anim.Finished += (s, e) =>
            {
                if (!_disposed && _root.Opacity < 0.05f) _root.Hide();
            };
            _anim.Play();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            UiKit.StopAndDispose(ref _timer);
            UiKit.StopAndDispose(ref _anim);
            _root.Unparent();
            _label.Dispose();
            _root.Dispose();
        }
    }
}
