using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace PulseGuard.Data;

/// <summary>
/// Used only by `dotnet ef` at design time so migrations can be generated without starting the API
/// or committing a real connection string. Override with ConnectionStrings__Default if needed.
/// </summary>
public class PulseGuardDbContextFactory : IDesignTimeDbContextFactory<PulseGuardDbContext>
{
    public PulseGuardDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? "Host=localhost;Port=5432;Database=pulseguard;Username=pulseguard;Password=pulseguard_dev";

        var options = new DbContextOptionsBuilder<PulseGuardDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new PulseGuardDbContext(options);
    }
}
