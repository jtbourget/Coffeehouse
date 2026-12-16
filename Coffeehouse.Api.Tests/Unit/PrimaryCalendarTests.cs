using System.Text.Json;
using Coffeehouse.Api.Services;

namespace Coffeehouse.Api.Tests.Unit;

public sealed class PrimaryCalendarTests
{
    [Fact]
    public void EveryPrimary_HasASource_AndFallsBeforeTheGeneralElection()
    {
        using var stream = typeof(PrimaryCalendar).Assembly.GetManifestResourceStream("Primaries.json")!;
        using var document = JsonDocument.Parse(stream);
        var entries = document.RootElement.EnumerateArray().ToList();

        Assert.Equal(entries.Count, entries.Select(e => (e.GetProperty("state").GetString(), e.GetProperty("date").GetString())).Distinct().Count());
        Assert.All(entries, e =>
        {
            Assert.Contains(e.GetProperty("state").GetString(), StateHelper.StateNameToCode.Values);
            Assert.InRange(e.GetProperty("date").GetDateTime(), new DateTime(2028, 1, 1), new DateTime(2028, 9, 30));
            Assert.StartsWith("https://", e.GetProperty("sourceUrl").GetString());
            Assert.True(e.GetProperty("presidential").GetBoolean() || e.GetProperty("congressional").GetBoolean());
        });
    }

    [Theory]
    [InlineData("DEM", "Democratic")]
    [InlineData("Democratic-Farmer-Labor", "Democratic")]
    [InlineData("Democratic Party", "Democratic")]
    [InlineData("rep", "Republican")]
    [InlineData("Republican Party", "Republican")]
    [InlineData("Libertarian", "Libertarian")]
    public void PartyNames_HaveOneSpelling(string party, string expected) => Assert.Equal(expected, PrimaryCalendar.PartyName(party));
}
