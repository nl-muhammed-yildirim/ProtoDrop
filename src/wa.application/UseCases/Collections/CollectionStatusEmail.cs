namespace wa.application.UseCases.Collections;

/// <summary>F-COL-005: one contributor email kind for an entry status.</summary>
/// <param name="Kind">Template id carried in email.sent / email.failed (for example <c>collection_done</c>).</param>
/// <param name="Folder">Folder under Emails/templates holding <c>en.html</c> and <c>en.txt</c>.</param>
/// <param name="SubjectFormat">Subject format; <c>{0}</c> is the collection title.</param>
/// <param name="CtaQuery">Appended to the collection link for the CTA (for example <c>?resubmit</c>); empty for none.</param>
public sealed record CollectionStatusEmail(string Kind, string Folder, string SubjectFormat, string CtaQuery);
