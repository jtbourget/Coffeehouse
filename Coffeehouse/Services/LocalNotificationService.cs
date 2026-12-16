using Microsoft.Extensions.Logging;
#if ANDROID
using Android.App;
using Android.Content;
using AndroidX.Core.App;
#endif

namespace Coffeehouse.Services;

/// <summary>
/// Cross-platform local notification dispatcher posting native Android notifications on API 26+/33+
/// and safely logging/no-oping on unpackaged desktop platforms where in-app badges/banners handle alerts.
/// </summary>
public class LocalNotificationService : ILocalNotificationService
{
    private const string ChannelId = "coffeehouse_alerts";
    private const string ChannelName = "Election & Ballot Alerts";

    private readonly ILogger<LocalNotificationService> _logger;

    /// <summary>
    /// Initializes a new instance of <see cref="LocalNotificationService"/>.
    /// </summary>
    public LocalNotificationService(ILogger<LocalNotificationService> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task ShowNotificationAsync(string title, string message, int notificationId)
    {
#if ANDROID
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(33))
            {
                var status = await MainThread.InvokeOnMainThreadAsync(() =>
                    Permissions.CheckStatusAsync<Permissions.PostNotifications>());
                if (status != PermissionStatus.Granted)
                {
                    status = await MainThread.InvokeOnMainThreadAsync(() =>
                        Permissions.RequestAsync<Permissions.PostNotifications>());
                }

                if (status != PermissionStatus.Granted)
                {
                    _logger.LogInformation("Android notification permission not granted; skipping native banner.");
                    return;
                }
            }

            var context = Android.App.Application.Context;
            if (context == null) return;

            var manager = (NotificationManager?)context.GetSystemService(Context.NotificationService);
            if (manager == null) return;

            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                var channel = new NotificationChannel(ChannelId, ChannelName, NotificationImportance.Default)
                {
                    Description = "Alerts for upcoming elections and verified candidates on your ballot."
                };
                manager.CreateNotificationChannel(channel);
            }

            PendingIntent? contentIntent = null;
            var launchIntent = context.PackageManager?.GetLaunchIntentForPackage(context.PackageName ?? string.Empty);
            if (launchIntent != null)
            {
                launchIntent.SetFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
                var flags = PendingIntentFlags.UpdateCurrent;
                if (OperatingSystem.IsAndroidVersionAtLeast(23))
                {
                    flags |= PendingIntentFlags.Immutable;
                }
                contentIntent = PendingIntent.GetActivity(context, notificationId, launchIntent, flags);
            }

            var builder = new NotificationCompat.Builder(context, ChannelId);
            builder.SetContentTitle(title);
            builder.SetContentText(message);
            var bigTextStyle = new NotificationCompat.BigTextStyle();
            bigTextStyle.BigText(message);
            builder.SetStyle(bigTextStyle);
            // Android draws the small icon in a single color, so it is the logo's outline; the large icon is the full-color logo.
            builder.SetSmallIcon(Resource.Drawable.ic_notification);
            builder.SetColor(Android.Graphics.Color.Rgb(176, 135, 87));
            builder.SetLargeIcon(Android.Graphics.BitmapFactory.DecodeResource(context.Resources, Resource.Drawable.notification_logo));
            builder.SetAutoCancel(true);
            builder.SetPriority(NotificationCompat.PriorityDefault);

            if (contentIntent != null)
            {
                builder.SetContentIntent(contentIntent);
            }

            var built = builder.Build();
            if (built != null)
            {
                manager.Notify(notificationId, built);
            }
            _logger.LogInformation("Posted Android local notification #{Id}: {Title}", notificationId, title);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to post Android local notification '{Title}'.", title);
        }
#else
        _logger.LogInformation("In-app notification alert: {Title} - {Message}", title, message);
        await Task.CompletedTask;
#endif
    }
}
