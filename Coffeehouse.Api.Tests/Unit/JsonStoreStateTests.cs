using Coffeehouse.Api.Data;
using Coffeehouse.Api.Models;

namespace Coffeehouse.Api.Tests.Unit;

public class JsonStoreStateTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _jsonPath;

    public JsonStoreStateTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"coffeehouse-jsonstore-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _jsonPath = Path.Combine(_tempDir, "profiles.json");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void JsonStoreState_SupportsCrudVerificationAndVideoAddition()
    {
        using var store = new JsonStoreState(_jsonPath);

        var created = store.Add(new CandidateProfile
        {
            Name = "Sam Rivera",
            OcdId = "ocd-division/country:us/state:wi",
            OwnerUsername = "sam"
        });

        Assert.True(created.Id > 0);
        Assert.False(created.IsVerified);
        Assert.True(store.Exists(created.Id));

        var pending = store.SubmitVerificationRequest(created.Id, "sam@campaign.org", "WI-991", "Proof", "sam");
        Assert.NotNull(pending);
        Assert.Equal(VerificationStatuses.Pending, pending.VerificationStatus);
        Assert.False(pending.IsVerified);

        var verified = store.ReviewVerification(created.Id, approve: true, notes: "Confirmed", reviewedBy: "instructor");
        Assert.NotNull(verified);
        Assert.True(verified.IsVerified);
        Assert.Equal(VerificationStatuses.Verified, verified.VerificationStatus);
        Assert.Equal("instructor", verified.VerifiedBy);

        var video = store.AddVideo(created.Id, new Video
        {
            Title = "Town Hall",
            VideoUrl = "/videos/townhall.mp4"
        });
        Assert.NotNull(video);
        Assert.Equal(created.Id, video.CandidateProfileId);

        var reloaded = store.Find(created.Id);
        Assert.NotNull(reloaded);
        Assert.Single(reloaded.Videos);
        Assert.True(store.Remove(created.Id));
        Assert.False(store.Exists(created.Id));
    }
}
