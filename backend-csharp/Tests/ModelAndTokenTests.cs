using Microsoft.EntityFrameworkCore;
using PulseGuard.Data;
using PulseGuard.Data.Entities;
using PulseGuard.Services;
using Monitor = PulseGuard.Data.Entities.Monitor;

namespace PulseGuard.Tests;

public class ModelAndTokenTests
{
    private const string ConnectionString = "Host=localhost;Port=5432;Database=pulseguard_model_test;Username=test;Password=test";

    private static PulseGuardDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<PulseGuardDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        return new PulseGuardDbContext(options);
    }

    [Fact]
    public void PingLogs_HasCompositeIndexOnMonitorIdAndTimestamp()
    {
        using var db = CreateContext();
        var entity = db.Model.FindEntityType(typeof(PingLog));
        Assert.NotNull(entity);
        Assert.Equal("PingLogs", entity!.GetTableName());

        var index = entity.GetIndexes().SingleOrDefault(i =>
            i.Properties.Select(p => p.Name).SequenceEqual(new[] { "MonitorId", "Timestamp" }));

        Assert.NotNull(index);
        Assert.False(index!.IsUnique);
        Assert.Equal("IX_PingLogs_MonitorId_Timestamp", index.GetDatabaseName());
    }

    [Fact]
    public void Model_ContainsAllTables_StoresEnumsAsStrings_AndHasNoLocalPasswords()
    {
        using var db = CreateContext();

        Assert.Equal("Users", db.Model.FindEntityType(typeof(User))!.GetTableName());
        Assert.Equal("Monitors", db.Model.FindEntityType(typeof(Monitor))!.GetTableName());
        Assert.Equal("PingLogs", db.Model.FindEntityType(typeof(PingLog))!.GetTableName());
        Assert.Equal("Incidents", db.Model.FindEntityType(typeof(Incident))!.GetTableName());
        Assert.Equal("AlertSettings", db.Model.FindEntityType(typeof(AlertSettings))!.GetTableName());

        var planProperty = db.Model.FindEntityType(typeof(User))!.FindProperty(nameof(User.Plan))!;
        Assert.Equal(typeof(string), planProperty.GetProviderClrType());

        var statusProperty = db.Model.FindEntityType(typeof(Monitor))!.FindProperty(nameof(Monitor.Status))!;
        Assert.Equal(typeof(string), statusProperty.GetProviderClrType());

        // Passwords are owned by Supabase Auth; the local profile table has no password column.
        var userType = db.Model.FindEntityType(typeof(User))!;
        Assert.Null(userType.FindProperty("PasswordHash"));

        // Email uniqueness is enforced by Supabase Auth, not locally (allows legacy/re-created users).
        Assert.DoesNotContain(userType.GetIndexes(), i => i.IsUnique);

        // Every foreign key cascades from user -> monitor and monitor -> logs/incidents.
        var monitorForeignKey = db.Model.FindEntityType(typeof(Monitor))!.GetForeignKeys().Single();
        Assert.Equal(DeleteBehavior.Cascade, monitorForeignKey.DeleteBehavior);
        Assert.Equal("UserId", monitorForeignKey.Properties.Single().Name);

        var pingLogForeignKey = db.Model.FindEntityType(typeof(PingLog))!.GetForeignKeys().Single();
        Assert.Equal(DeleteBehavior.Cascade, pingLogForeignKey.DeleteBehavior);

        var incidentForeignKey = db.Model.FindEntityType(typeof(Incident))!.GetForeignKeys().Single();
        Assert.Equal(DeleteBehavior.Cascade, incidentForeignKey.DeleteBehavior);
    }

    [Fact]
    public void SupabaseOptions_DerivesIssuerAndJwksUrl_AndChoosesVerificationMode()
    {
        var jwksMode = new SupabaseOptions { Url = "https://abc123.supabase.co/", JwtSecret = "" };
        Assert.Equal("https://abc123.supabase.co", jwksMode.NormalizedUrl);
        Assert.Equal("https://abc123.supabase.co/auth/v1", jwksMode.Issuer);
        Assert.Equal("https://abc123.supabase.co/auth/v1/.well-known/jwks.json", jwksMode.JwksUrl);
        Assert.True(jwksMode.UsesJwks);

        var legacyMode = new SupabaseOptions { Url = "https://abc123.supabase.co", JwtSecret = "secret" };
        Assert.False(legacyMode.UsesJwks);
    }
}
