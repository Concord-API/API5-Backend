using System.Text;
using Dapper;
using Npgsql;
using Ratio.Application.Abstractions;
using Ratio.Application.Cases;

namespace Ratio.Infrastructure.Persistence;

public sealed class CaseDetailReader(NpgsqlDataSource dataSource) : ICaseDetailReader
{
    private const string CaseSql = """
        SELECT dc.case_sk AS CaseSk, COALESCE(dc.case_number_formatted, dc.case_number) AS CaseNumber,
               c.court_code AS Court, dc.court_level AS CourtLevel, dc.secrecy_level > 0 AS Sealed, d.status AS SiteStatus,
               d.case_class AS CaseClass, d.subjects AS Subjects, d.judging_body AS JudgingBody, d.judge AS Judge,
               d.filed_at AS FiledAt, d.decision_date AS DecisionDate, d.decision_result AS DecisionResult,
               d.situation AS Situation, d.source_url AS SourceUrl, d.extracted_at AS ExtractedAt,
               dc.source_link AS OfficialLink, dc.source_link_type AS OfficialLinkType
        FROM dw.dim_case dc
        JOIN dw.dim_court c ON c.court_sk = dc.court_sk
        LEFT JOIN dw.case_site_detail d ON d.case_sk = dc.case_sk
        WHERE dc.case_number = @digits
        """;

    private const string MovementsSql = """
        SELECT moved_at AS Date, description AS Description
        FROM dw.case_site_movement
        WHERE case_sk = @caseSk
        ORDER BY seq
        """;

    private const string DataJudCaseSql = """
        SELECT cc.class_name AS CaseClass, dc.filed_at AS FiledAt, dc.extracted_at AS ExtractedAt,
               ARRAY(SELECT s.subject_name FROM dw.bridge_case_subject b
                     JOIN dw.dim_subject s ON s.subject_sk = b.subject_sk
                     WHERE b.case_sk = dc.case_sk ORDER BY s.subject_name) AS Subjects
        FROM dw.dim_case dc
        LEFT JOIN dw.dim_case_class cc ON cc.case_class_sk = dc.case_class_sk
        WHERE dc.case_sk = @caseSk
        """;

    private const string DataJudEventsSql = """
        SELECT COALESCE(d.full_date, f.occurred_at::date) AS Date, m.movement_name AS Movement,
               m.code_verified AS Decision, jb.body_name AS JudgingBody, f.source_url AS SourceUrl
        FROM dw.fact_case_event f
        JOIN dw.dim_movement m ON m.movement_sk = f.movement_sk
        LEFT JOIN dw.dim_judging_body jb ON jb.judging_body_sk = f.judging_body_sk
        LEFT JOIN dw.dim_date d ON d.date_sk = f.date_sk
        WHERE f.case_sk = @caseSk
        ORDER BY f.occurred_at DESC, f.event_sk DESC
        """;

    public async Task<CaseDetail?> GetAsync(string caseNumberDigits, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var row = await connection.QuerySingleOrDefaultAsync<CaseRow>(
            new CommandDefinition(CaseSql, new { digits = caseNumberDigits }, cancellationToken: cancellationToken));

        if (row is null)
        {
            return null;
        }

        var sealedCase = row.Sealed || row.SiteStatus == "sealed";
        IReadOnlyList<CaseMovement> movements = [];

        if (!sealedCase && row.SiteStatus == "found")
        {
            movements = (await connection.QueryAsync<MovementRow>(
                    new CommandDefinition(MovementsSql, new { caseSk = row.CaseSk }, cancellationToken: cancellationToken)))
                .Select(movement => new CaseMovement(DateOnly.FromDateTime(movement.Date), movement.Description))
                .ToArray();
        }

        var dataJud = sealedCase ? null : await DataJudAsync(connection, row.CaseSk, cancellationToken);

        return CaseView.From(new CaseSiteRecord(
            row.CaseNumber,
            row.Court,
            row.CourtLevel,
            sealedCase,
            row.SiteStatus,
            row.SiteStatus == "found" ? Fields(row) : null,
            movements,
            row.SourceUrl,
            row.ExtractedAt is null ? null : new DateTimeOffset(DateTime.SpecifyKind(row.ExtractedAt.Value, DateTimeKind.Utc)),
            row.OfficialLink,
            row.OfficialLinkType),
            dataJud);
    }

