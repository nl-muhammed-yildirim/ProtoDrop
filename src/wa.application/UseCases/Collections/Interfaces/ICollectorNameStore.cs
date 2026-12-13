namespace wa.application.UseCases.Collections;

/// <summary>US-068-01 (D-34): the name contributors see for a collector, for the collector's own preview.</summary>
public interface ICollectorNameStore
{
    /// <summary>Returns the user's public collector name, decided by <c>PublicCollectorName</c>.</summary>
    /// <param name="userId">Id of the signed-in user.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The name; null when contributors would see none, or when no such user exists.</returns>
    Task<string?> FindPublicNameAsync(Guid userId, CancellationToken ct);
}
