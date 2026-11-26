using System;
using CleanHome.Core.Models;

namespace CleanHome.Core.Logic
{
    public enum NavView
    {
        Home,
        Grid,
        ChEdit
    }

    public enum HomeZone
    {
        Dock,
        Utils,
        Channels
    }

    public enum RemoteKey
    {
        Left,
        Right,
        Up,
        Down,
        Ok,
        Back,
        ChannelUp,
        ChannelDown,
        ColorRed,
        ColorGreen
    }

    public enum NavActionKind
    {
        None,
        Repaint,
        LaunchApp,
        LaunchStore,
        OpenControls,
        CloseControls,
        ActivateControl,
        CloseWallPicker,
        SelectWallpaper,
        CycleWallpaper,
        TuneChannel,
        ToggleChannel,
        ToggleHomeApp,
        RefreshApps,
        EnterReorder,
        SwapReorderItem,
        LockReorder,
        CancelReorder,
        ShowSmartHubHint
    }

    public sealed class NavAction
    {
        public NavActionKind Kind { get; }
        public int Index { get; }
        public int FromIndex { get; }
        public int ToIndex { get; }
        public int Direction { get; }
        public bool IsChannelsRow { get; }

        public NavAction(
            NavActionKind kind,
            int index = -1,
            int fromIndex = -1,
            int toIndex = -1,
            int direction = 0,
            bool isChannelsRow = false)
        {
            Kind = kind;
            Index = index;
            FromIndex = fromIndex;
            ToIndex = toIndex;
            Direction = direction;
            IsChannelsRow = isChannelsRow;
        }

        public static readonly NavAction None = new NavAction(NavActionKind.None);
        public static readonly NavAction Repaint = new NavAction(NavActionKind.Repaint);
    }

    public sealed class NavigationState
    {
        public NavView View { get; private set; } = NavView.Home;
        public HomeZone Zone { get; private set; } = HomeZone.Dock;
        public bool EditingHome { get; private set; }
        public bool DockAway { get; private set; }
        public bool ControlsOpen { get; private set; }
        public bool WallOpen { get; private set; }
        public bool Reordering { get; private set; }
        public bool OkDown { get; private set; }
        public bool HoldFired { get; private set; }
        public bool SuppressActivate { get; private set; }

        public int Columns { get; set; } = 5;
        public int DockIndex { get; set; }
        public int UtilIndex { get; set; }
        public int ChannelIndex { get; set; }
        public int GridIndex { get; set; }
        public int ChannelEditIndex { get; set; }
        public int ControlsIndex { get; set; }
        public int WallIndex { get; set; }

        public int DockCount { get; set; }
        public int ChannelCount { get; set; }
        public int GridCount { get; set; }
        public int AllChannelsCount { get; set; }
        public int ControlsCount { get; set; }
        public int WallCount { get; set; }
        public bool IsEmptyAppListShown { get; set; }

        private int _reorderOriginIndex;

        public bool IsRescanBlocked => Reordering || ControlsOpen || WallOpen || View == NavView.ChEdit;

        public int GridFirstVisibleRow
        {
            get
            {
                var cols = Columns > 0 ? Columns : 5;
                var row = GridIndex / cols;
                return Math.Max(0, row - AppConstants.GridRowsAbove);
            }
        }

        public void ClampIndexes()
        {
            if (Zone == HomeZone.Channels && ChannelCount <= 0) Zone = HomeZone.Dock;
            DockIndex = Clamp(DockIndex, DockCount);
            UtilIndex = Clamp(UtilIndex, ItalianStrings.UtilButtons.Count);
            ChannelIndex = Clamp(ChannelIndex, ChannelCount);
            GridIndex = Clamp(GridIndex, GridCount);
            ChannelEditIndex = Clamp(ChannelEditIndex, AllChannelsCount);
            ControlsIndex = Clamp(ControlsIndex, ControlsCount);
            WallIndex = Clamp(WallIndex, WallCount);
        }

        public void ShowHome(HomeZone targetZone = HomeZone.Dock)
        {
            Reordering = false;
            View = NavView.Home;
            DockAway = false;
            EditingHome = false;
            Zone = targetZone == HomeZone.Channels && ChannelCount > 0 ? HomeZone.Channels : HomeZone.Dock;
            ClampIndexes();
        }

        public void ShowGrid(bool editing)
        {
            Reordering = false;
            View = NavView.Grid;
            Zone = HomeZone.Dock;
            EditingHome = editing;
            DockAway = false;
            GridIndex = 0;
            ClampIndexes();
        }

