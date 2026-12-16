using System.Text.Json;
using Coffeehouse.Models;
using Microsoft.Extensions.Logging;

namespace Coffeehouse.Services;

/// <summary>
/// Client coordinator that polls <c>/api/notifications</c>, keeps unread counts synchronized across views,
/// and invokes <see cref="ILocalNotificationService"/> once per newly discovered unread alert.
/// </summary>
public class NotificationCenterService : INotificationCenterService
{
    private const string GuestReadKey = "guest_read_notif_ids";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IAuthService _authService;
    private readonly ILocalNotificationService _localNotifications;
    private readonly ILogger<NotificationCenterService> _logger;
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    private List<NotificationItem> _notifications = new();
    private int _unreadCount;

    /// <inheritdoc />
    public event EventHandler? NotificationsUpdated;

    /// <inheritdoc />
    public int UnreadCount => _unreadCount;

    /// <inheritdoc />
    public IReadOnlyList<NotificationItem> Notifications => _notifications;

    /// <summary>
    /// Initializes a new instance of <see cref="NotificationCenterService"/>.
    /// </summary>
    public NotificationCenterService(
        IHttpClientFactory httpClientFactory,
        IAuthService authService,
        ILocalNotificationService localNotifications,
        ILogger<NotificationCenterService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _authService = authService;
        _localNotifications = localNotifications;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<NotificationFeedResponse> RefreshAsync(bool notifyNewOnDevice = true)
    {
        await _refreshLock.WaitAsync();
        try
        {
            var client = _httpClientFactory.CreateClient("CoffeehouseApi");
            var response = await client.GetAsync("/api/notifications");
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("GET /api/notifications failed with status {Status}.", response.StatusCode);
                return new NotificationFeedResponse { UnreadCount = _unreadCount, Notifications = _notifications };
            }

            var json = await response.Content.ReadAsStringAsync();
            var feed = JsonSerializer.Deserialize<NotificationFeedResponse>(json, _jsonOptions)
                ?? new NotificationFeedResponse();

            feed.Notifications ??= new List<NotificationItem>();
            if (!await _authService.IsLoggedInAsync())
            {
                GuestReadAlerts.Apply(feed, Preferences.Default.Get(GuestReadKey, string.Empty));
            }

            _notifications = feed.Notifications;
            _unreadCount = feed.UnreadCount;

            if (notifyNewOnDevice)
            {
                await DispatchNewDeviceNotificationsAsync(_notifications);
            }

            NotificationsUpdated?.Invoke(this, EventArgs.Empty);
            return feed;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to refresh notifications.");
            return new NotificationFeedResponse { UnreadCount = _unreadCount, Notifications = _notifications };
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task MarkAsReadAsync(string notificationId)
    {
        if (string.IsNullOrWhiteSpace(notificationId)) return;

        try
        {
            if (await _authService.IsLoggedInAsync())
            {
                var client = _httpClientFactory.CreateClient("CoffeehouseApi");
                await client.PostAsync($"/api/notifications/{Uri.EscapeDataString(notificationId)}/read", null);
            }
            else
            {
                RememberGuestRead(new[] { notificationId });
            }

            var target = _notifications.FirstOrDefault(n => string.Equals(n.Id, notificationId, StringComparison.Ordinal));
            if (target != null && !target.IsRead)
            {
                target.IsRead = true;
                _unreadCount = Math.Max(0, _unreadCount - 1);
                NotificationsUpdated?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to mark notification '{Id}' as read.", notificationId);
        }
    }

    /// <inheritdoc />
    public async Task MarkAllAsReadAsync()
    {
        try
        {
            if (await _authService.IsLoggedInAsync())
            {
                var client = _httpClientFactory.CreateClient("CoffeehouseApi");
                await client.PostAsync("/api/notifications/read-all", null);
            }
            else
            {
                RememberGuestRead(_notifications.Select(n => n.Id));
            }

            foreach (var n in _notifications)
            {
                n.IsRead = true;
            }
            _unreadCount = 0;
            NotificationsUpdated?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to mark all notifications as read.");
        }
    }

    private static void RememberGuestRead(IEnumerable<string> ids) =>
        Preferences.Default.Set(GuestReadKey, GuestReadAlerts.Add(Preferences.Default.Get(GuestReadKey, string.Empty), ids));

    private async Task DispatchNewDeviceNotificationsAsync(IReadOnlyList<NotificationItem> items)
    {
        var unreadItems = items.Where(i => !i.IsRead && !string.IsNullOrWhiteSpace(i.Id)).ToList();
        if (unreadItems.Count == 0) return;

        var username = await _authService.GetUsernameAsync();
        var prefKey = $"pushed_notif_ids_{(string.IsNullOrWhiteSpace(username) ? "anon" : username.Trim().ToLowerInvariant())}";
        var raw = Preferences.Default.Get(prefKey, string.Empty);
        var pushed = string.IsNullOrWhiteSpace(raw)
            ? new HashSet<string>(StringComparer.Ordinal)
            : raw.Split('|', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);

        var addedAny = false;
        foreach (var item in unreadItems.Take(3))
        {
            if (pushed.Add(item.Id))
            {
                addedAny = true;
                var stableIntId = Math.Abs(StringComparer.Ordinal.GetHashCode(item.Id));
                await _localNotifications.ShowNotificationAsync(item.Title, item.Message, stableIntId);
            }
        }

        if (addedAny)
        {
            Preferences.Default.Set(prefKey, string.Join('|', pushed.TakeLast(100)));
        }
    }
}
