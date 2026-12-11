using System.Text.Json;
using Dapper;
using Microsoft.Extensions.Logging;
using Npgsql;
using Ratio.Application.Abstractions;

namespace Ratio.Infrastructure.Persistence;

public sealed class ThemeDetailReader(NpgsqlDataSource dataSource, ILogger<ThemeDetailReader> logger) : IThemeDetailReader
{
    private const string Sql = """
        SELECT t.theme_key AS ThemeKey, t.theme_name AS Name, t.subject_area AS SubjectArea,
               ts.score AS StrengthScore, ts.level AS Level, s.case_count AS CaseCount,
               ts.judged AS JudgedCount, s.court_count AS CourtCount,
               s.period_start_year AS PeriodStartYear, s.period_end_year AS PeriodEndYear,
               ts.last_decision_date AS LastDecisionDate, n.lead::text AS Lead, n.body::text AS Body,
               n.text_origin AS TextOrigin, n.methodology_version AS MethodologyVersion,
               n.generated_at AS GeneratedAt, cfg.min_judged_for_grade AS MinJudgedForGrade
        FROM dw.dim_theme t
        LEFT JOIN dw.theme_summary s ON s.theme_sk = t.theme_sk
        LEFT JOIN dw.theme_strength ts ON ts.theme_sk = t.theme_sk
        LEFT JOIN dw.theme_narrative n ON n.theme_sk = t.theme_sk
        LEFT JOIN dw.strength_config cfg ON cfg.id = 1
        WHERE t.theme_key = @themeKey
        """;

    private const string BreakdownSql = """
        SELECT CASE d.polarity_reference
                   WHEN 'pretensao_autor' THEN s.claim_polarity_label
                   ELSE 'acolhimento da pretensão de quem recorreu'
               END AS PolarityLabel,
               d.judged_count AS Judged, d.upheld_count AS Upheld,
               d.partially_upheld_count AS PartiallyUpheld, d.rejected_count AS Rejected,
               cfg.min_judged_for_percentage AS MinJudgedForPercentage, d.polarity_reference AS Polarity
        FROM dw.theme_outcome_distribution d
        JOIN dw.dim_theme t ON t.theme_sk = d.theme_sk
        JOIN dw.theme_summary s ON s.theme_sk = d.theme_sk
        LEFT JOIN dw.strength_config cfg ON cfg.id = 1
        WHERE t.theme_key = @themeKey
        ORDER BY d.polarity_reference
        """;

    private const string AppealInstanceSql = """
        SELECT 'acolhimento da pretensão de quem recorreu' AS PolarityLabel,
               a.judged_count AS Judged, a.upheld_count AS Upheld,
               a.partially_upheld_count AS PartiallyUpheld, a.rejected_count AS Rejected,
               cfg.min_judged_for_percentage AS MinJudgedForPercentage, a.instance AS Polarity
        FROM dw.theme_appeal_by_instance a
        JOIN dw.dim_theme t ON t.theme_sk = a.theme_sk
        LEFT JOIN dw.strength_config cfg ON cfg.id = 1
        WHERE t.theme_key = @themeKey
        ORDER BY CASE a.instance WHEN 'state' THEN 0 ELSE 1 END
        """;

    private const string CourtAlignmentSql = """
        SELECT c.court_code AS CourtCode,
               CASE WHEN c.court_code IN ('STJ', 'STF') THEN tbc.appeal_upheld_count + tbc.appeal_rejected_count
                    ELSE tbc.claim_upheld_count + tbc.claim_rejected_count END AS N,
               CASE WHEN c.court_code IN ('STJ', 'STF') THEN tbc.appeal_upheld_count
                    ELSE tbc.claim_upheld_count END AS Upheld,
               CASE WHEN c.court_code IN ('STJ', 'STF')
                    THEN 'provimento do recurso (pretensão do recorrente)'
                    ELSE s.claim_polarity_label END AS PolarityLabel,
               cfg.min_judged_for_percentage AS MinJudgedForPercentage
        FROM dw.theme_by_court tbc
        JOIN dw.dim_theme t ON t.theme_sk = tbc.theme_sk
        JOIN dw.dim_court c ON c.court_code = tbc.court_code
        JOIN dw.theme_summary s ON s.theme_sk = tbc.theme_sk
        LEFT JOIN dw.strength_config cfg ON cfg.id = 1
        WHERE t.theme_key = @themeKey
        ORDER BY c.court_code
        """;

