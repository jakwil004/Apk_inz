using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Logging;
using Usterki.Client;
using Usterki.Client.Notifications;
using Usterki.Client.Tickets;
using Usterki.Client.Residents;
using Usterki.Mobile.Services;

namespace Usterki.Mobile;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>().ConfigureFonts(fonts =>
            fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular"));
        builder.Services.AddMauiBlazorWebView();
#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif
        builder.Services.AddSingleton<HttpClient>(_ => ApiConnection.CreateHttpClient());
        builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
        builder.Services.AddSingleton<IRefreshTokenStore>(_ => new SecureRefreshTokenStore(ApiConnection.BaseAddress));
        builder.Services.AddSingleton<AuthSession>();
        builder.Services.AddSingleton<ApiClient>();
        builder.Services.AddSingleton<TicketsClient>();
        builder.Services.AddAuthorizationCore();
        builder.Services.AddCascadingAuthenticationState();
        builder.Services.AddScoped<MobileAuthenticationStateProvider>();
        builder.Services.AddScoped<AuthenticationStateProvider>(services =>
            services.GetRequiredService<MobileAuthenticationStateProvider>());
        builder.Services.AddSingleton<NativePhotoService>();
        builder.Services.AddSingleton<TechnicianTicketsClient>();
        builder.Services.AddSingleton<RegistrationClient>();
        builder.Services.AddSingleton<ResidentInvitationsClient>();
        builder.Services.AddSingleton<NotificationsClient>();
        builder.Services.AddSingleton<PushDevicesClient>();
        builder.Services.AddSingleton<PendingInvitationStore>();
        builder.Services.AddSingleton<MobilePushCoordinator>();
#if ANDROID
        builder.Services.AddSingleton<IPushPlatform, AndroidPushPlatform>();
#else
        builder.Services.AddSingleton<IPushPlatform, UnsupportedPushPlatform>();
#endif
        return builder.Build();
    }
}
