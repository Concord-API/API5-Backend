using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Ratio.Infrastructure.Migrations;

namespace Ratio.Infrastructure.Tests.Migrations;

public class ThemeShiftTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private sealed record ShiftRow(
        long ThemeKey,
        long EarlierUpheld,
        long EarlierJudged,
        decimal EarlierRate,
        long RecentUpheld,
        long RecentJudged,
        decimal RecentRate);

    private sealed record SignificanceRow(decimal RateDifference, decimal PValue);

    private const string Cases =
        "(1, 101, 2020, 219, 3), " +
        "(1, 101, 2021, 219, 10), " +
        "(1, 101, 2021, 221, 6), " +
        "(1, 101, 2024, 220, 5), " +
        "(1, 101, 2025, 219, 4), " +
        "(1, 101, 2025, 220, 10), " +
        "(1, 101, 2026, 219, 2), " +
        "(1, 101, 2026, 220, 6), " +
        "(2, 102, 2022, 220, 20), " +
        "(2, 102, 2025, 219, 19), " +
        "(3, 103, 2023, 219, 19), " +
        "(3, 103, 2026, 220, 20), " +
        "(4, 104, 2022, 219, 60), " +
        "(4, 104, 2022, 220, 40), " +
        "(4, 104, 2025, 219, 40), " +
        "(4, 104, 2025, 220, 60), " +
        "(5, 105, 2023, 219, 12), " +
        "(5, 105, 2023, 220, 8), " +
        "(5, 105, 2026, 219, 8), " +
        "(5, 105, 2026, 220, 12), " +
        "(6, 106, 2021, 219, 120), " +
        "(6, 106, 2021, 220, 80), " +
        "(6, 106, 2025, 219, 90), " +
        "(6, 106, 2025, 220, 110), " +
        "(7, 107, 2022, 239, 20), " +
        "(7, 107, 2025, 239, 20)";

    private const string Seed =
        "INSERT INTO dw.strength_config (methodology_version, reference_year) VALUES ('1.0', 2026); " +
        "INSERT INTO dw.dim_decision_outcome (outcome_code, outcome_label, counts_in_metric) VALUES " +
        "('Granted', 'Procedente', true), ('PartiallyGranted', 'Parcialmente procedente', true), ('Denied', 'Improcedente', true); " +
        "INSERT INTO dw.dim_movement (movement_code, movement_name, outcome_sk, code_verified, polarity_reference) " +
        "SELECT m.code, m.name, o.outcome_sk, true, m.polarity FROM (VALUES " +
        "(219, 'Procedência', 'Granted', 'pretensao_autor'), " +
        "(220, 'Improcedência', 'Denied', 'pretensao_autor'), " +
        "(221, 'Procedência em Parte', 'PartiallyGranted', 'pretensao_autor'), " +
        "(239, 'Não-Provimento', 'Denied', 'pretensao_recorrente')) AS m(code, name, outcome, polarity) " +
        "JOIN dw.dim_decision_outcome o ON o.outcome_code = m.outcome; " +
        "INSERT INTO dw.dim_court (court_code, court_name, state_uf) VALUES ('TJSP', 'Tribunal de Justiça de São Paulo', 'SP'); " +
        "INSERT INTO dw.dim_case_class (class_name, claimant_type) VALUES ('Ação de Cobrança', 'autor_particular'); " +
        "INSERT INTO dw.dim_date (date_sk, full_date, year, quarter, month, month_name, day) " +
        "SELECT y * 10000 + 615, make_date(y, 6, 15), y, 2, 6, 'Junho', 15 FROM generate_series(2020, 2026) y; " +
        "CREATE TEMP TABLE seed_case AS " +
        "SELECT format('T%s-%s-%s-%s', s.theme_key, s.year, s.movement_code, n) AS case_number, s.theme_key, s.subject_code, s.year, s.movement_code " +
        "FROM (VALUES " + Cases + ") s(theme_key, subject_code, year, movement_code, total) " +
        "CROSS JOIN LATERAL generate_series(1, s.total) n; " +
        "INSERT INTO dw.dim_theme (theme_name, theme_key) SELECT DISTINCT 'Tema ' || theme_key, theme_key FROM seed_case; " +
        "INSERT INTO dw.dim_subject (subject_name, subject_code) SELECT DISTINCT 'Assunto ' || subject_code, subject_code FROM seed_case; " +
        "INSERT INTO dw.bridge_theme_subject (theme_sk, subject_sk) " +
        "SELECT DISTINCT t.theme_sk, su.subject_sk FROM seed_case sc " +
        "JOIN dw.dim_theme t ON t.theme_key = sc.theme_key JOIN dw.dim_subject su ON su.subject_code = sc.subject_code; " +
        "INSERT INTO dw.dim_case (case_number, court_sk, case_class_sk, court_level, source, extracted_at) " +
        "SELECT sc.case_number, c.court_sk, cc.case_class_sk, 'First', 'datajud', now() FROM seed_case sc " +
        "CROSS JOIN dw.dim_court c CROSS JOIN dw.dim_case_class cc; " +
        "INSERT INTO dw.bridge_case_subject (case_sk, subject_sk) " +
        "SELECT dc.case_sk, su.subject_sk FROM seed_case sc " +
        "JOIN dw.dim_case dc ON dc.case_number = sc.case_number JOIN dw.dim_subject su ON su.subject_code = sc.subject_code; " +
        "INSERT INTO dw.fact_case_event (case_sk, court_sk, movement_sk, date_sk, occurred_at, source_url, extracted_at, natural_key) " +
        "SELECT dc.case_sk, dc.court_sk, m.movement_sk, sc.year * 10000 + 615, make_date(sc.year, 6, 15)::timestamptz, 'https://example.org', now(), 'evt:' || dc.case_sk " +
        "FROM seed_case sc JOIN dw.dim_case dc ON dc.case_number = sc.case_number JOIN dw.dim_movement m ON m.movement_code = sc.movement_code;";

    private NpgsqlDataSource _dataSource = null!;

    public async Task InitializeAsync()
    {
        var database = await postgres.CreateDatabaseAsync();
        await new DatabaseMigrator(database, NullLogger<DatabaseMigrator>.Instance).MigrateAsync(CancellationToken.None);
        _dataSource = NpgsqlDataSource.Create(database);
        await ExecuteAsync(Seed);
        await ExecuteAsync("REFRESH MATERIALIZED VIEW dw.case_current_result");
        await ExecuteAsync("REFRESH MATERIALIZED VIEW dw.theme_summary");
        await ExecuteAsync("REFRESH MATERIALIZED VIEW dw.theme_strength");
        await ExecuteAsync("REFRESH MATERIALIZED VIEW dw.theme_by_year");
        await ExecuteAsync("REFRESH MATERIALIZED VIEW dw.theme_shift");
    }

    public Task DisposeAsync() => _dataSource.DisposeAsync().AsTask();

    private async Task ExecuteAsync(string sql)
    {
        await using var command = _dataSource.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<ShiftRow?> ShiftOfAsync(long themeKey)
    {
        await using var connection = _dataSource.CreateConnection();
        return await connection.QuerySingleOrDefaultAsync<ShiftRow>(
            "SELECT t.theme_key AS ThemeKey, s.earlier_upheld AS EarlierUpheld, s.earlier_judged AS EarlierJudged, " +
            "s.earlier_rate AS EarlierRate, s.recent_upheld AS RecentUpheld, s.recent_judged AS RecentJudged, s.recent_rate AS RecentRate " +
            "FROM dw.theme_shift s JOIN dw.dim_theme t ON t.theme_sk = s.theme_sk WHERE t.theme_key = @themeKey",
            new { themeKey });
    }

    private async Task<SignificanceRow?> SignificanceOfAsync(long themeKey)
    {
        await using var connection = _dataSource.CreateConnection();
        return await connection.QuerySingleOrDefaultAsync<SignificanceRow>(
            "SELECT s.rate_difference AS RateDifference, s.p_value AS PValue " +
            "FROM dw.theme_shift s JOIN dw.dim_theme t ON t.theme_sk = s.theme_sk WHERE t.theme_key = @themeKey",
            new { themeKey });
    }

    [Fact]
    public async Task Computes_the_upheld_rate_of_each_window_with_its_judged_count()
    {
        var shift = await ShiftOfAsync(1);

        Assert.Equal(new ShiftRow(1, 16, 21, 0.762m, 6, 22, 0.273m), shift);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Leaves_out_the_theme_with_fewer_than_20_judged_cases_in_a_window(long themeKey)
    {
        var shift = await ShiftOfAsync(themeKey);

        Assert.Null(shift);
    }

    [Theory]
    [InlineData(1, -0.489, 0.0013)]
    [InlineData(4, -0.2, 0.0047)]
    public async Task Records_the_rate_difference_and_the_two_proportion_p_value(long themeKey, double difference, double pValue)
    {
        var significance = await SignificanceOfAsync(themeKey);

        Assert.Equal(new SignificanceRow((decimal)difference, (decimal)pValue), significance);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    public async Task Leaves_out_the_shift_that_is_not_significant_or_under_20_points(long themeKey)
    {
        var shift = await ShiftOfAsync(themeKey);

        Assert.Null(shift);
    }

    [Fact]
    public async Task Leaves_out_the_theme_with_appeal_decisions_only()
    {
        var shift = await ShiftOfAsync(7);

        Assert.Null(shift);
    }
}