    private const string CourtActivitySql = """
        SELECT a.court_code AS CourtCode, a.decision_count AS Decisions, a.last_decision_date AS LastDecisionDate
        FROM dw.theme_court_activity a
        JOIN dw.dim_theme t ON t.theme_sk = a.theme_sk
        WHERE t.theme_key = @themeKey
        """;

    private const string YearlyAlignmentSql = """
        SELECT y.year AS Year,
               y.claim_upheld_count + y.claim_rejected_count AS N,
               y.claim_upheld_count AS Upheld,
               s.claim_polarity_label AS PolarityLabel,
               cfg.min_judged_for_percentage AS MinJudgedForPercentage
        FROM dw.theme_by_year y
        JOIN dw.dim_theme t ON t.theme_sk = y.theme_sk
        JOIN dw.theme_summary s ON s.theme_sk = y.theme_sk
        LEFT JOIN dw.strength_config cfg ON cfg.id = 1
        WHERE t.theme_key = @themeKey
        ORDER BY y.year
        """;

    private const string PrecedentSplitSql = """
        SELECT p.precedent_kind AS Kind, p.precedent_number AS Number, p.thesis AS Thesis,
               s.judged_at AS JudgedAt, p.source_url AS Link, p.extracted_at AS ExtractedAt,
               s.link_method AS LinkMethod,
               round(s.similarity::numeric, 4)::double precision AS Similarity,
               round(s.similarity_threshold::numeric, 4)::double precision AS SimilarityThreshold,
               cfg.min_judged_for_precedent_split AS MinJudged,
               s.before_upheld AS BeforeUpheld, s.before_judged AS BeforeJudged, s.before_rate AS BeforeRate,
               s.after_upheld AS AfterUpheld, s.after_judged AS AfterJudged, s.after_rate AS AfterRate
        FROM dw.theme_precedent_split s
        JOIN dw.dim_theme t ON t.theme_sk = s.theme_sk
        JOIN dw.dim_precedent p ON p.precedent_sk = s.precedent_sk
        CROSS JOIN dw.strength_config cfg
        WHERE t.theme_key = @themeKey
        """;

    public async Task<ThemeDetail?> GetThemeAsync(long themeKey, CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            var row = await connection.QuerySingleOrDefaultAsync<ThemeDetailRow>(
                new CommandDefinition(Sql, new { themeKey }, cancellationToken: cancellationToken));

            if (row is null)
            {
                return null;
            }

            var breakdown = await connection.QueryAsync<BreakdownRow>(
                new CommandDefinition(BreakdownSql, new { themeKey }, cancellationToken: cancellationToken));

            IReadOnlyList<CourtAlignmentRow> courtAlignments;
            try
            {
                courtAlignments = (await connection.QueryAsync<CourtAlignmentRow>(
                    new CommandDefinition(CourtAlignmentSql, new { themeKey }, cancellationToken: cancellationToken)))
                    .AsList();
            }
            catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.ObjectNotInPrerequisiteState)
            {
                courtAlignments = [];
            }

            var activity = await ReadCourtActivityAsync(connection, themeKey, cancellationToken);
            var yearlyAlignments = await ReadYearlyAlignmentsAsync(connection, themeKey, cancellationToken);
            var shift = await ReadShiftAsync(connection, themeKey, cancellationToken);
            var precedentSplit = await ReadPrecedentSplitAsync(connection, themeKey, cancellationToken);

