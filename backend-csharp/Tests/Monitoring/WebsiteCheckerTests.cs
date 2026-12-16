using System.Net;
using System.Net.Http;
using Microsoft.Extensions.Logging.Abstractions;
using PulseGuard.Monitoring;

namespace PulseGuard.Tests.Monitoring;

public class WebsiteCheckerTests
{
    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;
        private readonly object _sync = new();

        public StubHttpMessageHandler(Func<HttpRequestMessage, int, Task<HttpResponseMessage>> handler)
        {
            _handler = (request, ct) =>
            {
                int call;
                lock (_sync)
                {
                    RequestUris.Add(request.RequestUri!);
                    call = RequestUris.Count;
                }

                return handler(request, call);
            };
        }

        public List<Uri> RequestUris { get; } = [];

        public int Calls
        {
            get
            {
                lock (_sync)
                {
                    return RequestUris.Count;
                }
            }
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            _handler(request, cancellationToken);
    }

    private static SsrfGuard Guard(Dictionary<string, string>? hostMap = null)
    {
        return new SsrfGuard((host, _) =>
        {
            var ip = hostMap?.TryGetValue(host, out var mapped) == true ? mapped : "93.184.216.34";
            return Task.FromResult<IReadOnlyList<IPAddress>>(new IPAddress[] { IPAddress.Parse(ip) });
        });
    }

    private static WebsiteChecker CreateChecker(
        StubHttpMessageHandler handler,
        SsrfGuard? guard = null,
        MonitoringOptions? options = null,
        Func<IPAddress, CancellationToken, Task<bool?>>? icmpProbe = null,
        Func<string, int, CancellationToken, Task<DateTimeOffset?>>? certificateProbe = null)
    {
        return new WebsiteChecker(
            guard ?? Guard(),
            options ?? new MonitoringOptions { EnableIcmp = false, RequestTimeoutSeconds = 5 },
            NullLogger<WebsiteChecker>.Instance,
            handler,
            icmpProbe ?? ((_, _) => Task.FromResult<bool?>(null)),
            certificateProbe ?? ((_, _, _) => Task.FromResult<DateTimeOffset?>(null)));
    }

    [Fact]
    public async Task Check_Http200_ReturnsSuccessWithStatusLatencyDnsAndCertificate()
    {
        var certExpiry = new DateTimeOffset(2027, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        using var checker = CreateChecker(
            handler,
            certificateProbe: (host, port, _) =>
            {
                Assert.Equal("public.example", host);
                Assert.Equal(443, port);
                return Task.FromResult<DateTimeOffset?>(certExpiry);
            });

        var result = await checker.CheckAsync(new Uri("https://public.example/health"));

        Assert.True(result.Success);
        Assert.Equal(200, result.StatusCode);
        Assert.Null(result.Error);
        Assert.True(result.LatencyMs >= 0);
        Assert.NotNull(result.DnsMs);
        Assert.Equal(certExpiry, result.CertificateExpiresAt);
        Assert.Equal("https://public.example/health", Assert.Single(handler.RequestUris).ToString());
    }

    [Fact]
    public async Task Check_IcmpFailureAlone_DoesNotMakeSiteDown()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        using var checker = CreateChecker(
            handler,
            options: new MonitoringOptions { EnableIcmp = true, RequestTimeoutSeconds = 5 },
            icmpProbe: (_, _) => Task.FromResult<bool?>(false));

        var result = await checker.CheckAsync(new Uri("http://public.example/"));

        Assert.True(result.Success);
        Assert.Equal(200, result.StatusCode);
        Assert.False(result.IcmpReachable);
    }

    [Fact]
    public async Task Check_Http500_ReturnsFailureWithStatusCode()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        using var checker = CreateChecker(handler);

        var result = await checker.CheckAsync(new Uri("http://public.example/"));

        Assert.False(result.Success);
        Assert.Equal(500, result.StatusCode);
        Assert.Contains("500", result.Error);
    }

    [Fact]
    public async Task Check_RedirectToMetadataLiteral_IsBlockedBeforeSecondRequest()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.Location = new Uri("http://169.254.169.254/latest/meta-data/");
            return Task.FromResult(response);
        });
        using var checker = CreateChecker(handler);

        var result = await checker.CheckAsync(new Uri("https://public.example/"));

        Assert.False(result.Success);
        Assert.Null(result.StatusCode);
        Assert.Contains("blocked", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, handler.Calls);
        Assert.Equal("https://public.example/", handler.RequestUris[0].ToString());
    }

    [Fact]
    public async Task Check_RedirectToHostnameResolvingPrivate_IsBlockedBeforeSecondRequest()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.Location = new Uri("http://internal.example/secret");
            return Task.FromResult(response);
        });
        var guard = Guard(new Dictionary<string, string> { ["internal.example"] = "10.0.0.5" });
        using var checker = CreateChecker(handler, guard);

        var result = await checker.CheckAsync(new Uri("https://public.example/"));

        Assert.False(result.Success);
        Assert.Contains("blocked", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Check_PublicRedirect_IsFollowedAndFinalStatusIsUsed()
    {
        var handler = new StubHttpMessageHandler((request, call) =>
        {
            if (call == 1)
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri("/next", UriKind.Relative);
                return Task.FromResult(redirect);
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        using var checker = CreateChecker(handler);

        var result = await checker.CheckAsync(new Uri("https://public.example/start"));

        Assert.True(result.Success);
        Assert.Equal(200, result.StatusCode);
        Assert.Equal(2, handler.Calls);
        Assert.Equal("https://public.example/next", handler.RequestUris[1].ToString());
    }

    [Fact]
    public async Task Check_TooManyRedirects_Fails()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.Location = new Uri("https://public.example/loop");
            return Task.FromResult(response);
        });
        using var checker = CreateChecker(handler, options: new MonitoringOptions { EnableIcmp = false, MaxRedirects = 2, RequestTimeoutSeconds = 5 });

        var result = await checker.CheckAsync(new Uri("https://public.example/"));

        Assert.False(result.Success);
        Assert.Contains("redirect", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(3, handler.Calls);
    }

    [Fact]
    public async Task Check_PrivateLiteralUrl_IsRejectedWithoutDnsOrHttp()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        using var checker = CreateChecker(handler);

        var result = await checker.CheckAsync(new Uri("http://127.0.0.1:8080/admin"));

        Assert.False(result.Success);
        Assert.Contains("blocked", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, handler.Calls);
    }
}
