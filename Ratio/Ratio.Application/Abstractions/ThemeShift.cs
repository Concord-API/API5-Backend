namespace Ratio.Application.Abstractions;

public sealed record ShiftWindow(int StartYear, int EndYear, long Upheld, long Judged, decimal Rate);

public sealed record ThemeShift(
    ShiftWindow Earlier,
    ShiftWindow Recent,
    string Direction,
    decimal RateDifference,
    decimal PValue)
{
    public const int EarlierStartYear = 2021;
    public const int EarlierEndYear = 2024;
    public const int RecentStartYear = 2025;
    public const int RecentEndYear = 2026;

    public static ThemeShift Create(
        long earlierUpheld,
        long earlierJudged,
        decimal earlierRate,
        long recentUpheld,
        long recentJudged,
        decimal recentRate,
        decimal rateDifference,
        decimal pValue) =>
        new(
            new ShiftWindow(EarlierStartYear, EarlierEndYear, earlierUpheld, earlierJudged, earlierRate),
            new ShiftWindow(RecentStartYear, RecentEndYear, recentUpheld, recentJudged, recentRate),
            rateDifference > 0 ? "alta" : "queda",
            rateDifference,
            pValue);
}

public sealed record ShiftingTheme(long ThemeKey, string Name, string? SubjectArea, ThemeShift Shift);
