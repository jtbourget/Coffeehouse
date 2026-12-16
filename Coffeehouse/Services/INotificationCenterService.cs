using Coffeehouse.Models;

namespace Coffeehouse.Services;

/// <summary>
/// Manages fetching, caching, read-marking, and native push dispatching for user notifications.
/// </summary>
public interface INotificationCenterService
{
    /// <summary>Raised whenever the notification feed or unread count changes.</summary>
    event EventHandler? NotificationsUpdated;

    /// <summary>Latest cached unread notification count.</summary>
    int UnreadCount { get; }

    /// <summary>Latest cached notifications.</summary>
    IReadOnlyList<NotificationItem> Notifications { get; }

    /// <summary>Fetches notifications from the API, updates badge state, and optionally dispatches native alerts for new unread items.</summary>
    Task<NotificationFeedResponse> RefreshAsync(bool notifyNewOnDevice = true);

    /// <summary>Marks a specific notification as read, on the API or on this device for guests, and updates local state.</summary>
    Task MarkAsReadAsync(string notificationId);

    /// <summary>Marks all current notifications as read, on the API or on this device for guests, and updates local state.</summary>
    Task MarkAllAsReadAsync();
}
