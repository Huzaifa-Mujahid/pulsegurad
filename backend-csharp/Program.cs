using System.IdentityModel.Tokens.Jwt;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using PulseGuard.Data;
using PulseGuard.DataStructures;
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

// Database: Supabase PostgreSQL via Npgsql (set ConnectionStrings__Default to the Supabase
// direct/session connection string; migrations run with `dotnet ef database update`).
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

// Auth: Supabase Auth (email/password on the frontend). The API verifies Supabase-issued access
// tokens (asymmetric JWKS by default, legacy HS256 secret when Supabase__JwtSecret is set).
builder.Services.AddOptions<SupabaseOptions>()
    .Configure<IConfiguration>((options, configuration) =>
        configuration.GetSection(SupabaseOptions.SectionName).Bind(options));
builder.Services.AddHttpClient(SupabaseJwksConfigurationManager.HttpClientName, client =>
{
    client.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddSingleton<SupabaseJwksConfigurationManager>();
builder.Services.AddScoped<UserService>();
builder.Services.AddScoped<MonitorService>();
builder.Services.AddScoped<MonitorInsightsService>();
builder.Services.AddScoped<MlAnomalyService>();
builder.Services.AddScoped<AlertSettingsService>();
builder.Services.AddScoped<AlertDeliveryService>();

// ML service (Task 7): optional internal FastAPI service. Raw env vars ML_SERVICE_URL /
// ML_INTERNAL_API_KEY are accepted in addition to the Ml:ServiceUrl / Ml:InternalApiKey section.
builder.Services.AddOptions<MlOptions>()
    .Configure<IConfiguration>((options, configuration) =>
    {
        configuration.GetSection(MlOptions.SectionName).Bind(options);
        if (string.IsNullOrWhiteSpace(options.ServiceUrl))
        {
            options.ServiceUrl = configuration["ML_SERVICE_URL"] ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(options.InternalApiKey))
        {
            options.InternalApiKey = configuration["ML_INTERNAL_API_KEY"] ?? string.Empty;
        }
    });
builder.Services.AddHttpClient(MlAnomalyClient.HttpClientName, (serviceProvider, client) =>
{
    client.Timeout = serviceProvider.GetRequiredService<IOptions<MlOptions>>().Value.Timeout;
});
builder.Services.AddSingleton<IMlAnomalyClient, MlAnomalyClient>();

// ML weekly reports (Task 8): same Python service, longer timeout for Matplotlib rendering.
builder.Services.AddHttpClient(MlReportClient.HttpClientName, (serviceProvider, client) =>
{
    client.Timeout = serviceProvider.GetRequiredService<IOptions<MlOptions>>().Value.ReportTimeout;
});
builder.Services.AddSingleton<IMlReportClient, MlReportClient>();
builder.Services.AddScoped<WeeklyReportService>();

// Real-time live check updates (Task 5): SignalR hub, per-user groups, camelCase JSON.
builder.Services.AddSingleton<DomainTrie>();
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
    .Configure<IOptions<SupabaseOptions>, SupabaseJwksConfigurationManager>((options, supabaseOptionsAccessor, jwksManager) =>
    {
        var supabase = supabaseOptionsAccessor.Value;
        options.MapInboundClaims = false;

        var validation = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = supabase.Issuer,
            ValidateAudience = true,
            ValidAudience = supabase.Audience,
            ValidateIssuerSigningKey = true,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = JwtRegisteredClaimNames.Sub
        };

        if (supabase.UsesJwks)
        {
            options.ConfigurationManager = jwksManager;
            options.RefreshOnIssuerKeyNotFound = true;
            validation.ValidAlgorithms = ["ES256", "RS256"];
        }
        else
        {
            validation.IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(supabase.JwtSecret.Trim()));
            validation.ValidAlgorithms = [SecurityAlgorithms.HmacSha256];
        }

        options.TokenValidationParameters = validation;

        // Browsers cannot set an Authorization header on WebSockets, so the SignalR client
        // supplies its token as ?access_token=... only for the hub path. REST keeps the header.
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

// Fail fast on missing/invalid config — checked after Build so tests/other config sources apply.
var supabaseOptions = app.Services.GetRequiredService<IOptions<SupabaseOptions>>().Value;
var supabaseUrl = supabaseOptions.NormalizedUrl;
if (string.IsNullOrWhiteSpace(supabaseUrl)
    || !Uri.TryCreate(supabaseUrl, UriKind.Absolute, out var parsedSupabaseUrl)
    || (parsedSupabaseUrl.Scheme != Uri.UriSchemeHttps && parsedSupabaseUrl.Scheme != Uri.UriSchemeHttp)
    || string.IsNullOrWhiteSpace(parsedSupabaseUrl.Host))
{
    throw new InvalidOperationException(
        "Supabase:Url is missing or invalid. Set Supabase__Url to your project URL (e.g. https://your-project.supabase.co).");
}

if (string.IsNullOrWhiteSpace(supabaseOptions.Audience))
{
    throw new InvalidOperationException("Supabase:Audience must be configured (Supabase__Audience, default 'authenticated').");
}

if (!supabaseOptions.UsesJwks && Encoding.UTF8.GetByteCount(supabaseOptions.JwtSecret.Trim()) < 32)
{
    throw new InvalidOperationException(
        "Supabase:JwtSecret must be at least 32 bytes when set. Leave it empty to use the project's JWKS endpoint.");
}

app.UseCors("Frontend");
app.UseAuthentication();
app.UseMiddleware<SupabaseUserProvisioningMiddleware>();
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
