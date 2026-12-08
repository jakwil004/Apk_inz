using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Usterki.Client;

namespace Usterki.Admin.Security;

public sealed class AdminAuthenticationStateProvider : AuthenticationStateProvider, IDisposable
{
    private readonly AuthSession _session;

    public AdminAuthenticationStateProvider(AuthSession session)
    {
        _session = session;
        _session.Changed += SessionChanged;
    }

    public override Task<AuthenticationState> GetAuthenticationStateAsync()
    {
        var user = _session.User;
        var principal = new ClaimsPrincipal(new ClaimsIdentity());

        if (user is not null)
        {
            principal = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Name, $"{user.FirstName} {user.LastName}"),
                new Claim(ClaimTypes.Email, user.Email)
            ], "UsterkiApiSession"));
        }

        return Task.FromResult(new AuthenticationState(principal));
    }

    private void SessionChanged() =>
        NotifyAuthenticationStateChanged(GetAuthenticationStateAsync());

    public void Dispose() => _session.Changed -= SessionChanged;
}