            return Map(row) with
            {
                OutcomeBreakdown = await SplitAppealsAsync(connection, themeKey, breakdown.AsList(), cancellationToken),
                CourtAlignments = courtAlignments.Select(alignment => WithActivity(MapCourtAlignment(alignment), activity)).ToArray(),
                YearlyAlignments = yearlyAlignments.Select(MapYearlyAlignment).ToArray(),
                YearlyTrend = MapYearlyTrend(yearlyAlignments),
                Shift = shift,
                PrecedentSplit = precedentSplit
            };
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.ObjectNotInPrerequisiteState)
        {
            logger.LogWarning(exception, "As views do DW não foram populadas: a carga ainda não foi aplicada neste banco.");
            return null;
        }
    }

    private static ThemeDetail Map(ThemeDetailRow row) =>
        new(
            row.ThemeKey,
            row.Name,
            row.SubjectArea,
            row.StrengthScore,
            row.MinJudgedForGrade is not null && row.JudgedCount >= row.MinJudgedForGrade ? row.Level : null,
            row.CaseCount ?? 0,
            row.JudgedCount ?? 0,
            row.CourtCount ?? 0,
            row.PeriodStartYear,
            row.PeriodEndYear,
            ToDateOnly(row.LastDecisionDate),
            MapNarrative(row));

    private static ThemeNarrative? MapNarrative(ThemeDetailRow row) =>
        row.Lead is null
            ? null
            : new ThemeNarrative(
                JsonSerializer.Deserialize<JsonElement[]>(row.Lead) ?? [],
                JsonSerializer.Deserialize<JsonElement[]>(row.Body!) ?? [],
                row.TextOrigin!,
                row.MethodologyVersion!,
                DateOnly.FromDateTime(row.GeneratedAt!.Value));

    private static async Task<IReadOnlyList<OutcomeBreakdown>> SplitAppealsAsync(
        NpgsqlConnection connection, long themeKey, List<BreakdownRow> rows, CancellationToken cancellationToken)
    {
        var families = rows.Select(MapBreakdown).ToList();
        var appealIndex = rows.FindIndex(row => row.Polarity == "pretensao_recorrente");

        if (appealIndex < 0)
        {
            return families;
        }

        try
        {
            var instances = (await connection.QueryAsync<BreakdownRow>(
                new CommandDefinition(AppealInstanceSql, new { themeKey }, cancellationToken: cancellationToken))).AsList();

            if (instances.Count == 0)
            {
                return families;
            }

            families.RemoveAt(appealIndex);
            families.InsertRange(
                appealIndex,
                instances.Select(row => MapBreakdown(row) with { Instance = row.Polarity }));
            return families;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.ObjectNotInPrerequisiteState)
        {
            return families;
        }
    }

    private static OutcomeBreakdown MapBreakdown(BreakdownRow row)
    {
        var meetsFloor = row.MinJudgedForPercentage is not null && row.Judged >= row.MinJudgedForPercentage;

        OutcomeCategory Category(string outcome, long count) =>
            new(outcome, count, meetsFloor ? Math.Round((decimal)count / row.Judged, 4) : null);

        return new OutcomeBreakdown(
            row.PolarityLabel,
            row.Judged,
            [
                Category("Procedente", row.Upheld),
                Category("Parcialmente procedente", row.PartiallyUpheld),
                Category("Improcedente", row.Rejected)
            ]);
    }

    private static async Task<Dictionary<string, CourtActivityRow>> ReadCourtActivityAsync(
        NpgsqlConnection connection, long themeKey, CancellationToken cancellationToken)
    {
        try
        {
            var rows = await connection.QueryAsync<CourtActivityRow>(
                new CommandDefinition(CourtActivitySql, new { themeKey }, cancellationToken: cancellationToken));

            return rows.ToDictionary(row => row.CourtCode);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.ObjectNotInPrerequisiteState)
        {
            return [];
        }
    }

    private static CourtAlignment WithActivity(CourtAlignment alignment, Dictionary<string, CourtActivityRow> activity) =>
        activity.TryGetValue(alignment.CourtCode, out var row)
            ? alignment with { Decisions = row.Decisions, LastDecisionDate = ToDateOnly(row.LastDecisionDate) }
            : alignment;

    private static CourtAlignment MapCourtAlignment(CourtAlignmentRow row) =>
        new(
            row.CourtCode,
            row.N,
            row.MinJudgedForPercentage is not null && row.N >= row.MinJudgedForPercentage
                ? Math.Round((decimal)row.Upheld / row.N, 4)
                : null,
            row.PolarityLabel);

    private static YearlyAlignment MapYearlyAlignment(YearlyAlignmentRow row) =>
        new(
            row.Year,
            row.N,
            row.MinJudgedForPercentage is not null && row.N >= row.MinJudgedForPercentage
                ? Math.Round((decimal)row.Upheld / row.N, 4)
                : null,
            row.PolarityLabel);

    private static YearlyTrend? MapYearlyTrend(IReadOnlyList<YearlyAlignmentRow> rows)
    {
        if (rows.Count < 2)
        {
            return null;
        }

        var first = MapYearlyAlignment(rows[0]);
        var last = MapYearlyAlignment(rows[^1]);

        return first.Percentage is null || last.Percentage is null
            ? null
            : new YearlyTrend(first.Percentage.Value, last.Percentage.Value, first.PolarityLabel);
    }

    private static async Task<IReadOnlyList<YearlyAlignmentRow>> ReadYearlyAlignmentsAsync(
        NpgsqlConnection connection, long themeKey, CancellationToken cancellationToken)
    {
        try
        {
            return (await connection.QueryAsync<YearlyAlignmentRow>(
                new CommandDefinition(YearlyAlignmentSql, new { themeKey }, cancellationToken: cancellationToken)))
                .AsList();
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.ObjectNotInPrerequisiteState)
        {
            return [];
        }
    }

    private static async Task<ThemeShift?> ReadShiftAsync(
        NpgsqlConnection connection, long themeKey, CancellationToken cancellationToken)
    {
        try
        {
            var row = await connection.QuerySingleOrDefaultAsync<ShiftColumns.Row>(
                new CommandDefinition(ShiftColumns.ByThemeKey, new { themeKey }, cancellationToken: cancellationToken));
            return row?.Shift;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.ObjectNotInPrerequisiteState)
        {
            return null;
        }
    }

    private static async Task<PrecedentSplit?> ReadPrecedentSplitAsync(
        NpgsqlConnection connection, long themeKey, CancellationToken cancellationToken)
    {
        try
        {
            var row = await connection.QuerySingleOrDefaultAsync<PrecedentSplitRow>(
                new CommandDefinition(PrecedentSplitSql, new { themeKey }, cancellationToken: cancellationToken));

            return row is null
                ? null
                : new PrecedentSplit(
                    new SplitPrecedent(row.Kind, row.Number, row.Thesis, DateOnly.FromDateTime(row.JudgedAt), row.Link),
                    row.LinkMethod,
                    row.Similarity,
                    row.SimilarityThreshold,
                    row.MinJudged,
                    new SplitSide(row.BeforeUpheld, row.BeforeJudged, row.BeforeRate),
                    new SplitSide(row.AfterUpheld, row.AfterJudged, row.AfterRate),
                    new PrecedentSource(
                        PrecedentReader.SourceName,
                        PrecedentReader.SourceUrl,
                        new DateTimeOffset(DateTime.SpecifyKind(row.ExtractedAt, DateTimeKind.Utc))));
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.ObjectNotInPrerequisiteState)
        {
            return null;
        }
    }

    private static DateOnly? ToDateOnly(DateTime? value) =>
        value is null ? null : DateOnly.FromDateTime(value.Value);

    private sealed record ThemeDetailRow(
        long ThemeKey,
        string Name,
        string? SubjectArea,
        int? StrengthScore,
        string? Level,
        long? CaseCount,
        long? JudgedCount,
        long? CourtCount,
        short? PeriodStartYear,
        short? PeriodEndYear,
        DateTime? LastDecisionDate,
        string? Lead,
        string? Body,
        string? TextOrigin,
        string? MethodologyVersion,
        DateTime? GeneratedAt,
        short? MinJudgedForGrade);

    private sealed record BreakdownRow(
        string PolarityLabel,
        long Judged,
        long Upheld,
        long PartiallyUpheld,
        long Rejected,
        short? MinJudgedForPercentage,
        string Polarity);

    private sealed record CourtActivityRow(string CourtCode, long Decisions, DateTime? LastDecisionDate);

    private sealed record YearlyAlignmentRow(
        short Year,
        long N,
        long Upheld,
        string PolarityLabel,
        short? MinJudgedForPercentage);

    private sealed record CourtAlignmentRow(
        string CourtCode,
        long N,
        long Upheld,
        string PolarityLabel,
        short? MinJudgedForPercentage);

    private sealed class PrecedentSplitRow
    {
        public string Kind { get; init; } = "";

        public int Number { get; init; }

        public string Thesis { get; init; } = "";

        public DateTime JudgedAt { get; init; }

        public string Link { get; init; } = "";

        public DateTime ExtractedAt { get; init; }

        public string LinkMethod { get; init; } = "";

        public double Similarity { get; init; }

        public double SimilarityThreshold { get; init; }

        public int MinJudged { get; init; }

        public long BeforeUpheld { get; init; }

        public long BeforeJudged { get; init; }

        public decimal? BeforeRate { get; init; }

        public long AfterUpheld { get; init; }

        public long AfterJudged { get; init; }

        public decimal? AfterRate { get; init; }
    }
}
