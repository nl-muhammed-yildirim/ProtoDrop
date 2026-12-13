/**
 * US-068-03 (D-34): the collector's public name from a collection response, or null. The server already withholds a name made from the email;
 * null here means "no name to show" (missing, not a string, or blank). PII (EC-068-3.1): never pass it to telemetry.
 */
export function readCollectorName(value: unknown): string | null {
  const name = typeof value === 'string' ? value.trim() : ''
  return name === '' ? null : name
}
