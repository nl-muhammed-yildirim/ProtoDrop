using MediatR;
using Microsoft.Extensions.Logging;
using wa.application.Telemetry;
using wa.domain.Telemetry;

namespace wa.application.UseCases.Transfers;

/// <summary>
/// T-003-04 (TA-4.2#5, TA-9.1): the only business logic behind POST /api/v1/public/transfers/{linkId}/unlock:
/// PBKDF2-SHA256 verify against Transfer.PasswordHash with the SAME PasswordHasher + user-id keying as SendTransfer (transfer.Id.ToString("n"));
/// correct → mint the 7-day unlock JWT. Status always wins over credentials (D6/US-003-05) — terminal rows never reach the password logic.
/// </summary>
/// <param name="store">Store that reads the transfer by link id.</param>
/// <param name="minter">Mints the unlock token returned on a correct password.</param>
/// <param name="telemetry">Reporter for the <c>password_correct</c> and <c>password_wrong</c> events.</param>
/// <param name="logger">Logger injected for the handler (currently unused).</param>
public sealed class UnlockTransferHandler(
    IPublicTransferStore store,
    IUnlockTokenMinter minter,
    WaTelemetryReporter telemetry,
    ILogger<UnlockTransferHandler> logger) : IRequestHandler<UnlockTransferCommand, UnlockTransferResult>
{
    private readonly IPublicTransferStore _store = store;
    private readonly IUnlockTokenMinter _minter = minter;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly ILogger<UnlockTransferHandler> _logger = logger;

    /// <inheritdoc />
    public async Task<UnlockTransferResult> Handle(UnlockTransferCommand request, CancellationToken cancellationToken)
    {
        // D1: null password (missing body/field) → VALIDATION via the application-level exception, BEFORE any DB access.
        if (request.Password is null)
            throw new UnlockPasswordMissingException("A password is required to unlock this transfer.");

        // Same lookup as endpoint 4 (TA-9.6): unknown, malformed, unsent and deleted links are one NotFound — no enumeration.
        // D6: status check BEFORE any password logic — an expired/deleted row cannot be unlocked regardless of credentials.
        var (state, transfer, _) = await PublicTransferLookup.ResolveAsync(_store, request.LinkId, cancellationToken);
        if (transfer is null)
            return new UnlockTransferResult(UnlockState.NotFound);

        if (state == PublicTransferState.Expired)
            return new UnlockTransferResult(UnlockState.Expired, SenderEmail: transfer.SenderEmail);

        if (state == PublicTransferState.DownloadLimit)
            return new UnlockTransferResult(UnlockState.DownloadLimit, SenderEmail: transfer.SenderEmail);

        // Active but no password set → NotFound (FR-003-9 single-body invariant — same as endpoint 4's unknown case).
        if (transfer.PasswordHash is null)
            return new UnlockTransferResult(UnlockState.NotFound);

        // TA-9.1: exact inverse of SendTransfer.cs — same PasswordHasher<string>, same user-id keying (transfer.Id.ToString("n")).
        // Any drift here means every correct password fails; the integration + unit tests pin this via a known id+hash pair.
        var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<string>();
        var verifyStatus = hasher.VerifyHashedPassword(transfer.Id.ToString("n"), transfer.PasswordHash, request.Password);

        if (verifyStatus is not (Microsoft.AspNetCore.Identity.PasswordVerificationResult.Success or Microsoft.AspNetCore.Identity.PasswordVerificationResult.SuccessRehashNeeded))
        {
            // TA-9.4: property-free event — the password value never enters any log line; only the closed name travels.
            _telemetry.LogEvent(TelemetryEvents.PasswordWrong);
            return new UnlockTransferResult(UnlockState.WrongPassword); // D2.6: result state, not an exception — Program.cs maps the 401 body
        }

        _telemetry.LogEvent(TelemetryEvents.PasswordCorrect);
        return new UnlockTransferResult(UnlockState.Active, Token: _minter.Mint(request.LinkId));
    }
}
