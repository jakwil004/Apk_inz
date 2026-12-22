namespace Usterki.Contracts.Residents;

public sealed record InvitationEmailStatusResponse(
    string State, int Attempts, DateTime? SentAtUtc, bool SenderEnabled);
