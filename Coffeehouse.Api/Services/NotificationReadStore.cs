using System.Text.Json;
using Microsoft.Extensions.Hosting;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Thread-safe store tracking which notification IDs each user (or anonymous local user) has marked as read.
/// Persists optionally to <c>Data/NotificationReads.json</c> when hosted with an <see cref="IHostEnvironment"/>.
/// </summary>
public class NotificationReadStore
{
    private readonly Dictionary<string, HashSet<string>> _readByUser = new(StringComparer.OrdinalIgnoreCase);
    private readonly string? _filePath;
    private readonly object _sync = new();
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    /// <summary>
    /// Initializes a new instance of <see cref="NotificationReadStore"/>.
    /// </summary>
    /// <param name="environment">Optional host environment used to persist read state on disk.</param>
    public NotificationReadStore(IHostEnvironment? environment = null)
    {
        if (environment != null)
        {
            _filePath = Path.Combine(environment.ContentRootPath, "Data", "NotificationReads.json");
            LoadFromDisk();
        }
    }

    /// <summary>Returns <c>true</c> if the notification ID has been read by the given user.</summary>
    public bool IsRead(string? username, string notificationId)
    {
        var key = NormalizeUserKey(username);
        lock (_sync)
        {
            return _readByUser.TryGetValue(key, out var set) && set.Contains(notificationId);
        }
    }

    /// <summary>Marks a single notification ID as read for the specified user.</summary>
    public void MarkRead(string? username, string notificationId)
    {
        if (string.IsNullOrWhiteSpace(notificationId)) return;

        var key = NormalizeUserKey(username);
        lock (_sync)
        {
            if (!_readByUser.TryGetValue(key, out var set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                _readByUser[key] = set;
            }

            if (set.Add(notificationId))
            {
                SaveToDisk();
            }
        }
    }

    /// <summary>Marks all provided notification IDs as read for the specified user.</summary>
    public void MarkAllRead(string? username, IEnumerable<string> notificationIds)
    {
        var key = NormalizeUserKey(username);
        lock (_sync)
        {
            if (!_readByUser.TryGetValue(key, out var set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                _readByUser[key] = set;
            }

            var changed = false;
            foreach (var id in notificationIds)
            {
                if (!string.IsNullOrWhiteSpace(id) && set.Add(id))
                {
                    changed = true;
                }
            }

            if (changed)
            {
                SaveToDisk();
            }
        }
    }

    private static string NormalizeUserKey(string? username) =>
        string.IsNullOrWhiteSpace(username) ? "__anonymous__" : username.Trim();

    private void LoadFromDisk()
    {
        if (string.IsNullOrEmpty(_filePath) || !File.Exists(_filePath)) return;

        try
        {
            var json = File.ReadAllText(_filePath);
            var parsed = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(json, _jsonOptions);
            if (parsed == null) return;

            foreach (var (user, ids) in parsed)
            {
                _readByUser[user] = new HashSet<string>(ids ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            }
        }
        catch
        {
            // Ignore malformed local read state cache
        }
    }

    private void SaveToDisk()
    {
        if (string.IsNullOrEmpty(_filePath)) return;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            var serializable = _readByUser.ToDictionary(
                kvp => kvp.Key,
                kvp => kvp.Value.ToList(),
                StringComparer.OrdinalIgnoreCase);
            File.WriteAllText(_filePath, JsonSerializer.Serialize(serializable, _jsonOptions));
        }
        catch
        {
            // Best-effort persistence
        }
    }
}
