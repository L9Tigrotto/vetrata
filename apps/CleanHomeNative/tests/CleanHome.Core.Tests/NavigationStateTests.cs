using CleanHome.Core.Logic;
using Xunit;

namespace CleanHome.Core.Tests
{
    public sealed class NavigationStateTests
    {
        private static NavigationState MakeHomeNav(int dockCount = 6, int channelCount = 4)
        {
            return new NavigationState
            {
                DockCount = dockCount,
                ChannelCount = channelCount,
                GridCount = 20,
                AllChannelsCount = 445,
                ControlsCount = 10,
                WallCount = 5
            };
        }

        [Fact]
        public void DockIdleHide_WakesOnDownLeftRightOkAndUpReachesUtils()
        {
            var nav = MakeHomeNav();
            Assert.True(nav.TryHideDockOnIdle());
            Assert.True(nav.DockAway);

            // Down wakes dock without jumping straight to channels.
            Assert.Equal(NavActionKind.Repaint, nav.OnKeyDown(RemoteKey.Down).Kind);
            Assert.False(nav.DockAway);
            Assert.Equal(HomeZone.Dock, nav.Zone);

            // Right wakes dock and moves focus.
            Assert.True(nav.TryHideDockOnIdle());
            Assert.Equal(NavActionKind.Repaint, nav.OnKeyDown(RemoteKey.Right).Kind);
            Assert.False(nav.DockAway);
            Assert.Equal(1, nav.DockIndex);

            // OK wakes dock with a Repaint on keydown so failed launches do not leave it hidden, then launches on keyup.
            Assert.True(nav.TryHideDockOnIdle());
            Assert.Equal(NavActionKind.Repaint, nav.OnKeyDown(RemoteKey.Ok).Kind);
            Assert.False(nav.DockAway);
            Assert.Equal(NavActionKind.LaunchApp, nav.OnKeyUp(RemoteKey.Ok).Kind);

            // Up from hidden dock reaches Utils; Back returns to visible Dock.
            Assert.True(nav.TryHideDockOnIdle());
            nav.OnKeyDown(RemoteKey.Up);
            Assert.Equal(HomeZone.Utils, nav.Zone);
            nav.OnKeyDown(RemoteKey.Back);
            Assert.Equal(HomeZone.Dock, nav.Zone);
            Assert.False(nav.DockAway);
        }

        [Fact]
        public void HoldReorder_SwapsLocksAndCancelsCleanly()
        {
            var nav = MakeHomeNav();
            nav.OnKeyDown(RemoteKey.Ok);
            var enter = nav.OnHoldTimerElapsed();
            Assert.Equal(NavActionKind.EnterReorder, enter.Kind);
            Assert.True(nav.Reordering);
            Assert.True(nav.IsRescanBlocked);
            Assert.False(nav.TryHideDockOnIdle());

            // KeyUp after hold must not launch.
            Assert.Equal(NavActionKind.None, nav.OnKeyUp(RemoteKey.Ok).Kind);

            var swap = nav.OnKeyDown(RemoteKey.Right);
            Assert.Equal(NavActionKind.SwapReorderItem, swap.Kind);
            Assert.Equal(0, swap.FromIndex);
            Assert.Equal(1, swap.ToIndex);

            // Back cancels and restores origin index.
            var cancel = nav.OnKeyDown(RemoteKey.Back);
            Assert.Equal(NavActionKind.CancelReorder, cancel.Kind);
            Assert.False(nav.Reordering);
            Assert.Equal(0, nav.DockIndex);

            // Lock on second OK press suppresses KeyUp activation.
            nav.OnKeyDown(RemoteKey.Ok);
            nav.OnHoldTimerElapsed();
            nav.OnKeyUp(RemoteKey.Ok);
            Assert.Equal(NavActionKind.LockReorder, nav.OnKeyDown(RemoteKey.Ok).Kind);
            Assert.Equal(NavActionKind.None, nav.OnKeyUp(RemoteKey.Ok).Kind);
        }

        [Fact]
        public void Popups_IgnoreRepeatedOkAndBlockRescansAndResetOnPause()
        {
            var nav = MakeHomeNav();
            nav.OpenControls();
            Assert.True(nav.IsRescanBlocked);
            Assert.Equal(NavActionKind.ActivateControl, nav.OnKeyDown(RemoteKey.Ok, isRepeat: false).Kind);
            Assert.Equal(NavActionKind.None, nav.OnKeyDown(RemoteKey.Ok, isRepeat: true).Kind);
            Assert.Equal(NavActionKind.None, nav.OnKeyUp(RemoteKey.Ok).Kind);

            nav.ResetOnPause();
            Assert.False(nav.ControlsOpen);
            Assert.False(nav.WallOpen);
            Assert.False(nav.IsRescanBlocked);
        }

