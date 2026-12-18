using Microsoft.AspNetCore.Components.Authorization;
using Usterki.Admin.Security;
using Usterki.Client;
using Usterki.Client.Members;
using Usterki.Client.Properties;
using Usterki.Client.Tickets;

namespace Usterki.Admin.Services;

public static class ServiceRegistration
{
    public const string ApiHttpClientName = "UsterkiApi";

    public static IServiceCollection AddUsterkiAdminCore(
        this IServiceCollection services, IConfiguration configuration)
    {
        var value = configuration["Api:BaseUrl"];

        if (!Uri.TryCreate(value, UriKind.Absolute, out var address) ||
            address.Scheme != Uri.UriSchemeHttps ||
            address.AbsolutePath != "/" ||
            !string.IsNullOrEmpty(address.UserInfo) ||
            !string.IsNullOrEmpty(address.Query) ||
            !string.IsNullOrEmpty(address.Fragment))
        {
            throw new InvalidOperationException(
                "Api:BaseUrl musi wskazywać katalog główny API przez HTTPS, " +
                "np. https://localhost:7226/.");
        }

        services.AddSingleton(TimeProvider.System);
        services.AddHttpClient(ApiHttpClientName, http =>
        {
            http.BaseAddress = address;
            http.Timeout = TimeSpan.FromSeconds(60);
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false
        });

        services.AddScoped(sp => sp.GetRequiredService<IHttpClientFactory>()
            .CreateClient(ApiHttpClientName));

        services.AddScoped<IRefreshTokenStore, CircuitRefreshTokenStore>();
        services.AddScoped<AuthSession>();
        services.AddScoped<ApiClient>();
        services.AddScoped<RegistrationClient>();
        services.AddScoped<AdminPropertiesClient>();
        services.AddScoped<AdminTicketsClient>();
        services.AddScoped<AdminMembersClient>();
        services.AddScoped<AuthenticationStateProvider, AdminAuthenticationStateProvider>();
        return services;
    }
}
