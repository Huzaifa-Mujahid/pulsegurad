using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PulseGuard.Services;

namespace PulseGuard.Tests;

/// <summary>Test host for anomaly API tests: real API + fake ML client with a configured service.</summary>
public sealed class MlApiTestFactory : TestWebAppFactory
{
    internal RecordingMlAnomalyClient MlClient { get; } = new();

    public MlApiTestFactory()
        : base(new Dictionary<string, string?>
        {
            ["Ml:ServiceUrl"] = "http://ml.test",
            ["Ml:InternalApiKey"] = "test-ml-internal-key"
        })
    {
    }

    protected override void ConfigureAdditionalServices(IServiceCollection services)
    {
        services.RemoveAll<IMlAnomalyClient>();
        services.AddSingleton<IMlAnomalyClient>(MlClient);
    }
}
