namespace Byohar.Domain.Entities.Admin;

/// <summary>
/// One action a platform admin took in the admin panel: who, what, on which record and when.
/// Written after the action succeeds and never edited, so it is a trustworthy history.
/// </summary>
public class AdminAuditLog
{
    public Guid Id { get; set; }
    public DateTime OccurredOn { get; set; }
    public Guid AdminUserId { get; set; }
    public string AdminEmail { get; set; } = string.Empty;

    /// <summary>Dotted code, e.g. "wedding.activate", "user.deactivate", "plan.update".</summary>
    public string Action { get; set; } = string.Empty;

    /// <summary>wedding | user | plan | request | export.</summary>
    public string TargetType { get; set; } = string.Empty;
    public Guid? TargetId { get; set; }

    /// <summary>Name of the record at the time, so the log still reads well if it is renamed or deleted.</summary>
    public string? TargetName { get; set; }

    /// <summary>Short human summary, e.g. "Gold · ₹4,999 · UPI".</summary>
    public string? Detail { get; set; }
    public string? IpAddress { get; set; }
}
