using Microsoft.AspNetCore.DataProtection;
using Usterki.Domain.Entities;
using Usterki.Infrastructure.Persistence;

namespace Usterki.Api.Emails;

public sealed class InvitationEmailQueue(AppDbContext db, IDataProtectionProvider protection)
{
    public void Stage(ResidentInvitation invitation, string token)
    {
        db.Set<ResidentInvitationEmail>().Add(new ResidentInvitationEmail
        {
            InvitationId = invitation.Id,
            ProtectedToken = Protector(protection, invitation.Id).Protect(token)
        });
    }

    public static IDataProtector Protector(IDataProtectionProvider provider, Guid invitationId) =>
        provider.CreateProtector("Usterki.InvitationEmail.v1", invitationId.ToString("D"));
}
