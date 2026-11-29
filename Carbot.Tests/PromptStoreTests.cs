using Carbot;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Carbot.Tests;

/// <summary>
/// Tests PromptStore against a real relational database (SQLite in-memory),
/// so ordering / filtering behaves the same way it does against Postgres.
/// </summary>
public class PromptStoreTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly PromptStore _store;

    public PromptStoreTests()
    {
        // The in-memory DB lives as long as this connection stays open.
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<CarbotDbContext>()
            .UseSqlite(_connection)
            .Options;

        using (var db = new CarbotDbContext(options))
        {
            db.Database.EnsureCreated();
        }

        _store = new PromptStore(new TestDbContextFactory(options));
    }

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task Empty_store_returns_placeholder_messages()
    {
        Assert.Equal("No truths yet.", await _store.GetRandomTruthAsync());
        Assert.Equal("No dares yet.", await _store.GetRandomDareAsync());
    }

    [Fact]
    public async Task Added_truth_is_returned()
    {
        await _store.AddTruthAsync("Favourite colour?");

        var truths = await _store.GetTruthsAsync();

        Assert.Equal(new[] { "Favourite colour?" }, truths);
    }

    [Fact]
    public async Task Added_dare_is_returned()
    {
        await _store.AddDareAsync("Sing a song");

        var dares = await _store.GetDaresAsync();

        Assert.Equal(new[] { "Sing a song" }, dares);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Blank_prompts_are_ignored(string text)
    {
        await _store.AddTruthAsync(text);
        await _store.AddDareAsync(text);

        Assert.Empty(await _store.GetTruthsAsync());
        Assert.Empty(await _store.GetDaresAsync());
    }

    [Fact]
    public async Task Truths_and_dares_are_kept_separate()
    {
        await _store.AddTruthAsync("T1");
        await _store.AddDareAsync("D1");

        Assert.Equal(new[] { "T1" }, await _store.GetTruthsAsync());
        Assert.Equal(new[] { "D1" }, await _store.GetDaresAsync());
    }

    [Fact]
    public async Task Prompts_are_returned_in_insertion_order()
    {
        await _store.AddTruthAsync("first");
        await _store.AddTruthAsync("second");
        await _store.AddTruthAsync("third");

        Assert.Equal(new[] { "first", "second", "third" }, await _store.GetTruthsAsync());
    }

    [Fact]
    public async Task Random_truth_is_one_of_the_stored_truths()
    {
        var expected = new[] { "a", "b", "c" };
        foreach (var t in expected) await _store.AddTruthAsync(t);

        for (var i = 0; i < 20; i++)
        {
            Assert.Contains(await _store.GetRandomTruthAsync(), expected);
        }
    }

    [Fact]
    public async Task Remove_truth_by_index_removes_the_correct_one()
    {
        await _store.AddTruthAsync("keep-1");
        await _store.AddTruthAsync("remove-me");
        await _store.AddTruthAsync("keep-2");

        var removed = await _store.RemoveTruthAsync(1); // zero-based

        Assert.True(removed);
        Assert.Equal(new[] { "keep-1", "keep-2" }, await _store.GetTruthsAsync());
    }

    [Fact]
    public async Task Remove_dare_by_index_removes_the_correct_one()
    {
        await _store.AddDareAsync("remove-me");
        await _store.AddDareAsync("keep");

        var removed = await _store.RemoveDareAsync(0);

        Assert.True(removed);
        Assert.Equal(new[] { "keep" }, await _store.GetDaresAsync());
    }

    [Theory]
    [InlineData(5)]
    [InlineData(1)]
    public async Task Remove_with_out_of_range_index_returns_false(int index)
    {
        await _store.AddTruthAsync("only one");

        Assert.False(await _store.RemoveTruthAsync(index));
        Assert.Single(await _store.GetTruthsAsync());
    }

    [Fact]
    public async Task Removing_a_truth_does_not_touch_dares()
    {
        await _store.AddTruthAsync("truth");
        await _store.AddDareAsync("dare");

        await _store.RemoveTruthAsync(0);

        Assert.Empty(await _store.GetTruthsAsync());
        Assert.Equal(new[] { "dare" }, await _store.GetDaresAsync());
    }

    private sealed class TestDbContextFactory : IDbContextFactory<CarbotDbContext>
    {
        private readonly DbContextOptions<CarbotDbContext> _options;
        public TestDbContextFactory(DbContextOptions<CarbotDbContext> options) => _options = options;
        public CarbotDbContext CreateDbContext() => new(_options);
    }
}
