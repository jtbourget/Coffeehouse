namespace Coffeehouse.Models;

/// <summary>
/// Tracks which alerts a guest has read. The list is kept on the device because the server can't tell guests apart.
/// </summary>
public static class GuestReadAlerts
{
    private const int MaxRemembered = 200;

    /// <summary>Marks the alerts in <paramref name="saved"/> as read, moves unread alerts first, and recounts them.</summary>
    public static void Apply(NotificationFeedResponse feed, string? saved)
    {
        var readIds = Parse(saved).ToHashSet(StringComparer.Ordinal);
        foreach (var item in feed.Notifications)
        {
            item.IsRead = readIds.Contains(item.Id);
        }

        feed.Notifications = feed.Notifications.OrderBy(n => n.IsRead).ToList();
        feed.UnreadCount = feed.Notifications.Count(n => !n.IsRead);
    }

    /// <summary>Returns the saved list with more alerts added, keeping the most recent ones.</summary>
    public static string Add(string? saved, IEnumerable<string> ids)
    {
        var added = ids.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToList();
        return string.Join('|', Parse(saved).Except(added, StringComparer.Ordinal).Concat(added).TakeLast(MaxRemembered));
    }

    private static string[] Parse(string? saved) =>
        (saved ?? string.Empty).Split('|', StringSplitOptions.RemoveEmptyEntries);
}
