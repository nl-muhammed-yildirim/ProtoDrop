using wa.domain;

namespace wa.application.UseCases.Sso;

/// <summary>Persistence port for SSO account links (US-038-02, D5, D7, D8). Implemented in wa.infrastructure.Persistence.</summary>
public interface ISsoAccountStore
{
    /// <summary>Finds the account that carries the external id, deleted or not.</summary>
    /// <param name="externalId">The external id, <c>{orgId:n}:{subject}</c>.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The account, or null when none is linked.</returns>
    Task<AppUser?> FindByExternalIdAsync(string externalId, CancellationToken ct);

    /// <summary>
    /// Links the external id to an account in one transaction: locks the account row, refuses an unconfirmed account (the mailbox must be proven; a magic-link redeem confirms it before this call) and a different or duplicate external id, sets <c>PrimaryOrgId</c> when empty
    /// (first org wins) and adds the OrgMember row (role Member) when none exists. An existing OrgMember row is left as it is.
    /// </summary>
    /// <param name="userId">The account that proved itself.</param>
    /// <param name="orgId">The organization.</param>
    /// <param name="externalId">The external id, <c>{orgId:n}:{subject}</c>.</param>
    /// <param name="nowUtc">Time stamped on a new OrgMember row.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The outcome.</returns>
    Task<SsoLinkOutcome> LinkAsync(Guid userId, Guid orgId, string externalId, DateTime nowUtc, CancellationToken ct);

    /// <summary>
    /// Creates a confirmed account without a password, with <c>PrimaryOrgId</c> and the OrgMember row (role Member), in one transaction (FR-038-2 JIT).
    /// </summary>
    /// <param name="user">The new account; <c>EmailConfirmed</c> is true and <c>PasswordHash</c> null.</param>
    /// <param name="orgId">The organization.</param>
    /// <param name="nowUtc">Time stamped on the OrgMember row.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>True when the account was created; false when the email is already taken (a race), in which case nothing is written.</returns>
    Task<bool> CreateJitAsync(AppUser user, Guid orgId, DateTime nowUtc, CancellationToken ct);
}
