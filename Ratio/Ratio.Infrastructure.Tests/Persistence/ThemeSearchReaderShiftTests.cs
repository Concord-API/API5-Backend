using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Ratio.Application.Abstractions;
using Ratio.Infrastructure.Migrations;
using Ratio.Infrastructure.Persistence;

namespace Ratio.Infrastructure.Tests.Persistence;

public class ThemeSearchReaderShiftTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private static readonly ThemeShift FallingRate = ThemeShift.Create(30, 50, 0.6m, 15, 50, 0.3m, -0.3m, 0.0026m);

    private NpgsqlDataSource _dataSource = null!;
    private ThemeSearchReader _reader = null!;

    public async Task InitializeAsync()
    {
        var database = await postgres.CreateDatabaseAsync();
        await new DatabaseMigrator(database, NullLogger<DatabaseMigrator>.Instance).MigrateAsync(CancellationToken.None);
        _dataSource = NpgsqlDataSource.Create(database);
        _reader = new ThemeSearchReader(_dataSource, NullLogger<ThemeSearchReader>.Instance);
        await ShiftingThemesSeed.LoadAsync(_dataSource);
    }

    public Task DisposeAsync() => _dataSource.DisposeAsync().AsTask();

    [Fact]
    public async Task Adds_the_shift_to_the_result_item_of_a_shifting_theme()
    {
        var themes = await _reader.TopThemesAsync(20, ThemeFilters.None, CancellationToken.None);

        Assert.Equal(FallingRate, themes.Single(theme => theme.ThemeKey == 1).Shift);
        Assert.Null(themes.Single(theme => theme.ThemeKey == 3).Shift);
    }

    [Fact]
    public async Task Keeps_the_shift_of_the_whole_theme_when_the_courts_are_filtered()
    {
        var filters = ThemeFilters.None with { Courts = ["TJSP"] };

        var themes = await _reader.TopThemesAsync(20, filters, CancellationToken.None);

        Assert.Equal(FallingRate, themes.Single(theme => theme.ThemeKey == 1).Shift);
        Assert.Null(themes.Single(theme => theme.ThemeKey == 3).Shift);
    }

    [Fact]
    public async Task Keeps_the_results_when_the_theme_shift_view_was_not_populated()
    {
        await using (var command = _dataSource.CreateCommand("REFRESH MATERIALIZED VIEW dw.theme_shift WITH NO DATA"))
        {
            await command.ExecuteNonQueryAsync();
        }

        var themes = await _reader.TopThemesAsync(20, ThemeFilters.None, CancellationToken.None);

        Assert.Equal([1, 2, 3], themes.Select(theme => theme.ThemeKey).Order());
        Assert.All(themes, theme => Assert.Null(theme.Shift));
    }
}
