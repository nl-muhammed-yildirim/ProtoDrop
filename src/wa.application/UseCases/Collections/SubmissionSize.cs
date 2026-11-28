using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.application.UseCases.Collections;

/// <summary>The size rule shared by the submission draft and finalize steps: the declared files against the owner's plan limits.</summary>
internal static class SubmissionSize
{
    /// <summary>Checks the declared file sizes against MAX_SINGLE_FILE and MAX_TRANSFER_SIZE (strict: exactly-at-limit passes).</summary>
    /// <param name="sizes">Declared size in bytes of every file.</param>
    /// <param name="limits">The collection owner's effective limits.</param>
    /// <returns>The exception to throw when a limit is exceeded; null when the selection fits.</returns>
    internal static TransferSizeExceededException? Violation(IReadOnlyList<long> sizes, LimitsRecord limits)
    {
        long total = 0;
        long overSingle = 0;
        foreach (var size in sizes)
        {
            total += size;
            if (overSingle == 0 && size > limits.MaxSingleFile) overSingle = size;
        }

        return overSingle > 0 || total > limits.MaxTransferSize
            ? new TransferSizeExceededException(total, limits.MaxTransferSize, overSingle, limits.MaxSingleFile)
            : null;
    }
}
