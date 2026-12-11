using Npgsql;

namespace Ratio.Infrastructure.Tests.Persistence;

public static class ShiftingThemesSeed
{
    public const string Cases =
        "(1, 101, 2022, 219, 30), " +
        "(1, 101, 2022, 220, 20), " +
        "(1, 101, 2025, 219, 15), " +
        "(1, 101, 2025, 220, 35), " +
        "(2, 102, 2022, 219, 10), " +
        "(2, 102, 2022, 220, 30), " +
        "(2, 102, 2025, 219, 25), " +
        "(2, 102, 2025, 220, 15), " +
        "(3, 103, 2022, 219, 20), " +
        "(3, 103, 2022, 220, 20), " +
        "(3, 103, 2025, 219, 21), " +
        "(3, 103, 2025, 220, 19)";

    private const string Seed =
        "INSERT INTO dw.strength_config (methodology_version, reference_year) VALUES ('1.0', 2026); " +
        "INSERT INTO dw.dim_decision_outcome (outcome_code, outcome_label, counts_in_metric) VALUES " +
        "('Granted', 'Procedente', true), ('Denied', 'Improcedente', true); " +
        "INSERT INTO dw.dim_movement (movement_code, movement_name, outcome_sk, code_verified, polarity_reference) " +
        "SELECT m.code, m.name, o.outcome_sk, true, 'pretensao_autor' FROM (VALUES " +
        "(219, 'Procedência', 'Granted'), " +
        "(220, 'Improcedência', 'Denied')) AS m(code, name, outcome) " +
        "JOIN dw.dim_decision_outcome o ON o.outcome_code = m.outcome; " +
        "INSERT INTO dw.dim_court (court_code, court_name, state_uf) VALUES ('TJSP', 'Tribunal de Justiça de São Paulo', 'SP'); " +
        "INSERT INTO dw.dim_case_class (class_name, claimant_type) VALUES ('Ação de Cobrança', 'autor_particular'); " +
        "INSERT INTO dw.dim_date (date_sk, full_date, year, quarter, month, month_name, day) " +
        "SELECT y * 10000 + 615, make_date(y, 6, 15), y, 2, 6, 'Junho', 15 FROM generate_series(2020, 2026) y; " +
        "INSERT INTO dw.dim_theme (theme_name, theme_key, subject_area) VALUES " +
        "('Juros abusivos', 1, 'BANCARIO'), ('Cobrança indevida', 2, 'CONSUMIDOR'), ('Tema estável', 3, 'CIVIL'); " +
        "CREATE TEMP TABLE seed_case AS " +
        "SELECT format('T%s-%s-%s-%s', s.theme_key, s.year, s.movement_code, n) AS case_number, s.theme_key, s.subject_code, s.year, s.movement_code " +
        "FROM (VALUES " + Cases + ") s(theme_key, subject_code, year, movement_code, total) " +
        "CROSS JOIN LATERAL generate_series(1, s.total) n; " +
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

    public static async Task LoadAsync(NpgsqlDataSource dataSource)
    {
        await ExecuteAsync(dataSource, Seed);
        await RefreshAsync(dataSource);
    }

    public static async Task RefreshAsync(NpgsqlDataSource dataSource)
    {
        while (true)
        {
            var pending = await PendingViewsAsync(dataSource);
            var refreshed = 0;

            foreach (var view in pending)
            {
                try
                {
                    await ExecuteAsync(dataSource, $"REFRESH MATERIALIZED VIEW dw.{view}");
                    refreshed++;
                }
                catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.ObjectNotInPrerequisiteState)
                {
                }
            }

            if (refreshed == 0)
            {
                return;
            }
        }
    }

    private static async Task<List<string>> PendingViewsAsync(NpgsqlDataSource dataSource)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT matviewname FROM pg_matviews WHERE schemaname = 'dw' AND NOT ispopulated ORDER BY matviewname");
        await using var reader = await command.ExecuteReaderAsync();
        var views = new List<string>();

        while (await reader.ReadAsync())
        {
            views.Add(reader.GetString(0));
        }

        return views;
    }

    private static async Task ExecuteAsync(NpgsqlDataSource dataSource, string sql)
    {
        await using var command = dataSource.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }
}
