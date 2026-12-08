using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Usterki.Admin.Services;
using Usterki.Client;
using Usterki.Contracts.Auth;
using Xunit;

namespace Usterki.Client.Tests;

public sealed class AdminSessionIsolationTests
{
    [Fact]
    public async Task SeparateScopes_KeepUsersAndTokensIsolated()
    {
        using var provider = CreateProvider();
        using var scopeA = provider.CreateScope();
        using var scopeB = provider.CreateScope();
        var sessionA = scopeA.ServiceProvider.GetRequiredService<AuthSession>();
        var sessionB = scopeB.ServiceProvider.GetRequiredService<AuthSession>();
        var storeA = scopeA.ServiceProvider.GetRequiredService<IRefreshTokenStore>();
        var storeB = scopeB.ServiceProvider.GetRequiredService<IRefreshTokenStore>();

        Assert.NotSame(sessionA, sessionB);
        Assert.NotSame(storeA, storeB);

        await Task.WhenAll(
            sessionA.LoginAsync(Login("owner.a@example.test")),
            sessionB.LoginAsync(Login("owner.b@example.test")));

        Assert.Equal(FakeServer.UserA, sessionA.User!.Id);
        Assert.Equal(FakeServer.UserB, sessionB.User!.Id);
        Assert.NotNull(await storeA.ReadAsync());
        Assert.NotNull(await storeB.ReadAsync());
        Assert.NotEqual(await storeA.ReadAsync(), await storeB.ReadAsync());

        var profileA = await scopeA.ServiceProvider.GetRequiredService<ApiClient>()
            .GetAsync<CurrentUserResponse>("api/auth/me");
        var profileB = await scopeB.ServiceProvider.GetRequiredService<ApiClient>()
            .GetAsync<CurrentUserResponse>("api/auth/me");
        Assert.Equal(FakeServer.UserA, profileA.Id);
        Assert.Equal(FakeServer.UserB, profileB.Id);

        await sessionA.LogoutAsync();
        Assert.Null(sessionA.User);
        Assert.Null(await storeA.ReadAsync());
        Assert.Equal(FakeServer.UserB, sessionB.User!.Id);
        Assert.NotNull(await storeB.ReadAsync());

        var stillB = await scopeB.ServiceProvider.GetRequiredService<ApiClient>()
            .GetAsync<CurrentUserResponse>("api/auth/me");
        Assert.Equal(FakeServer.UserB, stillB.Id);
    }

    [Fact]
    public async Task AuthenticationState_DoesNotPromoteOrganizationRolesToGlobalRoles()
    {
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var session = scope.ServiceProvider.GetRequiredService<AuthSession>();
        var stateProvider = scope.ServiceProvider.GetRequiredService<AuthenticationStateProvider>();
        Assert.False((await stateProvider.GetAuthenticationStateAsync()).User.Identity!.IsAuthenticated);

        await session.LoginAsync(Login("owner.a@example.test"));
        var state = await stateProvider.GetAuthenticationStateAsync();
        Assert.True(state.User.Identity!.IsAuthenticated);
        Assert.Equal(FakeServer.UserA.ToString(),
            state.User.FindFirst(ClaimTypes.NameIdentifier)?.Value);
        Assert.DoesNotContain(state.User.Claims, claim => claim.Type == ClaimTypes.Role);
        Assert.Equal("Owner", Assert.Single(session.User!.Organizations).Role);

        await session.LogoutAsync();
        Assert.False((await stateProvider.GetAuthenticationStateAsync()).User.Identity!.IsAuthenticated);
    }

    [Fact]
    public void AuthSession_IsScoped_AndCannotBeResolvedFromRoot()
    {
        using var provider = CreateProvider();
        Assert.Throws<InvalidOperationException>(
            () => provider.GetRequiredService<AuthSession>());
    }

    [Fact]
    public async Task Delete_Accepts204WithoutJson_AndKeepsSession()
    {
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var session = scope.ServiceProvider.GetRequiredService<AuthSession>();
        await session.LoginAsync(Login("owner.a@example.test"));

        await scope.ServiceProvider.GetRequiredService<ApiClient>().DeleteAsync(
            $"api/organizations/{Guid.NewGuid():D}/invitations/{Guid.NewGuid():D}");

        Assert.NotNull(session.User);
    }

    private static LoginRequest Login(string email) => new()
    {
        Email = email,
        Password = "TestPassword123!"
    };

    private static ServiceProvider CreateProvider()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Api:BaseUrl"] = "https://localhost:7226/"
            }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddUsterkiAdminCore(configuration);
        services.AddHttpClient(ServiceRegistration.ApiHttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new FakeServer());
        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });
    }

    private sealed class FakeServer : HttpMessageHandler
    {
        public static readonly Guid UserA = Guid.Parse("c5c08310-27f0-47da-9a9d-eefb28c00e01");
        public static readonly Guid UserB = Guid.Parse("c5c08310-27f0-47da-9a9d-eefb28c00e02");

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/api/auth/login")
            {
                var login = await request.Content!.ReadFromJsonAsync<LoginRequest>(
                    cancellationToken: cancellationToken);
                var userId = login!.Email == "owner.a@example.test" ? UserA : UserB;
                var now = DateTime.UtcNow;
                return Json(new AuthResponse(
                    $"access-{userId:D}", now.AddMinutes(15),
                    $"refresh-{userId:D}-{Guid.NewGuid():N}", now.AddDays(30)));
            }

            var bearer = request.Headers.Authorization;
            var value = bearer?.Parameter;
            if (bearer?.Scheme != "Bearer" || value is null ||
                !value.StartsWith("access-", StringComparison.Ordinal) ||
                !Guid.TryParse(value["access-".Length..], out var id))
            {
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            }

            if (path == "/api/auth/me")
            {
                var isA = id == UserA;
                return Json(new CurrentUserResponse(id,
                    isA ? "owner.a@example.test" : "owner.b@example.test",
                    isA ? "Anna" : "Jan", "Testowy",
                    new[] { new OrganizationMembershipResponse(id, "Organizacja testowa", "Owner") }));
            }

            if (path == "/api/auth/logout" || request.Method == HttpMethod.Delete)
                return new HttpResponseMessage(HttpStatusCode.NoContent);

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json<T>(T body) =>
            new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
    }
}
