using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

namespace Carbot;

/// <summary>
/// Brings the database schema up to date on startup and seeds default prompts.
/// </summary>
public static class DatabaseInitializer
{
    public static void Initialize(CarbotDbContext db, ILogger logger)
    {
        BaselineLegacyDatabase(db, logger);

        var pending = db.Database.GetPendingMigrations().ToList();
        if (pending.Count > 0)
        {
            logger.LogInformation("Applying {Count} migration(s): {Migrations}", pending.Count, string.Join(", ", pending));
        }
        db.Database.Migrate();

        if (!db.Prompts.Any())
        {
            db.Prompts.AddRange(
                new Prompt { Type = PromptType.Truth, Text = "What is your biggest irrational fear?" },
                new Prompt { Type = PromptType.Truth, Text = "Have you ever lied about something serious?" },
                new Prompt { Type = PromptType.Truth, Text = "Who is your crush currently?" },
                new Prompt { Type = PromptType.Dare, Text = "Eat healthier today" },
                new Prompt { Type = PromptType.Dare, Text = "Drink some water" },
                new Prompt { Type = PromptType.Dare, Text = "Do 10 push-ups" }
            );
            db.SaveChanges();
        }
    }

    /// <summary>
    /// Databases created before migrations were introduced (with EnsureCreated) already have
    /// the tables from the first migration but no migration history, so Migrate() would try to
    /// create them again and fail. Mark the first migration as applied for those databases.
    /// </summary>
    private static void BaselineLegacyDatabase(CarbotDbContext db, ILogger logger)
    {
        var creator = db.GetService<IRelationalDatabaseCreator>();
        var history = db.GetService<IHistoryRepository>();

        if (!creator.Exists() || history.Exists() || !creator.HasTables())
        {
            return; // new DB, already on migrations, or empty: nothing to baseline
        }

        var initial = db.Database.GetMigrations().First();
        logger.LogWarning("Existing database without migration history found; marking {Migration} as applied", initial);

        db.Database.ExecuteSqlRaw(history.GetCreateScript());
        db.Database.ExecuteSqlRaw(history.GetInsertScript(new HistoryRow(initial, ProductInfo.GetVersion())));
    }
}
