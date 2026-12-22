namespace Usterki.Client.Residents;

public static class InvitationLink
{
    public static bool IsValidToken(string? token)
    {
        if (token is null || token.Length is < 40 or > 200 || token.Any(char.IsWhiteSpace)) return false;
        Span<byte> bytes = stackalloc byte[150];
        return Convert.TryFromBase64String(token, bytes, out var length) && length == 64;
    }

    public static bool TryParse(string? value, out string token)
    {
        token = string.Empty;
        if (value is null || value.Length > 1024 || !Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme != "usterki" || uri.Host != "invite" || !uri.IsDefaultPort ||
            uri.UserInfo.Length != 0 || uri.AbsolutePath is not ("" or "/") || uri.Fragment.Length != 0 ||
            !uri.Query.StartsWith("?token=", StringComparison.Ordinal) || uri.Query.Contains('&')) return false;
        try
        {
            var candidate = Uri.UnescapeDataString(uri.Query[7..]);
            if (!IsValidToken(candidate)) return false;
            token = candidate;
            return true;
        }
        catch (UriFormatException) { return false; }
    }
}
