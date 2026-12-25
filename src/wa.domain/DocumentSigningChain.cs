namespace wa.domain;

/// <summary>
/// US-030-02 (FR-030-1, FR-030-5): the sequential signing rule as a pure function over the recipient list. No I/O, no clock.
/// Signers are walked by ascending <see cref="DocumentRecipient.Order"/>: the first one who has not signed is active
/// (or the chain stops there when that signer declined); later pending signers wait (or are stopped).
/// </summary>
public static class DocumentSigningChain
{
    /// <summary>Turn of every recipient, keyed by recipient id (the same address may appear twice, EC-030-3).</summary>
    /// <param name="recipients">The signers of one document, in any list order.</param>
    /// <returns>One <see cref="SignerTurn"/> per recipient id.</returns>
    public static IReadOnlyDictionary<Guid, SignerTurn> Turns(IEnumerable<DocumentRecipient> recipients)
    {
        ArgumentNullException.ThrowIfNull(recipients);
        var turns = new Dictionary<Guid, SignerTurn>();
        SignerTurn? after = null; // null until the chain is cut; then Waiting or Stopped
        foreach (var r in recipients.OrderBy(r => r.Order))
        {
            if (r.Status == DocumentRecipientStatus.Signed)
            {
                turns[r.Id] = SignerTurn.Signed;
                continue;
            }

            if (r.Status == DocumentRecipientStatus.Declined)
            {
                turns[r.Id] = SignerTurn.Declined;
                after ??= SignerTurn.Stopped;
                continue;
            }

            if (after is { } cut)
            {
                turns[r.Id] = cut;
                continue;
            }

            turns[r.Id] = SignerTurn.Active;
            after = SignerTurn.Waiting;
        }

        return turns;
    }

    /// <summary>The signer who is asked to sign now.</summary>
    /// <param name="recipients">The signers of one document.</param>
    /// <returns>The active recipient, or null after a decline or once everyone signed.</returns>
    public static DocumentRecipient? Current(IEnumerable<DocumentRecipient> recipients)
    {
        ArgumentNullException.ThrowIfNull(recipients);
        var list = recipients.ToList();
        var turns = Turns(list);
        return list.FirstOrDefault(r => turns[r.Id] == SignerTurn.Active);
    }

    /// <summary>True when the list is not empty and every signer has signed.</summary>
    /// <param name="recipients">The signers of one document.</param>
    /// <returns>Whether the chain is complete.</returns>
    public static bool IsComplete(IEnumerable<DocumentRecipient> recipients)
    {
        ArgumentNullException.ThrowIfNull(recipients);
        var list = recipients.ToList();
        return list.Count > 0 && list.All(r => r.Status == DocumentRecipientStatus.Signed);
    }

    /// <summary>Wire name of a turn.</summary>
    /// <param name="turn">The turn.</param>
    /// <returns><c>active</c>, <c>waiting</c>, <c>stopped</c>, <c>signed</c> or <c>declined</c>.</returns>
    public static string WireName(SignerTurn turn) => turn switch
    {
        SignerTurn.Active => "active",
        SignerTurn.Waiting => "waiting",
        SignerTurn.Stopped => "stopped",
        SignerTurn.Signed => "signed",
        SignerTurn.Declined => "declined",
        _ => "unknown",
    };
}
