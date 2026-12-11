using System.Linq;
using Xunit;

namespace StickyEdge.Tests
{
    public class CityCatalogTests
    {
        [Fact] public void Search_Budapest_Korean() => Assert.Contains(StickyEdge.CityCatalog.Search("부다페스트"), c => c.ZoneId == "Central Europe Standard Time");
        [Fact] public void Search_Hungary_Korean_And_English()
        {
            Assert.Contains(StickyEdge.CityCatalog.Search("헝가리"), c => c.English == "Budapest");
            Assert.Contains(StickyEdge.CityCatalog.Search("hungary"), c => c.English == "Budapest");
        }
        [Fact] public void Search_Malaysia()
        {
            foreach (var query in new[] { "말레이시아", "malaysia", "kuala" })
                Assert.Contains(StickyEdge.CityCatalog.Search(query), c => c.English == "Kuala Lumpur" && c.ZoneId == "Singapore Standard Time");
        }
        [Fact] public void Search_IsCaseInsensitiveAndSubstring() => Assert.Contains(StickyEdge.CityCatalog.Search("ondon"), c => c.English == "London");
        [Theory]
        [InlineData("newyork", "New York", "Eastern Standard Time")]
        [InlineData("샌 프란시스코", "San Francisco", "Pacific Standard Time")]
        [InlineData("seattle", "Seattle", "Pacific Standard Time")]
        [InlineData("Washington D.C.", "Washington D.C.", "Eastern Standard Time")]
        [InlineData("boston", "Boston", "Eastern Standard Time")]
        [InlineData("osaka", "Osaka", "Tokyo Standard Time")]
        [InlineData("호치민", "Ho Chi Minh City", "SE Asia Standard Time")]
        [InlineData("mumbai", "Mumbai", "India Standard Time")]
        [InlineData("shenzhen", "Shenzhen", "China Standard Time")]
        [InlineData("frankfurt", "Frankfurt", "W. Europe Standard Time")]
        [InlineData("munich", "Munich", "W. Europe Standard Time")]
        [InlineData("milan", "Milan", "W. Europe Standard Time")]
        [InlineData("barcelona", "Barcelona", "Romance Standard Time")]
        [InlineData("brussels", "Brussels", "Romance Standard Time")]
        [InlineData("geneva", "Geneva", "W. Europe Standard Time")]
        public void SearchFindsCitiesWithoutRequiringSpaces(string query, string city, string zoneId)
        {
            Assert.Contains(CityCatalog.Search(query), c => c.English == city && c.ZoneId == zoneId);
        }
        [Fact] public void Search_Empty_ReturnsAll() => Assert.Equal(StickyEdge.CityCatalog.All.Count, StickyEdge.CityCatalog.Search("").Count);
        [Fact] public void Search_NoMatch_ReturnsEmpty() => Assert.Empty(StickyEdge.CityCatalog.Search("not-a-city"));
        [Fact] public void AllCities_ZoneIdsResolveOnThisMachine() => Assert.All(StickyEdge.CityCatalog.All, c => Assert.NotNull(StickyEdge.WorldClock.Find(c.ZoneId)));
        [Fact] public void AllCities_NoDuplicateNames() => Assert.Equal(StickyEdge.CityCatalog.All.Count, StickyEdge.CityCatalog.All.Select(c => c.English).Distinct().Count());
        [Fact] public void ZoneEntry_ParsesPlainAndLabeled()
        {
            Assert.Equal(("UTC", null), StickyEdge.ZoneEntry.Parse("UTC"));
            Assert.Equal(("Central Europe Standard Time", "부다페스트"), StickyEdge.ZoneEntry.Parse("Central Europe Standard Time|부다페스트"));
        }
        [Fact] public void ZoneEntry_RoundTrip() => Assert.Equal("Central Europe Standard Time|부다페스트", StickyEdge.ZoneEntry.Format("Central Europe Standard Time", "부다페스트"));

        [Fact]
        public void ZoneEntryKeyUsesTheStoredOrDefaultLabel()
        {
            Assert.Equal(ZoneEntry.Key("Korea Standard Time"), ZoneEntry.Key("Korea Standard Time|서울"));
            Assert.NotEqual(ZoneEntry.Key("Singapore Standard Time|싱가포르"),
                ZoneEntry.Key("Singapore Standard Time|쿠알라룸푸르"));
            Assert.Null(ZoneEntry.Key("UTC").Label);
        }
    }
}
