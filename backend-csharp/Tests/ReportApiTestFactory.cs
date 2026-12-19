using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PulseGuard.Services;

namespace PulseGuard.Tests;

/// <summary>Test host for weekly report API tests: real API + fake report client with ML configured.</summary>
public sealed class ReportApiTestFactory : TestWebAppFactory
{
    internal RecordingMlReportClient MlClient { get; } = new();

    public ReportApiTestFactory()
        : base(new Dictionary<string, string?>
        {
            ["Ml:ServiceUrl"] = "http://ml.test",
            ["Ml:InternalApiKey"] = "test-ml-internal-key"
        })
    {
    }

    protected override void ConfigureAdditionalServices(IServiceCollection services)
    {
        services.RemoveAll<IMlReportClient>();
        services.AddSingleton<IMlReportClient>(MlClient);
    }
}
