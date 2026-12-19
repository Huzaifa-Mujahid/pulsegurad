using System.Runtime.CompilerServices;
using PulseGuard.Contracts;
using PulseGuard.Monitoring;
using PulseGuard.Services;

namespace PulseGuard.Tests;

internal sealed class RecordingMonitorEventPublisher : IMonitorEventPublisher
{
    private readonly object _sync = new();
    private readonly List<(Guid UserId, MonitorCheckedEvent Event)> _published = [];

    public Exception? ThrowOnPublish { get; set; }

    public IReadOnlyList<(Guid UserId, MonitorCheckedEvent Event)> Published
    {
        get
        {
            lock (_sync)
            {
                return _published.ToList();
            }
        }
    }

    public Task PublishMonitorCheckedAsync(
        Guid userId,
        MonitorCheckedEvent evt,
        CancellationToken cancellationToken = default)
    {
        if (ThrowOnPublish is not null)
        {
            throw ThrowOnPublish;
        }

        lock (_sync)
        {
            _published.Add((userId, evt));
        }

        return Task.CompletedTask;
    }
}

internal sealed class RecordingAlertQueue : IAlertQueue
{
    private readonly object _sync = new();
    private readonly List<AlertNotification> _enqueued = [];

    public bool ThrowOnEnqueue { get; set; }

    public bool Full { get; set; }

    public IReadOnlyList<AlertNotification> Enqueued
    {
        get
        {
            lock (_sync)
            {
                return _enqueued.ToList();
            }
        }
    }

    public bool TryEnqueue(AlertNotification notification)
    {
        if (ThrowOnEnqueue)
        {
            throw new InvalidOperationException("queue failure");
        }

        if (Full)
        {
            return false;
        }

        lock (_sync)
        {
            _enqueued.Add(notification);
        }

        return true;
    }

    public async IAsyncEnumerable<AlertNotification> ReadAllAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.CompletedTask;
        yield break;
    }
}

internal sealed class FakeEmailAlertSender : IEmailAlertSender
{
    private readonly object _sync = new();
    private readonly List<(string To, string Subject, string Body)> _sent = [];

    public bool IsConfigured { get; set; } = true;

    public Exception? FailWith { get; set; }

    public TimeSpan Delay { get; set; } = TimeSpan.Zero;

    public int Attempts { get; private set; }

    public IReadOnlyList<(string To, string Subject, string Body)> Sent
    {
        get
        {
            lock (_sync)
            {
                return _sent.ToList();
            }
        }
    }

    public async Task SendAsync(
        string toEmail,
        string subject,
        string body,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            Attempts++;
        }

        if (Delay > TimeSpan.Zero)
        {
            await Task.Delay(Delay, cancellationToken);
        }

        if (FailWith is not null)
        {
            throw FailWith;
        }

        lock (_sync)
        {
            _sent.Add((toEmail, subject, body));
        }
    }
}

internal sealed class RecordingMlAnomalyClient : IMlAnomalyClient
{
    private readonly object _sync = new();
    private readonly List<MlDetectRequest> _requests = [];

    public MlDetectResponse? Response { get; set; }

    public Exception? ThrowWith { get; set; }

    public IReadOnlyList<MlDetectRequest> Requests
    {
        get
        {
            lock (_sync)
            {
                return _requests.ToList();
            }
        }
    }

    public Task<MlDetectResponse?> DetectAsync(
        MlDetectRequest request,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            _requests.Add(request);
        }

        if (ThrowWith is not null)
        {
            throw ThrowWith;
        }

        return Task.FromResult(Response);
    }
}

internal sealed class RecordingMlReportClient : IMlReportClient
{
    private readonly object _sync = new();
    private readonly List<MlWeeklyReportRequest> _requests = [];

    public MlReportFile? Response { get; set; }

    public Exception? ThrowWith { get; set; }

    public IReadOnlyList<MlWeeklyReportRequest> Requests
    {
        get
        {
            lock (_sync)
            {
                return _requests.ToList();
            }
        }
    }

    public Task<MlReportFile?> RenderWeeklyReportAsync(
        MlWeeklyReportRequest request,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            _requests.Add(request);
        }

        if (ThrowWith is not null)
        {
            throw ThrowWith;
        }

        return Task.FromResult(Response);
    }
}

internal sealed class FakeWebhookAlertSender : IAlertWebhookSender
{
    private readonly object _sync = new();
    private readonly List<(string Url, string Content)> _discord = [];
    private readonly List<(string Url, string Content)> _slack = [];

    public Exception? FailDiscordWith { get; set; }

    public Exception? FailSlackWith { get; set; }

    public int DiscordAttempts { get; private set; }

    public int SlackAttempts { get; private set; }

    public IReadOnlyList<(string Url, string Content)> DiscordSent
    {
        get
        {
            lock (_sync)
            {
                return _discord.ToList();
            }
        }
    }

    public IReadOnlyList<(string Url, string Content)> SlackSent
    {
        get
        {
            lock (_sync)
            {
                return _slack.ToList();
            }
        }
    }

    public Task SendDiscordAsync(string webhookUrl, string content, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            DiscordAttempts++;
        }

        if (FailDiscordWith is not null)
        {
            throw FailDiscordWith;
        }

        lock (_sync)
        {
            _discord.Add((webhookUrl, content));
        }

        return Task.CompletedTask;
    }

    public Task SendSlackAsync(string webhookUrl, string content, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            SlackAttempts++;
        }

        if (FailSlackWith is not null)
        {
            throw FailSlackWith;
        }

        lock (_sync)
        {
            _slack.Add((webhookUrl, content));
        }

        return Task.CompletedTask;
    }
}
