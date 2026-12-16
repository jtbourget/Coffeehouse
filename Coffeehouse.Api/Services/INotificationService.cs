using Coffeehouse.Api.DTOs;
using Coffeehouse.Api.Models;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Builds personalized civic notifications (upcoming elections, verified ballot candidates, and candidate verification updates)
/// and tracks read status per signed-in user. Guests' read status is kept on their device.
/// </summary>
public interface INotificationService
{
    /// <summary>Generates the ordered notification feed for the specified user, or for a guest using the address sent by their device.</summary>
    Task<NotificationFeedResponseDto> GetNotificationsAsync(string? username = null, DateTime? utcNowOverride = null, UserAddress? deviceAddress = null);

    /// <summary>Marks a single notification as read for the user. Does nothing for guests.</summary>
    Task MarkAsReadAsync(string notificationId, string? username = null);

    /// <summary>Marks all current notifications as read for the user. Does nothing for guests.</summary>
    Task MarkAllAsReadAsync(string? username = null, UserAddress? deviceAddress = null);
}
