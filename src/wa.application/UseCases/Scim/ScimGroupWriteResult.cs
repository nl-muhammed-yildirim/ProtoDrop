namespace wa.application.UseCases.Scim;

/// <summary>US-039-02: result of <see cref="IScimGroupStore.UpsertAsync"/>.</summary>
/// <param name="Resource">The stored group after the write, with its members.</param>
/// <param name="MembersChanged">True when the member set changed in this call.</param>
/// <param name="Created">True when the group was created in this call.</param>
public sealed record ScimGroupWriteResult(ScimGroupResource Resource, bool MembersChanged, bool Created);
