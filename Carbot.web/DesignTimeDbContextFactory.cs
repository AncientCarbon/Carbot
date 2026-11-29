using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Carbot;

/// <summary>
/// Used only by `dotnet ef` (creating migrations, CI checks). Lets the tooling build the
/// DbContext without running Program.cs, so no .env or live database is required.
/// </summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<CarbotDbContext>
{
    public CarbotDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__CarbotDb")
            ?? "Host=localhost;Database=carbot;Username=carbot;Password=design-time-only";

        var options = new DbContextOptionsBuilder<CarbotDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new CarbotDbContext(options);
    }
}
