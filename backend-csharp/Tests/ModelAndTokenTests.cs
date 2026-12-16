using System.IdentityModel.Tokens.Jwt;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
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
    public void Model_ContainsAllFourTables_AndStoresEnumsAsStrings()
    {
        using var db = CreateContext();

        Assert.Equal("Users", db.Model.FindEntityType(typeof(User))!.GetTableName());
        Assert.Equal("Monitors", db.Model.FindEntityType(typeof(Monitor))!.GetTableName());
        Assert.Equal("PingLogs", db.Model.FindEntityType(typeof(PingLog))!.GetTableName());
        Assert.Equal("Incidents", db.Model.FindEntityType(typeof(Incident))!.GetTableName());

        var planProperty = db.Model.FindEntityType(typeof(User))!.FindProperty(nameof(User.Plan))!;
        Assert.Equal(typeof(string), planProperty.GetProviderClrType());

        var statusProperty = db.Model.FindEntityType(typeof(Monitor))!.FindProperty(nameof(Monitor.Status))!;
        Assert.Equal(typeof(string), statusProperty.GetProviderClrType());

        // Every foreign key cascades from user -> monitor and monitor -> logs/incidents.
        var monitorForeignKey = db.Model.FindEntityType(typeof(Monitor))!.GetForeignKeys().Single();
        Assert.Equal(DeleteBehavior.Cascade, monitorForeignKey.DeleteBehavior);
        Assert.Equal("UserId", monitorForeignKey.Properties.Single().Name);

        var pingLogForeignKey = db.Model.FindEntityType(typeof(PingLog))!.GetForeignKeys().Single();
        Assert.Equal(DeleteBehavior.Cascade, pingLogForeignKey.DeleteBehavior);

        var incidentForeignKey = db.Model.FindEntityType(typeof(Incident))!.GetForeignKeys().Single();
        Assert.Equal(DeleteBehavior.Cascade, incidentForeignKey.DeleteBehavior);

        // Email must be unique.
        var emailIndex = db.Model.FindEntityType(typeof(User))!.GetIndexes()
            .Single(i => i.Properties.Single().Name == nameof(User.Email));
        Assert.True(emailIndex.IsUnique);
    }

    [Fact]
    public void JwtTokenService_IssuesSignedTokenWithExpectedClaimsAndExpiry()
    {
        var options = Options.Create(new JwtOptions
        {
            Issuer = "PulseGuard",
            Audience = "PulseGuard",
            Secret = TestWebAppFactory.TestJwtSecret,
            ExpiryMinutes = 30
        });
        var service = new JwtTokenService(options);
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = "huzaifa.offcial.dev@gmail.com",
            Plan = UserPlan.Free
        };

        var before = DateTimeOffset.UtcNow;
        var issued = service.Issue(user);
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(issued.Token);

        Assert.Equal("PulseGuard", jwt.Issuer);
        Assert.Contains("PulseGuard", jwt.Audiences);
        Assert.Equal(user.Id.ToString(), jwt.Claims.Single(c => c.Type == "sub").Value);
        Assert.Equal(user.Email, jwt.Claims.Single(c => c.Type == "email").Value);
        Assert.Equal("Free", jwt.Claims.Single(c => c.Type == "plan").Value);
        Assert.True(issued.ExpiresAt > before.AddMinutes(29));
        Assert.True(issued.ExpiresAt <= DateTimeOffset.UtcNow.AddMinutes(31));
        Assert.Equal("HS256", jwt.Header.Alg);
    }
}
