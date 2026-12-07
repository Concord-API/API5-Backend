using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Ratio.Infrastructure.Migrations;
using Ratio.Infrastructure.Tests.Persistence;

namespace Ratio.Infrastructure.Tests.Migrations;

public class ThemePrecedentSplitTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private sealed class SplitRow
    {
        public long ThemeKey { get; init; }

        public int PrecedentNumber { get; init; }

        public DateTime JudgedAt { get; init; }

        public long BeforeUpheld { get; init; }

        public long BeforeJudged { get; init; }

        public decimal? BeforeRate { get; init; }

        public long AfterUpheld { get; init; }

        public long AfterJudged { get; init; }

        public decimal? AfterRate { get; init; }

        public string LinkMethod { get; init; } = "";

        public float Similarity { get; init; }

        public float SimilarityThreshold { get; init; }
    }

    private const string Query =
        "SELECT t.theme_key AS ThemeKey, p.precedent_number AS PrecedentNumber, s.judged_at AS JudgedAt, " +
        "s.before_upheld AS BeforeUpheld, s.before_judged AS BeforeJudged, s.before_rate AS BeforeRate, " +
        "s.after_upheld AS AfterUpheld, s.after_judged AS AfterJudged, s.after_rate AS AfterRate, " +
        "s.link_method AS LinkMethod, s.similarity AS Similarity, s.similarity_threshold AS SimilarityThreshold " +
        "FROM dw.theme_precedent_split s " +
        "JOIN dw.dim_theme t ON t.theme_sk = s.theme_sk " +
        "JOIN dw.dim_precedent p ON p.precedent_sk = s.precedent_sk " +
        "ORDER BY t.theme_key";

    private NpgsqlDataSource _dataSource = null!;

    public async Task InitializeAsync()
    {
        var database = await postgres.CreateDatabaseAsync();
        await new DatabaseMigrator(database, NullLogger<DatabaseMigrator>.Instance).MigrateAsync(CancellationToken.None);
        _dataSource = NpgsqlDataSource.Create(database);
        await PrecedentSplitSeed.LoadAsync(_dataSource);
    }

    public Task DisposeAsync() => _dataSource.DisposeAsync().AsTask();

    private async Task<SplitRow[]> SplitsAsync()
    {
        await using var connection = await _dataSource.OpenConnectionAsync();
        return (await connection.QueryAsync<SplitRow>(Query)).ToArray();
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var command = _dataSource.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Rates_the_cases_decided_before_and_after_the_judgment_year()
    {
        var split = Assert.Single(await SplitsAsync(), row => row.ThemeKey == 1);

        Assert.Equal(952, split.PrecedentNumber);
        Assert.Equal(new DateTime(2022, 6, 1), split.JudgedAt);
        Assert.Equal((10, 30, 0.333m), (split.BeforeUpheld, split.BeforeJudged, split.BeforeRate));
        Assert.Equal((25, 30, 0.833m), (split.AfterUpheld, split.AfterJudged, split.AfterRate));
        Assert.Equal("embedding_cosine+lexical", split.LinkMethod);
        Assert.Equal(0.8f, split.Similarity);
        Assert.Equal(0.6f, split.SimilarityThreshold);
    }

    [Fact]
    public async Task Keeps_the_count_but_not_the_rate_of_a_side_under_the_n_floor()
    {
        var split = Assert.Single(await SplitsAsync(), row => row.ThemeKey == 2);

        Assert.Equal((15, 19), (split.BeforeUpheld, split.BeforeJudged));
        Assert.Null(split.BeforeRate);
        Assert.Equal((20, 30, 0.667m), (split.AfterUpheld, split.AfterJudged, split.AfterRate));
    }

    [Fact]
    public async Task Leaves_out_a_topic_without_a_related_repetitive_theme()
    {
        Assert.DoesNotContain(await SplitsAsync(), row => row.ThemeKey == 3);
    }

    [Fact]
    public async Task Does_not_divide_by_zero_when_a_side_has_no_judged_cases()
    {
        var split = Assert.Single(await SplitsAsync(), row => row.ThemeKey == 4);

        Assert.Equal((0, 0), (split.BeforeUpheld, split.BeforeJudged));
        Assert.Null(split.BeforeRate);
    }

    [Fact]
    public async Task Follows_the_n_floor_declared_in_the_settings()
    {
        await ExecuteAsync("UPDATE dw.strength_config SET min_judged_for_precedent_split = 19");
        await ExecuteAsync("REFRESH MATERIALIZED VIEW dw.theme_precedent_split");

        var split = Assert.Single(await SplitsAsync(), row => row.ThemeKey == 2);

        Assert.Equal(0.789m, split.BeforeRate);
    }
}
