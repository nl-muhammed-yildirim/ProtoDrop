using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using wa.application.UseCases.Organizations;
using wa.domain.Scim;

namespace wa.infrastructure.Persistence;

/// <summary>
/// US-039-03 (EC-039-3): writes <c>ScimLastRejectedAtUtc</c> in the background. At most one write per organization per
/// <see cref="ScimSecret.RejectedWriteInterval"/> is queued (in memory, so per instance). A full queue drops the write; a failed write is logged.
/// </summary>
/// <param name="store">Persistence port; it opens its own context per call, so no request scope is used.</param>
/// <param name="timeProvider">Clock.</param>
/// <param name="logger">Reports failed writes.</param>
public sealed partial class ScimRejectionRecorder(IScimSecretStore store, TimeProvider timeProvider, ILogger<ScimRejectionRecorder> logger)
    : BackgroundService, IScimRejectionRecorder
{
    /// <summary>Most writes that can wait in the queue; more are dropped.</summary>
    public const int Capacity = 1000;

    private readonly IScimSecretStore _store = store;
    private readonly TimeProvider _timeProvider = timeProvider;
    private readonly ILogger<ScimRejectionRecorder> _logger = logger;
    private readonly ConcurrentDictionary<Guid, DateTime> _lastQueued = new();
    private readonly Channel<(Guid OrgId, DateTime AtUtc)> _queue = Channel.CreateBounded<(Guid OrgId, DateTime AtUtc)>(Capacity);

    /// <summary>Number of writes waiting in the queue.</summary>
    public int Pending => _queue.Reader.Count;

    /// <inheritdoc />
    public void Record(Guid orgId)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (_lastQueued.TryGetValue(orgId, out var last))
        {
            if (now - last < ScimSecret.RejectedWriteInterval || !_lastQueued.TryUpdate(orgId, now, last)) return;
        }
        else if (!_lastQueued.TryAdd(orgId, now))
        {
            return;
        }

        // A dropped write gives its throttle slot back, so a later request can try again.
        if (!_queue.Writer.TryWrite((orgId, now))) _lastQueued.TryRemove(KeyValuePair.Create(orgId, now));
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var (orgId, atUtc) in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await _store.MarkRejectedAsync(orgId, atUtc, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                LogRejectedWriteFailed(_logger, ex, orgId);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "SCIM rejected-time write failed for org {OrgId}")]
    private static partial void LogRejectedWriteFailed(ILogger logger, Exception exception, Guid orgId);
}
