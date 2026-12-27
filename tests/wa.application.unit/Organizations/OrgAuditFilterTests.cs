using wa.application.UseCases.Organizations;
using wa.domain;

namespace wa.application.unit.Organizations;

/// <summary>US-040-03 (FR-040-6, EC-040-3): parsing of the audit filter.</summary>
public class OrgAuditFilterTests
{
    [Fact]
    public void AllEmpty_AllNull()
    {
        var f = OrgAuditFilter.Parse(null, " ", "", null, "");

        Assert.Equal(new OrgAuditFilter(null, null, null, null, null, null, null, null), f);
    }

    [Fact]
    public void GuidActor_FiltersById()
    {
        var id = Guid.NewGuid();

        var f = OrgAuditFilter.Parse(id.ToString("n"), null, null, null, null);

        Assert.Equal(id, f.ActorId);
        Assert.Null(f.ActorEmail);
    }

    [Theory]
    [InlineData("SCIM:Acme", "scim:acme")]
    [InlineData(" system ", "system")]
    [InlineData("Dev@Example.com", "dev@example.com")]
    public void NonGuidActor_IsTrimmedAndLowerCased(string raw, string expected)
    {
        var f = OrgAuditFilter.Parse(raw, null, null, null, null);

        Assert.Null(f.ActorId);
        Assert.Equal(expected, f.ActorEmail);
    }

    [Theory]
    [InlineData("actor")]
    [InlineData("action")]
    [InlineData("entityType")]
    public void OverLength_NamesTheField(string field)
    {
        var actor = field == "actor" ? new string('a', OrgAuditEntry.ActorEmailMaxLength + 1) : null;
        var action = field == "action" ? new string('a', OrgAuditEntry.ActionMaxLength + 1) : null;
        var type = field == "entityType" ? new string('a', OrgAuditEntry.EntityTypeMaxLength + 1) : null;

        var ex = Assert.Throws<OrganizationValidationException>(() => OrgAuditFilter.Parse(actor, action, type, null, null));

        Assert.Equal(field, ex.Field);
    }

    [Fact]
    public void DateOnlyBounds_AreWholeUtcDays()
    {
        var f = OrgAuditFilter.Parse(null, null, null, "2026-03-01", "2026-03-04");

        Assert.Equal(new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc), f.FromUtc);
        Assert.Equal(new DateTime(2026, 3, 5, 0, 0, 0, DateTimeKind.Utc), f.ToUtcExclusive);
        Assert.Equal("2026-03-01", f.FromLabel);
        Assert.Equal("2026-03-04", f.ToLabel);
    }

    [Fact]
    public void InstantTo_IsInclusive_AndOffsetIsConvertedToUtc()
    {
        var f = OrgAuditFilter.Parse(null, null, null, "2026-03-01T10:00:00+02:00", "2026-03-04T10:00:00Z");

        Assert.Equal(new DateTime(2026, 3, 1, 8, 0, 0, DateTimeKind.Utc), f.FromUtc);
        Assert.Equal(new DateTime(2026, 3, 4, 10, 0, 0, DateTimeKind.Utc).AddTicks(1), f.ToUtcExclusive);
    }

    [Fact]
    public void InstantWithoutOffset_IsUtc()
    {
        var f = OrgAuditFilter.Parse(null, null, null, "2026-03-01T10:00:00", null);

        Assert.Equal(new DateTime(2026, 3, 1, 10, 0, 0, DateTimeKind.Utc), f.FromUtc);
    }

    [Theory]
    [InlineData("not-a-date", null, "from")]
    [InlineData(null, "2026-13-45", "to")]
    public void BadDate_NamesTheField(string? from, string? to, string field) =>
        Assert.Equal(field, Assert.Throws<OrganizationValidationException>(() => OrgAuditFilter.Parse(null, null, null, from, to)).Field);

    [Theory]
    [InlineData("2026-03-05", "2026-03-04")]
    [InlineData("2026-03-05T00:00:00Z", "2026-03-04T23:59:59Z")]
    public void FromNotBeforeTo_IsAToError(string from, string to) =>
        Assert.Equal("to", Assert.Throws<OrganizationValidationException>(() => OrgAuditFilter.Parse(null, null, null, from, to)).Field);

    [Fact]
    public void SameDay_FromAndTo_IsOneDay()
    {
        var f = OrgAuditFilter.Parse(null, null, null, "2026-03-04", "2026-03-04");

        Assert.Equal(f.FromUtc!.Value.AddDays(1), f.ToUtcExclusive);
    }
}
