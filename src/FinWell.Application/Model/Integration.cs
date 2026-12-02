namespace FinWell.Application.Model;

public enum ImportBatchStatus { Preview, Confirmed }

public sealed class ImportBatch : Entity
{
    public Guid AccountId { get; set; }
    public required string Source { get; set; }
    public string? FileName { get; set; }
    public ImportBatchStatus Status { get; set; }
    public int RowCount { get; set; }
    public int NewCount { get; set; }
    public required string RowsJson { get; set; }
}

public enum ExternalRecordStatus { PendingReview, Matched, Created, Ignored }

/// <summary>A row received from a bank file or provider, waiting for human review.</summary>
public sealed class ExternalRecord : Entity
{
    public required string Source { get; set; }
    public Guid? ConnectionId { get; set; }
    public Guid AccountId { get; set; }
    public required string ExternalId { get; set; }
    public DateOnly PostedOn { get; set; }
    public long AmountCents { get; set; }
    public required string Description { get; set; }
    public ExternalRecordStatus Status { get; set; }
    public Guid? MatchedTransactionId { get; set; }
    public Guid? ImportBatchId { get; set; }
    public int? InstallmentNumber { get; set; }
    public int? InstallmentCount { get; set; }
    public string? PayloadJson { get; set; }
}

public enum ConnectionStatus { Active, Error, Revoked }

public sealed class ExternalConnection : Entity
{
    public required string Provider { get; set; }
    public required string ExternalItemId { get; set; }
    public ConnectionStatus Status { get; set; }
    public DateTimeOffset? LastSyncAt { get; set; }
    public string? LastError { get; set; }

    /// <summary>JSON map of provider account id → local account id.</summary>
    public string AccountMapJson { get; set; } = "{}";
}

/// <summary>Idempotent inbox for external events (webhooks). Not workspace-scoped on receipt.</summary>
public sealed class InboxMessage
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Provider { get; set; }
    public required string EventId { get; set; }
    public required string PayloadJson { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    public string? LastError { get; set; }
    public bool DeadLetter { get; set; }
}

public sealed class JobRun
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Name { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public bool Succeeded { get; set; }
    public string? Error { get; set; }
}

public sealed class IdempotencyRecord : Entity
{
    public required string Key { get; set; }
    public required string Operation { get; set; }
    public required string RequestHash { get; set; }
    public int? StatusCode { get; set; }
    public string? ResponseBody { get; set; }
}

public enum PendingActionStatus { Pending, Executed, Rejected, Expired, Stale, Failed }

/// <summary>A write proposed by an agent (MCP); only executes after human approval in the UI.</summary>
public sealed class PendingAction : Entity
{
    public required string Kind { get; set; }
    public required string PayloadJson { get; set; }
    public required string PayloadHash { get; set; }
    public required string ImpactJson { get; set; }
    public required string Summary { get; set; }
    public required string ProposedBy { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public PendingActionStatus Status { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? ResultJson { get; set; }
    public string? Error { get; set; }
    public uint Version { get; set; }
}

/// <summary>Append-only audit trail.</summary>
public sealed class AuditEvent : Entity
{
    public required string Actor { get; set; }
    public required string Operation { get; set; }
    public required string EntityType { get; set; }
    public Guid? EntityId { get; set; }
    public string? DataJson { get; set; }
}
