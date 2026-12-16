using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PulseGuard.Data;
using PulseGuard.Data.Entities;

namespace PulseGuard.Tests;

public class AuthApiTests : IClassFixture<TestWebAppFactory>
{
    private readonly TestWebAppFactory _factory;

    public AuthApiTests(TestWebAppFactory factory)
    {
        _factory = factory;
        _factory.EnsureDatabaseCreated();
    }

    [Fact]
    public async Task Register_WithValidData_Returns201FreeUserAndUsableToken()
    {
        using var client = _factory.CreateClient();
        var email = ApiTestHelpers.UniqueEmail("huzaifa");

        var response = await client.PostAsJsonAsync("/api/auth/register", new
        {
            email = $"  {email.ToUpperInvariant()}  ",
            password = "Password123!"
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);

        var token = body.GetProperty("token").GetString();
        Assert.False(string.IsNullOrWhiteSpace(token));
        Assert.Equal(email, body.GetProperty("user").GetProperty("email").GetString());
        Assert.Equal("Free", body.GetProperty("user").GetProperty("plan").GetString());
        Assert.True(body.TryGetProperty("expiresAt", out var expiresAt));
        Assert.True(expiresAt.GetDateTimeOffset() > DateTimeOffset.UtcNow);

        // JWT carries the expected claims.
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
        Assert.Equal(body.GetProperty("user").GetProperty("id").GetString(), jwt.Claims.First(c => c.Type == "sub").Value);
        Assert.Equal(email, jwt.Claims.First(c => c.Type == "email").Value);
        Assert.Equal("Free", jwt.Claims.First(c => c.Type == "plan").Value);

        // Password is stored hashed, never in plain text.
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PulseGuardDbContext>();
        var saved = await db.Users.SingleAsync(u => u.Email == email);
        Assert.NotEqual("Password123!", saved.PasswordHash);
        Assert.DoesNotContain("Password123!", saved.PasswordHash);
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();
        Assert.NotEqual(PasswordVerificationResult.Failed,
            hasher.VerifyHashedPassword(saved, saved.PasswordHash, "Password123!"));

        // Token authenticates protected endpoints.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var meResponse = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);
        var me = await ApiTestHelpers.ReadJsonAsync(meResponse);
        Assert.Equal(email, me.GetProperty("email").GetString());
        Assert.Equal("Free", me.GetProperty("plan").GetString());
        Assert.Equal(saved.Id, me.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Register_DuplicateEmail_Returns409()
    {
        using var client = _factory.CreateClient();
        var email = ApiTestHelpers.UniqueEmail("duplicate");

        var first = await client.PostAsJsonAsync("/api/auth/register", new { email, password = "Password123!" });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var second = await client.PostAsJsonAsync("/api/auth/register", new { email = email.ToUpperInvariant(), password = "AnotherPass123!" });
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(second);
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("error").GetString()));
    }

    [Theory]
    [InlineData("not-an-email", "Password123!")]
    [InlineData("missing@", "Password123!")]
    [InlineData("valid@example.com", "short")]
    [InlineData("", "Password123!")]
    public async Task Register_WithInvalidInput_Returns400(string email, string password)
    {
        using var client = _factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/register", new { email, password });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("error").GetString()));
    }

    [Fact]
    public async Task Login_WithCorrectCredentials_ReturnsToken_WrongCredentialsReturn401()
    {
        using var client = _factory.CreateClient();
        var email = ApiTestHelpers.UniqueEmail("login");
        await ApiTestHelpers.RegisterAsync(client, email, "Password123!");

        var ok = await client.PostAsJsonAsync("/api/auth/login", new { email = email.ToUpperInvariant(), password = "Password123!" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var okBody = await ApiTestHelpers.ReadJsonAsync(ok);
        Assert.False(string.IsNullOrWhiteSpace(okBody.GetProperty("token").GetString()));
        Assert.Equal(email, okBody.GetProperty("user").GetProperty("email").GetString());

        var wrongPassword = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "WrongPassword123!" });
        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        var wrongBody = await ApiTestHelpers.ReadJsonAsync(wrongPassword);
        Assert.Equal("Invalid email or password.", wrongBody.GetProperty("error").GetString());

        var unknownEmail = await client.PostAsJsonAsync("/api/auth/login", new { email = "nobody@example.com", password = "Password123!" });
        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmail.StatusCode);

        var missingPassword = await client.PostAsJsonAsync("/api/auth/login", new { email });
        Assert.Equal(HttpStatusCode.BadRequest, missingPassword.StatusCode);
    }

    [Fact]
    public async Task ProtectedEndpoints_WithoutToken_Return401()
    {
        using var client = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/monitors")).StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-real-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/monitors")).StatusCode);
    }

    [Fact]
    public async Task Health_ReturnsOk()
    {
        using var client = _factory.CreateClient();
        var response = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ApiTestHelpers.ReadJsonAsync(response);
        Assert.Equal("ok", body.GetProperty("status").GetString());
    }
}
