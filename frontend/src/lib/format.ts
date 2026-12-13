/** Formats an ISO timestamp as `yyyy-MM-dd HH:mm:ssZ` (UTC), like the Blazor `u` format. */
export function formatUtc(iso: string): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) {
    return iso;
  }

  const pad = (value: number): string => String(value).padStart(2, '0');
  return (
    `${date.getUTCFullYear()}-${pad(date.getUTCMonth() + 1)}-${pad(date.getUTCDate())} ` +
    `${pad(date.getUTCHours())}:${pad(date.getUTCMinutes())}:${pad(date.getUTCSeconds())}Z`
  );
}

/** Shortens a GUID for compact table display, mirroring the Blazor `ShortId` helper. */
export function shortId(id: string): string {
  return id.length > 8 ? id.slice(0, 8) : id;
}
