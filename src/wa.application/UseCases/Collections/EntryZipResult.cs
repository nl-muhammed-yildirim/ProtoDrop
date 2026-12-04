namespace wa.application.UseCases.Collections;

/// <summary>US-027-02: result of <see cref="GetEntryZipUrlQuery"/>.</summary>
/// <param name="State">The outcome.</param>
/// <param name="Url">The 30-minute read URL of the zip; set for <see cref="EntryZipState.Ok"/>.</param>
/// <param name="PollAfterSec">Seconds the client waits before polling again; set for <see cref="EntryZipState.Generating"/>.</param>
public sealed record EntryZipResult(EntryZipState State, Uri? Url = null, int? PollAfterSec = null);
