using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Ratio.Application.Abstractions;
using Ratio.Infrastructure.Migrations;
using Ratio.Infrastructure.Persistence;

namespace Ratio.Infrastructure.Tests.Persistence;

public class ThemeShiftReaderTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private async Task<NpgsqlDataSource> MigratedAsync()
    {
        var database = await postgres.CreateDatabaseAsync();
        await new DatabaseMigrator(database, NullLogger<DatabaseMigrator>.Instance).MigrateAsync(CancellationToken.None);
        return NpgsqlDataSource.Create(database);
    }

    private static ThemeShiftReader Reader(NpgsqlDataSource dataSource) =>
        new(dataSource, NullLogger<ThemeShiftReader>.Instance);

    [Fact]
    public async Task Lists_the_shifting_themes_with_both_windows_direction_difference_and_p_value()
    {
        await using var dataSource = await MigratedAsync();
        await ShiftingThemesSeed.LoadAsync(dataSource);

        var themes = await Reader(dataSource).ListAsync(CancellationToken.None);

        Assert.Equal(
            [
                new ShiftingTheme(2, "Cobrança indevida", "CONSUMIDOR", new ThemeShift(
                    new ShiftWindow(2021, 2024, 10, 40, 0.25m),
                    new ShiftWindow(2025, 2026, 25, 40, 0.625m),
                    "alta",
                    0.375m,
                    0.0007m)),
                new ShiftingTheme(1, "Juros abusivos", "BANCARIO", new ThemeShift(
                    new ShiftWindow(2021, 2024, 30, 50, 0.6m),
                    new ShiftWindow(2025, 2026, 15, 50, 0.3m),
                    "queda",
                    -0.3m,
                    0.0026m))
            ],
            themes);
    }

    [Fact]
    public async Task Lists_nothing_when_no_theme_passes_the_shift_rule()
    {
        await using var dataSource = await MigratedAsync();
        await ShiftingThemesSeed.RefreshAsync(dataSource);

        Assert.Empty(await Reader(dataSource).ListAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Lists_nothing_when_the_warehouse_was_never_loaded()
    {
        await using var dataSource = await MigratedAsync();

        Assert.Empty(await Reader(dataSource).ListAsync(CancellationToken.None));
    }
}
