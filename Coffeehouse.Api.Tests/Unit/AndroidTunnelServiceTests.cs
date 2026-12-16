using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Coffeehouse.Api.Setup;
using Microsoft.Extensions.Logging.Abstractions;

namespace Coffeehouse.Api.Tests.Unit;

public class AndroidTunnelServiceTests
{
    [Fact]
    public async Task Refresh_TunnelsEveryReadyPhysicalDevice_EvenIfOneFails()
    {
        using var adb = new FakeAdbServer("broken\tdevice\nphone\tdevice\nemulator-5554\tdevice\nlocked\tunauthorized\n");
        using var service = new AndroidTunnelService(NullLogger<AndroidTunnelService>.Instance, adb.Port);

        await service.RefreshAsync(CancellationToken.None);

        Assert.Equal(
            new[]
            {
                "host:devices",
                "host:transport:broken",
                "host:transport:phone",
                "reverse:forward:tcp:5032;tcp:5032"
            },
            adb.Requests);
    }

    /// <summary>Answers the few adb requests the service makes; the device "broken" always fails.</summary>
    private sealed class FakeAdbServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly string _devices;

        public FakeAdbServer(string devices)
        {
            _devices = devices;
            _listener.Start();
            _ = AcceptAsync();
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public List<string> Requests { get; } = new();

        private async Task AcceptAsync()
        {
            try
            {
                while (true)
                {
                    using var client = await _listener.AcceptTcpClientAsync();
                    await ServeAsync(client.GetStream());
                }
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
            {
                // Stopped by Dispose.
            }
        }

        private async Task ServeAsync(NetworkStream stream)
        {
            var header = new byte[4];
            while (await stream.ReadAtLeastAsync(header, 4, throwOnEndOfStream: false) == 4)
            {
                var body = new byte[int.Parse(Encoding.ASCII.GetString(header), NumberStyles.HexNumber)];
                await stream.ReadExactlyAsync(body);
                var request = Encoding.UTF8.GetString(body);
                Requests.Add(request);

                var reply = request switch
                {
                    "host:devices" => $"OKAY{_devices.Length:X4}{_devices}",
                    "host:transport:broken" => "FAIL0007offline",
                    _ when request.StartsWith("reverse:") => "OKAYOKAY",
                    _ => "OKAY"
                };
                await stream.WriteAsync(Encoding.UTF8.GetBytes(reply));
            }
        }

        public void Dispose() => _listener.Dispose();
    }
}
