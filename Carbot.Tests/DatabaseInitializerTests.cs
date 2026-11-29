using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Carbot.Tests;

/// <summary>
/// Runs the real EF Core migrations against real Postgres, exactly like production startup does.
/// </summary>
[Collection(PostgresCollection.Name)]
public class DatabaseInitializerTests
{
    private readonly PostgresFixture _postgres;

    public DatabaseInitializerTests(PostgresFixture postgres) => _postgres = postgres;

    private static CarbotDbContext CreateContext(string connectionString) =>
        new(new DbContextOptionsBuilder<CarbotDbContext>().UseNpgsql(connectionString).Options);

    [Fact]
    public void Fresh_database_is_migrated_and_seeded()
    {
        using var db = CreateContext(_postgres.NewDatabaseConnectionString());

        DatabaseInitializer.Initialize(db, NullLogger.Instance);

        Assert.Empty(db.Database.GetPendingMigrations());
        Assert.Equal(db.Database.GetMigrations(), db.Database.GetAppliedMigrations());
        Assert.Equal(3, db.Prompts.Count(p => p.Type == PromptType.Truth));
        Assert.Equal(3, db.Prompts.Count(p => p.Type == PromptType.Dare));
    }

    [Fact]
    public void Running_twice_is_safe_and_does_not_reseed()
    {
        var cs = _postgres.NewDatabaseConnectionString();
        using (var db = CreateContext(cs)) DatabaseInitializer.Initialize(db, NullLogger.Instance);

        using var again = CreateContext(cs);
        DatabaseInitializer.Initialize(again, NullLogger.Instance);

        Assert.Equal(6, again.Prompts.Count());
    }

    [Fact]
    public void Legacy_database_created_with_EnsureCreated_is_baselined_and_keeps_its_data()
    {
        var cs = _postgres.NewDatabaseConnectionString();

        // Simulate the pre-migrations app: schema from EnsureCreated, some user data, no history table.
        using (var legacy = CreateContext(cs))
        {
            legacy.Database.EnsureCreated();
            legacy.Prompts.Add(new Prompt { Type = PromptType.Truth, Text = "Added by a user before migrations" });
            legacy.SaveChanges();
        }

        using var db = CreateContext(cs);
        DatabaseInitializer.Initialize(db, NullLogger.Instance);

        Assert.Empty(db.Database.GetPendingMigrations());
        Assert.Contains(db.Database.GetMigrations().First(), db.Database.GetAppliedMigrations());
        var truths = db.Prompts.Select(p => p.Text).ToList();
        Assert.Equal(new[] { "Added by a user before migrations" }, truths); // kept, not reseeded
    }
}
