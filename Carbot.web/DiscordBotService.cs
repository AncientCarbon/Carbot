using System;
using System.Threading;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using Discord.Interactions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using DotNetEnv;

namespace Carbot;

public class DiscordBotService : BackgroundService
{
    private readonly DiscordSocketClient _client;
    private readonly InteractionService _interactions;
    private readonly IServiceProvider _services;
    private readonly ILogger<DiscordBotService> _logger;
    private readonly BotStatus _status;

    private bool _modulesAdded;
    private ulong _guildId;
    private string? _token;

    public DiscordBotService(
        DiscordSocketClient client,
        InteractionService interactions,
        IServiceProvider services,
        ILogger<DiscordBotService> logger,
        BotStatus status)
    {
        _client = client;
        _interactions = interactions;
        _services = services;
        _logger = logger;
        _status = status;
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        Env.Load();
        _token = Environment.GetEnvironmentVariable("DISCORD_TOKEN");
        var guildIdStr = Environment.GetEnvironmentVariable("TEST_SERVER"); // private testing server

        if (string.IsNullOrWhiteSpace(_token) ||
            string.IsNullOrWhiteSpace(guildIdStr) ||
            !ulong.TryParse(guildIdStr, out _guildId))
        {
            _logger.LogError("Set tokens DISCORD_TOKEN and TEST_SERVER in .env");
            _status.RegistrationError = "DISCORD_TOKEN or TEST_SERVER missing/invalid in .env";
            return;
        }
        _client.Log += msg => { _logger.LogInformation("{Msg}", msg.ToString()); return Task.CompletedTask; };
        _interactions.Log += msg => { _logger.LogInformation("{Msg}", msg.ToString()); return Task.CompletedTask; };
        _client.InteractionCreated += async socketInteraction =>
        {
            try
            {
                var ctx = new SocketInteractionContext(_client, socketInteraction);
                await _interactions.ExecuteCommandAsync(ctx, _services);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while handling interaction");
                if (socketInteraction.Type == InteractionType.ApplicationCommand)
                {
                    await socketInteraction.GetOriginalResponseAsync()
                        .ContinueWith(async m => await (await m).DeleteAsync());
                }
            }
        };

        // Ready fires on every (re)connect: register once, and retry on the next Ready if it failed.
        // The outcome is exposed on /health, so a deploy with a wrong TEST_SERVER (or a bot that
        // isn't invited to that server) fails its health check instead of silently having no commands.
        _client.Ready += async () =>
        {
            if (_status.CommandsRegistered) return;
            try
            {
                if (!_modulesAdded)
                {
                    await _interactions.AddModuleAsync<SlashModule>(_services);
                    _modulesAdded = true;
                }
                await _interactions.RegisterCommandsToGuildAsync(_guildId);

                _status.CommandsRegistered = true;
                _status.RegistrationError = null;
                _logger.LogInformation("Slash commands synced to guild {GuildId}", _guildId);
                _logger.LogInformation("Commands: {Commands}", string.Join(", ", _interactions.SlashCommands));
            }
            catch (Exception ex)
            {
                _status.RegistrationError = $"Registering commands to guild {_guildId} failed: {ex.Message}";
                _logger.LogError(ex,
                    "Could not register slash commands to guild {GuildId}. Is TEST_SERVER right, and is the bot invited there with the applications.commands scope?",
                    _guildId);
            }
        };
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_token))
        {
            _logger.LogWarning("Discord bot not started because token is missing");
            return;
        }
        _status.LoginStarted = true; // arms the watchdog
        await _client.LoginAsync(TokenType.Bot, _token);
        await _client.StartAsync();

        _logger.LogInformation("Discord bot is running");

        try
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
        catch (TaskCanceledException)
        {
            // shutting down
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await _client.StopAsync();
        await _client.LogoutAsync();
        await base.StopAsync(cancellationToken);
    }
}