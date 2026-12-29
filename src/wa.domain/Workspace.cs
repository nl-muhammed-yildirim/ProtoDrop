using wa.domain.Privacy;

namespace wa.domain;

/// <summary>A workspace of an organization (F-ENT-006 DDL). TA-3.2 addition: dbo.Workspace. Every organization has a General workspace; admins add more (US-043-01).</summary>
public class Workspace
{
    /// <summary>Name of the one workspace every organization starts with.</summary>
    public const string GeneralName = "General";

    /// <summary>Maximum length of <see cref="Name"/>.</summary>
    public const int NameMaxLength = 80;

    /// <summary>Maximum length of <see cref="Description"/>.</summary>
    public const int DescriptionMaxLength = 200;

    /// <summary>Stored <see cref="Status"/> of an active workspace.</summary>
    public const byte ActiveStatus = 0;

    /// <summary>Stored <see cref="Status"/> of an archived workspace (US-043-03, FR-043-7).</summary>
    public const byte ArchivedStatus = 1;

    /// <summary>Primary key.</summary>
    public Guid Id { get; set; }

    /// <summary>The owning organization.</summary>
    public Guid OrganizationId { get; set; }

    /// <summary>Workspace label.</summary>
    [NotPii("team label typed by an org admin; not PII under TA-9.4")]
    public string Name { get; set; } = null!;

    /// <summary>Optional description.</summary>
    public string? Description { get; set; }

    /// <summary>The plan the workspace runs on.</summary>
    public Guid PlanId { get; set; }

    /// <summary>Partial LimitsRecord JSON; null = no overrides.</summary>
    public string? LimitsOverrides { get; set; }

    /// <summary>0 Active, 1 Archived.</summary>
    public byte Status { get; set; }

    /// <summary>UTC instant the workspace was created.</summary>
    public DateTime CreatedAtUtc { get; set; }
}
