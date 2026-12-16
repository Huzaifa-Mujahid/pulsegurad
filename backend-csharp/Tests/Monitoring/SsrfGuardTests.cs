using System.Net;
using System.Net.Sockets;
using PulseGuard.Monitoring;

namespace PulseGuard.Tests.Monitoring;

public class SsrfGuardTests
{
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("127.255.255.254")]
    [InlineData("10.0.0.1")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.255")]
    [InlineData("192.168.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("169.254.170.2")]
    [InlineData("100.100.100.200")]
    [InlineData("0.0.0.0")]
    [InlineData("224.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("::1")]
    [InlineData("::")]
    [InlineData("fc00::1")]
    [InlineData("fd00:ec2::254")]
    [InlineData("fe80::1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("::ffff:169.254.169.254")]
    public void IsBlocked_BlocksLoopbackPrivateLinkLocalAndMetadata(string ip)
    {
        Assert.True(SsrfGuard.IsBlocked(IPAddress.Parse(ip)));
    }

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("1.1.1.1")]
    [InlineData("93.184.216.34")]
    [InlineData("172.32.0.1")]
    [InlineData("2606:2800:220:1:248:1893:25c8:1946")]
    public void IsBlocked_AllowsPublicAddresses(string ip)
    {
        Assert.False(SsrfGuard.IsBlocked(IPAddress.Parse(ip)));
    }

    [Theory]
    [InlineData("ftp://example.com/file")]
    [InlineData("file:///etc/passwd")]
    [InlineData("http://localhost/")]
    [InlineData("http://api.localhost/")]
    [InlineData("http://metadata.google.internal/computeMetadata/v1/")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://127.0.0.1:8080/")]
    [InlineData("http://10.0.0.5/")]
    [InlineData("http://[::1]/")]
    [InlineData("http://user:pass@example.com/")]
    public void ValidateUri_RejectsUnsafeUrls(string url)
    {
        var guard = new SsrfGuard();

        Assert.False(guard.ValidateUri(new Uri(url), out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Theory]
    [InlineData("https://example.com/health")]
    [InlineData("http://example.com:8080/path?x=1")]
    [InlineData("https://[2606:2800:220:1:248:1893:25c8:1946]/")]
    public void ValidateUri_AcceptsPublicHttpAndHttpsUrls(string url)
    {
        var guard = new SsrfGuard();

        Assert.True(guard.ValidateUri(new Uri(url), out var error));
        Assert.Null(error);
    }

    [Fact]
    public async Task ResolveAllowedAddresses_BlocksHostnamesResolvingToPrivateOrMetadataIps()
    {
        static Task<IReadOnlyList<IPAddress>> Resolve(string host, CancellationToken _)
        {
            IReadOnlyList<IPAddress> result = host switch
            {
                "internal.example" => new IPAddress[] { IPAddress.Parse("10.1.2.3") },
                "metadata.example" => new IPAddress[] { IPAddress.Parse("169.254.169.254") },
                "metadata-v6.example" => new IPAddress[] { IPAddress.Parse("fd00:ec2::254") },
                "rebind.example" => new IPAddress[] { IPAddress.Parse("93.184.216.34"), IPAddress.Parse("127.0.0.1") },
                _ => new IPAddress[] { IPAddress.Parse("93.184.216.34") }
            };
            return Task.FromResult(result);
        }

        var guard = new SsrfGuard(Resolve);

        await Assert.ThrowsAsync<SsrfBlockedException>(() => guard.ResolveAllowedAddressesAsync("internal.example"));
        await Assert.ThrowsAsync<SsrfBlockedException>(() => guard.ResolveAllowedAddressesAsync("metadata.example"));
        await Assert.ThrowsAsync<SsrfBlockedException>(() => guard.ResolveAllowedAddressesAsync("metadata-v6.example"));
        await Assert.ThrowsAsync<SsrfBlockedException>(() => guard.ResolveAllowedAddressesAsync("rebind.example"));

        var addresses = await guard.ResolveAllowedAddressesAsync("public.example");
        Assert.Equal(IPAddress.Parse("93.184.216.34"), Assert.Single(addresses));
    }

    [Fact]
    public async Task ResolveAllowedAddresses_LiteralIpSkipsDnsAndIsValidated()
    {
        var resolverCalls = 0;
        var guard = new SsrfGuard(
            (_, _) =>
            {
                Interlocked.Increment(ref resolverCalls);
                return Task.FromResult<IReadOnlyList<IPAddress>>(new IPAddress[] { IPAddress.Parse("93.184.216.34") });
            });

        await Assert.ThrowsAsync<SsrfBlockedException>(() => guard.ResolveAllowedAddressesAsync("127.0.0.1"));
        await Assert.ThrowsAsync<SsrfBlockedException>(() => guard.ResolveAllowedAddressesAsync("169.254.169.254"));

        var allowed = await guard.ResolveAllowedAddressesAsync("93.184.216.34");
        Assert.Equal(IPAddress.Parse("93.184.216.34"), Assert.Single(allowed));
        Assert.Equal(0, resolverCalls);
    }

    [Fact]
    public async Task ConnectAsync_BlockedHost_NeverCallsSocketConnector()
    {
        var connectorCalls = 0;
        var guard = new SsrfGuard(
            (_, _) => Task.FromResult<IReadOnlyList<IPAddress>>(new IPAddress[] { IPAddress.Parse("169.254.169.254") }),
            (_, _, _) =>
            {
                Interlocked.Increment(ref connectorCalls);
                throw new InvalidOperationException("connector must not be called for a blocked address");
            });

        await Assert.ThrowsAsync<SsrfBlockedException>(() => guard.ConnectAsync("metadata.example", 80));
        Assert.Equal(0, connectorCalls);
    }

    [Fact]
    public async Task ConnectAsync_AllowedHost_ConnectsToVettedResolvedAddress()
    {
        IPAddress? connectedAddress = null;
        var connectedPort = 0;
        var guard = new SsrfGuard(
            (_, _) => Task.FromResult<IReadOnlyList<IPAddress>>(new IPAddress[] { IPAddress.Parse("93.184.216.34") }),
            (address, port, _) =>
            {
                connectedAddress = address;
                connectedPort = port;
                return Task.FromResult(new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp));
            });

        using var socket = await guard.ConnectAsync("public.example", 443);

        Assert.Equal(IPAddress.Parse("93.184.216.34"), connectedAddress);
        Assert.Equal(443, connectedPort);
        Assert.Equal(AddressFamily.InterNetwork, socket.AddressFamily);
    }
}
