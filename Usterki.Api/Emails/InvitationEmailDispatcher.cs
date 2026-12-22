using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Usterki.Domain.Entities;
using Usterki.Domain.Enums;
using Usterki.Infrastructure.Persistence;

namespace Usterki.Api.Emails;

public sealed class InvitationEmailDispatcher(
    AppDbContext db, IDataProtectionProvider protection,
    IInvitationMailSender sender, ILogger<InvitationEmailDispatcher> logger)
{
    public async Task<bool> DispatchOneAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var jobs = db.Set<ResidentInvitationEmail>();
        var id = await jobs.AsNoTracking()
            .Where(x => x.State == "Queued" && x.NextAttemptAtUtc <= now &&
                (x.LeaseUntilUtc == null || x.LeaseUntilUtc <= now))
            .OrderBy(x => x.NextAttemptAtUtc).ThenBy(x => x.Id)
            .Select(x => (Guid?)x.Id).FirstOrDefaultAsync(cancellationToken);
        if (id is null) return false;
        var lease = Guid.NewGuid();
        var claimed = await jobs.Where(x => x.Id == id && x.State == "Queued" &&
                (x.LeaseUntilUtc == null || x.LeaseUntilUtc <= now))
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.LeaseId, (Guid?)lease)
                .SetProperty(x => x.LeaseUntilUtc, (DateTime?)now.AddMinutes(5))
                .SetProperty(x => x.Attempts, x => x.Attempts + 1), cancellationToken);
        if (claimed == 0) return true;

        var job = await jobs.AsNoTracking().Include(x => x.Invitation)
            .ThenInclude(x => x.Unit).ThenInclude(x => x.Building)
            .SingleAsync(x => x.Id == id && x.LeaseId == lease, cancellationToken);
        var invitation = job.Invitation;
        var validIssuer = await db.OrganizationMemberships.AnyAsync(x =>
            x.OrganizationId == invitation.Unit.Building.OrganizationId &&
            x.UserId == invitation.CreatedByUserId && x.IsActive &&
            (x.Role == OrganizationRole.Owner || x.Role == OrganizationRole.Manager) &&
            db.Users.Any(u => u.Id == x.UserId && u.IsActive), cancellationToken);
        var owned = jobs.Where(x => x.Id == id && x.LeaseId == lease);
        if (invitation.AcceptedAtUtc != null || invitation.RevokedAtUtc != null ||
            invitation.ExpiresAtUtc <= DateTime.UtcNow || !validIssuer)
        {
            await FinishAsync(owned, "Cancelled", null, cancellationToken);
            return true;
        }
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            var token = InvitationEmailQueue.Protector(protection, invitation.Id).Unprotect(job.ProtectedToken);
            await sender.SendAsync(new InvitationMail(invitation.Id, invitation.Email, token,
                invitation.ExpiresAtUtc), timeout.Token);
            await FinishAsync(owned, "Sent", DateTime.UtcNow, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            
            logger.LogWarning("Invitation email job {JobId} failed ({FailureType}), attempt {Attempt}.",
                job.Id, exception.GetType().Name, job.Attempts);
            if (job.Attempts >= 6 || exception is System.Security.Cryptography.CryptographicException)
                await FinishAsync(owned, "Failed", null, cancellationToken);
            else
                await owned.ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.LeaseId, (Guid?)null)
                    .SetProperty(x => x.LeaseUntilUtc, (DateTime?)null)
                    .SetProperty(x => x.NextAttemptAtUtc,
                        DateTime.UtcNow.AddMinutes(Math.Pow(2, job.Attempts))), cancellationToken);
        }
        return true;
    }

    private static Task<int> FinishAsync(IQueryable<ResidentInvitationEmail> query,
        string state, DateTime? sentAt, CancellationToken token) => query.ExecuteUpdateAsync(s => s
            .SetProperty(x => x.State, state).SetProperty(x => x.SentAtUtc, sentAt)
            .SetProperty(x => x.ProtectedToken, string.Empty)
            .SetProperty(x => x.LeaseId, (Guid?)null)
            .SetProperty(x => x.LeaseUntilUtc, (DateTime?)null), token);
}
