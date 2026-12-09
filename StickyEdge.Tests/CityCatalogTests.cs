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
    }
}
