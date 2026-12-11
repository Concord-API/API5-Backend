using Dapper;
using Microsoft.Extensions.Logging;
using Npgsql;
using Ratio.Application.Abstractions;

namespace Ratio.Infrastructure.Persistence;

public sealed class ThemeShiftReader(NpgsqlDataSource dataSource, ILogger<ThemeShiftReader> logger) : IThemeShiftReader
{
    private const string Sql = """
        SELECT t.theme_key AS ThemeKey, t.theme_name AS Name, t.subject_area AS SubjectArea,
               s.earlier_upheld AS EarlierUpheld, s.earlier_judged AS EarlierJudged, s.earlier_rate AS EarlierRate,
               s.recent_upheld AS RecentUpheld, s.recent_judged AS RecentJudged, s.recent_rate AS RecentRate,
               s.rate_difference AS RateDifference, s.p_value AS PValue
        FROM dw.theme_shift s
        JOIN dw.dim_theme t ON t.theme_sk = s.theme_sk
        ORDER BY abs(s.rate_difference) DESC, t.theme_name
        """;

    public async Task<IReadOnlyList<ShiftingTheme>> ListAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            var rows = await connection.QueryAsync<ShiftingThemeRow>(
                new CommandDefinition(Sql, cancellationToken: cancellationToken));

            return rows
                .Select(row => new ShiftingTheme(
                    row.ThemeKey,
                    row.Name,
                    row.SubjectArea,
                    ThemeShift.Create(
                        row.EarlierUpheld,
                        row.EarlierJudged,
                        row.EarlierRate,
                        row.RecentUpheld,
                        row.RecentJudged,
                        row.RecentRate,
                        row.RateDifference,
                        row.PValue)))
                .ToArray();
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.ObjectNotInPrerequisiteState)
        {
            logger.LogWarning(exception, "As views do DW não foram populadas: a carga ainda não foi aplicada neste banco.");
            return [];
        }
    }

    private sealed class ShiftingThemeRow
    {
        public long ThemeKey { get; init; }

        public string Name { get; init; } = "";

        public string? SubjectArea { get; init; }

        public long EarlierUpheld { get; init; }

        public long EarlierJudged { get; init; }

        public decimal EarlierRate { get; init; }

        public long RecentUpheld { get; init; }

        public long RecentJudged { get; init; }

        public decimal RecentRate { get; init; }

        public decimal RateDifference { get; init; }

        public decimal PValue { get; init; }
    }
}
