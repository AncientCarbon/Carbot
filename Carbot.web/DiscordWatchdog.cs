using Discord;
using Discord.WebSocket;

namespace Carbot;

/// <summary>
/// Decides when a Discord disconnect has lasted long enough to give up on.
/// Pure logic (time is passed in), so it can be unit tested without Discord.
/// </summary>
public class DisconnectTracker
{
    private readonly TimeSpan _limit;
    private DateTimeOffset? _disconnectedSince;

    public DisconnectTracker(TimeSpan limit) => _limit = limit;

    /// <summary>Returns true when the bot has been continuously disconnected for at least the limit.</summary>
    public bool Observe(bool connected, DateTimeOffset now)
    {
        if (connected)
        {
            _disconnectedSince = null;
            return false;
        }

        _disconnectedSince ??= now;
        return now - _disconnectedSince.Value >= _limit;
    }
}

/// <summary>
/// Self-healing: Discord.Net reconnects by itself after normal network blips, but some failures
/// leave the bot permanently offline while the web UI keeps running. If the bot stays disconnected
/// longer than DISCORD_WATCHDOG_MINUTES (default 5, 0 = off), the app exits with code 1 and
/// Docker's `restart: always` starts a fresh container.
/// </summary>
public class DiscordWatchdog : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(30);

    private readonly DiscordSocketClient _client;
    private readonly BotStatus _status;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly ILogger<DiscordWatchdog> _logger;
    private readonly TimeSpan _limit;

    public DiscordWatchdog(
        DiscordSocketClient client,
        BotStatus status,
        IHostApplicationLifetime lifetime,
        ILogger<DiscordWatchdog> logger,
        IConfiguration config)
    {
        _client = client;
        _status = status;
        _lifetime = lifetime;
        _logger = logger;
        _limit = TimeSpan.FromMinutes(config.GetValue("DISCORD_WATCHDOG_MINUTES", 5.0));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_limit <= TimeSpan.Zero)
        {
            _logger.LogInformation("Discord watchdog disabled");
            return;
        }

        var tracker = new DisconnectTracker(_limit);
        using var timer = new PeriodicTimer(CheckInterval);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                // Only watch once the bot has actually tried to log in (not when the token is missing).
                if (!_status.LoginStarted) continue;

                var state = _client.ConnectionState;
                if (!tracker.Observe(state == ConnectionState.Connected, DateTimeOffset.UtcNow)) continue;

                _logger.LogCritical(
                    "Discord has been disconnected (state: {State}) for over {Minutes} minutes; exiting so Docker restarts the container",
                    state, _limit.TotalMinutes);
                Environment.ExitCode = 1;
                _lifetime.StopApplication();
                return;
            }
        }
        catch (OperationCanceledException)
        {
            // shutting down
        }
    }
}
