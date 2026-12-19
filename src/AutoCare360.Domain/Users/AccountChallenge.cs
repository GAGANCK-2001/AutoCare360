using AutoCare360.Domain.Common;

namespace AutoCare360.Domain.Users;

public enum ChallengePurpose { Activation, Recovery }

public sealed class AccountChallenge : Entity
{
    private AccountChallenge() { }

    public AccountChallenge(UserAccount account, ChallengePurpose purpose, byte[] verifier, DateTime expiresAtUtc)
    {
        if (verifier.Length != 32) throw new ArgumentException("Invalid challenge verifier.");
        (TenantId, UserId, SecurityVersion) = (account.TenantId, account.Id, account.SecurityVersion);
        (Purpose, Verifier, ExpiresAtUtc) = (purpose, verifier.ToArray(), expiresAtUtc);
    }

    public Guid TenantId { get; private set; }
    public Guid UserId { get; private set; }
    public long SecurityVersion { get; private set; }
    public ChallengePurpose Purpose { get; private set; }
    public byte[] Verifier { get; private set; } = [];
    public DateTime ExpiresAtUtc { get; private set; }
    public DateTime? ConsumedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public bool CanConsume(UserAccount account, ChallengePurpose purpose, DateTime now) =>
        ConsumedAtUtc is null && ExpiresAtUtc > now && Purpose == purpose &&
        TenantId == account.TenantId && UserId == account.Id && SecurityVersion == account.SecurityVersion &&
        account.State == (purpose == ChallengePurpose.Activation ? AccountState.PendingActivation : AccountState.Active);

    public void Consume(UserAccount account, ChallengePurpose purpose, DateTime now)
    {
        if (!CanConsume(account, purpose, now)) throw new InvalidOperationException("Challenge is invalid or expired.");
        ConsumedAtUtc = now;
    }
}

public sealed class SecurityAuditEvent : Entity
{
    private SecurityAuditEvent() { }

    public SecurityAuditEvent(Guid? tenantId, Guid? accountId, Guid? actorId, string eventCode, Guid correlationId)
    {
        (TenantId, AccountId, ActorId, EventCode, CorrelationId) =
            (tenantId, accountId, actorId, AccountText.Required(eventCode, 64), correlationId);
    }

    public Guid? TenantId { get; private set; }
    public Guid? AccountId { get; private set; }
    public Guid? ActorId { get; private set; }
    public string EventCode { get; private set; } = string.Empty;
    public Guid CorrelationId { get; private set; }
}
