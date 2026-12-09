/**
 * Column widths of the send-details fields (TA-3.2). They are schema widths, not Limits Registry constants,
 * so they do not come from the plan read.
 */

/** Transfer.Note NVARCHAR(500) — longest note the form accepts. */
export const NOTE_MAX_LENGTH = 500

/** Transfer.SenderName NVARCHAR(100) — longest sender name the form accepts. */
export const SENDER_NAME_MAX_LENGTH = 100

/** Note length at which the counter switches to its warning style (90 % of the maximum). */
export const NOTE_WARN_AT = Math.floor(NOTE_MAX_LENGTH * 0.9)
