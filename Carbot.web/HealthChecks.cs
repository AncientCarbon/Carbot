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

/// <summary>Healthy when the bot is connected to the Discord gateway.</summary>
public class DiscordHealthCheck : IHealthCheck
{
    private readonly DiscordSocketClient _client;

    public DiscordHealthCheck(DiscordSocketClient client) => _client = client;

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        var state = _client.ConnectionState;
        var data = new Dictionary<string, object>
        {
            ["connectionState"] = state.ToString(),
            ["latencyMs"] = _client.Latency,
            ["guilds"] = _client.Guilds.Count,
        };

        return Task.FromResult(state == ConnectionState.Connected
            ? HealthCheckResult.Healthy("Connected to Discord", data)
            : HealthCheckResult.Unhealthy($"Discord connection state: {state}", data: data));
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
