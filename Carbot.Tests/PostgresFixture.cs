using Npgsql;
using Testcontainers.PostgreSql;

namespace Carbot.Tests;

/// <summary>
/// Starts a throwaway Postgres container (same major version as production) for the test run.
/// Requires Docker: Docker Desktop locally, preinstalled on GitHub's ubuntu runners.
/// </summary>
public class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder()
        .WithImage("postgres:15")
        .Build();

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    /// <summary>Connection string to a fresh, uniquely named database (created on first use by EF).</summary>
    public string NewDatabaseConnectionString() =>
        new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Database = $"carbot_test_{Guid.NewGuid():N}",
        }.ConnectionString;
}

[CollectionDefinition(Name)]
public class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "Postgres";
}
