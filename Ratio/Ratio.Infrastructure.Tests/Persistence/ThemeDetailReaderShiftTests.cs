using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Ratio.Application.Abstractions;
using Ratio.Infrastructure.Migrations;
using Ratio.Infrastructure.Persistence;

namespace Ratio.Infrastructure.Tests.Persistence;

public class ThemeDetailReaderShiftTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly ThemeShift RisingRate = ThemeShift.Create(10, 40, 0.25m, 25, 40, 0.625m, 0.375m, 0.0007m);

    private async Task<NpgsqlDataSource> LoadedAsync()
    {
        var database = await postgres.CreateDatabaseAsync();
        await new DatabaseMigrator(database, NullLogger<DatabaseMigrator>.Instance).MigrateAsync(CancellationToken.None);
        var dataSource = NpgsqlDataSource.Create(database);
        await ShiftingThemesSeed.LoadAsync(dataSource);
        return dataSource;
    }

    private static ThemeDetailReader Reader(NpgsqlDataSource dataSource) =>
        new(dataSource, NullLogger<ThemeDetailReader>.Instance);

    [Fact]
    public async Task Adds_the_shift_to_the_detail_of_a_shifting_theme()
    {
        await using var dataSource = await LoadedAsync();

        var theme = await Reader(dataSource).GetThemeAsync(2, CancellationToken.None);

        Assert.Equal(RisingRate, theme!.Shift);
    }

    [Fact]
    public async Task Leaves_the_shift_empty_for_a_theme_that_did_not_shift()
    {
        await using var dataSource = await LoadedAsync();

        var theme = await Reader(dataSource).GetThemeAsync(3, CancellationToken.None);

        Assert.NotNull(theme);
        Assert.Null(theme.Shift);
    }

    [Fact]
    public async Task Keeps_the_detail_when_the_theme_shift_view_was_not_populated()
    {
        await using var dataSource = await LoadedAsync();
        await using (var command = dataSource.CreateCommand("REFRESH MATERIALIZED VIEW dw.theme_shift WITH NO DATA"))
        {
            await command.ExecuteNonQueryAsync();
        }

        var theme = await Reader(dataSource).GetThemeAsync(2, CancellationToken.None);

        Assert.NotNull(theme);
        Assert.Null(theme.Shift);
    }
}
