namespace Usterki.Api.Emails;

public sealed class InvitationEmailOptions
{
    public bool Enabled { get; set; }
    public string LandingPageUrl { get; set; } = "https://localhost:7227/invite/index.html";
    public string FromAddress { get; set; } = "usterki@example.test";
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 1025;
    public string Security { get; set; } = "StartTls";
    public string UserName { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string KeyRingPath { get; set; } = string.Empty;

    public static bool IsValid(InvitationEmailOptions options, bool development)
    {
        if (!Uri.TryCreate(options.LandingPageUrl, UriKind.Absolute, out var uri) ||
            uri.Scheme != "https" || !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            return false;
        if (!System.Net.Mail.MailAddress.TryCreate(options.FromAddress, out _)) return false;
        if (options.Port is < 1 or > 65535 || string.IsNullOrWhiteSpace(options.Host)) return false;
        if (options.Security is not ("StartTls" or "SslOnConnect" or "None")) return false;
        if (options.Security == "None" && (!development ||
            options.Host is not ("localhost" or "127.0.0.1" or "::1"))) return false;
        return true;
    }
}
