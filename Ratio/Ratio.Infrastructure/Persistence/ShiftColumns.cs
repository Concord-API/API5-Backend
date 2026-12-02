using Ratio.Application.Abstractions;

namespace Ratio.Infrastructure.Persistence;

internal static class ShiftColumns
{
    public const string Select = """
        sh.earlier_upheld AS ShiftEarlierUpheld, sh.earlier_judged AS ShiftEarlierJudged, sh.earlier_rate AS ShiftEarlierRate,
               sh.recent_upheld AS ShiftRecentUpheld, sh.recent_judged AS ShiftRecentJudged, sh.recent_rate AS ShiftRecentRate,
               sh.rate_difference AS ShiftRateDifference, sh.p_value AS ShiftPValue
        """;

    public const string Join = "LEFT JOIN dw.theme_shift sh ON sh.theme_sk = t.theme_sk";

    public static ThemeShift? Map(
        long? earlierUpheld,
        long? earlierJudged,
        decimal? earlierRate,
        long? recentUpheld,
        long? recentJudged,
        decimal? recentRate,
        decimal? rateDifference,
        decimal? pValue) =>
        rateDifference is null || pValue is null
            ? null
            : ThemeShift.Create(
                earlierUpheld ?? 0,
                earlierJudged ?? 0,
                earlierRate ?? 0,
                recentUpheld ?? 0,
                recentJudged ?? 0,
                recentRate ?? 0,
                rateDifference.Value,
                pValue.Value);
}
