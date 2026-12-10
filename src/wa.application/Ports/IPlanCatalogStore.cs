namespace wa.application.Ports;

/// <summary>Lists the plan codes of the public plan catalogue (US-066-01, TA-4.2 #34). Codes only — plan rows are read through the plans cache.</summary>
public interface IPlanCatalogStore
{
    /// <summary>Returns every plan code ordered by <c>SortOrder</c> ascending, then by <c>Code</c>.</summary>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The plan codes in catalogue order; empty when no plan is seeded.</returns>
    Task<IReadOnlyList<string>> ListCodesAsync(CancellationToken cancellationToken);
}
