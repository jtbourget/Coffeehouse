#if DEBUG
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace Coffeehouse.Services;

/// <summary>
/// Debug-only <see cref="HttpClientHandler"/> that trusts localhost self-signed HTTPS development certificates.
/// </summary>
public class DevCertificateHandler : HttpClientHandler
{
    /// <summary>
    /// Initializes a new instance of <see cref="DevCertificateHandler"/> with localhost certificate validation enabled.
    /// </summary>
    public DevCertificateHandler()
    {
        ServerCertificateCustomValidationCallback = ValidateLocalhostCertificate;
    }

    private static bool ValidateLocalhostCertificate(
        HttpRequestMessage request,
        X509Certificate2? cert,
        X509Chain? chain,
        SslPolicyErrors errors)
    {
        if (cert != null && cert.Issuer.Equals("CN=localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return errors == SslPolicyErrors.None;
    }
}
#endif