        public void ShowChannelEdit()
        {
            Reordering = false;
            View = NavView.ChEdit;
            Zone = HomeZone.Dock;
            DockAway = false;
            ChannelEditIndex = 0;
            ClampIndexes();
        }

        public void OpenControls()
        {
            ControlsOpen = true;
            ControlsIndex = 0;
            ClampIndexes();
        }

        public void CloseControls()
        {
            ControlsOpen = false;
        }

        public void OpenWallPicker(int currentWallIndex)
        {
            WallOpen = true;
            WallIndex = Clamp(currentWallIndex, WallCount);
        }

        public void CloseWallPicker()
        {
            WallOpen = false;
        }

        public void WakeDock()
        {
            DockAway = false;
        }

        public bool TryHideDockOnIdle()
        {
            if (View != NavView.Home || Reordering || WallOpen || ControlsOpen || DockCount <= 0) return false;
            DockAway = true;
            if (Zone == HomeZone.Channels) Zone = HomeZone.Dock;
            return true;
        }

        public bool IsOnReorderableRow()
        {
            if (View != NavView.Home) return false;
            return Zone == HomeZone.Dock ? DockCount > 1 : (Zone == HomeZone.Channels && ChannelCount > 1);
        }

        public NavAction OnKeyDown(RemoteKey key, bool isRepeat = false)
        {
            // Hidden dock: OK raises it and activates; Down raises it to Dock; Left/Right raise and move; Up reaches Utils.
            var wokeDock = false;
            if (DockAway && View == NavView.Home && Zone == HomeZone.Dock && key == RemoteKey.Ok)
            {
                DockAway = false;
                wokeDock = true;
            }
            if (DockAway && View == NavView.Home && !WallOpen && !ControlsOpen &&
                (key == RemoteKey.Down || (Zone == HomeZone.Dock && (key == RemoteKey.Left || key == RemoteKey.Right))))
            {
                DockAway = false;
                if (key == RemoteKey.Left || key == RemoteKey.Right)
                {
                    return HandleMove(key);
                }
                Zone = HomeZone.Dock;
                return NavAction.Repaint;
            }

            if (WallOpen || ControlsOpen)
            {
                if (key == RemoteKey.Ok)
                {
                    if (isRepeat) return NavAction.None;  // holding OK must not toggle a setting on every repeat
                    SuppressActivate = true;
                }
                if (WallOpen) return HandleWallPickerKey(key);
                return HandleControlsKey(key);
            }

            if (key == RemoteKey.ColorRed || key == RemoteKey.ColorGreen)
            {
                if (Reordering) return NavAction.None;
                return new NavAction(NavActionKind.CycleWallpaper, direction: key == RemoteKey.ColorGreen ? -1 : 1);
            }

            if (key == RemoteKey.Ok)
            {
                if (isRepeat)
                {
                    if (!SuppressActivate && !Reordering && IsOnReorderableRow())
                    {
                        return BeginReorder();
                    }
                    return NavAction.None;
                }
                OkDown = true;
                if (Reordering)
                {
                    SuppressActivate = true;
                    Reordering = false;
                    return new NavAction(NavActionKind.LockReorder, isChannelsRow: Zone == HomeZone.Channels);
                }
                HoldFired = false;
                return wokeDock ? NavAction.Repaint : NavAction.None;
            }

            if (key == RemoteKey.Back)
            {
                if (Reordering)
                {
                    return AbortReorder();
                }
                return HandleBack();
            }

            if (View == NavView.ChEdit && (key == RemoteKey.ChannelUp || key == RemoteKey.ChannelDown))
            {
                var dir = key == RemoteKey.ChannelUp ? ChannelMoveDirection.PageNext : ChannelMoveDirection.PagePrev;
                ChannelEditIndex = ChannelListPager.Move(ChannelEditIndex, AllChannelsCount, dir);
                return NavAction.Repaint;
            }

            if (key == RemoteKey.Left || key == RemoteKey.Right || key == RemoteKey.Up || key == RemoteKey.Down)
            {
                return HandleMove(key);
            }

            return NavAction.None;
        }

        public NavAction OnHoldTimerElapsed()
        {
            if (!OkDown || Reordering || !IsOnReorderableRow()) return NavAction.None;
            HoldFired = true;
            return BeginReorder();
        }

