using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Options;

namespace PulseGuard.Monitoring;

/// <summary>
/// Performs one website check:
/// <list type="number">
/// <item>validates the URL and resolves DNS through <see cref="SsrfGuard"/> (blocked addresses fail the check);</item>
/// <item>follows up to N redirects manually, validating every hop, with an HTTP timeout;</item>
/// <item>measures total HTTP latency and final status code (2xx/3xx = success);</item>
/// <item>optionally sends an ICMP ping as an informational signal only — it never decides success;</item>
/// <item>for https URLs, reads the certificate expiry with <see cref="SslStream"/> as a separate probe.</item>
/// </list>
/// The underlying <see cref="SocketsHttpHandler"/> uses <see cref="SsrfGuard.ConnectAsync"/> at connect
/// time, so DNS rebinding or a redirect cannot reach a private/metadata address.
/// </summary>
public sealed class WebsiteChecker : IWebsiteChecker, IDisposable
{
    private const int MaxErrorLength = 500;

    private readonly SsrfGuard _guard;
    private readonly MonitoringOptions _options;
    private readonly ILogger<WebsiteChecker> _logger;
    private readonly HttpClient _httpClient;
    private readonly Func<IPAddress, CancellationToken, Task<bool?>> _icmpProbe;
    private readonly Func<string, int, CancellationToken, Task<DateTimeOffset?>> _certificateProbe;

    public WebsiteChecker(SsrfGuard guard, IOptions<MonitoringOptions> options, ILogger<WebsiteChecker> logger)
        : this(guard, options.Value, logger, CreateHandler(guard), null, null)
    {
    }

