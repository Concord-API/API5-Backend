using System.Net.Http.Json;
using System.Text.Json;
using Moq;
using Ratio.Application.Abstractions;

namespace Ratio.Api.Tests.Controllers;

public class ThemePrecedentSplitControllerTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private static readonly ThemeDetail HealthPlanReadjustment = new(
        470,
        "Reajuste de plano de saúde por faixa etária",
        "CONSUMIDOR",
        71,
        "Dominante",
        120,
        90,
        3,
        2019,
        2026,
        new DateOnly(2026, 8, 30),
        null);

    private static readonly PrecedentSplit AroundTheme952 = new(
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
        new PrecedentSource(
            "STJ, Precedentes qualificados",
            "https://dadosabertos.web.stj.jus.br/dataset/precedentes-qualificados",
            new DateTimeOffset(2026, 8, 20, 9, 0, 0, TimeSpan.Zero)));

    private async Task<JsonElement> GetAsync(long key, PrecedentSplit? split)
    {
        factory.ThemeDetailReader
            .Setup(reader => reader.GetThemeAsync(key, It.IsAny<CancellationToken>()))
            .ReturnsAsync(HealthPlanReadjustment with { ThemeKey = key, PrecedentSplit = split });
        factory.ProvenanceReader
            .Setup(reader => reader.GetThemeAsync(key, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiFactory.LoadedCases);

        return await _client.GetFromJsonAsync<JsonElement>($"/api/themes/{key}");
    }

    private static JsonElement? SplitBlock(JsonElement body) =>
        body.GetProperty("unavailable").EnumerateArray()
            .Where(item => item.GetProperty("block").GetString() == "precedentSplit")
            .Select(item => (JsonElement?)item)
            .SingleOrDefault();

    [Fact]
    public async Task Returns_the_precedent_its_date_both_sides_source_and_link_method()
    {
        var body = await GetAsync(470, AroundTheme952);

        var split = body.GetProperty("precedentSplit");
        var precedent = split.GetProperty("precedent");
        Assert.Equal("Tema", precedent.GetProperty("kind").GetString());
        Assert.Equal(952, precedent.GetProperty("number").GetInt32());
        Assert.Equal("2022-06-01", precedent.GetProperty("judgedAt").GetString());
        Assert.Equal(
            "https://processo.stj.jus.br/repetitivos/temas_repetitivos/pesquisa.jsp?tema=952",
            precedent.GetProperty("link").GetString());
        Assert.Equal("embedding_cosine+lexical", split.GetProperty("linkMethod").GetString());
        Assert.Equal(0.8, split.GetProperty("similarity").GetDouble());
        Assert.Equal(0.6, split.GetProperty("similarityThreshold").GetDouble());
        Assert.Equal(20, split.GetProperty("minJudged").GetInt32());
        Assert.Equal(30, split.GetProperty("before").GetProperty("judged").GetInt64());
        Assert.Equal(0.333m, split.GetProperty("before").GetProperty("rate").GetDecimal());
        Assert.Equal(30, split.GetProperty("after").GetProperty("judged").GetInt64());
        Assert.Equal(0.833m, split.GetProperty("after").GetProperty("rate").GetDecimal());
        Assert.Equal("STJ, Precedentes qualificados", split.GetProperty("source").GetProperty("name").GetString());
        Assert.Equal("2026-08-20T09:00:00+00:00", split.GetProperty("source").GetProperty("extractedAt").GetString());
        Assert.Null(SplitBlock(body));
    }

    [Fact]
    public async Task Says_why_there_is_no_split_without_a_related_repetitive_theme()
    {
        var body = await GetAsync(471, null);

        Assert.Equal(JsonValueKind.Null, body.GetProperty("precedentSplit").ValueKind);
        var block = SplitBlock(body)!.Value;
        Assert.Equal("notApplicable", block.GetProperty("reason").GetString());
        Assert.Equal(
            "Este tema não tem Tema repetitivo do STJ julgado com similaridade acima do limiar declarado.",
            block.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Hides_the_split_and_says_why_when_a_side_is_under_the_n_floor()
    {
        var body = await GetAsync(472, AroundTheme952 with { Before = new SplitSide(15, 19, null) });

        Assert.Equal(JsonValueKind.Null, body.GetProperty("precedentSplit").ValueKind);
        var block = SplitBlock(body)!.Value;
        Assert.Equal("notApplicable", block.GetProperty("reason").GetString());
        Assert.Equal(
            "Há 19 processos julgados antes de 01/06/2022 e 30 depois; cada lado precisa de pelo menos 20 para a comparação.",
            block.GetProperty("message").GetString());
    }
}
