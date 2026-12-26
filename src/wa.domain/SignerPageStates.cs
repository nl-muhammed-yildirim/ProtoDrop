namespace wa.domain;

/// <summary>US-031-04 (FR-031-4, EC-031-5): the state a signer's link shows, as a pure function. No I/O, no clock.</summary>
public static class SignerPageStates
{
    /// <summary>Resolves the page state of one signer.</summary>
    /// <param name="documentStatus">The stored <see cref="DocumentStatus"/> byte.</param>
    /// <param name="recipients">All signers of the document.</param>
    /// <param name="recipientId">The signer row the link token names.</param>
    /// <returns>The state; null when the signer is not in the list or the document is still a draft.</returns>
    public static SignerPageState? Resolve(byte documentStatus, IReadOnlyList<DocumentRecipient> recipients, Guid recipientId)
    {
        ArgumentNullException.ThrowIfNull(recipients);
        if (!recipients.Any(r => r.Id == recipientId)) return null;
        if (documentStatus == DocumentStatus.Draft) return null;
        if (documentStatus == DocumentStatus.Voided) return SignerPageState.Voided;

        return DocumentSigningChain.Turns(recipients)[recipientId] switch
        {
            SignerTurn.Signed => SignerPageState.Signed,
            SignerTurn.Declined or SignerTurn.Stopped => SignerPageState.Declined,
            SignerTurn.Waiting => SignerPageState.Waiting,
            _ => SignerPageState.Active,
        };
    }

    /// <summary>Wire name of a state.</summary>
    /// <param name="state">The state.</param>
    /// <returns><c>active</c>, <c>waiting</c>, <c>signed</c>, <c>declined</c> or <c>voided</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined state.</exception>
    public static string WireName(SignerPageState state) => state switch
    {
        SignerPageState.Active => "active",
        SignerPageState.Waiting => "waiting",
        SignerPageState.Signed => "signed",
        SignerPageState.Declined => "declined",
        SignerPageState.Voided => "voided",
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
    };
}
