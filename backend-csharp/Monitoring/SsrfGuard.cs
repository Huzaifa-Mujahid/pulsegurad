using System.Net;
using System.Net.Sockets;

namespace PulseGuard.Monitoring;

/// <summary>Thrown when a URL or hostname resolves to a blocked address (SSRF protection).</summary>
public sealed class SsrfBlockedException(string message) : Exception(message);

/// <summary>
/// SSRF guard: only http/https URLs are allowed; loopback, private, link-local, CGNAT and cloud
/// metadata addresses are rejected both before a request and again when the TCP socket is opened.
/// <para>
/// <see cref="ConnectAsync"/> resolves the hostname and validates <b>every</b> returned address,
/// then connects the socket to the vetted IP. The HTTP handler calls it from its ConnectCallback,
/// so DNS rebinding and redirects cannot bypass the check.
/// </para>
/// </summary>
public sealed class SsrfGuard
{
    public delegate Task<IReadOnlyList<IPAddress>> DnsResolver(string host, CancellationToken cancellationToken);

    public delegate Task<Socket> SocketConnector(IPAddress address, int port, CancellationToken cancellationToken);

    private static readonly string[] BlockedHostNames =
    [
        "localhost",
        "metadata.google.internal",
        "metadata.goog",
        "instance-data",
        "instance-data.ec2.internal"
    ];

    private readonly DnsResolver _dnsResolver;
    private readonly SocketConnector? _socketConnector;

    public SsrfGuard() : this(null, null)
    {
    }

    /// <summary>Test seam: inject a fake DNS resolver and/or socket connector.</summary>
    public SsrfGuard(DnsResolver? dnsResolver, SocketConnector? socketConnector = null)
    {
        _dnsResolver = dnsResolver ?? DefaultResolveAsync;
        _socketConnector = socketConnector;
    }

    /// <summary>Checks scheme, host, embedded credentials and literal blocked IPs (no DNS lookup).</summary>
    public bool ValidateUri(Uri? uri, out string? error)
    {
        error = null;

        if (uri is null || !uri.IsAbsoluteUri)
        {
            error = "URL must be an absolute http:// or https:// address.";
            return false;
        }

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            error = "Only http:// and https:// URLs are allowed.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(uri.Host))
        {
            error = "URL must include a host.";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            error = "URLs with embedded credentials are not allowed.";
            return false;
        }

        var host = NormalizeHost(uri.DnsSafeHost);
        if (IsBlockedHostName(host))
        {
            error = $"Host '{host}' is blocked by SSRF protection.";
            return false;
        }

        if (IPAddress.TryParse(host, out var literal) && IsBlocked(literal))
        {
            error = $"Address {literal} is blocked (loopback, private, link-local, or metadata).";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Resolves a hostname and rejects the request if any resolved address is blocked. IP literals
    /// are validated directly without DNS.
    /// </summary>
    public async Task<IPAddress[]> ResolveAllowedAddressesAsync(string host, CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeHost(host);
        if (string.IsNullOrEmpty(normalized))
        {
            throw new SsrfBlockedException("Host is empty.");
        }

        if (IPAddress.TryParse(normalized, out var literal))
        {
            EnsureAllowed(literal, normalized);
            return [literal];
        }

        IReadOnlyList<IPAddress> addresses;
        try
        {
            addresses = await _dnsResolver(normalized, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is SocketException or ArgumentException)
        {
            throw new SocketException((int)SocketError.HostNotFound);
        }

        if (addresses.Count == 0)
        {
            throw new SocketException((int)SocketError.HostNotFound);
        }

        foreach (var address in addresses)
        {
            EnsureAllowed(address, normalized);
        }

        return addresses.ToArray();
    }

    /// <summary>
    /// Resolves and validates the host, then connects a TCP socket to one of the vetted IPs.
    /// Never connects to an address that has not passed <see cref="IsBlocked"/>.
    /// </summary>
    public async Task<Socket> ConnectAsync(string host, int port, CancellationToken cancellationToken = default)
    {
        var addresses = await ResolveAllowedAddressesAsync(host, cancellationToken);

        Exception? lastError = null;
        foreach (var address in addresses)
        {
            Socket? socket = null;
            try
            {
                if (_socketConnector is not null)
                {
                    return await _socketConnector(address, port, cancellationToken);
                }

                socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                await socket.ConnectAsync(address, port, cancellationToken);
                return socket;
            }
            catch (OperationCanceledException)
            {
                socket?.Dispose();
                throw;
            }
            catch (Exception ex) when (ex is SocketException or IOException)
            {
                socket?.Dispose();
                lastError = ex;
            }
        }

        throw lastError ?? new SocketException((int)SocketError.HostUnreachable);
    }

    /// <summary>True for loopback, private, link-local, CGNAT/metadata, multicast and reserved ranges.</summary>
    public static bool IsBlocked(IPAddress address)
    {
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv4MappedToIPv6)
            {
                return IsBlocked(address.MapToIPv4());
            }

            if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.IPv6Any) || address.Equals(IPAddress.IPv6None))
            {
                return true;
            }

            var b = address.GetAddressBytes();

            if ((b[0] & 0xFE) == 0xFC)
            {
                return true; // fc00::/7 unique local (includes fd00:ec2::254 metadata)
            }

            if (b[0] == 0xFE && (b[1] & 0xC0) == 0x80)
            {
                return true; // fe80::/10 link-local
            }

            if (b[0] == 0xFE && (b[1] & 0xC0) == 0xC0)
            {
                return true; // fec0::/10 deprecated site-local
            }

            if (b[0] == 0xFF)
            {
                return true; // multicast
            }

            if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8)
            {
                return true; // 2001:db8::/32 documentation
            }

