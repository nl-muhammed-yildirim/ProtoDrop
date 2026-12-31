namespace wa.application.UseCases.Organizations;

/// <summary>US-039-03 (EC-039-3): takes a rejected SCIM request off the response path, so the 401 never waits on a write.</summary>
public interface IScimRejectionRecorder
{
    /// <summary>
    /// Queues the organization's "last rejected" time, best-effort. Returns at once and never throws: the write may be throttled, dropped or fail.
    /// </summary>
    /// <param name="orgId">Organization whose slug the rejected request named.</param>
    void Record(Guid orgId);
}
