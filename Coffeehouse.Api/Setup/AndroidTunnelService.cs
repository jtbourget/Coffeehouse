using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Coffeehouse.Api.Setup;

/// <summary>
/// Development only: lets physical Android devices reach this API at http://localhost:5032, like running
/// <c>adb reverse tcp:5032 tcp:5032</c> whenever a device connects. Android drops the tunnel on every disconnect,
/// so it is re-applied every few seconds. Turn it off with <c>AndroidTunnel:Enabled=false</c>.
/// </summary>
/// <remarks>
/// Talks to the adb server directly instead of running adb.exe, because an adb.exe of a different version than
/// Visual Studio's would restart the server and interrupt debugging.
/// </remarks>
public class AndroidTunnelService : BackgroundService
{
    /// <summary>Port the mobile app uses (see ApiSettings in the Coffeehouse project).</summary>
    private const int ApiPort = 5032;

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(5);

    private readonly ILogger<AndroidTunnelService> _logger;
    private readonly int _adbPort;
    private HashSet<string> _tunneled = new();

    public AndroidTunnelService(ILogger<AndroidTunnelService> logger, int adbPort = 5037)
    {
        _logger = logger;
        _adbPort = adbPort;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        var triedToStartAdb = false;

        using var timer = new PeriodicTimer(Interval);
        try
        {
            do
            {
                try
                {
                    await RefreshAsync(stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    _tunneled.Clear();
                    _logger.LogDebug(ex, "The adb server is not available.");
                    if (!triedToStartAdb)
                    {
                        triedToStartAdb = true;
                        StartAdbServer();
                    }
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // The API is shutting down.
        }
    }

    /// <summary>Opens the tunnel on every connected physical device. Safe to repeat.</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        var tunneled = new HashSet<string>();
        foreach (var serial in await GetPhysicalDevicesAsync(cancellationToken))
        {
            try
            {
                await OpenTunnelAsync(serial, cancellationToken);
                tunneled.Add(serial);
                if (!_tunneled.Contains(serial))
                {
                    _logger.LogInformation("Android device {Serial} can reach the API at http://localhost:{Port}.", serial, ApiPort);
                }
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                // One device failing (for example, while disconnecting) must not affect the others.
                _logger.LogDebug(ex, "Could not open the API tunnel on Android device {Serial}.", serial);
            }
        }
        _tunneled = tunneled;
    }

    private async Task<List<string>> GetPhysicalDevicesAsync(CancellationToken cancellationToken)
    {
        using var timeout = CreateTimeout(cancellationToken);
        using var client = await ConnectAsync(timeout.Token);
        var stream = client.GetStream();
        await SendAsync(stream, "host:devices", timeout.Token);

        // One "serial<TAB>state" per line. Emulators reach the API at 10.0.2.2 and don't need a tunnel.
        return (await ReadTextAsync(stream, timeout.Token))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t'))
            .Where(parts => parts.Length == 2 && parts[1].Trim() == "device" && !parts[0].StartsWith("emulator-"))
            .Select(parts => parts[0])
            .ToList();
    }

    private async Task OpenTunnelAsync(string serial, CancellationToken cancellationToken)
    {
        using var timeout = CreateTimeout(cancellationToken);
        using var client = await ConnectAsync(timeout.Token);
        var stream = client.GetStream();
        await SendAsync(stream, $"host:transport:{serial}", timeout.Token);
        await SendAsync(stream, $"reverse:forward:tcp:{ApiPort};tcp:{ApiPort}", timeout.Token);
        // The first status is the adb server accepting the request; this one is the device's answer.
        await ReadStatusAsync(stream, timeout.Token);
    }

    private static CancellationTokenSource CreateTimeout(CancellationToken cancellationToken)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        source.CancelAfter(CallTimeout);
        return source;
    }

    private async Task<TcpClient> ConnectAsync(CancellationToken cancellationToken)
    {
        var client = new TcpClient(AddressFamily.InterNetwork);
        try
        {
            await client.ConnectAsync(IPAddress.Loopback, _adbPort, cancellationToken);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    // adb protocol: requests and text replies are prefixed with their length as four hex digits.
    private static async Task SendAsync(Stream stream, string request, CancellationToken cancellationToken)
    {
        var length = Encoding.UTF8.GetByteCount(request);
        await stream.WriteAsync(Encoding.UTF8.GetBytes($"{length:X4}{request}"), cancellationToken);
        await ReadStatusAsync(stream, cancellationToken);
    }

    private static async Task ReadStatusAsync(Stream stream, CancellationToken cancellationToken)
    {
        var status = await ReadExactAsync(stream, 4, cancellationToken);
        if (status == "OKAY") return;

        var reason = status == "FAIL" ? await ReadTextAsync(stream, cancellationToken) : $"unexpected reply '{status}'";
        throw new IOException($"adb: {reason}");
    }

    private static async Task<string> ReadTextAsync(Stream stream, CancellationToken cancellationToken)
    {
        var length = int.Parse(await ReadExactAsync(stream, 4, cancellationToken), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return await ReadExactAsync(stream, length, cancellationToken);
    }

    private static async Task<string> ReadExactAsync(Stream stream, int count, CancellationToken cancellationToken)
    {
        var buffer = new byte[count];
        await stream.ReadExactlyAsync(buffer, cancellationToken);
        return Encoding.UTF8.GetString(buffer);
    }

    /// <summary>Starts the adb server if the Android SDK is installed, for when Visual Studio hasn't already.</summary>
    private void StartAdbServer()
    {
        var adb = new[]
            {
                Environment.GetEnvironmentVariable("ANDROID_HOME"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Android", "android-sdk"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk")
            }
            .Where(sdk => !string.IsNullOrEmpty(sdk))
            .Select(sdk => Path.Combine(sdk!, "platform-tools", OperatingSystem.IsWindows() ? "adb.exe" : "adb"))
            .FirstOrDefault(File.Exists);
        if (adb == null) return;

        try
        {
            using var process = Process.Start(new ProcessStartInfo(adb, "start-server")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not start the adb server.");
        }
    }
}
