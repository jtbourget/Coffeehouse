using Coffeehouse.Api.Authentication;
using Coffeehouse.Api.Models;
using Coffeehouse.Api.Repositories;
using Coffeehouse.Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Coffeehouse.Api.Tests.Integration;

/// <summary>
/// Custom <see cref="WebApplicationFactory{TEntryPoint}"/> that hosts Coffeehouse.Api in memory
/// using an isolated temporary JSON store, an isolated registered-users directory, and in-memory
/// test doubles for SQL-backed repositories so integration tests run fast without SQL Server or Docker.
/// </summary>
public class CoffeehouseWebApplicationFactory : WebApplicationFactory<Program>
{
    public const string TestSigningKey = "CoffeehouseIntegrationTestSigningKey_MinimumLength32Chars!";
    public const string TestReviewerUsername = "instructor";
    public const string TestReviewerPassword = "ReviewerPassword123!";

    private readonly string _tempDirectory = Path.Combine(
        Path.GetTempPath(),
        "coffeehouse-integration-tests",
        Guid.NewGuid().ToString("N"));

    private readonly List<string> _createdVideoRelativeUrls = new();
    private readonly object _cleanupLock = new();

    public CoffeehouseWebApplicationFactory()
    {
        Directory.CreateDirectory(_tempDirectory);
        JsonFilePath = Path.Combine(_tempDirectory, "CandidateProfiles.json");
    }

    public string JsonFilePath { get; }

    public InMemoryAddressRepository AddressRepository { get; } = new();

    public InMemoryFavoritesRepository FavoritesRepository { get; } = new();

    public InMemoryElectionRepository ElectionRepository { get; } = new();

    public void TrackCreatedVideoUrl(string? videoUrl)
    {
        if (string.IsNullOrWhiteSpace(videoUrl))
        {
            return;
        }

        lock (_cleanupLock)
        {
            _createdVideoRelativeUrls.Add(videoUrl);
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        // Configure host settings before Program.cs reads DataSource/Authentication options.
        builder.UseSetting("DataSource:Provider", "Json");
        builder.UseSetting("DataSource:JsonFilePath", JsonFilePath);
        builder.UseSetting("DataSource:AutoStartDocker", "false");
        builder.UseSetting("DataSource:MigrateOnStartup", "false");
        builder.UseSetting("Authentication:Enabled", "true");
        builder.UseSetting("Authentication:Issuer", "CoffeehouseTeachingApi");
        builder.UseSetting("Authentication:Audience", "CoffeehouseStudents");
        builder.UseSetting("Authentication:SigningKey", TestSigningKey);
        builder.UseSetting("Authentication:AutoGenerateSigningKey", "false");

        builder.ConfigureTestServices(services =>
        {
            // Isolate DemoUserStore registrations in _tempDirectory so repo Data/RegisteredUsers.json stays untouched,
            // and provide a deterministic Reviewer account for integration tests.
            services.RemoveAll<DemoUserStore>();
            services.AddSingleton<DemoUserStore>(sp =>
            {
                var hasher = sp.GetRequiredService<PasswordHasher<DemoUser>>();
                var seededUser = new DemoUser
                {
                    Id = Guid.Parse("66666666-7777-8888-9999-000000000000"),
                    Username = TestReviewerUsername,
                    PasswordHash = string.Empty,
                    Role = "Reviewer"
                };
                var options = Options.Create(new DemoUserStoreOptions
                {
                    Users = new List<DemoUserEntry>
                    {
                        new()
                        {
                            Id = seededUser.Id,
                            Username = TestReviewerUsername,
                            PasswordHash = hasher.HashPassword(seededUser, TestReviewerPassword),
                            Role = "Reviewer"
                        }
                    }
                });
                return new DemoUserStore(hasher, options, new TempHostEnvironment(_tempDirectory));
            });

            // Replace SQL Server repositories used by tested endpoints with fast in-memory test doubles.
            services.RemoveAll<IAddressRepository>();
            services.AddSingleton<IAddressRepository>(AddressRepository);

            services.RemoveAll<IFavoritesRepository>();
            services.AddSingleton<IFavoritesRepository>(FavoritesRepository);

            services.RemoveAll<IElectionRepository>();
            services.AddSingleton<IElectionRepository>(ElectionRepository);

            services.RemoveAll<NotificationReadStore>();
            services.AddSingleton<NotificationReadStore>(_ => new NotificationReadStore(new TempHostEnvironment(_tempDirectory)));
        });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            try
            {
                var env = Services.GetService<IWebHostEnvironment>();
                var webRoot = env?.WebRootPath;
                if (!string.IsNullOrWhiteSpace(webRoot))
                {
                    lock (_cleanupLock)
                    {
                        foreach (var url in _createdVideoRelativeUrls)
                        {
                            var relative = url.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
                            var fullPath = Path.Combine(webRoot, relative);
                            if (File.Exists(fullPath))
                            {
                                File.Delete(fullPath);
                            }
                        }
                    }
                }
            }
            catch
            {
                // Ignore cleanup errors when host did not start.
            }

            try
            {
                if (Directory.Exists(_tempDirectory))
                {
                    Directory.Delete(_tempDirectory, recursive: true);
                }
            }
            catch
            {
                // Ignore temp file lock cleanup errors on test teardown.
            }
        }

        base.Dispose(disposing);
    }

