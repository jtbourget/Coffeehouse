using System.Security.Claims;
using Coffeehouse.Api.DTOs;
using Coffeehouse.Api.Infrastructure;
using Coffeehouse.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coffeehouse.Api.Controllers;

/// <summary>
/// Exposes personalized civic notifications (upcoming elections, verified ballot candidates,
/// and candidate verification decisions) along with read-state acknowledgement endpoints.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class NotificationsController : ControllerBase
{
    private readonly INotificationService _notificationService;

    /// <summary>
    /// Initializes a new instance of <see cref="NotificationsController"/>.
    /// </summary>
    public NotificationsController(INotificationService notificationService)
    {
        _notificationService = notificationService;
    }

    /// <summary>
    /// Retrieves current notifications and unread count scoped to the caller (or anonymous local session).
    /// </summary>
    [HttpGet]
    [AllowAnonymous]
    public async Task<ActionResult<NotificationFeedResponseDto>> GetNotifications()
    {
        var username = GetAuthenticatedUsername();
        var feed = await _notificationService.GetNotificationsAsync(username, deviceAddress: DeviceAddress.FromRequest(Request));
        return Ok(feed);
    }

    /// <summary>
    /// Marks a specific notification as read for the current caller.
    /// </summary>
    [HttpPost("{id}/read")]
    [AllowAnonymous]
    public async Task<IActionResult> MarkAsRead(string id)
    {
        var username = GetAuthenticatedUsername();
        await _notificationService.MarkAsReadAsync(id, username);
        return NoContent();
    }

    /// <summary>
    /// Marks all current notifications as read for the current caller.
    /// </summary>
    [HttpPost("read-all")]
    [AllowAnonymous]
    public async Task<IActionResult> MarkAllAsRead()
    {
        var username = GetAuthenticatedUsername();
        await _notificationService.MarkAllAsReadAsync(username, DeviceAddress.FromRequest(Request));
        return NoContent();
    }

    private string? GetAuthenticatedUsername() =>
        User.Identity?.IsAuthenticated == true
            ? User.FindFirst(ClaimTypes.Name)?.Value
            : null;
}