    private static async Task<CaseDataJudRecord?> DataJudAsync(
        NpgsqlConnection connection, long caseSk, CancellationToken cancellationToken)
    {
        var events = (await connection.QueryAsync<EventRow>(
            new CommandDefinition(DataJudEventsSql, new { caseSk }, cancellationToken: cancellationToken))).ToArray();

        if (events.Length == 0)
        {
            return null;
        }

        var dataJudCase = await connection.QuerySingleAsync<DataJudCaseRow>(
            new CommandDefinition(DataJudCaseSql, new { caseSk }, cancellationToken: cancellationToken));
        var decision = events.FirstOrDefault(row => row.Decision);
        var fields = new CaseFields(
            Repair(dataJudCase.CaseClass),
            dataJudCase.Subjects.Select(subject => Repair(subject)!).ToArray(),
            Repair(events.Select(row => row.JudgingBody).FirstOrDefault(body => body is not null)),
            null,
            Date(dataJudCase.FiledAt),
            decision is null ? null : DateOnly.FromDateTime(decision.Date),
            Repair(decision?.Movement),
            null);
        var movements = events
            .Select(row => new CaseMovement(DateOnly.FromDateTime(row.Date), Describe(row)))
            .ToArray();

        return new CaseDataJudRecord(
            fields,
            movements,
            events[0].SourceUrl,
            new DateTimeOffset(DateTime.SpecifyKind(dataJudCase.ExtractedAt, DateTimeKind.Utc)));
    }

    private static string Describe(EventRow row)
    {
        var movement = Repair(row.Movement)!;
        return row.JudgingBody is null ? movement : $"{movement} · {Repair(row.JudgingBody)}";
    }

    internal static string? Repair(string? text)
    {
        if (text is null || (text.IndexOf('Ã') < 0 && text.IndexOf('Â') < 0) || text.Any(c => c > '\u00FF'))
        {
            return text;
        }

        try
        {
            return new UTF8Encoding(false, true).GetString(Encoding.Latin1.GetBytes(text));
        }
        catch (DecoderFallbackException)
        {
            return text;
        }
    }

    private static CaseFields Fields(CaseRow row) => new(
        row.CaseClass,
        row.Subjects ?? [],
        row.JudgingBody,
        row.Judge,
        Date(row.FiledAt),
        Date(row.DecisionDate),
        row.DecisionResult,
        row.Situation);

    private static DateOnly? Date(DateTime? value) => value is null ? null : DateOnly.FromDateTime(value.Value);

    private sealed class CaseRow
    {
        public long CaseSk { get; init; }

        public string CaseNumber { get; init; } = "";

        public string Court { get; init; } = "";

        public string CourtLevel { get; init; } = "";

        public bool Sealed { get; init; }

        public string? SiteStatus { get; init; }

        public string? CaseClass { get; init; }

        public string[]? Subjects { get; init; }

        public string? JudgingBody { get; init; }

        public string? Judge { get; init; }

        public DateTime? FiledAt { get; init; }

        public DateTime? DecisionDate { get; init; }

        public string? DecisionResult { get; init; }

        public string? Situation { get; init; }

        public string? SourceUrl { get; init; }

        public DateTime? ExtractedAt { get; init; }

        public string? OfficialLink { get; init; }

        public string? OfficialLinkType { get; init; }
    }

    private sealed record MovementRow(DateTime Date, string Description);

    private sealed class DataJudCaseRow
    {
        public string? CaseClass { get; init; }

        public DateTime? FiledAt { get; init; }

        public DateTime ExtractedAt { get; init; }

        public string[] Subjects { get; init; } = [];
    }

    private sealed class EventRow
    {
        public DateTime Date { get; init; }

        public string Movement { get; init; } = "";

        public bool Decision { get; init; }

        public string? JudgingBody { get; init; }

        public string SourceUrl { get; init; } = "";
    }
}