    private sealed class TempHostEnvironment : IHostEnvironment
    {
        public TempHostEnvironment(string contentRootPath)
        {
            ContentRootPath = contentRootPath;
            ContentRootFileProvider = new NullFileProvider();
        }

        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Coffeehouse.Api.Tests";
        public string ContentRootPath { get; set; }
        public IFileProvider ContentRootFileProvider { get; set; }
    }

    public sealed class InMemoryAddressRepository : IAddressRepository
    {
        private readonly Dictionary<string, UserAddress> _addresses = new(StringComparer.OrdinalIgnoreCase);
        private readonly object _sync = new();
        private int _nextId = 1;

        public Task<UserAddress?> GetAddressAsync(string? username = null)
        {
            var key = NormalizeKey(username);
            lock (_sync)
            {
                if (_addresses.TryGetValue(key, out var existing))
                {
                    return Task.FromResult<UserAddress?>(Clone(existing));
                }

                return Task.FromResult<UserAddress?>(null);
            }
        }

        public Task<UserAddress> SaveAddressAsync(UserAddress address, string? username = null)
        {
            var key = NormalizeKey(username);
            lock (_sync)
            {
                if (!_addresses.TryGetValue(key, out var stored))
                {
                    stored = new UserAddress
                    {
                        Id = _nextId++,
                        Username = string.IsNullOrWhiteSpace(username) ? null : username.Trim()
                    };
                    _addresses[key] = stored;
                }

                stored.Street = address.Street;
                stored.City = address.City;
                stored.State = address.State;
                stored.ZipCode = address.ZipCode;

                return Task.FromResult(Clone(stored));
            }
        }

        private static string NormalizeKey(string? username) =>
            string.IsNullOrWhiteSpace(username) ? "__anonymous__" : username.Trim();

        private static UserAddress Clone(UserAddress source) => new()
        {
            Id = source.Id,
            Username = source.Username,
            Street = source.Street,
            City = source.City,
            State = source.State,
            ZipCode = source.ZipCode
        };
    }

    public sealed class InMemoryFavoritesRepository : IFavoritesRepository
    {
        private readonly Dictionary<(string User, int ContestId), FavoriteCandidate> _favorites = new();
        private readonly object _sync = new();
        private int _nextId = 1;

        public Task<IEnumerable<FavoriteCandidate>> GetFavoritesForElectionAsync(int electionId, string username)
        {
            lock (_sync)
            {
                return Task.FromResult<IEnumerable<FavoriteCandidate>>(
                    _favorites.Where(f => f.Key.User == username).Select(f => f.Value).ToList());
            }
        }

        public Task<bool> SetFavoriteAsync(int contestId, int candidateId, string username)
        {
            lock (_sync)
            {
                _favorites[(username, contestId)] = new FavoriteCandidate
                {
                    Id = _nextId++,
                    Username = username,
                    ContestId = contestId,
                    CandidateId = candidateId
                };
            }
            return Task.FromResult(true);
        }

        public Task RemoveFavoriteAsync(int contestId, string username)
        {
            lock (_sync)
            {
                _favorites.Remove((username, contestId));
            }
            return Task.CompletedTask;
        }
    }

    public sealed class InMemoryElectionRepository : IElectionRepository
    {
        private readonly List<Election> _elections = new();
        private readonly object _sync = new();

        public void SetElections(IEnumerable<Election> elections)
        {
            lock (_sync)
            {
                _elections.Clear();
                _elections.AddRange(elections);
            }
        }

        public Task<IEnumerable<Election>> GetAllAsync()
        {
            lock (_sync)
            {
                return Task.FromResult<IEnumerable<Election>>(_elections.ToList());
            }
        }

        public Task<Election?> GetByIdAsync(int id)
        {
            lock (_sync)
            {
                return Task.FromResult(_elections.FirstOrDefault(e => e.Id == id));
            }
        }
    }
}