            if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xFF && b[3] == 0x9B)
            {
                return true; // 64:ff9b::/96 NAT64 can embed private IPv4
            }

            if (b[0] == 0x20 && (b[1] == 0x02 || (b[1] == 0x01 && b[2] == 0x00 && b[3] == 0x00)))
            {
                return true; // 2002::/16 6to4 and 2001::/32 Teredo can embed private IPv4
            }

            for (var i = 0; i < 12; i++)
            {
                if (b[i] != 0)
                {
                    return false;
                }
            }

            return true; // IPv4-compatible ::/96
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();

            if (b[0] == 0) return true;                                    // 0.0.0.0/8
            if (b[0] == 10) return true;                                   // 10.0.0.0/8 private
            if (b[0] == 100 && b[1] is >= 64 and <= 127) return true;      // 100.64.0.0/10 CGNAT (incl. 100.100.100.200 metadata)
            if (b[0] == 127) return true;                                  // 127.0.0.0/8 loopback
            if (b[0] == 169 && b[1] == 254) return true;                   // 169.254.0.0/16 link-local (incl. 169.254.169.254 metadata)
            if (b[0] == 172 && b[1] is >= 16 and <= 31) return true;       // 172.16.0.0/12 private
            if (b[0] == 192 && b[1] == 0 && b[2] == 0) return true;        // 192.0.0.0/24 IETF protocol assignments
            if (b[0] == 192 && b[1] == 0 && b[2] == 2) return true;        // 192.0.2.0/24 documentation
            if (b[0] == 192 && b[1] == 168) return true;                   // 192.168.0.0/16 private
            if (b[0] == 192 && b[1] == 88 && b[2] == 99) return true;      // 192.88.99.0/24 6to4 relay
            if (b[0] == 198 && (b[1] == 18 || b[1] == 19)) return true;    // 198.18.0.0/15 benchmarking
            if (b[0] == 198 && b[1] == 51 && b[2] == 100) return true;     // 198.51.100.0/24 documentation
            if (b[0] == 203 && b[1] == 0 && b[2] == 113) return true;      // 203.0.113.0/24 documentation
            if (b[0] >= 224) return true;                                  // multicast, reserved, broadcast

            return false;
        }

        return true;
    }

    private static void EnsureAllowed(IPAddress address, string host)
    {
        if (IsBlocked(address))
        {
            throw new SsrfBlockedException(
                $"Address {address} for host '{host}' is blocked (loopback, private, link-local, or metadata).");
        }
    }

    private static bool IsBlockedHostName(string host)
    {
        if (host.Length == 0)
        {
            return false;
        }

        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return BlockedHostNames.Any(b => host.Equals(b, StringComparison.OrdinalIgnoreCase));
    }

    private static string NormalizeHost(string? host) =>
        (host ?? string.Empty).Trim().Trim('[', ']').TrimEnd('.').ToLowerInvariant();

    private static async Task<IReadOnlyList<IPAddress>> DefaultResolveAsync(string host, CancellationToken cancellationToken)
    {
        return await Dns.GetHostAddressesAsync(host, cancellationToken);
    }
}
