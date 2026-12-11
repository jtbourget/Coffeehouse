namespace Coffeehouse.Api.DTOs;

/// <summary>
/// Supported notification categories returned by the notifications endpoint.
/// </summary>
public static class NotificationTypes
{
    public const string UpcomingElection = "UpcomingElection";
    public const string CandidateVerified = "CandidateVerified";
    public const string VerificationDecision = "VerificationDecision";
}

/// <summary>
/// Represents a single personalized civic or candidate-verification notification item.
/// </summary>
public class NotificationItemDto
{
    /// <summary>Stable identifier used for read tracking and deduplication.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Notification category (<see cref="NotificationTypes"/>).</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>Short headline displayed in banners and native notifications.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Detailed notification description.</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>UTC timestamp associated with the event.</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>Indicates whether the current user has already marked this notification as read.</summary>
    public bool IsRead { get; set; }

    /// <summary>Optional target election ID for navigation.</summary>
    public int? ElectionId { get; set; }

    /// <summary>Optional target contest ID for navigation.</summary>
    public int? ContestId { get; set; }

    /// <summary>Optional target candidate ID for navigation.</summary>
    public int? CandidateId { get; set; }

    /// <summary>Optional candidate name for navigation lookup.</summary>
    public string? CandidateName { get; set; }

    /// <summary>Optional candidate profile ID for navigation.</summary>
    public int? CandidateProfileId { get; set; }
}

/// <summary>
/// Response envelope containing a user's notifications and current unread count.
/// </summary>
public class NotificationFeedResponseDto
{
    /// <summary>Number of unread notifications in <see cref="Notifications"/>.</summary>
    public int UnreadCount { get; set; }

    /// <summary>Ordered list of notifications for the current user.</summary>
    public List<NotificationItemDto> Notifications { get; set; } = new();
}