        [Fact]
        public void ChannelsStripChEditGridEditAndPauseDuringReorder_FollowBrief()
        {
            var nav = MakeHomeNav(dockCount: 5, channelCount: 3);

            // Down opens saved channels strip; OK tunes.
            Assert.Equal(NavActionKind.Repaint, nav.OnKeyDown(RemoteKey.Down).Kind);
            Assert.Equal(HomeZone.Channels, nav.Zone);
            nav.OnKeyDown(RemoteKey.Ok);
            Assert.Equal(NavActionKind.TuneChannel, nav.OnKeyUp(RemoteKey.Ok).Kind);

            // Hold OK on channel strip enters reorder; Right swaps; ResetOnPause cancels and restores origin.
            nav.OnKeyDown(RemoteKey.Ok);
            var enter = nav.OnHoldTimerElapsed();
            Assert.Equal(NavActionKind.EnterReorder, enter.Kind);
            Assert.True(enter.IsChannelsRow);
            nav.OnKeyUp(RemoteKey.Ok);

            var swap = nav.OnKeyDown(RemoteKey.Right);
            Assert.Equal(NavActionKind.SwapReorderItem, swap.Kind);
            Assert.True(swap.IsChannelsRow);
            Assert.Equal(1, nav.ChannelIndex);

            var paused = nav.ResetOnPause();
            Assert.Equal(NavActionKind.CancelReorder, paused.Kind);
            Assert.True(paused.IsChannelsRow);
            Assert.False(nav.Reordering);
            Assert.Equal(0, nav.ChannelIndex);

            // Modifica canali: CH+/CH- page by 30 channels and OK toggles saved membership.
            nav.ShowChannelEdit();
            Assert.True(nav.IsRescanBlocked);
            Assert.Equal(NavActionKind.Repaint, nav.OnKeyDown(RemoteKey.ChannelUp).Kind);
            Assert.Equal(30, nav.ChannelEditIndex);
            Assert.Equal(NavActionKind.Repaint, nav.OnKeyDown(RemoteKey.ChannelDown).Kind);
            Assert.Equal(0, nav.ChannelEditIndex);
            nav.OnKeyDown(RemoteKey.Ok);
            Assert.Equal(NavActionKind.ToggleChannel, nav.OnKeyUp(RemoteKey.Ok).Kind);

            // Edit Home grid: OK toggles dock membership, and Up from the top row returns Home.
            nav.ShowGrid(editing: true);
            nav.OnKeyDown(RemoteKey.Ok);
            Assert.Equal(NavActionKind.ToggleHomeApp, nav.OnKeyUp(RemoteKey.Ok).Kind);
            Assert.Equal(NavActionKind.Repaint, nav.OnKeyDown(RemoteKey.Up).Kind);
            Assert.Equal(NavView.Home, nav.View);
        }

        [Fact]
        public void WallPickerColorKeysAndGridScroll_FollowBrief()
        {
            var nav = MakeHomeNav();
            nav.WallCount = 5;
            nav.GridCount = 30;

            nav.OpenWallPicker(1);
            Assert.True(nav.IsRescanBlocked);
            Assert.Equal(NavActionKind.Repaint, nav.OnKeyDown(RemoteKey.Right).Kind);
            Assert.Equal(2, nav.WallIndex);
            var pick = nav.OnKeyDown(RemoteKey.Ok);
            Assert.Equal(NavActionKind.SelectWallpaper, pick.Kind);
            Assert.Equal(2, pick.Index);
            Assert.False(nav.WallOpen);
            Assert.Equal(NavActionKind.None, nav.OnKeyUp(RemoteKey.Ok).Kind);

            nav.OpenWallPicker(0);
            Assert.Equal(NavActionKind.CloseWallPicker, nav.OnKeyDown(RemoteKey.Back).Kind);
            Assert.False(nav.WallOpen);

            var red = nav.OnKeyDown(RemoteKey.ColorRed);
            Assert.Equal(NavActionKind.CycleWallpaper, red.Kind);
            Assert.Equal(1, red.Direction);
            var green = nav.OnKeyDown(RemoteKey.ColorGreen);
            Assert.Equal(NavActionKind.CycleWallpaper, green.Kind);
            Assert.Equal(-1, green.Direction);

            // Color keys must do nothing while reordering.
            nav.OnKeyDown(RemoteKey.Ok);
            Assert.Equal(NavActionKind.EnterReorder, nav.OnHoldTimerElapsed().Kind);
            nav.OnKeyUp(RemoteKey.Ok);
            Assert.Equal(NavActionKind.None, nav.OnKeyDown(RemoteKey.ColorRed).Kind);
            Assert.Equal(NavActionKind.None, nav.OnKeyDown(RemoteKey.ColorGreen).Kind);
            nav.OnKeyDown(RemoteKey.Back);

            nav.ShowGrid(editing: false);
            nav.GridIndex = 15; // row 3 in 5-col grid -> first visible row 1
            Assert.Equal(1, nav.GridFirstVisibleRow);
        }

        [Fact]
        public void WallPickerTopRowUpStaysPut_AndShowGridResetsChannelsZone()
        {
            var nav = MakeHomeNav(dockCount: 5, channelCount: 4);
            nav.WallCount = 10;

            nav.OpenWallPicker(2);
            Assert.Equal(NavActionKind.Repaint, nav.OnKeyDown(RemoteKey.Up).Kind);
            Assert.Equal(2, nav.WallIndex);

            Assert.Equal(NavActionKind.Repaint, nav.OnKeyDown(RemoteKey.Down).Kind);
            Assert.Equal(8, nav.WallIndex);
            Assert.Equal(NavActionKind.Repaint, nav.OnKeyDown(RemoteKey.Up).Kind);
            Assert.Equal(2, nav.WallIndex);
            nav.OnKeyDown(RemoteKey.Back);

            // Entering Grid while focused on Channels must reset Zone to Dock and activate Grid, not tune.
            nav.ShowHome(HomeZone.Channels);
            Assert.Equal(HomeZone.Channels, nav.Zone);
            nav.ShowGrid(editing: false);
            Assert.Equal(HomeZone.Dock, nav.Zone);
            nav.OnKeyDown(RemoteKey.Ok);
            var act = nav.OnKeyUp(RemoteKey.Ok);
            Assert.Equal(NavActionKind.LaunchApp, act.Kind);
            Assert.Equal(0, act.Index);
        }
    }
}
