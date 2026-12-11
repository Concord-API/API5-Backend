using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;

namespace Ratio.Api.IntegrationTests.Controllers;

public class ThemeShiftVisibilityTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const long DebtCollection = 1;

    private const string AddRecentCases = """
        CREATE TEMPORARY TABLE extra_case AS
        SELECT 800 + n AS seq, n <= {0} AS upheld
        FROM generate_series(1, {1}) AS n;

        INSERT INTO dw.dim_case (case_number, court_sk, case_class_sk, court_level, source, extracted_at)
        SELECT lpad((1000000 + e.seq)::text, 7, '0') || '-00.2025.8.19.0100', c.court_sk, cc.case_class_sk,
               'First', 'datajud', TIMESTAMPTZ '2026-10-01 12:00:00+00'
        FROM extra_case e
        JOIN dw.dim_court c ON c.court_code = 'TJRJ'
        CROSS JOIN dw.dim_case_class cc;

        INSERT INTO dw.bridge_case_subject (case_sk, subject_sk)
        SELECT dc.case_sk, s.subject_sk
        FROM extra_case e
        JOIN dw.dim_case dc ON dc.case_number = lpad((1000000 + e.seq)::text, 7, '0') || '-00.2025.8.19.0100'
        JOIN dw.dim_subject s ON s.subject_code = 100;

        INSERT INTO dw.fact_case_event (case_sk, court_sk, movement_sk, date_sk, occurred_at, source_url, extracted_at, natural_key)
        SELECT dc.case_sk, dc.court_sk, m.movement_sk, 20250902, TIMESTAMPTZ '2025-09-02 00:00:00+00',
               'https://example.org/processo/' || dc.case_number, TIMESTAMPTZ '2026-10-01 12:00:00+00', 'extra:' || dc.case_number
        FROM extra_case e
        JOIN dw.dim_case dc ON dc.case_number = lpad((1000000 + e.seq)::text, 7, '0') || '-00.2025.8.19.0100'
        JOIN dw.dim_movement m ON m.movement_code = CASE WHEN e.upheld THEN 219 ELSE 220 END;

        DROP TABLE extra_case;

        REFRESH MATERIALIZED VIEW dw.case_current_result;
        REFRESH MATERIALIZED VIEW dw.theme_summary;
        REFRESH MATERIALIZED VIEW dw.theme_strength;
        REFRESH MATERIALIZED VIEW dw.theme_outcome_distribution;
        REFRESH MATERIALIZED VIEW dw.theme_by_court;
        REFRESH MATERIALIZED VIEW dw.theme_by_year;
        REFRESH MATERIALIZED VIEW dw.theme_shift;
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
    }

    public Task DisposeAsync() => _api.DisposeAsync().AsTask();

    private async Task AddRecentCasesAsync(int upheld, int total)
    {
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        await using var command = dataSource.CreateCommand(
            string.Format(CultureInfo.InvariantCulture, AddRecentCases, upheld, total));
        await command.ExecuteNonQueryAsync();
    }

    private async Task<long[]> HomeThemeKeysAsync()
    {
        var body = await _client.GetFromJsonAsync<JsonElement>("/api/themes/shifts");
        return body.GetProperty("themes").EnumerateArray()
            .Select(theme => theme.GetProperty("themeKey").GetInt64())
            .ToArray();
    }

    private async Task<JsonElement> ResultItemShiftAsync()
    {
        var body = await _client.GetFromJsonAsync<JsonElement>("/api/themes?q=cobranca%20de%20divida");
        var item = body.GetProperty("themes").EnumerateArray()
            .Single(theme => theme.GetProperty("themeKey").GetInt64() == DebtCollection);
        return item.GetProperty("shift");
    }

    private async Task<JsonElement> HeaderShiftAsync()
    {
        var body = await _client.GetFromJsonAsync<JsonElement>($"/api/themes/{DebtCollection}");
        return body.GetProperty("shift");
    }

    private async Task AssertShownEverywhereAsync()
    {
        Assert.Contains(DebtCollection, await HomeThemeKeysAsync());
        Assert.Equal(JsonValueKind.Object, (await ResultItemShiftAsync()).ValueKind);
        Assert.Equal(JsonValueKind.Object, (await HeaderShiftAsync()).ValueKind);
    }

    private async Task AssertHiddenEverywhereAsync()
    {
        Assert.DoesNotContain(DebtCollection, await HomeThemeKeysAsync());
        Assert.Equal(JsonValueKind.Null, (await ResultItemShiftAsync()).ValueKind);
        Assert.Equal(JsonValueKind.Null, (await HeaderShiftAsync()).ValueKind);
    }

    [Fact]
    public async Task Hides_the_shift_with_19_judged_cases_in_the_recent_window()
    {
        await AddRecentCasesAsync(upheld: 0, total: 9);

        await AssertHiddenEverywhereAsync();
    }

    [Fact]
    public async Task Hides_the_shift_of_20_points_that_is_not_significant()
    {
        await AddRecentCasesAsync(upheld: 7, total: 10);

        await AssertHiddenEverywhereAsync();
    }

    [Fact]
    public async Task Shows_the_shift_once_the_recent_window_reaches_20_judged_cases()
    {
        await AddRecentCasesAsync(upheld: 0, total: 10);

        await AssertShownEverywhereAsync();
    }
}
