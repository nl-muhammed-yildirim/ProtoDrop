using wa.application.Ports;
using wa.domain;

namespace wa.application.Limits;

/// <summary>
/// Scoped accessor: the middleware binds the session user (or guest) once; the first GetAsync resolves and memoizes for the request.
/// Guest / missing user row → Free (FR-020-4); soft-deleted user → last-known plan (EC-020-3). Unknown plan code propagates as PlanUnknownException.
/// US-040-04: also resolves the session's sending workspace and the plan of a workspace-attributed send (workspace override → workspace plan → org plan → personal), fresh per call (no memo).
/// </summary>
/// <param name="users">Store that maps a user id to the plan code.</param>
/// <param name="limits">Provider of the effective limits.</param>
/// <param name="features">Provider of the effective feature toggles.</param>
/// <param name="workspaces">Store that resolves the sending workspace and workspace plan codes.</param>
public sealed class PlanContextAccessor(IUserPlanStore users, ILimitsProvider limits, IFeaturesProvider features, IWorkspacePlanStore workspaces) : IPlanContextAccessor
{
    private bool _bound;
    private Guid? _userId;
    private Task<PlanContext>? _resolved;

    /// <summary>Binds the session user id (null = guest). Exactly once per scope.</summary>
    /// <param name="userId">Id of the signed-in user, or null for a guest.</param>
    /// <exception cref="InvalidOperationException">Thrown when the accessor was already bound for this request.</exception>
    public void Bind(Guid? userId)
    {
        if (_bound) throw new InvalidOperationException("PlanContext is already bound for this request.");
        _userId = userId;
        _bound = true;
    }

    /// <inheritdoc />
    public async Task<PlanContext> GetAsync(CancellationToken cancellationToken = default)
    {
        if (!_bound) throw new InvalidOperationException("PlanContext read before it was bound for this request.");

        var task = _resolved ??= ResolveAsync(cancellationToken);
        try
        {
            return await task;
        }
        catch
        {
            // Failures are not cached (same rule as the limits caches): a retry within the request re-resolves.
            if (ReferenceEquals(_resolved, task)) _resolved = null;
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<SendingWorkspace?> GetSendingWorkspaceAsync(CancellationToken cancellationToken = default)
    {
        if (!_bound) throw new InvalidOperationException("PlanContext read before it was bound for this request.");
        return _userId is { } id ? await workspaces.GetSendingWorkspaceAsync(id, cancellationToken) : null;
    }

    /// <inheritdoc />
    public async Task<PlanContext> GetForWorkspaceAsync(Guid? workspaceId, CancellationToken cancellationToken = default)
    {
        if (!_bound) throw new InvalidOperationException("PlanContext read before it was bound for this request.");
        if (workspaceId is not { } wsId) return await GetAsync(cancellationToken);

        var codes = await workspaces.GetPlanCodesAsync(wsId, cancellationToken);
        if (codes is null) return await GetAsync(cancellationToken);

        var code = codes.WorkspaceActive ? codes.WorkspacePlanCode : codes.OrgPlanCode;
        // Sequential on purpose: keeps one DB round-trip at a time per request.
        var resolvedLimits = await limits.Resolve(code, cancellationToken);
        var resolvedFeatures = await features.Resolve(code, cancellationToken);
        // US-043-02 (FR-043-4, AC-043-5): override → workspace plan → org plan (archived) → personal. The only place overrides are read.
        if (!codes.WorkspaceActive || string.IsNullOrWhiteSpace(codes.LimitsOverrides))
            return new PlanContext(code, resolvedLimits, resolvedFeatures);
        if (!WorkspaceLimitsOverrides.TryParse(codes.LimitsOverrides, out var overrides, out var error))
            throw new InvalidOperationException($"Workspace {wsId:N} has invalid LimitsOverrides: {error}"); // fail closed: ignoring it could silently loosen limits
        return new PlanContext(code, overrides.ApplyTo(resolvedLimits), resolvedFeatures) { SendsDisabled = overrides.DisablesSends };
    }

    private async Task<PlanContext> ResolveAsync(CancellationToken cancellationToken)
    {
        var code = _userId is { } id
            ? await users.GetPlanCodeAsync(id, cancellationToken) ?? ILimitsProvider.GuestPlanCode
            : ILimitsProvider.GuestPlanCode;

        // Sequential on purpose: keeps one DB round-trip at a time per request.
        var resolvedLimits = await limits.Resolve(code, cancellationToken);
        var resolvedFeatures = await features.Resolve(code, cancellationToken);
        return new PlanContext(code, resolvedLimits, resolvedFeatures);
    }
}
