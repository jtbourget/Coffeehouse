using Coffeehouse.Models;

namespace Coffeehouse.Api.Tests.Unit;

public class GuestReadAlertsTests
{
    [Fact]
    public void Apply_MarksSavedAlertsRead_AndMovesUnreadFirst()
    {
        var feed = new NotificationFeedResponse
        {
            UnreadCount = 3,
            Notifications = { new() { Id = "a" }, new() { Id = "b" }, new() { Id = "c" } }
        };

        GuestReadAlerts.Apply(feed, GuestReadAlerts.Add(null, new[] { "a" }));

        Assert.Equal(new[] { "b", "c", "a" }, feed.Notifications.Select(n => n.Id));
        Assert.Equal(2, feed.UnreadCount);
        Assert.True(feed.Notifications[2].IsRead);
    }

    [Fact]
    public void Add_KeepsEarlierAlerts_WithoutDuplicates_AndDropsTheOldest()
    {
        Assert.Equal("b|a|c", GuestReadAlerts.Add("a|b", new[] { "a", "c", "" }));

        var full = GuestReadAlerts.Add("oldest", Enumerable.Range(1, 200).Select(i => $"n{i}")).Split('|');
        Assert.Equal(200, full.Length);
        Assert.DoesNotContain("oldest", full);
    }
}
