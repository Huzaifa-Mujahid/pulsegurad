using System.IdentityModel.Tokens.Jwt;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using PulseGuard.Data;
using PulseGuard.Data.Entities;
using PulseGuard.Hubs;
using PulseGuard.Monitoring;
using PulseGuard.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.Configure<ApiBehaviorOptions>(options =>
{
    options.InvalidModelStateResponseFactory = context =>
    {
        var message = context.ModelState.Values
            .SelectMany(v => v.Errors)
            .Select(e => e.ErrorMessage)
            .FirstOrDefault(m => !string.IsNullOrWhiteSpace(m)) ?? "Invalid request.";
        return new BadRequestObjectResult(new { error = message });
    };
});

builder.Services.AddDbContext<PulseGuardDbContext>((serviceProvider, options) =>
{
    var connectionString = serviceProvider.GetRequiredService<IConfiguration>().GetConnectionString("Default");
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        throw new InvalidOperationException(
            "Connection string 'Default' is not configured. Set the ConnectionStrings__Default environment variable (see .env.example).");
    }

    options.UseNpgsql(connectionString);
});

builder.Services.AddOptions<JwtOptions>()
    .Configure<IConfiguration>((options, configuration) =>
        configuration.GetSection(JwtOptions.SectionName).Bind(options));

builder.Services.AddSingleton<JwtTokenService>();
builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<MonitorService>();
builder.Services.AddScoped<MonitorInsightsService>();
builder.Services.AddScoped<AlertSettingsService>();
builder.Services.AddScoped<AlertDeliveryService>();

// Real-time live check updates (Task 5): SignalR hub, per-user groups, camelCase JSON.
builder.Services.AddSignalR()
    .AddJsonProtocol(options =>
    {
        options.PayloadSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });
builder.Services.AddSingleton<IMonitorEventPublisher, SignalRMonitorEventPublisher>();

// Alerts (Task 5): Gmail SMTP + official Discord/Slack webhooks, delivered off the monitoring path.
builder.Services.AddOptions<GmailOptions>()
    .Configure<IConfiguration>((options, configuration) =>
        configuration.GetSection(GmailOptions.SectionName).Bind(options));
builder.Services.AddSingleton<IEmailAlertSender, GmailSmtpEmailSender>();
builder.Services.AddHttpClient(HttpWebhookAlertSender.HttpClientName, client =>
    {
        client.Timeout = TimeSpan.FromSeconds(10);
    })
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton<IAlertWebhookSender, HttpWebhookAlertSender>();
builder.Services.AddSingleton<IAlertQueue, AlertQueue>();
builder.Services.AddHostedService<AlertDispatcher>();

// Frontend CORS (Task 4): explicit dev origins; override with Cors__AllowedOrigins__0 etc.
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? ["http://localhost:5173"];
builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
        policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod());
});

// Monitoring engine (Task 3): custom heap scheduling, SSRF-safe checks, incident tracking, retention.
builder.Services.AddOptions<MonitoringOptions>()
    .Configure<IConfiguration>((options, configuration) =>
        configuration.GetSection(MonitoringOptions.SectionName).Bind(options));
builder.Services.AddSingleton<SsrfGuard>();
builder.Services.AddSingleton<IWebsiteChecker, WebsiteChecker>();
builder.Services.AddSingleton<MonitoringEngine>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<MonitoringEngine>());
builder.Services.AddHostedService<PingLogRetentionService>();

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer();

builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>>((options, jwtOptionsAccessor) =>
    {
        var jwtOptions = jwtOptionsAccessor.Value;
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.Secret)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = JwtRegisteredClaimNames.Sub
        };

        // Browsers cannot set an Authorization header on WebSockets, so the SignalR client
        // supplies its JWT as ?access_token=... only for the hub path. REST keeps the header.
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(accessToken)
                    && context.HttpContext.Request.Path.StartsWithSegments(MonitorHub.Route))
                {
                    context.Token = accessToken;
                }

                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization();

var app = builder.Build();

// Fail fast on missing/invalid secrets — checked after Build so tests/other config sources apply.
var jwtOptions = app.Services.GetRequiredService<IOptions<JwtOptions>>().Value;
if (string.IsNullOrWhiteSpace(jwtOptions.Secret) || Encoding.UTF8.GetByteCount(jwtOptions.Secret) < 32)
{
    throw new InvalidOperationException(
        "Jwt:Secret is missing or shorter than 32 bytes. Set the Jwt__Secret environment variable (see .env.example).");
}

if (string.IsNullOrWhiteSpace(jwtOptions.Issuer) || string.IsNullOrWhiteSpace(jwtOptions.Audience))
{
    throw new InvalidOperationException("Jwt:Issuer and Jwt:Audience must be configured (Jwt__Issuer, Jwt__Audience).");
}

app.UseCors("Frontend");
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/api/health", () => Results.Ok(new
{
    status = "ok",
    timestampUtc = DateTimeOffset.UtcNow
}));

app.MapControllers();
app.MapHub<MonitorHub>(MonitorHub.Route);

app.Run();

public partial class Program;
