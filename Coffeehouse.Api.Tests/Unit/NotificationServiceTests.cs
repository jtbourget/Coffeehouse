using Coffeehouse.Api.DTOs;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Repositories;
using Coffeehouse.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Coffeehouse.Api.Tests.Unit;

public class NotificationServiceTests
{
    private readonly Mock<IElectionRepository> _electionRepoMock = new();
    private readonly Mock<ICandidateProfileRepository> _profileRepoMock = new();
    private readonly Mock<IAddressRepository> _addressRepoMock = new();
    private readonly Mock<IFavoritesRepository> _favoritesRepoMock = new();
    private readonly NotificationReadStore _readStore = new();
    private readonly NotificationService _service;

    public NotificationServiceTests()
    {
        _service = new NotificationService(
            _electionRepoMock.Object,
            _profileRepoMock.Object,
            _addressRepoMock.Object,
            _favoritesRepoMock.Object,
            _readStore,
            NullLogger<NotificationService>.Instance);
    }

    [Fact]
    public async Task GetNotificationsAsync_ReturnsUpcomingElections_AndVerifiedBallotCandidates_ScopedToUserState()
    {
        var now = new DateTime(2027, 4, 1, 12, 0, 0, DateTimeKind.Utc);

        _addressRepoMock.Setup(r => r.GetAddressAsync("alice")).ReturnsAsync(new UserAddress
        {
            Id = 1,
            Username = "alice",
            Street = "100 State St",
            City = "Madison",
            State = "Wisconsin",
            ZipCode = "53703"
        });

        _electionRepoMock.Setup(r => r.GetAllAsync()).ReturnsAsync(new List<Election>
        {
            new()
            {
                Id = 10,
                Name = "Wisconsin Spring Election",
                ElectionDate = new DateTime(2027, 4, 6),
                Contests = new List<Contest>
                {
                    new()
                    {
                        Id = 100,
                        OfficeName = "Wisconsin Supreme Court",
                        OcdId = "ocd-division/country:us/state:wi",
                        Candidates = new List<Candidate>
                        {
                            new() { Id = 500, ContestId = 100, Name = "Chris Taylor" },
                            new() { Id = 501, ContestId = 100, Name = "Unverified Opponent" }
                        }
                    }
                }
            },
            new()
            {
                Id = 20,
                Name = "Alabama Primary",
                ElectionDate = new DateTime(2027, 5, 1),
                Contests = new List<Contest>
                {
                    new()
                    {
                        Id = 200,
                        OfficeName = "Governor",
                        OcdId = "ocd-division/country:us/state:al",
                        Candidates = new List<Candidate>
                        {
                            new() { Id = 600, ContestId = 200, Name = "AL Verified" }
                        }
                    }
                }
            }
        });

        _favoritesRepoMock.Setup(r => r.GetFavoritesForElectionAsync(10, "alice")).ReturnsAsync(new List<FavoriteCandidate>
        {
            new() { Id = 1, ContestId = 100, CandidateId = 500 }
        });

        _profileRepoMock.Setup(r => r.GetAllProfilesAsync(null)).ReturnsAsync(new List<CandidateProfile>
        {
            new()
            {
                Id = 77,
                Name = "Chris Taylor",
                OcdId = "ocd-division/country:us/state:wi",
                IsVerified = true,
                VerificationStatus = VerificationStatuses.Verified,
                VerifiedAt = now.AddHours(-2)
            },
            new()
            {
                Id = 78,
                Name = "AL Verified",
                OcdId = "ocd-division/country:us/state:al",
                IsVerified = true,
                VerificationStatus = VerificationStatuses.Verified,
                VerifiedAt = now.AddHours(-1)
            }
        });

        var feed = await _service.GetNotificationsAsync("alice", now);

        Assert.Equal(2, feed.UnreadCount);
        Assert.Equal(2, feed.Notifications.Count);

        var verifiedNotif = Assert.Single(feed.Notifications, n => n.Type == NotificationTypes.CandidateVerified);
        Assert.Contains("Favorited Candidate Verified", verifiedNotif.Title);
        Assert.Equal(500, verifiedNotif.CandidateId);
        Assert.Equal(77, verifiedNotif.CandidateProfileId);

        var electionNotif = Assert.Single(feed.Notifications, n => n.Type == NotificationTypes.UpcomingElection);
        Assert.Contains("Election in 5 Days", electionNotif.Title);
        Assert.Equal(10, electionNotif.ElectionId);
    }

