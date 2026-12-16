using System.Collections.Concurrent;
using System.Net;
using Coffeehouse.Api.Services;
using Coffeehouse.Api.Tests.Unit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Coffeehouse.Api.Tests.Integration;

public class LogPrivacyTests
{
    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task PlaceLookups_DoNotLogThePlaceId(HttpStatusCode googleStatus)
    {
        var logs = new CapturingLoggerProvider();
        var google = StubHttpHandler.Returning("""{"addressComponents":[]}""", googleStatus);
        using var baseFactory = new CoffeehouseWebApplicationFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("GooglePlacesApiKey", "test-key");
            builder.ConfigureLogging(l => l.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
            builder.ConfigureServices(s =>
                s.AddHttpClient<GooglePlacesService>().ConfigurePrimaryHttpMessageHandler(() => google));
        });
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/places/details/SecretPlaceId");

        Assert.Equal(googleStatus == HttpStatusCode.OK, response.IsSuccessStatusCode);
        Assert.Contains("SecretPlaceId", Assert.Single(google.Urls));
        Assert.Contains(logs.Messages, m => m.Contains("places/details request"));
        Assert.DoesNotContain(logs.Messages, m => m.Contains("SecretPlaceId"));
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Messages { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format) =>
            Messages.Enqueue($"{format(state, ex)} {ex}");
        public void Dispose() { }
    }
}
