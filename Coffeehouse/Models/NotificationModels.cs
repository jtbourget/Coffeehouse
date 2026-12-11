namespace Coffeehouse.Models;

/// <summary>
/// Client model representing an upcoming election, verified ballot candidate, or candidate verification notification.
/// </summary>
public class NotificationItem
{
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public bool IsRead { get; set; }
    public int? ElectionId { get; set; }
    public int? ContestId { get; set; }
    public int? CandidateId { get; set; }
    public string? CandidateName { get; set; }
    public int? CandidateProfileId { get; set; }

    public string IconGlyph => Type switch
    {
        "CandidateVerified" => "✓",
        "VerificationDecision" => "📣",
        _ => "🗳️"
    };

    public string TypeLabel => Type switch
    {
        "CandidateVerified" => "BALLOT CANDIDATE VERIFIED",
        "VerificationDecision" => "VERIFICATION UPDATE",
        _ => "UPCOMING ELECTION"
    };

    public string FormattedDate => CreatedAt == default
        ? string.Empty
        : CreatedAt.ToLocalTime().ToString("MMM d, yyyy");

    public bool IsUnread => !IsRead;
}

/// <summary>
/// API response envelope returned by <c>GET /api/notifications</c>.
/// </summary>
public class NotificationFeedResponse
{
    public int UnreadCount { get; set; }
    public List<NotificationItem> Notifications { get; set; } = new();
}
