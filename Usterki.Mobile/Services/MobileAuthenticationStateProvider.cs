using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Usterki.Client;

namespace Usterki.Mobile.Services;

public sealed class MobileAuthenticationStateProvider
    : AuthenticationStateProvider, IDisposable
{
    private readonly AuthSession _session;

    public MobileAuthenticationStateProvider(AuthSession session)
    {
        _session = session;
        _session.Changed += OnSessionChanged;
    }

    public override Task<AuthenticationState>
        GetAuthenticationStateAsync()
    {
        var user = _session.User;

        if (user is null)
        {
            return Task.FromResult(
                new AuthenticationState(
                    new ClaimsPrincipal(new ClaimsIdentity())));
        }

        var name = $"{user.FirstName} {user.LastName}".Trim();

        var identity = new ClaimsIdentity(
            new[]
            {
                new Claim(
                    ClaimTypes.NameIdentifier,
                    user.Id.ToString()),

                new Claim(
                    ClaimTypes.Name,
                    string.IsNullOrWhiteSpace(name) ? user.Email : name),

                new Claim(ClaimTypes.Email, user.Email)
            },
            authenticationType: "ApiSession");

        return Task.FromResult(
            new AuthenticationState(new ClaimsPrincipal(identity)));
    }

    private void OnSessionChanged()
    {
        NotifyAuthenticationStateChanged(
            GetAuthenticationStateAsync());
    }

    public void Dispose()
    {
        _session.Changed -= OnSessionChanged;
    }
}