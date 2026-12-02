namespace FinWell.Application.Model;

/// <summary>Base for workspace-owned rows. WorkspaceId is set automatically on insert and filtered on query.</summary>
public abstract class Entity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid WorkspaceId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class Workspace
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string OwnerEmail { get; set; }
    public required string Name { get; set; }
    public string TimeZone { get; set; } = "America/Sao_Paulo";
    public string Currency { get; set; } = "BRL";
    public DateTimeOffset CreatedAt { get; set; }
}
