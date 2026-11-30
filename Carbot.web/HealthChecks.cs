using System.Text.Json;
using Discord;
using Discord.WebSocket;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Carbot;

/// <summary>Healthy when the Postgres database accepts connections.</summary>
public class DatabaseHealthCheck : IHealthCheck
{
    private readonly IDbContextFactory<CarbotDbContext> _dbFactory;

    public DatabaseHealthCheck(IDbContextFactory<CarbotDbContext> dbFactory) => _dbFactory = dbFactory;

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            return await db.Database.CanConnectAsync(ct)
                ? HealthCheckResult.Healthy("Database reachable")
                : HealthCheckResult.Unhealthy("Database not reachable");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Database check failed", ex);
        }
    }
}

/// <summary>Bot state shared between DiscordBotService (writes) and DiscordHealthCheck (reads).</summary>
public class BotStatus
{
    public volatile bool LoginStarted;
    public volatile bool CommandsRegistered;
    public volatile string? RegistrationError;
}

/// <summary>Healthy when the bot is connected to the Discord gateway AND its slash commands are registered.</summary>
public class DiscordHealthCheck : IHealthCheck
{
    private readonly DiscordSocketClient _client;
    private readonly BotStatus _status;

    public DiscordHealthCheck(DiscordSocketClient client, BotStatus status)
    {
        _client = client;
        _status = status;
    }

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        var state = _client.ConnectionState;
        var data = new Dictionary<string, object>
        {
            ["connectionState"] = state.ToString(),
            ["commandsRegistered"] = _status.CommandsRegistered,
            ["latencyMs"] = _client.Latency,
            ["guilds"] = _client.Guilds.Count,
        };

        if (state != ConnectionState.Connected)
        {
            return Task.FromResult(HealthCheckResult.Unhealthy($"Discord connection state: {state}", data: data));
        }

        return Task.FromResult(_status.CommandsRegistered
            ? HealthCheckResult.Healthy("Connected to Discord, slash commands registered", data)
            : HealthCheckResult.Unhealthy(
                $"Connected, but slash commands are not registered: {_status.RegistrationError ?? "pending"}", data: data));
    }
}

public static class HealthEndpoints
{
    /// <summary>Commit SHA baked into the image at build time ("dev" for local builds).</summary>
    public static string Version => Environment.GetEnvironmentVariable("APP_VERSION") ?? "dev";

    private static readonly DateTime StartedAt =
        System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime();

    public static void MapCarbotHealthChecks(this WebApplication app)
    {
        // Liveness: the process is up and serving HTTP. No dependency checks.
        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false,
            ResponseWriter = WriteJson,
        });

        // Readiness: database + Discord. Returns 503 if anything is unhealthy.
        app.MapHealthChecks("/health", new HealthCheckOptions
        {
            ResponseWriter = WriteJson,
        });
    }

    private static Task WriteJson(HttpContext http, HealthReport report)
    {
        http.Response.ContentType = "application/json";
        var body = new
        {
            status = report.Status.ToString(),
            version = Version,
            uptimeSeconds = (long)(DateTime.UtcNow - StartedAt).TotalSeconds,
            checks = report.Entries.ToDictionary(
                e => e.Key,
                e => new
                {
                    status = e.Value.Status.ToString(),
                    description = e.Value.Description,
                    data = e.Value.Data,
                }),
        };
        return http.Response.WriteAsync(JsonSerializer.Serialize(body,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    }
}
