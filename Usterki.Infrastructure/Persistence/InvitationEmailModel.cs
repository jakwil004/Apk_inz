using Microsoft.EntityFrameworkCore;
using Usterki.Domain.Entities;

namespace Usterki.Infrastructure.Persistence;

public static class InvitationEmailModel
{
    public static void ConfigureInvitationEmails(this ModelBuilder builder)
    {
        builder.Entity<ResidentInvitationEmail>(entity =>
        {
            entity.ToTable("ResidentInvitationEmails");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.InvitationId).IsUnique();
            entity.Property(x => x.ProtectedToken).HasMaxLength(4096).IsRequired();
            entity.Property(x => x.State).HasMaxLength(20).IsRequired();
            entity.HasIndex(x => new { x.State, x.NextAttemptAtUtc });
            entity.HasOne(x => x.Invitation).WithMany()
                .HasForeignKey(x => x.InvitationId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
