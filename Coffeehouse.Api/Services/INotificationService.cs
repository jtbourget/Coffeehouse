using Coffeehouse.Api.DTOs;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Builds personalized civic notifications (upcoming elections, verified ballot candidates, and candidate verification updates)
/// and tracks read status per user.
/// </summary>
public interface INotificationService
{
    /// <summary>Generates the ordered notification feed for the specified user (or anonymous local session).</summary>
    Task<NotificationFeedResponseDto> GetNotificationsAsync(string? username = null, DateTime? utcNowOverride = null);

    /// <summary>Marks a single notification as read for the user.</summary>
    Task MarkAsReadAsync(string notificationId, string? username = null);

    /// <summary>Marks all current notifications as read for the user.</summary>
    Task MarkAllAsReadAsync(string? username = null);
}