    /// <summary>Test seam: inject a fake HTTP handler and fake ICMP/TLS probes.</summary>
    internal WebsiteChecker(
        SsrfGuard guard,
        MonitoringOptions options,
        ILogger<WebsiteChecker> logger,
        HttpMessageHandler? httpHandler,
        Func<IPAddress, CancellationToken, Task<bool?>>? icmpProbe = null,
        Func<string, int, CancellationToken, Task<DateTimeOffset?>>? certificateProbe = null)
    {
        _guard = guard;
        _options = options;
        _logger = logger;
        _httpClient = new HttpClient(httpHandler ?? CreateHandler(guard), disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        _icmpProbe = icmpProbe ?? DefaultIcmpProbeAsync;
        _certificateProbe = certificateProbe ?? DefaultCertificateProbeAsync;
    }

    public async Task<CheckResult> CheckAsync(Uri target, CancellationToken cancellationToken = default)
    {
        var startedUtc = DateTimeOffset.UtcNow;

        if (!_guard.ValidateUri(target, out var uriError))
        {
            return Failure(startedUtc, 0, uriError!, null, null, null);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_options.RequestTimeout);
        var checkCt = timeoutCts.Token;

        int? dnsMs;
        IPAddress[] addresses;
        var dnsWatch = Stopwatch.StartNew();
        try
        {
            addresses = await _guard.ResolveAllowedAddressesAsync(target.DnsSafeHost, checkCt);
            dnsWatch.Stop();
            dnsMs = (int)Math.Min(dnsWatch.ElapsedMilliseconds, int.MaxValue);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Failure(startedUtc, 0, $"DNS resolution timed out after {FormatSeconds(_options.RequestTimeout)}s.", null, null, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is SsrfBlockedException or SocketException or ArgumentException)
        {
            return Failure(startedUtc, 0, ex.Message, null, null, null);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "DNS resolution failed for {Host}", target.Host);
            return Failure(startedUtc, 0, ex.Message, null, null, null);
        }

        // Optional extra signals: neither one can make a reachable site look down.
        Task<bool?> icmpTask = Task.FromResult<bool?>(null);
        if (_options.EnableIcmp && addresses.Length > 0)
        {
            icmpTask = SafeProbeAsync(() => _icmpProbe(addresses[0], checkCt));
        }

        Task<DateTimeOffset?> certificateTask = Task.FromResult<DateTimeOffset?>(null);
        if (target.Scheme == Uri.UriSchemeHttps)
        {
            var certificatePort = target.IsDefaultPort ? 443 : target.Port;
            certificateTask = SafeProbeAsync(() => _certificateProbe(target.DnsSafeHost, certificatePort, checkCt));
        }

        int? statusCode = null;
        string? error = null;
        var current = target;
        var httpWatch = Stopwatch.StartNew();

        try
        {
            for (var hop = 0; hop <= _options.EffectiveMaxRedirects; hop++)
            {
                if (hop > 0)
                {
                    // Validate every redirect target before sending anything to it.
                    if (!_guard.ValidateUri(current, out var redirectError))
                    {
                        error = redirectError;
                        statusCode = null;
                        break;
                    }

                    await _guard.ResolveAllowedAddressesAsync(current.DnsSafeHost, checkCt);
                }

                using var request = new HttpRequestMessage(HttpMethod.Get, current);
                request.Headers.UserAgent.ParseAdd("PulseGuard/1.0");

                using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, checkCt);
                statusCode = (int)response.StatusCode;

                if (statusCode is >= 300 and < 400 && response.Headers.Location is { } location)
                {
                    if (hop == _options.EffectiveMaxRedirects)
                    {
                        error = $"Too many redirects (limit {_options.EffectiveMaxRedirects}).";
                        statusCode = null;
                        break;
                    }

                    if (!Uri.TryCreate(current, location, out var next))
                    {
                        error = "Redirect returned an invalid Location header.";
                        statusCode = null;
                        break;
                    }

                    current = next;
                    statusCode = null;
                    continue;
                }

                if (statusCode is >= 200 and < 400)
                {
                    error = null;
                }
                else
                {
                    error = $"HTTP {statusCode} {response.ReasonPhrase}".Trim();
                }

                break;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            error = $"Request timed out after {FormatSeconds(_options.RequestTimeout)}s.";
            statusCode = null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is SsrfBlockedException || ex.InnerException is SsrfBlockedException)
        {
            error = (ex as SsrfBlockedException)?.Message ?? ex.InnerException!.Message;
            statusCode = null;
        }
        catch (Exception ex)
        {
            error = string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;
            statusCode = null;
        }

        httpWatch.Stop();
        var latencyMs = (int)Math.Min(httpWatch.ElapsedMilliseconds, int.MaxValue);

        var icmpReachable = await icmpTask;
        var certificateExpiresAt = await certificateTask;

        var success = error is null && statusCode is >= 200 and < 400;
        if (!success && error is null)
        {
            error = "Check failed.";
        }

        if (!success)
        {
            _logger.LogDebug("Check failed for {Url}: {Error}", target, error);
        }

        return new CheckResult(
            startedUtc,
            success,
            latencyMs,
            statusCode,
            success ? null : Truncate(error, MaxErrorLength),
            dnsMs,
            icmpReachable,
            certificateExpiresAt);
    }

    public void Dispose() => _httpClient.Dispose();

    private async Task<bool?> DefaultIcmpProbeAsync(IPAddress address, CancellationToken cancellationToken)
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(address, (int)_options.IcmpTimeout.TotalMilliseconds).WaitAsync(cancellationToken);
            return reply.Status == IPStatus.Success;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "ICMP probe failed for {Address} (ignored; ICMP is optional)", address);
            return null;
        }
    }

    private async Task<DateTimeOffset?> DefaultCertificateProbeAsync(string host, int port, CancellationToken cancellationToken)
    {
        try
        {
            DateTimeOffset? expiry = null;
            using var socket = await _guard.ConnectAsync(host, port, cancellationToken);
            using var network = new NetworkStream(socket, ownsSocket: false);
            using var ssl = new SslStream(
                network,
                leaveInnerStreamOpen: false,
                (_, certificate, _, _) =>
                {
                    if (certificate is X509Certificate2 x509)
                    {
                        expiry = new DateTimeOffset(x509.NotAfter.ToUniversalTime(), TimeSpan.Zero);
                    }
                    else if (certificate is not null)
                    {
                        using var copy = X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());
                        expiry = new DateTimeOffset(copy.NotAfter.ToUniversalTime(), TimeSpan.Zero);
                    }

                    // This probe only reads the certificate dates; HttpClient does the real validation.
                    return true;
                });

            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = host,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                ApplicationProtocols = [SslApplicationProtocol.Http11]
            }, cancellationToken);

            return expiry;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Certificate probe failed for {Host}:{Port} (ignored)", host, port);
            return null;
        }
    }

    private static async Task<T?> SafeProbeAsync<T>(Func<Task<T?>> probe)
    {
        try
        {
            return await probe();
        }
        catch
        {
            return default;
        }
    }

    private static SocketsHttpHandler CreateHandler(SsrfGuard guard) =>
        new()
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            ConnectCallback = async (context, cancellationToken) =>
            {
                var socket = await guard.ConnectAsync(context.DnsEndPoint.Host, context.DnsEndPoint.Port, cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
        };

    private static CheckResult Failure(
        DateTimeOffset startedUtc,
        int latencyMs,
        string error,
        int? statusCode,
        int? dnsMs,
        bool? icmpReachable) =>
        new(startedUtc, false, latencyMs, statusCode, Truncate(error, MaxErrorLength), dnsMs, icmpReachable, null);

    private static string FormatSeconds(TimeSpan timeout) => timeout.TotalSeconds.ToString("0.#");

    private static string Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