        public NavAction OnKeyUp(RemoteKey key)
        {
            if (key != RemoteKey.Ok) return NavAction.None;
            var wasDown = OkDown;
            OkDown = false;

            if (SuppressActivate)
            {
                SuppressActivate = false;
                return NavAction.None;
            }
            if (HoldFired)
            {
                HoldFired = false;
                return NavAction.None;
            }
            if (!wasDown || Reordering) return NavAction.None;

            return HandleActivate();
        }

        public NavAction ResetOnPause()
        {
            OkDown = false;
            HoldFired = false;
            SuppressActivate = false;
            ControlsOpen = false;
            WallOpen = false;
            if (Reordering)
            {
                return AbortReorder();
            }
            return NavAction.None;
        }

        private NavAction BeginReorder()
        {
            Reordering = true;
            var isCh = Zone == HomeZone.Channels;
            _reorderOriginIndex = isCh ? ChannelIndex : DockIndex;
            return new NavAction(NavActionKind.EnterReorder, index: _reorderOriginIndex, isChannelsRow: isCh);
        }

        private NavAction AbortReorder()
        {
            var isCh = Zone == HomeZone.Channels;
            Reordering = false;
            if (isCh) ChannelIndex = Clamp(_reorderOriginIndex, ChannelCount);
            else DockIndex = Clamp(_reorderOriginIndex, DockCount);
            return new NavAction(NavActionKind.CancelReorder, index: _reorderOriginIndex, isChannelsRow: isCh);
        }

        private NavAction HandleWallPickerKey(RemoteKey key)
        {
            switch (key)
            {
                case RemoteKey.Left:
                    WallIndex = Clamp(WallIndex - 1, WallCount);
                    return NavAction.Repaint;
                case RemoteKey.Right:
                    WallIndex = Clamp(WallIndex + 1, WallCount);
                    return NavAction.Repaint;
                case RemoteKey.Up:
                    if (WallIndex >= AppConstants.WallCols) WallIndex -= AppConstants.WallCols;
                    return NavAction.Repaint;
                case RemoteKey.Down:
                    WallIndex = Clamp(WallIndex + AppConstants.WallCols, WallCount);
                    return NavAction.Repaint;
                case RemoteKey.Ok:
                    var selected = WallIndex;
                    WallOpen = false;
                    return new NavAction(NavActionKind.SelectWallpaper, index: selected);
                case RemoteKey.Back:
                    WallOpen = false;
                    return new NavAction(NavActionKind.CloseWallPicker);
                default:
                    return NavAction.None;
            }
        }

        private NavAction HandleControlsKey(RemoteKey key)
        {
            switch (key)
            {
                case RemoteKey.Up:
                    ControlsIndex = Clamp(ControlsIndex - 1, ControlsCount);
                    return NavAction.Repaint;
                case RemoteKey.Down:
                    ControlsIndex = Clamp(ControlsIndex + 1, ControlsCount);
                    return NavAction.Repaint;
                case RemoteKey.Ok:
                    return new NavAction(NavActionKind.ActivateControl, index: ControlsIndex);
                case RemoteKey.Back:
                    ControlsOpen = false;
                    return new NavAction(NavActionKind.CloseControls);
                default:
                    return NavAction.None;
            }
        }

