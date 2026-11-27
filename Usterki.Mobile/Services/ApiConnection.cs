using System.Net.Security;
using System.Security.Cryptography;
using Microsoft.Maui.Devices;

namespace Usterki.Mobile.Services;

public static class ApiConnection
{
#if DEBUG
    private const string DevelopmentCertificateSha256 =
        "8CADA33FED2C684C72ADDE7C8A633467E704B5925AEB47CD3A545B3A195C83A4";
#endif

    public static Uri BaseAddress
    {
        get
        {
#if DEBUG
            return DeviceInfo.Platform == DevicePlatform.Android
                ? new Uri("https://10.0.2.2:7226/")
                : new Uri("https://localhost:7226/");
#else
            throw new InvalidOperationException(
                "Przed wydaniem aplikacji skonfiguruj adres produkcyjnego API.");
#endif
        }
    }

    public static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false
        };

#if DEBUG
        var expectedHash = Convert.FromHexString(
            DevelopmentCertificateSha256);

        if (expectedHash.Length != 32)
        {
            throw new InvalidOperationException(
                "Nieprawidłowy odcisk SHA-256 certyfikatu.");
        }

        handler.ServerCertificateCustomValidationCallback =
            (request, certificate, chain, errors) =>
            {
                if (errors == SslPolicyErrors.None)
                {
                    return true;
                }

                var uri = request.RequestUri;

                if (certificate is null ||
                    uri is null ||
                    uri.Scheme != Uri.UriSchemeHttps ||
                    uri.Port != 7226 ||
                    (uri.Host != "10.0.2.2" &&
                     uri.Host != "localhost"))
                {
                    return false;
                }

                var now = DateTime.UtcNow;

                if (now < certificate.NotBefore.ToUniversalTime() ||
                    now > certificate.NotAfter.ToUniversalTime())
                {
                    return false;
                }

                var actualHash = SHA256.HashData(certificate.RawData);

                return CryptographicOperations.FixedTimeEquals(
                    expectedHash,
                    actualHash);
            };
#endif

        return new HttpClient(handler)
        {
            BaseAddress = BaseAddress,
            Timeout = TimeSpan.FromSeconds(30)
        };
    }
}