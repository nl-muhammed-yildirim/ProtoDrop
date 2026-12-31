using wa.application.UseCases.Organizations;

namespace wa.application.unit.Organizations;

/// <summary><see cref="IScimRejectionRecorder"/> that keeps the recorded org ids.</summary>
internal sealed class RecordingScimRejections : IScimRejectionRecorder
{
    public List<Guid> OrgIds { get; } = [];

    public void Record(Guid orgId) => OrgIds.Add(orgId);
}
