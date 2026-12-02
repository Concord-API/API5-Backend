using System.Net.Http.Json;
using System.Text.Json;
using Moq;
using Ratio.Application.Abstractions;

namespace Ratio.Api.Tests.Controllers;

public class ThemeShiftsControllerTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private static readonly ShiftingTheme WrongfulCharge = new(
        2,
        "Cobrança indevida",
        "CONSUMIDOR",
        ThemeShift.Create(10, 40, 0.25m, 25, 40, 0.625m, 0.375m, 0.0007m));

    private async Task<JsonElement> GetAsync(IReadOnlyList<ShiftingTheme> themes)
    {
        factory.ThemeShiftReader
            .Setup(reader => reader.ListAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(themes);
        factory.ProvenanceReader
            .Setup(reader => reader.GetGlobalAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiFactory.LoadedCases);

        return await _client.GetFromJsonAsync<JsonElement>("/api/themes/shifts");
    }

    private static void AssertWindow(JsonElement window, int startYear, int endYear, long upheld, long judged, decimal rate)
    {
        Assert.Equal(startYear, window.GetProperty("startYear").GetInt32());
        Assert.Equal(endYear, window.GetProperty("endYear").GetInt32());
        Assert.Equal(upheld, window.GetProperty("upheld").GetInt64());
        Assert.Equal(judged, window.GetProperty("judged").GetInt64());
        Assert.Equal(rate, window.GetProperty("rate").GetDecimal());
    }

    [Fact]
    public async Task Returns_each_shifting_theme_with_both_windows_direction_difference_and_p_value()
    {
        var body = await GetAsync([WrongfulCharge]);

        Assert.Equal(1, body.GetProperty("total").GetInt32());
        var theme = Assert.Single(body.GetProperty("themes").EnumerateArray());
        Assert.Equal(2, theme.GetProperty("themeKey").GetInt64());
        Assert.Equal("Cobrança indevida", theme.GetProperty("name").GetString());
        Assert.Equal("CONSUMIDOR", theme.GetProperty("subjectArea").GetString());
        var shift = theme.GetProperty("shift");
        AssertWindow(shift.GetProperty("earlier"), 2021, 2024, 10, 40, 0.25m);
        AssertWindow(shift.GetProperty("recent"), 2025, 2026, 25, 40, 0.625m);
        Assert.Equal("alta", shift.GetProperty("direction").GetString());
        Assert.Equal(0.375m, shift.GetProperty("rateDifference").GetDecimal());
        Assert.Equal(0.0007m, shift.GetProperty("pValue").GetDecimal());
        Assert.Empty(body.GetProperty("unavailable").EnumerateArray());
    }

    [Fact]
    public async Task Returns_the_source_and_the_extraction_date_of_the_cases()
    {
        var body = await GetAsync([WrongfulCharge]);

        var source = Assert.Single(body.GetProperty("provenance").GetProperty("sources").EnumerateArray());
        Assert.Equal("cases", source.GetProperty("block").GetString());
        Assert.Equal("DataJud/CNJ", source.GetProperty("name").GetString());
        Assert.Equal("2026-08-28T10:00:00+00:00", source.GetProperty("extractedAt").GetString());
    }

    [Fact]
    public async Task Says_why_the_block_is_empty_when_no_theme_shifted()
    {
        var body = await GetAsync([]);

        Assert.Equal(0, body.GetProperty("total").GetInt32());
        Assert.Empty(body.GetProperty("themes").EnumerateArray());
        var unavailable = Assert.Single(body.GetProperty("unavailable").EnumerateArray());
        Assert.Equal("themeShifts", unavailable.GetProperty("block").GetString());
        Assert.Equal("notApplicable", unavailable.GetProperty("reason").GetString());
        Assert.Equal(
            "Nenhum tema mudou de forma significativa entre 2021–2024 e 2025–2026.",
            unavailable.GetProperty("message").GetString());
    }
}
