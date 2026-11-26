using System.Collections.Generic;
using CleanHome.Core.Logic;
using CleanHome.Core.Models;
using Xunit;

namespace CleanHome.Core.Tests
{
    public sealed class ChannelListPagerTests
    {
        private static List<ChannelEntry> Make445Channels()
        {
            var list = new List<ChannelEntry>(445);
            for (var i = 1; i <= 445; i++)
            {
                list.Add(new ChannelEntry(i, 65534, "Canale " + i));
            }
            return list;
        }

        [Fact]
        public void GetPageSlice_Pages445ChannelsIntoFifteenPagesOfThirtyWithTwentyFiveOnLastPage()
        {
            var all = Make445Channels();

            var first = ChannelListPager.GetPageSlice(all, 0);
            Assert.Equal(1, first.PageNumber);
            Assert.Equal(15, first.TotalPages);
            Assert.Equal(30, first.Items.Count);
            Assert.Equal(0, first.FocusedOffset);

            var last = ChannelListPager.GetPageSlice(all, 444);
            Assert.Equal(15, last.PageNumber);
            Assert.Equal(15, last.TotalPages);
            Assert.Equal(420, last.StartIndex);
            Assert.Equal(25, last.Items.Count);
            Assert.Equal(24, last.FocusedOffset);
            Assert.Equal(445, last.Items[24].Major);
        }

        [Fact]
        public void Move_SupportsDirectionalAndChannelPageNavigationWithClamping()
        {
            Assert.Equal(0, ChannelListPager.Move(0, 445, ChannelMoveDirection.Left));
            Assert.Equal(0, ChannelListPager.Move(2, 445, ChannelMoveDirection.PagePrev));
            Assert.Equal(30, ChannelListPager.Move(0, 445, ChannelMoveDirection.PageNext));
            Assert.Equal(444, ChannelListPager.Move(430, 445, ChannelMoveDirection.PageNext));
            Assert.Equal(5, ChannelListPager.Move(0, 445, ChannelMoveDirection.Down));
            Assert.Equal(0, ChannelListPager.Move(5, 445, ChannelMoveDirection.Up));
            Assert.Equal(2, ChannelListPager.Move(2, 445, ChannelMoveDirection.Up));
        }

        [Fact]
        public void ToggleChannel_EnforcesMaxEightAndSeedTakesSeven()
        {
            var all = Make445Channels();
            var saved = ChannelListPager.SeedFromList(all);
            Assert.Equal(7, saved.Count);

            Assert.Equal(ToggleChannelOutcome.Added, ChannelListPager.ToggleChannel(saved, all[7]));
            Assert.Equal(8, saved.Count);
            Assert.Equal(ToggleChannelOutcome.AtCapacity, ChannelListPager.ToggleChannel(saved, all[8]));
            Assert.Equal(ToggleChannelOutcome.Removed, ChannelListPager.ToggleChannel(saved, all[0]));
            Assert.Equal(7, saved.Count);
        }
    }
}
