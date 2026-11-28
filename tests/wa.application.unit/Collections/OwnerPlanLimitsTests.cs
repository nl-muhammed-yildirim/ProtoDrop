using wa.application.Limits;
using wa.application.Ports;
using wa.application.UseCases.Collections;
using wa.domain;

namespace wa.application.unit.Collections;

/// <summary>US-026-01 (FR-026-4): the owner's plan code decides the limits; a missing user row falls back to the guest plan.</summary>
public class OwnerPlanLimitsTests
{
    [Fact]
    public async Task OwnerCode_IsResolved()
    {
        var owner = Guid.NewGuid();
        var limits = new RecordingLimits();

        var result = await new OwnerPlanLimits(new StubUsers(owner, "pro"), limits).ForOwnerAsync(owner, CancellationToken.None);

        Assert.Equal("pro", limits.Requested);
        Assert.Equal(42, result.MaxTransferSize);
    }

    [Fact]
    public async Task MissingUserRow_ResolvesGuestPlan()
    {
        var limits = new RecordingLimits();

        await new OwnerPlanLimits(new StubUsers(Guid.NewGuid(), "pro"), limits).ForOwnerAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(ILimitsProvider.GuestPlanCode, limits.Requested);
    }

    private sealed class StubUsers(Guid userId, string code) : IUserPlanStore
    {
        public Task<string?> GetPlanCodeAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(id == userId ? code : null);
    }

    private sealed class RecordingLimits : ILimitsProvider
    {
        public string? Requested { get; private set; }

        public Task<LimitsRecord> Resolve(string? planCode, CancellationToken cancellationToken = default)
        {
            Requested = planCode;
            return Task.FromResult(new LimitsRecord { MaxTransferSize = 42 });
        }
    }
}
