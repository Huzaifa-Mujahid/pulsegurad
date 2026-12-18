/**
 * Client-side mirror of the API's official webhook URL rules. The server re-validates every
 * URL on save and again before every delivery, so this only gives immediate field feedback.
 */
export const DISCORD_WEBHOOK_ERROR =
  'Discord webhook must be an official https://discord.com/api/webhooks/... URL.';
export const SLACK_WEBHOOK_ERROR =
  'Slack webhook must be an official https://hooks.slack.com/services/... URL.';

const MAX_URL_LENGTH = 2048;

/** Returns null when the field is blank (channel cleared) or the URL is an official Discord webhook. */
export function validateDiscordWebhook(value: string): string | null {
  const trimmed = value.trim();
  if (!trimmed) return null;
  return isOfficialDiscord(trimmed) ? null : DISCORD_WEBHOOK_ERROR;
}

/** Returns null when the field is blank (channel cleared) or the URL is an official Slack webhook. */
export function validateSlackWebhook(value: string): string | null {
  const trimmed = value.trim();
  if (!trimmed) return null;
  return isOfficialSlack(trimmed) ? null : SLACK_WEBHOOK_ERROR;
}

function isOfficialDiscord(url: string): boolean {
  const parsed = parseOfficialHttpsUrl(url);
  if (!parsed) return false;
  if (parsed.hostname !== 'discord.com' && parsed.hostname !== 'discordapp.com') return false;

  const segments = splitPath(parsed.pathname);
  if (!segments) return false;
  if (segments.length === 4) {
    return (
      segments[0] === 'api' &&
      segments[1] === 'webhooks' &&
      isDiscordId(segments[2]) &&
      isWebhookToken(segments[3])
    );
  }
  if (segments.length === 5) {
    return (
      segments[0] === 'api' &&
      isApiVersion(segments[1]) &&
      segments[2] === 'webhooks' &&
      isDiscordId(segments[3]) &&
      isWebhookToken(segments[4])
    );
  }
  return false;
}

function isOfficialSlack(url: string): boolean {
  const parsed = parseOfficialHttpsUrl(url);
  if (!parsed) return false;
  if (parsed.hostname !== 'hooks.slack.com') return false;

  const segments = splitPath(parsed.pathname);
  if (!segments || segments.length !== 4 || segments[0] !== 'services') return false;
  return segments.slice(1).every(isWebhookToken);
}

function parseOfficialHttpsUrl(value: string): URL | null {
  if (value.length > MAX_URL_LENGTH) return null;
  // Backslashes can be normalized into path separators by URL parsers; reject them outright.
  if (value.includes('\\')) return null;

  let parsed: URL;
  try {
    parsed = new URL(value);
  } catch {
    return null;
  }

  if (parsed.protocol !== 'https:') return null;
  if (parsed.username || parsed.password) return null;
  // URL normalizes an explicit default port (443) to '', matching the server's IsDefaultPort.
  if (parsed.port) return null;
  if (parsed.search || parsed.hash) return null;
  return parsed;
}

function splitPath(pathname: string): string[] | null {
  if (!pathname.startsWith('/')) return null;
  const trimmed = pathname.replace(/^\/+|\/+$/g, '');
  if (!trimmed) return null;
  const segments = trimmed.split('/');
  if (
    segments.some(
      (segment) =>
        segment.length === 0 ||
        segment === '.' ||
        segment === '..' ||
        segment.includes('%') ||
        segment.includes('\\'),
    )
  ) {
    return null;
  }
  return segments;
}

function isApiVersion(segment: string): boolean {
  return /^v\d{1,3}$/.test(segment);
}

function isDiscordId(segment: string): boolean {
  return /^\d{1,32}$/.test(segment);
}

function isWebhookToken(segment: string): boolean {
  return /^[A-Za-z0-9._-]{1,256}$/.test(segment);
}
