using System.Net;
using System.Net.Http.Json;
using Carbot;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Carbot.Tests;

/// <summary>
/// Boots the real ASP.NET app (Program.cs) in-process against a real Postgres database,
/// with the Discord bot removed so no token/network is needed. Startup runs the real
/// migrations + seeding, so these tests also cover that path.
/// </summary>
public class CarbotWebFactory : WebApplicationFactory<Program>
{
    private readonly string _connectionString;

    public CarbotWebFactory(string connectionString) => _connectionString = connectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:CarbotDb", _connectionString);

        builder.ConfigureTestServices(services =>
        {
            // Don't connect to Discord during tests.
            foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService)
                                                  && d.ImplementationType == typeof(DiscordBotService)).ToList())
            {
                services.Remove(d);
            }
        });
    }
}

[Collection(PostgresCollection.Name)]
public class WebEndpointTests : IDisposable
{
    private readonly CarbotWebFactory _factory;

    // Each test gets its own app instance and its own fresh database.
    public WebEndpointTests(PostgresFixture postgres) =>
        _factory = new CarbotWebFactory(postgres.NewDatabaseConnectionString());

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Truths_endpoint_returns_seeded_truths()
    {
        var client = _factory.CreateClient();

        var truths = await client.GetFromJsonAsync<List<string>>("/truths");

        Assert.NotNull(truths);
        Assert.Contains("What is your biggest irrational fear?", truths);
    }

    [Fact]
    public async Task Dares_endpoint_returns_seeded_dares()
    {
        var client = _factory.CreateClient();

        var dares = await client.GetFromJsonAsync<List<string>>("/dares");

        Assert.NotNull(dares);
        Assert.Contains("Drink some water", dares);
    }

    [Fact]
    public async Task Index_page_renders_html_with_prompts()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("<title>Carbot Prompts</title>", html);
        Assert.Contains("Do 10 push-ups", html);
    }

    [Fact]
    public async Task Index_page_html_encodes_prompt_text()
    {
        var store = _factory.Services.GetRequiredService<PromptStore>();
        await store.AddTruthAsync("<script>alert('x')</script>");

        var html = await _factory.CreateClient().GetStringAsync("/");

        Assert.DoesNotContain("<script>alert('x')</script>", html);
        Assert.Contains("&lt;script&gt;", html);
    }

    [Fact]
    public async Task Live_refresh_script_never_injects_prompt_text_as_html()
    {
        var html = await _factory.CreateClient().GetStringAsync("/");

        // Regression guard: the 5s refresh used to build the lists with innerHTML (XSS).
        Assert.DoesNotContain("innerHTML", html);
        Assert.Contains("textContent", html);
    }

    [Fact]
    public async Task Liveness_endpoint_is_ok()
    {
        var response = await _factory.CreateClient().GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Health_endpoint_reports_each_dependency()
    {
        // In tests the DB is up but the bot never logs in to Discord,
        // so overall health must be Unhealthy (503) and say why.
        var response = await _factory.CreateClient().GetAsync("/health");
        using var json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        var checks = root.GetProperty("checks");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("Unhealthy", root.GetProperty("status").GetString());
        Assert.Equal("Healthy", checks.GetProperty("database").GetProperty("status").GetString());
        Assert.Equal("Unhealthy", checks.GetProperty("discord").GetProperty("status").GetString());
        Assert.False(checks.GetProperty("discord").GetProperty("data").GetProperty("commandsRegistered").GetBoolean());
        Assert.False(string.IsNullOrEmpty(root.GetProperty("version").GetString()));
    }

    [Fact]
    public async Task Stylesheet_is_served()
    {
        var response = await _factory.CreateClient().GetAsync("/css/site.css");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
