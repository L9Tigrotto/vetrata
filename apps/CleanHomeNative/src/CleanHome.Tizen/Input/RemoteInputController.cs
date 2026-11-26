using System;
using CleanHome.Core.Logic;
using CleanHome.Tizen.UI;
using Tizen.NUI;
using NuiTimer = Tizen.NUI.Timer;

namespace CleanHome.Tizen.Input
{
    public sealed class RemoteInputController : IDisposable
    {
        private readonly NavigationState _nav;
        private readonly Action<NavAction> _onAction;
        private readonly Action _onUserActivity;

        private NuiTimer _holdTimer;
        private bool _okPhysicallyDown;
        private bool _disposed;

        public RemoteInputController(
            NavigationState nav,
            Action<NavAction> onAction,
            Action onUserActivity)
        {
            _nav = nav ?? throw new ArgumentNullException(nameof(nav));
            _onAction = onAction ?? throw new ArgumentNullException(nameof(onAction));
            _onUserActivity = onUserActivity;

            Window.Instance.KeyEvent += OnWindowKeyEvent;
        }

        public void ResetOnPause()
        {
            UiKit.StopAndDispose(ref _holdTimer);
            _okPhysicallyDown = false;
        }

        private void OnWindowKeyEvent(object sender, Window.KeyEventArgs e)
        {
            if (_disposed || e == null || e.Key == null) return;
            if (!TryMapKey(e.Key.KeyPressedName, out var key)) return;

            if (e.Key.State == Key.StateType.Down)
            {
                _onUserActivity?.Invoke();

                var isRepeat = false;
                if (key == RemoteKey.Ok)
                {
                    isRepeat = _okPhysicallyDown;
                    _okPhysicallyDown = true;
                }

                var action = _nav.OnKeyDown(key, isRepeat);

                if (key == RemoteKey.Ok && !isRepeat && !_nav.ControlsOpen && !_nav.WallOpen && !_nav.Reordering && _nav.IsOnReorderableRow())
                {
                    ArmHoldTimer();
                }
                else if (key != RemoteKey.Ok || action.Kind == NavActionKind.LockReorder || action.Kind == NavActionKind.EnterReorder)
                {
                    UiKit.StopAndDispose(ref _holdTimer);
                }

                if (action.Kind != NavActionKind.None)
                {
                    _onAction(action);
                }
            }
            else if (e.Key.State == Key.StateType.Up)
            {
                if (key == RemoteKey.Ok)
                {
                    _okPhysicallyDown = false;
                    UiKit.StopAndDispose(ref _holdTimer);
                }

                var action = _nav.OnKeyUp(key);
                if (action.Kind != NavActionKind.None)
                {
                    _onAction(action);
                }
            }
        }

        private void ArmHoldTimer()
        {
            UiKit.StopAndDispose(ref _holdTimer);
            _holdTimer = new NuiTimer(AppConstants.HoldMs);
            _holdTimer.Tick += (s, e) =>
            {
                UiKit.StopAndDispose(ref _holdTimer);
                var action = _nav.OnHoldTimerElapsed();
                if (action.Kind != NavActionKind.None)
                {
                    _onAction(action);
                }
                return false;
            };
            _holdTimer.Start();
        }

        private static bool TryMapKey(string keyName, out RemoteKey key)
        {
            switch (keyName)
            {
                case "Left": key = RemoteKey.Left; return true;
                case "Right": key = RemoteKey.Right; return true;
                case "Up": key = RemoteKey.Up; return true;
                case "Down": key = RemoteKey.Down; return true;
                case "Return":
                case "KP_Enter":
                    key = RemoteKey.Ok; return true;
                case "XF86Back":
                case "Escape":
                case "BackSpace":
                    key = RemoteKey.Back; return true;
                // VERIFY: CH keys delivered without GrabKey on Q60A (PageUp/PageDown and arrows also page Modifica canali).
                case "XF86RaiseChannel":
                case "Prior":
                case "Page_Up":
                    key = RemoteKey.ChannelUp; return true;
                case "XF86LowerChannel":
                case "Next":
                case "Page_Down":
                    key = RemoteKey.ChannelDown; return true;
                case "XF86Red":
                    key = RemoteKey.ColorRed; return true;
                case "XF86Green":
                    key = RemoteKey.ColorGreen; return true;
                default:
                    key = default(RemoteKey);
                    return false;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ResetOnPause();
            Window.Instance.KeyEvent -= OnWindowKeyEvent;
        }
    }
}
