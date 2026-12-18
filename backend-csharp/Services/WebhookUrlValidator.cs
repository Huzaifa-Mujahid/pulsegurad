namespace PulseGuard.Services;

/// <summary>
/// Accepts only official Discord and Slack incoming-webhook URLs over HTTPS on their exact
/// official hosts. Guards against look-alike hosts (discord.com.evil.com), userinfo tricks,
/// non-default ports, query/fragment smuggling and malformed token paths.
/// </summary>
public static class WebhookUrlValidator
{
    public const int MaxUrlLength = 2048;

    public const string DiscordInvalidMessage =
        "Discord webhook must be an official https://discord.com/api/webhooks/... URL.";

    public const string SlackInvalidMessage =
        "Slack webhook must be an official https://hooks.slack.com/services/... URL.";

    /// <summary>Returns null when valid, otherwise a user-facing error message.</summary>
    public static string? ValidateDiscord(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return DiscordInvalidMessage;
        }

        var trimmed = url.Trim();
        if (!TryParseWebhookUri(trimmed, out var uri))
        {
            return DiscordInvalidMessage;
        }

        if (!IsHost(uri, "discord.com") && !IsHost(uri, "discordapp.com"))
        {
            return DiscordInvalidMessage;
        }

        var segments = SplitPath(uri);
        if (segments is null)
        {
            return DiscordInvalidMessage;
        }

        var valid = segments.Length switch
        {
            4 => segments[0] == "api"
                && segments[1] == "webhooks"
                && IsDiscordId(segments[2])
                && IsWebhookToken(segments[3]),
            5 => segments[0] == "api"
                && IsApiVersion(segments[1])
                && segments[2] == "webhooks"
                && IsDiscordId(segments[3])
                && IsWebhookToken(segments[4]),
            _ => false
        };

        return valid ? null : DiscordInvalidMessage;
    }

    /// <summary>Returns null when valid, otherwise a user-facing error message.</summary>
    public static string? ValidateSlack(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return SlackInvalidMessage;
        }

        var trimmed = url.Trim();
        if (!TryParseWebhookUri(trimmed, out var uri))
        {
            return SlackInvalidMessage;
        }

        if (!IsHost(uri, "hooks.slack.com"))
        {
            return SlackInvalidMessage;
        }

        var segments = SplitPath(uri);
        if (segments is null || segments.Length != 4 || segments[0] != "services")
        {
            return SlackInvalidMessage;
        }

        var valid = segments.Skip(1).All(IsWebhookToken);
        return valid ? null : SlackInvalidMessage;
    }

    public static bool IsOfficialDiscord(string? url) => ValidateDiscord(url) is null;

    public static bool IsOfficialSlack(string? url) => ValidateSlack(url) is null;

    private static bool TryParseWebhookUri(string url, out Uri uri)
    {
        uri = null!;
        if (url.Length > MaxUrlLength)
        {
            return false;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed))
        {
            return false;
        }

        // HTTPS only, no embedded credentials, default HTTPS port only, no query or fragment.
        if (parsed.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(parsed.UserInfo)
            || !parsed.IsDefaultPort
            || !string.IsNullOrEmpty(parsed.Query)
            || !string.IsNullOrEmpty(parsed.Fragment))
        {
            return false;
        }

        uri = parsed;
        return true;
    }

    private static bool IsHost(Uri uri, string expectedHost) =>
        string.Equals(uri.Host, expectedHost, StringComparison.OrdinalIgnoreCase);

    private static string[]? SplitPath(Uri uri)
    {
        var path = uri.AbsolutePath;
        if (!path.StartsWith('/'))
        {
            return null;
        }

        var trimmed = path.Trim('/');
        if (trimmed.Length == 0)
        {
            return null;
        }

        var segments = trimmed.Split('/');
        // Reject empty segments ("//"), percent-encoded separators and dot segments.
        if (segments.Any(segment =>
                segment.Length == 0
                || segment is "." or ".."
                || segment.Contains('%')
                || segment.Contains('\\')))
        {
            return null;
        }

        return segments;
    }

    private static bool IsApiVersion(string segment) =>
        segment.Length is >= 2 and <= 4
        && segment[0] == 'v'
        && segment.Skip(1).All(char.IsAsciiDigit);

    private static bool IsDiscordId(string segment) =>
        segment.Length is >= 1 and <= 32 && segment.All(char.IsAsciiDigit);

    private static bool IsWebhookToken(string segment) =>
        segment.Length is >= 1 and <= 256
        && segment.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.');
}
