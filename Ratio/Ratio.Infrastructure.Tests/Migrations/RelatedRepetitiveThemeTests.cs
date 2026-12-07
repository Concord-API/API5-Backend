using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Ratio.Infrastructure.Migrations;

namespace Ratio.Infrastructure.Tests.Migrations;

public class RelatedRepetitiveThemeTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private sealed record RelatedRow(long ThemeKey, int PrecedentNumber, string LinkMethod, float Similarity, float SimilarityThreshold);

    private const string Seed =
        "INSERT INTO dw.strength_config (methodology_version, reference_year) VALUES ('1.0', 2026); " +
        "INSERT INTO dw.dim_theme (theme_name, theme_key) VALUES " +
        "('Maior similaridade', 1), ('Abaixo do limiar', 2), ('Tema sem data', 3), " +
        "('Outro tipo de precedente', 4), ('Sem ligação', 5), ('Empate', 6); " +
        "INSERT INTO dw.dim_precedent (precedent_kind, precedent_number, thesis, status, judged_at, source_url, extracted_at) VALUES " +
        "('Tema', 100, 'Tese 100', 'Trânsito em Julgado', '2019-03-10', 'https://stj.jus.br/100', now()), " +
        "('Tema', 200, 'Tese 200', 'Trânsito em Julgado', '2020-05-20', 'https://stj.jus.br/200', now()), " +
        "('Tema', 300, 'Tese 300', 'Trânsito em Julgado', '2021-07-01', 'https://stj.jus.br/300', now()), " +
        "('Tema', 400, 'Tese 400', 'Afetado', NULL, 'https://stj.jus.br/400', now()), " +
        "('Tema', 500, 'Tese 500', 'Trânsito em Julgado', '2018-02-14', 'https://stj.jus.br/500', now()), " +
        "('Súmula', 10, 'Enunciado 10', 'Vigente', '2015-01-01', 'https://stj.jus.br/sumula/10', now()), " +
        "('Tema', 600, 'Tese 600', 'Trânsito em Julgado', '2017-09-09', 'https://stj.jus.br/600', now()), " +
        "('Tema', 700, 'Tese 700', 'Trânsito em Julgado', '2016-11-11', 'https://stj.jus.br/700', now()); " +
        "INSERT INTO dw.bridge_theme_precedent (theme_sk, precedent_sk, link_method, similarity, embedding_model) " +
        "SELECT t.theme_sk, p.precedent_sk, 'embedding_cosine+lexical', v.similarity, 'modelo' FROM (VALUES " +
        "(1, 'Tema', 100, 0.62::real), (1, 'Tema', 200, 0.81::real), " +
        "(2, 'Tema', 300, 0.59::real), " +
        "(3, 'Tema', 400, 0.90::real), (3, 'Tema', 500, 0.70::real), " +
        "(4, 'Súmula', 10, 0.95::real), " +
        "(6, 'Tema', 600, 0.70::real), (6, 'Tema', 700, 0.70::real)) v(theme_key, kind, number, similarity) " +
        "JOIN dw.dim_theme t ON t.theme_key = v.theme_key " +
        "JOIN dw.dim_precedent p ON p.precedent_kind = v.kind AND p.precedent_number = v.number;";

    private const string Query =
        "SELECT t.theme_key AS ThemeKey, p.precedent_number AS PrecedentNumber, r.link_method AS LinkMethod, " +
        "r.similarity AS Similarity, r.similarity_threshold AS SimilarityThreshold " +
        "FROM dw.theme_related_repetitive r " +
        "JOIN dw.dim_theme t ON t.theme_sk = r.theme_sk " +
        "JOIN dw.dim_precedent p ON p.precedent_sk = r.precedent_sk " +
        "ORDER BY t.theme_key";

    private NpgsqlConnection _connection = null!;

    public async Task InitializeAsync()
    {
        var database = await postgres.CreateDatabaseAsync();
        await new DatabaseMigrator(database, NullLogger<DatabaseMigrator>.Instance).MigrateAsync(CancellationToken.None);
        _connection = new NpgsqlConnection(database);
        await _connection.OpenAsync();
        await _connection.ExecuteAsync(Seed);
    }

    public Task DisposeAsync() => _connection.DisposeAsync().AsTask();

    private async Task<RelatedRow[]> RelatedAsync() => (await _connection.QueryAsync<RelatedRow>(Query)).ToArray();

    [Fact]
    public async Task Picks_the_judged_repetitive_theme_with_the_highest_similarity()
    {
        var rows = await RelatedAsync();

        var related = Assert.Single(rows, row => row.ThemeKey == 1);
        Assert.Equal(200, related.PrecedentNumber);
        Assert.Equal("embedding_cosine+lexical", related.LinkMethod);
        Assert.Equal(0.81f, related.Similarity);
        Assert.Equal(0.6f, related.SimilarityThreshold);
    }

    [Fact]
    public async Task Leaves_out_a_repetitive_theme_under_the_declared_threshold()
    {
        var rows = await RelatedAsync();

        Assert.DoesNotContain(rows, row => row.ThemeKey == 2);
    }

    [Fact]
    public async Task Skips_a_repetitive_theme_without_a_judgment_date()
    {
        var rows = await RelatedAsync();

        Assert.Equal(500, Assert.Single(rows, row => row.ThemeKey == 3).PrecedentNumber);
    }

    [Fact]
    public async Task Ignores_other_kinds_of_precedent_and_topics_without_links()
    {
        var rows = await RelatedAsync();

        Assert.DoesNotContain(rows, row => row.ThemeKey == 4);
        Assert.DoesNotContain(rows, row => row.ThemeKey == 5);
    }

    [Fact]
    public async Task Breaks_a_similarity_tie_by_the_highest_number()
    {
        var rows = await RelatedAsync();

        Assert.Equal(700, Assert.Single(rows, row => row.ThemeKey == 6).PrecedentNumber);
    }

    [Fact]
    public async Task Follows_the_threshold_declared_in_the_settings()
    {
        await _connection.ExecuteAsync("UPDATE dw.strength_config SET related_precedent_min_similarity = 0.55");

        var rows = await RelatedAsync();

        var related = Assert.Single(rows, row => row.ThemeKey == 2);
        Assert.Equal(300, related.PrecedentNumber);
        Assert.Equal(0.55f, related.SimilarityThreshold);
    }
}