    [Fact]
    public async Task GetNotificationsAsync_IncludesVerificationDecisionForOwner_AndTracksReadState()
    {
        var now = new DateTime(2027, 4, 1, 12, 0, 0, DateTimeKind.Utc);
        _addressRepoMock.Setup(r => r.GetAddressAsync("cand_user")).ReturnsAsync((UserAddress?)null);
        _electionRepoMock.Setup(r => r.GetAllAsync()).ReturnsAsync(new List<Election>());
        _profileRepoMock.Setup(r => r.GetAllProfilesAsync(null)).ReturnsAsync(new List<CandidateProfile>
        {
            new()
            {
                Id = 9,
                Name = "Pat Candidate",
                OcdId = "ocd-division/country:us",
                OwnerUsername = "cand_user",
                IsVerified = true,
                VerificationStatus = VerificationStatuses.Verified,
                VerifiedBy = "instructor",
                VerifiedAt = now
            }
        });

        var beforeRead = await _service.GetNotificationsAsync("cand_user", now);
        Assert.Equal(1, beforeRead.UnreadCount);
        var decision = Assert.Single(beforeRead.Notifications);
        Assert.Equal(NotificationTypes.VerificationDecision, decision.Type);
        Assert.False(decision.IsRead);

        await _service.MarkAsReadAsync(decision.Id, "cand_user");

        var afterRead = await _service.GetNotificationsAsync("cand_user", now);
        Assert.Equal(0, afterRead.UnreadCount);
        Assert.True(afterRead.Notifications[0].IsRead);
    }

    [Fact]
    public async Task ElectionsHeldByPartOfAState_DoNotAlertTheWholeState()
    {
        var now = new DateTime(2027, 1, 5, 0, 0, 0, DateTimeKind.Utc);
        _electionRepoMock.Setup(r => r.GetAllAsync()).ReturnsAsync(new List<Election>
        {
            new() { Id = 1, Name = "Chicago Election", ElectionDate = new DateTime(2027, 2, 23), OcdId = "ocd-division/country:us/state:il/place:chicago" },
            new() { Id = 2, Name = "Illinois Election", ElectionDate = new DateTime(2027, 4, 6), OcdId = "ocd-division/country:us/state:il" }
        });
        _profileRepoMock.Setup(r => r.GetAllProfilesAsync(null)).ReturnsAsync(new List<CandidateProfile>());

        var feed = await _service.GetNotificationsAsync(null, now);

        Assert.Equal(2, Assert.Single(feed.Notifications).ElectionId);
    }

    [Theory]
    [InlineData(false, "ocd-division/country:us/state:wi/cd:2", 0)]
    [InlineData(true, "ocd-division/country:us/state:wi/cd:2", 1)]
    // Someone with the same name running somewhere else is a different person.
    [InlineData(true, "ocd-division/country:us/state:mn/cd:2", 0)]
    public async Task VerifiedHouseCandidate_AlertsOnlyVotersWhoPickedThem(bool picked, string profileOcdId, int expectedAlerts)
    {
        var now = new DateTime(2028, 10, 1, 0, 0, 0, DateTimeKind.Utc);
        _electionRepoMock.Setup(r => r.GetAllAsync()).ReturnsAsync(new List<Election>
        {
            new()
            {
                Id = 10,
                Name = "2028 Wisconsin General Election",
                ElectionDate = new DateTime(2028, 11, 7),
                Contests =
                {
                    new Contest
                    {
                        Id = 100,
                        OfficeName = "Representative in Congress District 2",
                        OcdId = "ocd-division/country:us/state:wi/cd:2",
                        Candidates = { new Candidate { Id = 500, Name = "Ann Jones" } }
                    }
                }
            }
        });
        _profileRepoMock.Setup(r => r.GetAllProfilesAsync(null)).ReturnsAsync(new List<CandidateProfile>
        {
            new() { Id = 1, Name = "Ann Jones", OcdId = profileOcdId, IsVerified = true }
        });
        _favoritesRepoMock.Setup(r => r.GetFavoritesForElectionAsync(10, "alice")).ReturnsAsync(picked
            ? new[] { new FavoriteCandidate { ContestId = 100, CandidateId = 500 } }
            : Array.Empty<FavoriteCandidate>());

        var feed = await _service.GetNotificationsAsync("alice", now);

        Assert.Equal(expectedAlerts, feed.Notifications.Count(n => n.Type == NotificationTypes.CandidateVerified));
    }
}
