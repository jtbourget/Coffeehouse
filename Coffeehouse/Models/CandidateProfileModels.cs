using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Coffeehouse.Models;

/// <summary>
/// Client-side display and verification projection of a candidate profile returned by the API.
/// The owner and verification details are only filled in for the profile's owner and for reviewers.
/// </summary>
public class CandidateProfileDisplay
{
    public int Id { get; set; }
    public string OcdId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Bio { get; set; }
    public string? WebsiteUrl { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? OwnerUsername { get; set; }

    /// <summary>True if a candidate account has claimed the profile.</summary>
    public bool IsClaimed { get; set; }
    public bool IsVerified { get; set; }
    public string VerificationStatus { get; set; } = "Unverified";
    public string? VerificationEmail { get; set; }
    public string? VerificationFilingId { get; set; }
    public string? VerificationNotes { get; set; }
    public DateTime? VerificationRequestedAt { get; set; }
    public DateTime? VerifiedAt { get; set; }
    public string? VerifiedBy { get; set; }

    /// <summary>Whether official records list this candidate: true, false, or null if they couldn't be checked. Reviewers only.</summary>
    public bool? OfficialRecordMatched { get; set; }

    /// <summary>What the official record check found. Reviewers only.</summary>
    public string? OfficialRecordSummary { get; set; }
    public List<Video> Videos { get; set; } = new();

    public bool HasOfficialRecordCheck => !string.IsNullOrWhiteSpace(OfficialRecordSummary);

    public string OfficialRecordHeading => OfficialRecordMatched switch
    {
        true => "✓ Official record found",
        false => "⚠ No matching official record",
        null => "Official records couldn't be checked"
    };

    public string FormattedStatus => VerificationStatus switch
    {
        "Verified" => "✓ Verified Candidate",
        "Pending" => "Pending Review",
        "Rejected" => "Verification Rejected",
        _ => IsVerified ? "✓ Verified Candidate" : "Unverified"
    };

    public bool IsPendingVerification =>
        string.Equals(VerificationStatus, "Pending", StringComparison.OrdinalIgnoreCase);

    public bool CanSubmitVerification => !IsVerified;

    public bool HasVideos => Videos != null && Videos.Count > 0;

    public string Subtitle => string.IsNullOrWhiteSpace(Bio) ? OcdId : Bio;
}

/// <summary>Client payload for submitting candidate verification credentials.</summary>
public class RequestVerificationDto
{
    public string VerificationEmail { get; set; } = string.Empty;
    public string VerificationFilingId { get; set; } = string.Empty;
    public string? VerificationNotes { get; set; }
}

/// <summary>Client payload for claiming the profile of a candidate on a ballot.</summary>
public class ClaimCandidateDto
{
    public int CandidateId { get; set; }
}

/// <summary>Client payload for approving or rejecting a pending verification request.</summary>
public class ReviewVerificationDto
{
    public bool Approve { get; set; }
    public string? Notes { get; set; }
}

/// <summary>Client payload for adding a hosted campaign video URL.</summary>
public class SaveVideoDto
{
    public string Title { get; set; } = string.Empty;
    public string VideoUrl { get; set; } = string.Empty;
}

/// <summary>Client payload for creating or updating a candidate profile.</summary>
public class SaveCandidateProfileDto
{
    public string OcdId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Bio { get; set; }
    public string? WebsiteUrl { get; set; }
}

/// <summary>RFC 7807 ProblemDetails deserialization model for API validation and authorization errors.</summary>
public class ProblemDetailsDto
{
    public string? Type { get; set; }
    public string? Title { get; set; }
    public int? Status { get; set; }
    public string? Detail { get; set; }
    public Dictionary<string, string[]>? Errors { get; set; }
}

public class LoginResponseDto
{
    public string AccessToken { get; set; } = string.Empty;
    public string TokenType { get; set; } = string.Empty;
    public int ExpiresIn { get; set; }
    public string Username { get; set; } = string.Empty;
    public string Role { get; set; } = "Candidate";
}

/// <summary>Result wrapper returned by <see cref="Services.IAuthService"/> login and registration operations.</summary>
public class AuthResult
{
    public bool IsSuccess { get; private init; }
    public string? ErrorMessage { get; private init; }

    public static AuthResult Success() => new() { IsSuccess = true };
    public static AuthResult Failed(string message) => new() { IsSuccess = false, ErrorMessage = message };
}

/// <summary>Standardized HTTP operation outcome returned by MAUI API clients.</summary>
public class ApiResult
{
    public bool IsSuccess { get; init; }
    public HttpStatusCode StatusCode { get; init; }
    public ProblemDetailsDto? Problem { get; init; }
    public string? NetworkErrorMessage { get; init; }

    public bool IsUnauthorized => StatusCode == HttpStatusCode.Unauthorized;
    public bool IsForbidden => StatusCode == HttpStatusCode.Forbidden;
    public bool IsNotFound => StatusCode == HttpStatusCode.NotFound;
    public bool IsValidationError => StatusCode == HttpStatusCode.BadRequest;
    public bool IsConflict => StatusCode == HttpStatusCode.Conflict;

    public string ErrorMessage
    {
        get
        {
            if (!string.IsNullOrEmpty(NetworkErrorMessage)) return NetworkErrorMessage;
            if (Problem?.Detail != null) return Problem.Detail;
            if (Problem?.Title != null) return Problem.Title;
            if (IsUnauthorized) return "Authentication required. Please log in.";
            if (IsNotFound) return "Record not found.";
            return $"Request failed with status {(int)StatusCode}";
        }
    }

    public static ApiResult Ok() => new() { IsSuccess = true, StatusCode = HttpStatusCode.OK };
    public static ApiResult Created() => new() { IsSuccess = true, StatusCode = HttpStatusCode.Created };
    public static ApiResult NoContent() => new() { IsSuccess = true, StatusCode = HttpStatusCode.NoContent };

    public static ApiResult Failure(HttpStatusCode code, ProblemDetailsDto? problem = null, string? networkError = null) =>
        new() { IsSuccess = false, StatusCode = code, Problem = problem, NetworkErrorMessage = networkError };
}

public class ApiResult<T> : ApiResult
{
    public T? Value { get; init; }

    public static ApiResult<T> Success(T value, HttpStatusCode code = HttpStatusCode.OK) =>
        new() { IsSuccess = true, StatusCode = code, Value = value };

    public static new ApiResult<T> Failure(HttpStatusCode code, ProblemDetailsDto? problem = null, string? networkError = null) =>
        new() { IsSuccess = false, StatusCode = code, Problem = problem, NetworkErrorMessage = networkError };
}
