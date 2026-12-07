using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;

namespace Ratio.Api.IntegrationTests.Controllers;

public class ThemePrecedentSplitTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const string Precedents = """
        INSERT INTO dw.dim_precedent (precedent_kind, precedent_number, thesis, status, judged_at, source_url, extracted_at) VALUES
            ('Tema', 952, 'Tese julgada entre 2023 e 2025.', 'Trânsito em Julgado', '2024-03-01', 'https://stj.jus.br/tema/952', '2026-10-01T12:00:00Z'),
            ('Tema', 958, 'Tese julgada em 2022.', 'Trânsito em Julgado', '2022-03-15', 'https://stj.jus.br/tema/958', '2026-10-01T12:00:00Z'),
            ('Tema', 300, 'Tese pouco parecida.', 'Trânsito em Julgado', '2023-01-10', 'https://stj.jus.br/tema/300', '2026-10-01T12:00:00Z');
        INSERT INTO dw.bridge_theme_precedent (theme_sk, precedent_sk, link_method, similarity, embedding_model)
        SELECT t.theme_sk, p.precedent_sk, 'embedding_cosine+lexical', v.similarity, 'modelo'
        FROM (VALUES (1, 952, 0.80::real), (2, 958, 0.70::real), (3, 300, 0.50::real)) v(theme_key, number, similarity)
        JOIN dw.dim_theme t ON t.theme_key = v.theme_key
        JOIN dw.dim_precedent p ON p.precedent_kind = 'Tema' AND p.precedent_number = v.number;
        REFRESH MATERIALIZED VIEW dw.theme_precedent_split;
        """;

    private string _connectionString = null!;
    private RatioApiFactory _api = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _connectionString = await postgres.CreateDatabaseAsync();
        _api = new RatioApiFactory(_connectionString);
        _client = _api.CreateClient();
        await _api.LoadSampleAsync();
        await ExecuteAsync(Precedents);
    }

    public Task DisposeAsync() => _api.DisposeAsync().AsTask();

    private async Task ExecuteAsync(string sql)
    {
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        await using var command = dataSource.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<JsonElement> GetThemeAsync(long key) =>
        await _client.GetFromJsonAsync<JsonElement>($"/api/themes/{key}");

    private static JsonElement[] SplitBlocks(JsonElement theme) =>
        theme.GetProperty("unavailable").EnumerateArray()
            .Where(item => item.GetProperty("block").GetString() == "precedentSplit")
            .ToArray();

    private static void AssertHiddenBecause(JsonElement theme, string message)
    {
        Assert.Equal(JsonValueKind.Null, theme.GetProperty("precedentSplit").ValueKind);
        var block = Assert.Single(SplitBlocks(theme));
        Assert.Equal("notApplicable", block.GetProperty("reason").GetString());
        Assert.Equal(message, block.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Hides_the_split_when_both_sides_are_under_the_n_floor()
    {
        var theme = await GetThemeAsync(1);

        AssertHiddenBecause(
            theme,
            "Há 14 processos julgados antes de 01/03/2024 e 10 depois; cada lado precisa de pelo menos 20 para a comparação.");
    }

    [Fact]
    public async Task Hides_the_split_when_one_side_is_under_the_n_floor()
    {
        await ExecuteAsync("""
            UPDATE dw.strength_config SET min_judged_for_precedent_split = 10;
            REFRESH MATERIALIZED VIEW dw.theme_precedent_split;
            """);

        var theme = await GetThemeAsync(2);

        AssertHiddenBecause(
            theme,
            "Há 6 processos julgados antes de 15/03/2022 e 10 depois; cada lado precisa de pelo menos 10 para a comparação.");
    }

    [Fact]
    public async Task Hides_the_split_of_a_topic_without_a_related_repetitive_theme()
    {
        var theme = await GetThemeAsync(3);

        AssertHiddenBecause(
            theme,
            "Este tema não tem Tema repetitivo do STJ julgado com similaridade acima do limiar declarado.");
    }

    [Fact]
    public async Task Shows_the_split_once_both_sides_reach_the_n_floor()
    {
        await ExecuteAsync("""
            UPDATE dw.strength_config SET min_judged_for_precedent_split = 10;
            REFRESH MATERIALIZED VIEW dw.theme_precedent_split;
            """);

        var theme = await GetThemeAsync(1);

        var split = theme.GetProperty("precedentSplit");
        Assert.Equal(952, split.GetProperty("precedent").GetProperty("number").GetInt32());
        Assert.Equal(14, split.GetProperty("before").GetProperty("judged").GetInt64());
        Assert.Equal(0.857m, split.GetProperty("before").GetProperty("rate").GetDecimal());
        Assert.Equal(10, split.GetProperty("after").GetProperty("judged").GetInt64());
        Assert.Equal(0.7m, split.GetProperty("after").GetProperty("rate").GetDecimal());
        Assert.Empty(SplitBlocks(theme));
    }
}
