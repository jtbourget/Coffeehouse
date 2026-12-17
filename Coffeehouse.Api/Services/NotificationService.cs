using Coffeehouse.Api.DTOs;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Repositories;
using Microsoft.Extensions.Logging;

namespace Coffeehouse.Api.Services;

/// <summary>
/// Generates notifications for upcoming elections on a user's localized ballot,
/// candidates on their ballot who become verified, and candidate verification decisions.
/// </summary>
public class NotificationService : INotificationService
{
    private readonly IElectionRepository _electionRepository;
    private readonly ICandidateProfileRepository _profileRepository;
    private readonly IAddressRepository _addressRepository;
    private readonly IFavoritesRepository _favoritesRepository;
    private readonly NotificationReadStore _readStore;
    private readonly ILogger<NotificationService> _logger;

    /// <summary>
    /// Initializes a new instance of <see cref="NotificationService"/>.
    /// </summary>
    public NotificationService(
        IElectionRepository electionRepository,
        ICandidateProfileRepository profileRepository,
        IAddressRepository addressRepository,
        IFavoritesRepository favoritesRepository,
        NotificationReadStore readStore,
        ILogger<NotificationService> logger)
    {
        _electionRepository = electionRepository;
        _profileRepository = profileRepository;
        _addressRepository = addressRepository;
        _favoritesRepository = favoritesRepository;
        _readStore = readStore;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<NotificationFeedResponseDto> GetNotificationsAsync(string? username = null, DateTime? utcNowOverride = null, UserAddress? deviceAddress = null)
    {
        var nowUtc = utcNowOverride ?? DateTime.UtcNow;
        var todayUtc = nowUtc.Date;

        var address = string.IsNullOrWhiteSpace(username)
            ? deviceAddress
            : await _addressRepository.GetAddressAsync(username) ?? deviceAddress;

        var userState = StateHelper.NormalizeStateCode(address?.State);
        var allElections = (await _electionRepository.GetAllAsync()).ToList();
        var upcomingElections = allElections
            .Where(e => e.ElectionDate.Date >= todayUtc)
            // The voter's city and county aren't known here, so skip elections held by only part of a state.
            .Where(e => StateHelper.FromOcdId(e.OcdId) is not { } code || e.OcdId == StateHelper.DivisionId(code))
            .Where(e => !IsOnlyLocal(e))
            .OrderBy(e => e.ElectionDate)
            .ToList();

        if (!string.IsNullOrEmpty(userState))
        {
            var matchingStateElections = upcomingElections.Where(e =>
            {
                var electionState = StateHelper.GetElectionState(e);
                return string.IsNullOrEmpty(electionState)
                    || string.Equals(electionState, userState, StringComparison.OrdinalIgnoreCase);
            }).ToList();

            if (matchingStateElections.Count > 0)
            {
                upcomingElections = matchingStateElections;
            }
        }

        var allProfiles = (await _profileRepository.GetAllProfilesAsync()).ToList();
        var notifications = new List<NotificationItemDto>();

        // 1. Verification decisions for the signed-in candidate owner
        if (!string.IsNullOrWhiteSpace(username))
        {
            var normalizedUser = username.Trim();
            foreach (var ownProfile in allProfiles.Where(p =>
                string.Equals(p.OwnerUsername, normalizedUser, StringComparison.OrdinalIgnoreCase) &&
                (string.Equals(p.VerificationStatus, VerificationStatuses.Verified, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(p.VerificationStatus, VerificationStatuses.Rejected, StringComparison.OrdinalIgnoreCase))))
            {
                var isApproved = ownProfile.IsVerified;
                var id = $"profile-decision-{ownProfile.Id}-{ownProfile.VerificationStatus}";
                notifications.Add(new NotificationItemDto
                {
                    Id = id,
                    Type = NotificationTypes.VerificationDecision,
                    Title = isApproved
                        ? $"You're Verified: {ownProfile.Name}"
                        : $"Verification Rejected: {ownProfile.Name}",
                    Message = isApproved
                        ? $"Your candidate profile was approved by {ownProfile.VerifiedBy ?? "a reviewer"}. Profile editing and campaign video uploads are now unlocked."
                        : $"Your verification request requires attention: {ownProfile.VerificationNotes ?? "See verification notes for details."}",
                    CreatedAt = ownProfile.VerifiedAt ?? ownProfile.VerificationRequestedAt ?? ownProfile.CreatedAt,
                    IsRead = _readStore.IsRead(username, id),
                    CandidateProfileId = ownProfile.Id,
                    CandidateName = ownProfile.Name
                });
            }
        }

        // 2. Verified candidates on the user's localized ballot
        var verifiedByName = allProfiles
            .Where(p => p.IsVerified && !string.IsNullOrWhiteSpace(p.Name))
            .GroupBy(p => p.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.VerifiedAt ?? p.CreatedAt).First(), StringComparer.OrdinalIgnoreCase);

        var notifiedVerifiedProfileIds = new HashSet<int>();
        foreach (var election in upcomingElections)
        {
            // Favorites belong to signed-in users, so anonymous callers have none.
            var favoriteCandidateIds = string.IsNullOrWhiteSpace(username)
                ? new HashSet<int>()
                : (await _favoritesRepository.GetFavoritesForElectionAsync(election.Id, username))
                    .Select(f => f.CandidateId)
                    .ToHashSet();

            if (election.Contests == null) continue;
            foreach (var contest in election.Contests)
            {
                if (contest.Candidates == null) continue;
                // The voter's districts aren't known here, so for races that aren't statewide only alert on candidates they picked.
                var isLocalRace = !string.IsNullOrEmpty(contest.OcdId)
                    && contest.OcdId != "ocd-division/country:us"
                    && (StateHelper.FromOcdId(contest.OcdId) is not { } contestState || contest.OcdId != StateHelper.DivisionId(contestState));
                foreach (var cand in contest.Candidates)
                {
                    if (string.IsNullOrWhiteSpace(cand.Name)) continue;
                    if (!verifiedByName.TryGetValue(cand.Name.Trim(), out var profile)) continue;

                    var isFavorited = favoriteCandidateIds.Contains(cand.Id);
                    if (isLocalRace && !isFavorited) continue;
                    if (!notifiedVerifiedProfileIds.Add(profile.Id)) continue;

                    var id = $"ballot-verified-{profile.Id}";
                    notifications.Add(new NotificationItemDto
                    {
                        Id = id,
                        Type = NotificationTypes.CandidateVerified,
                        Title = isFavorited
                            ? $"Favorited Candidate Verified: {cand.Name}"
                            : $"Ballot Candidate Verified: {cand.Name}",
                        Message = isFavorited
                            ? $"Your saved candidate {cand.Name} ({contest.OfficeName}) is now verified for {election.Name}. Watch their campaign videos and platform."
                            : $"{cand.Name} ({contest.OfficeName}) on your {election.Name} ballot is verified. Tap to view their campaign profile and videos.",
                        CreatedAt = profile.VerifiedAt ?? profile.CreatedAt,
                        IsRead = _readStore.IsRead(username, id),
                        ElectionId = election.Id,
                        ContestId = contest.Id,
                        CandidateId = cand.Id,
                        CandidateName = cand.Name,
                        CandidateProfileId = profile.Id
                    });
                }
            }
        }

        // 3. Upcoming elections on the user's localized schedule
        foreach (var election in upcomingElections.Take(5))
        {
            var daysUntil = (int)(election.ElectionDate.Date - todayUtc).TotalDays;
            var id = $"election-{election.Id}-{election.ElectionDate:yyyyMMdd}";
            var headlinePrefix = daysUntil switch
            {
                0 => "Election Day Today",
                1 => "Election Tomorrow",
                <= 30 => $"Election in {daysUntil} Days",
                _ => "Upcoming Election"
            };

            notifications.Add(new NotificationItemDto
            {
                Id = id,
                Type = NotificationTypes.UpcomingElection,
                Title = $"{headlinePrefix}: {election.Name}",
                Message = daysUntil == 0
                    ? $"Polls are open today ({election.ElectionDate:MMM d, yyyy}). Review your saved voting list before heading to the polls."
                    : $"Scheduled for {election.ElectionDate:MMM d, yyyy}. Check contests, candidates, and your saved voting list.",
                CreatedAt = todayUtc,
                IsRead = _readStore.IsRead(username, id),
                ElectionId = election.Id
            });
        }

        // Order unread items first, then verified/decision alerts and soonest events
        var ordered = notifications
            .OrderBy(n => n.IsRead)
            .ThenBy(n => n.Type == NotificationTypes.UpcomingElection ? 1 : 0)
            .ThenByDescending(n => n.CreatedAt)
            .ToList();

        var unreadCount = ordered.Count(n => !n.IsRead);
        _logger.LogDebug("Built {Total} notifications ({Unread} unread) for user '{User}'.",
            ordered.Count, unreadCount, username ?? "anonymous");

        return new NotificationFeedResponseDto
        {
            UnreadCount = unreadCount,
            Notifications = ordered
        };
    }

    /// <summary>Returns true if everything stored for an election is for single cities, counties or school districts.</summary>
    private static bool IsOnlyLocal(Election election)
    {
        var areas = (election.Contests ?? new()).Select(c => c.OcdId)
            .Concat((election.Referendums ?? new()).Select(r => r.OcdId))
            .ToList();
        return areas.Count > 0 && areas.All(LocalAreas.IsLocal);
    }

    /// <inheritdoc />
    public Task MarkAsReadAsync(string notificationId, string? username = null)
    {
        _readStore.MarkRead(username, notificationId);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task MarkAllAsReadAsync(string? username = null, UserAddress? deviceAddress = null)
    {
        if (string.IsNullOrWhiteSpace(username)) return;

        var feed = await GetNotificationsAsync(username, deviceAddress: deviceAddress);
        _readStore.MarkAllRead(username, feed.Notifications.Select(n => n.Id));
    }
}
