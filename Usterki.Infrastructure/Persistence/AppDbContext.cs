using System;
using System.Collections.Generic;
using System.Text;

using Microsoft.EntityFrameworkCore;
using Usterki.Domain.Entities;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Usterki.Infrastructure.Identity;

namespace Usterki.Infrastructure.Persistence;

public class AppDbContext : IdentityUserContext<ApplicationUser, Guid>
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<Building> Buildings => Set<Building>();
    public DbSet<Unit> Units => Set<Unit>();
    public DbSet<OrganizationMembership> OrganizationMemberships => Set<OrganizationMembership>();
    public DbSet<UserSession> UserSessions => Set<UserSession>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<ResidentInvitation> ResidentInvitations => Set<ResidentInvitation>();
    public DbSet<UnitResident> UnitResidents => Set<UnitResident>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketStatusHistory> TicketStatusHistories => Set<TicketStatusHistory>();
    public DbSet<TicketComment> TicketComments => Set<TicketComment>();
    public DbSet<TicketPhoto> TicketPhotos => Set<TicketPhoto>();
    public DbSet<TicketAssignmentHistory> TicketAssignmentHistories => Set<TicketAssignmentHistory>();
    public DbSet<UserNotification> UserNotifications=> Set<UserNotification>();
    public DbSet<NotificationPushMessage> NotificationPushMessages=> Set<NotificationPushMessage>();
    public DbSet<PushDevice> PushDevices => Set<PushDevice>();
    public DbSet<TicketExportAudit> TicketExportAudits => Set<TicketExportAudit>();
    public DbSet<OrganizationAccessAudit> OrganizationAccessAudits => Set<OrganizationAccessAudit>();
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ConfigureInvitationEmails();
        modelBuilder.Entity<ApplicationUser>(entity =>
        {
            entity.Property(x => x.FirstName)
                .HasMaxLength(100)
                .IsRequired();

            entity.Property(x => x.LastName)
                .HasMaxLength(100)
                .IsRequired();

            entity.Property(x => x.CreatedAtUtc)
                .IsRequired();

            entity.HasIndex(x => x.NormalizedEmail)
                .HasDatabaseName("EmailIndex")
                .IsUnique();
        });
        modelBuilder.Entity<TicketPhoto>(entity =>
        {
            entity.HasKey(photo => photo.Id);

            entity.Property(photo => photo.ContentType)
                .HasMaxLength(50)
                .IsRequired();

            entity.HasIndex(photo => photo.StorageId)
                .IsUnique();

            entity.HasIndex(photo => new
            {
                photo.TicketId,
                photo.CreatedAtUtc
            });

            entity.HasOne(photo => photo.Ticket)
                .WithMany()
                .HasForeignKey(photo => photo.TicketId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(photo => photo.UploadedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<TicketAssignmentHistory>(entity =>
        {
            entity.ToTable("TicketAssignmentHistories");

            entity.HasKey(x => x.Id);

            entity.Property(x => x.Reason)
                .HasMaxLength(1000)
                .IsRequired();

            entity.HasIndex(x => new { x.TicketId, x.ChangedAtUtc });

            entity.HasOne(x => x.Ticket)
                .WithMany()
                .HasForeignKey(x => x.TicketId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.PreviousTechnicianId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.NewTechnicianId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.ChangedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<TicketStatusHistory>(entity =>
        {
            entity.ToTable("TicketStatusHistories");

            entity.HasKey(x => x.Id);

            entity.Property(x => x.FromStatus)
                .HasConversion<string>()
                .HasMaxLength(30);

            entity.Property(x => x.ToStatus)
                .HasConversion<string>()
                .HasMaxLength(30)
                .IsRequired();

            entity.Property(x => x.Reason)
                .HasMaxLength(1000)
                .IsRequired();

            entity.HasIndex(x => new { x.TicketId, x.ChangedAtUtc });

            entity.HasOne(x => x.Ticket)
                .WithMany()
                .HasForeignKey(x => x.TicketId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.ChangedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TicketComment>(entity =>
        {
            entity.ToTable("TicketComments");

            entity.HasKey(x => x.Id);

            entity.Property(x => x.Content)
                .HasMaxLength(4000)
                .IsRequired();

            entity.HasIndex(x => new { x.TicketId, x.CreatedAtUtc });

            entity.HasOne(x => x.Ticket)
                .WithMany()
                .HasForeignKey(x => x.TicketId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.AuthorId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<Ticket>(entity =>
        {
            entity.ToTable("Tickets");

            entity.HasKey(x => x.Id);

            entity.Property(x => x.Title)
                .HasMaxLength(150)
                .IsRequired();

            entity.Property(x => x.Version)
                .IsConcurrencyToken();

            entity.Property(x => x.Description)
                .HasMaxLength(4000)
                .IsRequired();

            entity.Property(x => x.LocationDetails)
                .HasMaxLength(200)
                .IsRequired();

            entity.Property(x => x.Category)
                .HasConversion<string>()
                .HasMaxLength(30)
                .IsRequired();

            entity.Property(x => x.Status)
                .HasConversion<string>()
                .HasMaxLength(30)
                .IsRequired();

            entity.HasOne(x => x.Unit)
                .WithMany()
                .HasForeignKey(x => x.UnitId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.ReporterId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.AssignedTechnicianId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(x => new { x.AssignedTechnicianId,x.CreatedAtUtc });

            entity.HasIndex(x => new { x.ReporterId, x.CreatedAtUtc });

            entity.HasIndex(x => new { x.UnitId, x.CreatedAtUtc });
        });

        modelBuilder.Entity<ResidentInvitation>(entity =>
        {
            entity.ToTable("ResidentInvitations");

            entity.HasKey(x => x.Id);

            entity.Property(x => x.Email)
                .HasMaxLength(256)
                .IsRequired();

            entity.Property(x => x.NormalizedEmail)
                .HasMaxLength(256)
                .IsRequired();

            entity.Property(x => x.TokenHash)
                .HasMaxLength(64)
                .IsRequired();

            entity.HasIndex(x => x.TokenHash)
                .IsUnique();

            entity.HasOne(x => x.Unit)
                .WithMany()
                .HasForeignKey(x => x.UnitId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.CreatedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<UnitResident>(entity =>
        {
            entity.ToTable("UnitResidents");

            entity.HasKey(x => new { x.UnitId, x.UserId });

            entity.HasIndex(x => x.UserId);

            entity.HasOne(x => x.Unit)
                .WithMany()
                .HasForeignKey(x => x.UnitId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OrganizationMembership>(entity =>
        {
            entity.ToTable("OrganizationMemberships");

            entity.HasKey(x => new
            {
                x.OrganizationId,
                x.UserId
            });

            entity.Property(x => x.Role)
                .HasConversion<string>()
                .HasMaxLength(30)
                .IsRequired();

            entity.Property(x => x.JoinedAtUtc)
                .IsRequired();

            entity.HasOne(x => x.Organization)
                .WithMany(x => x.Memberships)
                .HasForeignKey(x => x.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);


            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(x => x.UserId);
        });

        modelBuilder.Entity<Organization>(entity =>
        {
            entity.ToTable("Organizations");

            entity.HasKey(x => x.Id);

            entity.Property(x => x.Name)
                .HasMaxLength(200)
                .IsRequired();

            entity.Property(x => x.CreatedAtUtc)
                .IsRequired();
        });

        modelBuilder.Entity<Building>(entity =>
        {
            entity.ToTable("Buildings");

            entity.HasKey(x => x.Id);

            entity.Property(x => x.Name)
                .HasMaxLength(150)
                .IsRequired();

            entity.Property(x => x.City)
                .HasMaxLength(100)
                .IsRequired();

            entity.Property(x => x.PostalCode)
                .HasMaxLength(20)
                .IsRequired();

            entity.Property(x => x.Street)
                .HasMaxLength(150)
                .IsRequired();

            entity.Property(x => x.BuildingNumber)
                .HasMaxLength(20)
                .IsRequired();

            entity.HasOne(x => x.Organization)
                .WithMany(x => x.Buildings)
                .HasForeignKey(x => x.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Unit>(entity =>
        {
            entity.ToTable("Units");

            entity.HasKey(x => x.Id);

            entity.Property(x => x.Number)
                .HasMaxLength(20)
                .IsRequired();

            entity.HasIndex(x => new { x.BuildingId, x.Number })
                .IsUnique();

            entity.HasOne(x => x.Building)
                .WithMany(x => x.Units)
                .HasForeignKey(x => x.BuildingId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<UserSession>(entity =>
        {
            entity.ToTable("UserSessions");

            entity.HasKey(x => x.Id);

            entity.HasIndex(x => x.UserId);

            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RefreshToken>(entity =>
        {
            entity.ToTable("RefreshTokens");

            entity.HasKey(x => x.Id);

            entity.Property(x => x.TokenHash)
                .HasMaxLength(64)
                .IsRequired();

            entity.HasIndex(x => x.TokenHash)
                .IsUnique();

            entity.HasOne(x => x.Session)
                .WithMany(x => x.RefreshTokens)
                .HasForeignKey(x => x.SessionId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<UserNotification>(entity =>
        {
            entity.HasKey(notification => notification.Id);

            entity.Property(notification => notification.Type)
                .HasConversion<string>()
                .HasMaxLength(50);

            entity.Property(notification => notification.Message)
                .HasMaxLength(300)
                .IsRequired();

            entity.HasIndex(notification => new
            {
                notification.EventId,
                notification.RecipientUserId
            }).IsUnique();

            entity.HasIndex(notification => new
            {
                notification.RecipientUserId,
                notification.CreatedAtUtc
            });

            entity.HasIndex(notification => new
            {
                notification.RecipientUserId,
                notification.ReadAtUtc
            });

            entity.HasOne(notification => notification.Ticket)
                .WithMany()
                .HasForeignKey(notification => notification.TicketId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(notification => notification.RecipientUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<NotificationPushMessage>(entity =>
        {
            entity.HasKey(message => message.Id);

            entity.HasIndex(message => message.NotificationId)
                .IsUnique();

            entity.Property(message => message.CompletionReason)
                .HasMaxLength(50);

            entity.HasIndex(message => new
            {
                message.ProcessedAtUtc,
                message.NextAttemptAtUtc
            });

            entity.HasOne(message => message.Notification)
                .WithOne()
                .HasForeignKey<NotificationPushMessage>(
                    message => message.NotificationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PushDevice>(entity =>
        {
            entity.HasKey(device => device.Id);

            entity.Property(device => device.FirebaseInstallationId)
                .HasMaxLength(200)
                .IsRequired();

            entity.HasIndex(device => device.FirebaseInstallationId)
                .IsUnique();

            entity.HasIndex(device => new
            {
                device.UserId,
                device.IsActive
            });

            entity.Property(device => device.Version)
                .IsConcurrencyToken();

            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(device => device.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<UserSession>()
                .WithMany()
                .HasForeignKey(device => device.SessionId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TicketExportAudit>(entity =>
        {
            entity.HasKey(audit => audit.Id);

            entity.Property(audit => audit.Format)
                .HasMaxLength(10)
                .IsRequired();

            entity.Property(audit => audit.FiltersJson)
                .HasColumnType("text")
                .IsRequired();

            entity.HasIndex(audit => new
            {
                audit.OrganizationId,
                audit.GeneratedAtUtc
            });

            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(audit => audit.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(audit => audit.ExportedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OrganizationAccessAudit>(entity =>
        {
            entity.ToTable("OrganizationAccessAudits");

            entity.HasKey(x => x.Id);

            entity.Property(x => x.Role)
                .HasConversion<string>()
                .HasMaxLength(30)
                .IsRequired();

            entity.Property(x => x.Reason)
                .HasMaxLength(1000)
                .IsRequired();

            entity.HasIndex(x => new
            {
                x.OrganizationId,
                x.ChangedAtUtc,
                x.Id
            });

            entity.HasIndex(x => new
            {
                x.OrganizationId,
                x.TargetUserId,
                x.ChangedAtUtc
            });

            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(x => x.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.TargetUserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.ChangedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

}