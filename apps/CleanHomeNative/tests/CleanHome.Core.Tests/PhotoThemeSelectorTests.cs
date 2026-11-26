using System;
using CleanHome.Core.Logic;
using Xunit;

namespace CleanHome.Core.Tests
{
    public sealed class PhotoThemeSelectorTests
    {
        [Theory]
        [InlineData(2026, 10, 24, "m10")]
        [InlineData(2026, 10, 25, "halloween")]
        [InlineData(2026, 11, 1, "halloween")]
        [InlineData(2026, 11, 2, "m11")]
        [InlineData(2026, 12, 7, "m12")]
        [InlineData(2026, 12, 8, "christmas")]
        [InlineData(2026, 12, 31, "christmas")]
        [InlineData(2027, 1, 1, "christmas")]
        [InlineData(2027, 1, 6, "christmas")]
        [InlineData(2027, 1, 7, "m1")]
        public void SelectForDate_HandlesMonthBoundariesHalloweenAndChristmasYearWrap(int year, int month, int day, string expectedId)
        {
            var theme = PhotoThemeSelector.SelectForDate(new DateTime(year, month, day, 12, 0, 0));
            Assert.Equal(expectedId, theme.Id);
        }

        [Fact]
        public void MonthQueries_ProvideFiveNonEmptyEnglishQueriesForEveryMonth()
        {
            Assert.Equal(12, PhotoThemeSelector.MonthQueries.Count);
            for (var m = 0; m < 12; m++)
            {
                Assert.Equal(5, PhotoThemeSelector.MonthQueries[m].Count);
                foreach (var q in PhotoThemeSelector.MonthQueries[m])
                {
                    Assert.False(string.IsNullOrWhiteSpace(q));
                }
            }
        }

        [Fact]
        public void SelectForDate_AssignsExpectedSeasonalFallbacks()
        {
            Assert.Equal(new[] { "fallback/autumn.jpg" }, PhotoThemeSelector.SelectForDate(new DateTime(2026, 9, 15)).FallbackResources);
            Assert.Equal(new[] { "fallback/autumn.jpg" }, PhotoThemeSelector.SelectForDate(new DateTime(2026, 10, 31)).FallbackResources);
            Assert.Equal(new[] { "fallback/christmas.jpg" }, PhotoThemeSelector.SelectForDate(new DateTime(2026, 12, 25)).FallbackResources);
            Assert.Equal(
                new[] { "fallback/landscape-1.jpg", "fallback/landscape-2.jpg" },
                PhotoThemeSelector.SelectForDate(new DateTime(2026, 5, 10)).FallbackResources);
        }
    }
}
