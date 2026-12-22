namespace Usterki.Domain.Entities;

public sealed class ResidentInvitationEmail
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid InvitationId { get; set; }
    public ResidentInvitation Invitation { get; set; } = null!;
    public string ProtectedToken { get; set; } = string.Empty;
    public string State { get; set; } = "Queued";
    public int Attempts { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime NextAttemptAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? SentAtUtc { get; set; }
    public Guid? LeaseId { get; set; }
    public DateTime? LeaseUntilUtc { get; set; }
}
