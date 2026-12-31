namespace wa.application.UseCases.Sso;

/// <summary>Result of <see cref="ISsoAccountStore.LinkAsync"/> (D7).</summary>
public enum SsoLinkOutcome
{
    /// <summary>The external id was written.</summary>
    Linked,

    /// <summary>The account already carries exactly this external id.</summary>
    AlreadyLinked,

    /// <summary>The account carries another external id, or another account already has this one.</summary>
    Conflict,

    /// <summary>The account's email is not confirmed, so the mailbox is not proven.</summary>
    Unconfirmed,

    /// <summary>The account does not exist or is deleted.</summary>
    NotFound,
}
