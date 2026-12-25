using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using wa.application.unit.Privacy;
using wa.domain;
using wa.infrastructure.Persistence;

namespace wa.application.unit.Documents;

/// <summary>US-032-02 (FR-032-1): dbo.AuditEntry is append-only; EF refuses to modify a saved row.</summary>
public class AuditEntryReadOnlyModelTests
{
    [Fact]
    public void EveryAuditEntryProperty_ThrowsWhenModifiedAfterSave()
    {
        var type = PiiConvention.Model().FindEntityType(typeof(AuditEntry))!;
        var properties = type.GetProperties().ToList();

        Assert.Equal(8, properties.Count);
        Assert.All(properties, p => Assert.Equal(PropertySaveBehavior.Throw, p.GetAfterSaveBehavior()));
    }

    [Fact]
    public async Task SavedEntry_CannotBeModified_ThroughEf()
    {
        var options = new DbContextOptionsBuilder<WaDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var at = new DateTime(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc);
        long id;

        await using (var db = new WaDbContext(options))
        {
            var entry = AuditEntry.Signed(Guid.NewGuid(), Guid.NewGuid(), "a@x.com", null, "Chrome", at);
            db.Set<AuditEntry>().Add(entry);
            await db.SaveChangesAsync();
            id = entry.Id;
        }

        await using (var db = new WaDbContext(options))
        {
            var tracked = await db.Set<AuditEntry>().SingleAsync(e => e.Id == id);
            tracked.ActorEmail = "b@x.com";
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }

        await using (var db = new WaDbContext(options))
        {
            var detached = await db.Set<AuditEntry>().AsNoTracking().SingleAsync(e => e.Id == id);
            detached.AtUtc = at.AddDays(1);
            db.Update(detached);
            try
            {
                await db.SaveChangesAsync();
            }
            catch (InvalidOperationException)
            {
                // EF may throw or skip the read-only columns; only the stored outcome matters.
            }
        }

        await using (var db = new WaDbContext(options))
        {
            var stored = await db.Set<AuditEntry>().AsNoTracking().SingleAsync(e => e.Id == id);
            Assert.Equal("a@x.com", stored.ActorEmail);
            Assert.Equal(at, stored.AtUtc);
        }
    }
}
