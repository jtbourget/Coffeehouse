namespace Coffeehouse.Services;

/// <summary>
/// Abstraction for displaying native device notifications when new election or candidate verification alerts arrive.
/// </summary>
public interface ILocalNotificationService
{
    /// <summary>
    /// Displays an OS-level notification when supported on the current platform.
    /// </summary>
    Task ShowNotificationAsync(string title, string message, int notificationId);
}
