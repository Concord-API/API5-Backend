using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Ratio.Application.Abstractions;
using Ratio.Infrastructure.Migrations;
using Ratio.Infrastructure.Persistence;

namespace Ratio.Infrastructure.Tests.Persistence;

public class ThemeDetailReaderPrecedentSplitTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private static readonly PrecedentSource StjSource = new(
        "STJ, Precedentes qualificados",
        "https://dadosabertos.web.stj.jus.br/dataset/precedentes-qualificados",
        new DateTimeOffset(2026, 8, 20, 9, 0, 0, TimeSpan.Zero));

    private NpgsqlDataSource _dataSource = null!;
    private ThemeDetailReader _reader = null!;

    public async Task InitializeAsync()
    {
        var database = await postgres.CreateDatabaseAsync();
        await new DatabaseMigrator(database, NullLogger<DatabaseMigrator>.Instance).MigrateAsync(CancellationToken.None);
        _dataSource = NpgsqlDataSource.Create(database);
        _reader = new ThemeDetailReader(_dataSource, NullLogger<ThemeDetailReader>.Instance);
        await PrecedentSplitSeed.LoadAsync(_dataSource);
    }

    public Task DisposeAsync() => _dataSource.DisposeAsync().AsTask();

    [Fact]
    public async Task Adds_the_precedent_and_both_sides_to_the_detail()
    {
        var theme = await _reader.GetThemeAsync(1, CancellationToken.None);

        Assert.Equal(
            new PrecedentSplit(
                new SplitPrecedent(
                    "Tema",
                    952,
                    "O reajuste por faixa etária é válido.",
                    new DateOnly(2022, 6, 1),
                    "https://processo.stj.jus.br/repetitivos/temas_repetitivos/pesquisa.jsp?tema=952"),
                "embedding_cosine+lexical",
                0.8,
                0.6,
                20,
                new SplitSide(10, 30, 0.333m),
                new SplitSide(25, 30, 0.833m),
                StjSource),
            theme!.PrecedentSplit);
    }

    [Fact]
    public async Task Keeps_the_counts_without_the_rate_of_a_side_under_the_n_floor()
    {
        var theme = await _reader.GetThemeAsync(2, CancellationToken.None);

        Assert.Equal(new SplitSide(15, 19, null), theme!.PrecedentSplit!.Before);
        Assert.Equal(new SplitSide(20, 30, 0.667m), theme.PrecedentSplit.After);
        Assert.False(theme.PrecedentSplit.HasBothSides());
    }

    [Fact]
    public async Task Leaves_the_split_empty_for_a_topic_without_a_related_repetitive_theme()
    {
        var theme = await _reader.GetThemeAsync(3, CancellationToken.None);

        Assert.NotNull(theme);
        Assert.Null(theme.PrecedentSplit);
    }

    [Fact]
    public async Task Keeps_the_detail_when_the_split_view_was_not_populated()
    {
        await using (var command = _dataSource.CreateCommand("REFRESH MATERIALIZED VIEW dw.theme_precedent_split WITH NO DATA"))
        {
            await command.ExecuteNonQueryAsync();
        }

        var theme = await _reader.GetThemeAsync(1, CancellationToken.None);

        Assert.NotNull(theme);
        Assert.Null(theme.PrecedentSplit);
    }
}
