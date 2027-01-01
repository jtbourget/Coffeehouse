using System.Net;
using System.Text;
using Coffeehouse.Api.Data;
using Coffeehouse.Api.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Coffeehouse.Api.Tests.Unit;

/// <summary>Answers HTTP requests from a delegate and records the requested URLs.</summary>
internal sealed class StubHttpHandler(Func<string, (HttpStatusCode Status, string Body)> respond) : HttpMessageHandler
{
    public const string EmptyResults = """{"results":[]}""";

    public List<string> Urls { get; } = new();

    public (HttpStatusCode Status, string Body) Respond(string url) => respond(url);

    /// <summary>Files that aren't text, by the end of their URL.</summary>
    public Dictionary<string, byte[]> Files { get; } = new();

    public static StubHttpHandler Returning(string body, HttpStatusCode status = HttpStatusCode.OK) => new(_ => (status, body));

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.AbsoluteUri;
        lock (Urls) Urls.Add(url);
        if (Files.FirstOrDefault(f => url.EndsWith(f.Key)).Value is { } file)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file) });
        }
        var (status, body) = respond(url);
        return Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        });
    }
}

internal static class BallotServices
{
    public static GeocodioService Geocodio(HttpMessageHandler handler, string? apiKey = "test-key") =>
        new(new HttpClient(handler), new MemoryCache(new MemoryCacheOptions()), Config("GeocodioApiKey", apiKey), NullLogger<GeocodioService>.Instance);

    public static FecCandidateService Fec(HttpMessageHandler handler) =>
        new(new HttpClient(handler), new MemoryCache(new MemoryCacheOptions()), Config("FecApiKey", "test-key"),
            NullLogger<FecCandidateService>.Instance);

    public static ConnecticutElections Connecticut(HttpMessageHandler handler) =>
        new(new HttpClient(handler), new MemoryCache(new MemoryCacheOptions()), NullLogger<ConnecticutElections>.Instance);

    public static DelawareElections Delaware(HttpMessageHandler handler) =>
        new(new HttpClient(handler), new MemoryCache(new MemoryCacheOptions()), NullLogger<DelawareElections>.Instance);

    public static HawaiiElections Hawaii(HttpMessageHandler handler) =>
        new(new HttpClient(handler), new MemoryCache(new MemoryCacheOptions()), NullLogger<HawaiiElections>.Instance);

    public static MinnesotaElectionFiles Minnesota(HttpMessageHandler handler) =>
        new(new HttpClient(handler), new MemoryCache(new MemoryCacheOptions()), NullLogger<MinnesotaElectionFiles>.Instance);

    public static NorthCarolinaElectionFiles NorthCarolina(HttpMessageHandler handler) =>
        new(new HttpClient(handler), new MemoryCache(new MemoryCacheOptions()), NullLogger<NorthCarolinaElectionFiles>.Instance);

    public static OklahomaElections Oklahoma(HttpMessageHandler handler) =>
        new(new HttpClient(handler), new MemoryCache(new MemoryCacheOptions()), NullLogger<OklahomaElections>.Instance);

    public static SouthCarolinaElections SouthCarolina(HttpMessageHandler handler) =>
        new(new HttpClient(handler), new MemoryCache(new MemoryCacheOptions()), NullLogger<SouthCarolinaElections>.Instance);

    public static VirginiaElections Virginia(HttpMessageHandler handler) =>
        new(new HttpClient(handler), new MemoryCache(new MemoryCacheOptions()), NullLogger<VirginiaElections>.Instance);

    public static WashingtonElections Washington(HttpMessageHandler handler, IMemoryCache? cache = null, TimeSpan? patience = null) =>
        new(new HttpClient(handler), cache ?? new MemoryCache(new MemoryCacheOptions()), NullLogger<WashingtonElections>.Instance)
        {
            Patience = patience ?? TimeSpan.FromMinutes(1)
        };

    public static WestVirginiaElections WestVirginia(HttpMessageHandler handler) =>
        new(new HttpClient(handler), new MemoryCache(new MemoryCacheOptions()), NullLogger<WestVirginiaElections>.Instance);

    public static WisconsinSchoolReferendums Wisconsin(HttpMessageHandler handler) =>
        new(new HttpClient(handler), new MemoryCache(new MemoryCacheOptions()), NullLogger<WisconsinSchoolReferendums>.Instance);

    public static WisconsinBallots WisconsinBallots(HttpMessageHandler handler, IMemoryCache? cache = null) =>
        new(new HttpClient(handler), cache ?? new MemoryCache(new MemoryCacheOptions()), NullLogger<WisconsinBallots>.Instance);

    private static IConfiguration Config(string key, string? value) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [key] = value }).Build();
}

/// <summary>An AppDbContext schema in a private in-memory SQLite database, so relational constraints apply.</summary>
internal sealed class SqliteDatabase : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public SqliteDatabase()
    {
        _connection.Open();
        using var context = CreateContext();
        context.Database.EnsureCreated();
    }

    public void Configure(DbContextOptionsBuilder options) => options.UseSqlite(_connection);

    public AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>();
        Configure(options);
        return new AppDbContext(options.Options);
    }

    public void Dispose() => _connection.Dispose();
}