        private NavAction HandleMove(RemoteKey key)
        {
            if (Reordering)
            {
                var isCh = Zone == HomeZone.Channels;
                var count = isCh ? ChannelCount : DockCount;
                var from = isCh ? ChannelIndex : DockIndex;
                var to = key == RemoteKey.Left ? from - 1 : (key == RemoteKey.Right ? from + 1 : -1);
                if (to < 0 || to >= count) return NavAction.None;
                if (isCh) ChannelIndex = to;
                else DockIndex = to;
                return new NavAction(NavActionKind.SwapReorderItem, fromIndex: from, toIndex: to, isChannelsRow: isCh);
            }

            if (View == NavView.ChEdit)
            {
                var dir = key == RemoteKey.Left ? ChannelMoveDirection.Left :
                          key == RemoteKey.Right ? ChannelMoveDirection.Right :
                          key == RemoteKey.Up ? ChannelMoveDirection.Up : ChannelMoveDirection.Down;
                ChannelEditIndex = ChannelListPager.Move(ChannelEditIndex, AllChannelsCount, dir);
                return NavAction.Repaint;
            }

            if (View == NavView.Grid)
            {
                var cols = Columns > 0 ? Columns : 5;
                var i = GridIndex;
                if (key == RemoteKey.Left) i = Math.Max(0, i - 1);
                else if (key == RemoteKey.Right) i = Math.Min(Math.Max(0, GridCount - 1), i + 1);
                else if (key == RemoteKey.Up && i < cols)
                {
                    ShowHome(HomeZone.Dock);
                    return NavAction.Repaint;
                }
                else if (key == RemoteKey.Up) i = Math.Max(0, i - cols);
                else if (key == RemoteKey.Down) i = Math.Min(Math.Max(0, GridCount - 1), i + cols);
                GridIndex = i;
                return NavAction.Repaint;
            }

            if (Zone == HomeZone.Channels)
            {
                if (key == RemoteKey.Left) ChannelIndex = Math.Max(0, ChannelIndex - 1);
                else if (key == RemoteKey.Right) ChannelIndex = Math.Min(Math.Max(0, ChannelCount - 1), ChannelIndex + 1);
                else if (key == RemoteKey.Up) Zone = HomeZone.Dock;
                return NavAction.Repaint;
            }

            if (Zone == HomeZone.Utils)
            {
                if (key == RemoteKey.Left) UtilIndex = Math.Max(0, UtilIndex - 1);
                else if (key == RemoteKey.Right) UtilIndex = Math.Min(ItalianStrings.UtilButtons.Count - 1, UtilIndex + 1);
                else if (key == RemoteKey.Down) Zone = HomeZone.Dock;
                return NavAction.Repaint;
            }

            if (key == RemoteKey.Left) DockIndex = Math.Max(0, DockIndex - 1);
            else if (key == RemoteKey.Right) DockIndex = Math.Min(Math.Max(0, DockCount - 1), DockIndex + 1);
            else if (key == RemoteKey.Up)
            {
                Zone = HomeZone.Utils;
                UtilIndex = 0;
            }
            else if (key == RemoteKey.Down)
            {
                if (ChannelCount <= 0) return NavAction.None;
                Zone = HomeZone.Channels;
            }
            return NavAction.Repaint;
        }

        private NavAction HandleActivate()
        {
            if (IsEmptyAppListShown && View == NavView.Home && Zone == HomeZone.Dock)
            {
                return new NavAction(NavActionKind.RefreshApps);
            }
            if (View == NavView.ChEdit)
            {
                if (AllChannelsCount <= 0) return NavAction.None;
                return new NavAction(NavActionKind.ToggleChannel, index: ChannelEditIndex);
            }
            if (View == NavView.Grid)
            {
                if (GridCount <= 0) return NavAction.Repaint;
                return EditingHome
                    ? new NavAction(NavActionKind.ToggleHomeApp, index: GridIndex)
                    : new NavAction(NavActionKind.LaunchApp, index: GridIndex);
            }
            if (Zone == HomeZone.Channels)
            {
                if (ChannelCount <= 0) return NavAction.None;
                return new NavAction(NavActionKind.TuneChannel, index: ChannelIndex);
            }
            if (Zone == HomeZone.Utils)
            {
                var util = ItalianStrings.UtilButtons[Clamp(UtilIndex, ItalianStrings.UtilButtons.Count)];
                if (util.Key == "all")
                {
                    ShowGrid(editing: false);
                    return NavAction.Repaint;
                }
                if (util.Key == "store") return new NavAction(NavActionKind.LaunchStore);
                if (util.Key == "controls")
                {
                    OpenControls();
                    return new NavAction(NavActionKind.OpenControls);
                }
                return NavAction.None;
            }
            if (DockCount <= 0) return NavAction.None;
            return new NavAction(NavActionKind.LaunchApp, index: DockIndex);
        }

        private NavAction HandleBack()
        {
            if (View == NavView.ChEdit)
            {
                ShowHome(HomeZone.Channels);
                return NavAction.Repaint;
            }
            if (View == NavView.Grid)
            {
                ShowHome(HomeZone.Dock);
                return NavAction.Repaint;
            }
            if (Zone == HomeZone.Utils || Zone == HomeZone.Channels)
            {
                Zone = HomeZone.Dock;
                DockAway = false;  // Up from a hidden dock reaches Utils; Back must not land on an off-screen dock.
                return NavAction.Repaint;
            }
            return new NavAction(NavActionKind.ShowSmartHubHint);
        }

        private static int Clamp(int value, int count)
        {
            if (count <= 0) return 0;
            if (value < 0) return 0;
            if (value >= count) return count - 1;
            return value;
        }
    }
}
