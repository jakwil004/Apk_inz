using Microsoft.AspNetCore.DataProtection;

namespace Usterki.Api.Emails;

public static class InvitationEmailRegistration
{
    public static IServiceCollection AddInvitationEmails(this IServiceCollection services,
        IConfiguration configuration, IWebHostEnvironment environment)
    {
        var section = configuration.GetSection("InvitationEmail");
        services.AddOptions<InvitationEmailOptions>().Bind(section)
            .Validate(x => InvitationEmailOptions.IsValid(x, environment.IsDevelopment()),
                "Invalid InvitationEmail configuration.").ValidateOnStart();
        var path = section[nameof(InvitationEmailOptions.KeyRingPath)];
        if (string.IsNullOrWhiteSpace(path))
        {
            if (!environment.IsDevelopment() && !environment.IsEnvironment("Testing"))
                throw new InvalidOperationException("Configure InvitationEmail:KeyRingPath outside the repository.");
            path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Usterki", "DataProtectionKeys");
        }
        if (!Path.IsPathFullyQualified(path)) throw new InvalidOperationException("KeyRingPath must be absolute.");
        Directory.CreateDirectory(path);
        var dataProtection = services.AddDataProtection().SetApplicationName("Usterki.Api")
            .PersistKeysToFileSystem(new DirectoryInfo(path));
        if (OperatingSystem.IsWindows()) dataProtection.ProtectKeysWithDpapi();
        services.AddScoped<InvitationEmailQueue>();
        services.AddScoped<IInvitationMailSender, SmtpInvitationMailSender>();
        services.AddScoped<InvitationEmailDispatcher>();
        services.AddHostedService<InvitationEmailWorker>();
        return services;
    }
}
