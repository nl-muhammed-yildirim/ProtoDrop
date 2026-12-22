using System.Net.Mail;
using MediatR;
using wa.application.Ports;
using wa.domain;

namespace wa.application.UseCases.Albums;

/// <summary>
/// US-036-01 (AC-036-5): issues a new contributor link, turning off the earlier ones, then publishes <c>album.contributor_invited</c> so f-email sends it.
/// Valid for <see cref="ContributorToken.LinkDays"/> days (D-38).
/// </summary>
/// <param name="store">Persistence port.</param>
/// <param name="events">Publishes the event.</param>
/// <param name="time">Clock source.</param>
public sealed class InviteAlbumContributorHandler(IAlbumContributionStore store, IEventPublisher events, TimeProvider time)
    : IRequestHandler<InviteAlbumContributorCommand, InviteAlbumContributorResult>
{
    private readonly IAlbumContributionStore _store = store;
    private readonly IEventPublisher _events = events;
    private readonly TimeProvider _time = time;

    /// <inheritdoc />
    /// <exception cref="AlbumValidationException">The address is not a valid email address.</exception>
    /// <exception cref="AlbumContributionException">Not the owner's album, or the album is closed.</exception>
    public async Task<InviteAlbumContributorResult> Handle(InviteAlbumContributorCommand request, CancellationToken cancellationToken)
    {
        var email = request.Email?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(email) || email.Length > CollectionEntry.SenderEmailMaxLength || !IsValidEmail(email))
            throw AlbumValidationException.ForEmailInvalid();

        var album = await AlbumContributionAccess.OwnedAsync(_store, request.AlbumId, request.OwnerId, cancellationToken);
        if (album.Status == AlbumStatus.Closed) throw AlbumContributionException.For(AlbumContributionReason.Closed);

        var now = _time.GetUtcNow().UtcDateTime;
        var token = new ContributorToken { Id = Guid.NewGuid(), AlbumId = album.Id, ExpiresAtUtc = now.AddDays(ContributorToken.LinkDays) };
        var outcome = await _store.IssueTokenAsync(token, now, cancellationToken);
        if (outcome != AlbumInviteOutcome.Issued)
            throw AlbumContributionException.For(outcome == AlbumInviteOutcome.Closed ? AlbumContributionReason.Closed : AlbumContributionReason.NotFound);

        await _events.PublishAsync(new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.AlbumContributorInvited,
            Version = 1,
            OccurredAtUtc = now,
            CorrelationId = AlbumCorrelation.Current(),
            PartitionKey = token.Id.ToString("n"),
            Payload = new { albumId = album.Id, contributorTokenId = token.Id, to = email }
        }, cancellationToken);

        return new InviteAlbumContributorResult(token.Id, token.ExpiresAtUtc!.Value);
    }

    // The same MailAddress rule as signup (no regex): the parsed address must equal the input, so the display-name form is refused.
    private static bool IsValidEmail(string email)
    {
        try
        {
            return new MailAddress(email).Address == email;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
