using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using Google.Apis.Auth.OAuth2;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Usterki.Infrastructure.Notifications;

namespace Usterki.Api.Emails;

public static class FirebaseDeliveryRegistration
{
    public static IServiceCollection AddFirebaseDelivery(this IServiceCollection services, IConfiguration configuration)
    {
        if (!configuration.GetValue<bool>("Firebase:Enabled")) return services;
        services.RemoveAll<FirebaseMessaging>();
        services.RemoveAll<IPushSender>();
        services.AddSingleton(_ =>
        {
            var app = FirebaseApp.DefaultInstance ?? FirebaseApp.Create(new AppOptions
            {
                Credential = GoogleCredential.GetApplicationDefault(),
                ProjectId = configuration["Firebase:ProjectId"]
            });
            return FirebaseMessaging.GetMessaging(app);
        });
        services.AddSingleton<IPushSender, FirebasePushSender>();
        return services;
    }
}
