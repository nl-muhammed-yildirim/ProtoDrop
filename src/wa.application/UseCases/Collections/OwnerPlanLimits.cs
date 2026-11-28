using wa.application.Limits;
using wa.application.Ports;
using wa.domain;

namespace wa.application.UseCases.Collections;

/// <summary>
/// <see cref="IOwnerPlanLimits"/> over the plan store and the limits provider: the same two calls the request-scoped plan context makes,
/// but for an explicit user id instead of the session user.
/// </summary>
/// <param name="users">Store that maps a user id to the plan code.</param>
/// <param name="limits">Provider of the effective limits.</param>
public sealed class OwnerPlanLimits(IUserPlanStore users, ILimitsProvider limits) : IOwnerPlanLimits
{
    private readonly IUserPlanStore _users = users;
    private readonly ILimitsProvider _limits = limits;

    /// <inheritdoc />
    public async Task<LimitsRecord> ForOwnerAsync(Guid ownerAppUserId, CancellationToken ct)
    {
        var code = await _users.GetPlanCodeAsync(ownerAppUserId, ct) ?? ILimitsProvider.GuestPlanCode;
        return await _limits.Resolve(code, ct);
    }
}
