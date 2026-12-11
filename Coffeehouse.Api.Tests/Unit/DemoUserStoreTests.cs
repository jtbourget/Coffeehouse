using Coffeehouse.Api.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Coffeehouse.Api.Tests.Unit;

public class DemoUserStoreTests : IDisposable
{
    private readonly string _tempDir;

    public DemoUserStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"coffeehouse-userstore-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void TryRegisterUser_PersistsVoterAndCandidate_AndRejectsReviewer()
    {
        var store = CreateStore();

        var reviewerAttempt = store.TryRegisterUser("badadmin", "StrongPass1!", "Reviewer", out _, out var reviewerError);
        Assert.False(reviewerAttempt);
        Assert.Contains("Voter or Candidate", reviewerError);

        var voterOk = store.TryRegisterUser("alice_voter", "Password123!", "Voter", out var voterUser, out _);
        Assert.True(voterOk);
        Assert.NotNull(voterUser);
        Assert.Equal("Voter", voterUser.Role);

        var dupAttempt = store.TryRegisterUser("ALICE_VOTER", "Password123!", "Candidate", out _, out var dupError);
        Assert.False(dupAttempt);
        Assert.Contains("already taken", dupError);

        // Reload store from disk to verify persistence
        var reloadedStore = CreateStore();
        Assert.True(reloadedStore.TryGetUser("alice_voter", out var loadedUser));
        Assert.Equal("Voter", loadedUser.Role);
        Assert.Equal(PasswordVerificationResult.Success, reloadedStore.VerifyPassword(loadedUser, "Password123!"));
    }

    [Fact]
    public void DemoUserEntry_MapsInstructorToReviewerAndDefaultToCandidate()
    {
        var instructor = new DemoUserEntry
        {
            Id = Guid.NewGuid(),
            Username = "instructor",
            PasswordHash = "hash"
        }.ToUser();

        var student = new DemoUserEntry
        {
            Id = Guid.NewGuid(),
            Username = "student",
            PasswordHash = "hash"
        }.ToUser();

        Assert.Equal("Reviewer", instructor.Role);
        Assert.Equal("Candidate", student.Role);
    }

    private DemoUserStore CreateStore()
    {
        var hasher = new PasswordHasher<DemoUser>();
        var options = Options.Create(new DemoUserStoreOptions { Users = new() });
        return new DemoUserStore(hasher, options, new TestHostEnvironment(_tempDir));
    }

    private sealed class TestHostEnvironment(string contentRootPath) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "Coffeehouse.Api.Tests";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
