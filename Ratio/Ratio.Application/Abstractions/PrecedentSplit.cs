namespace Ratio.Application.Abstractions;

public sealed record SplitSide(long Upheld, long Judged, decimal? Rate);

public sealed record SplitPrecedent(string Kind, int Number, string Thesis, DateOnly JudgedAt, string Link);

public sealed record PrecedentSplit(
    SplitPrecedent Precedent,
    string LinkMethod,
    double Similarity,
    double SimilarityThreshold,
    int MinJudged,
    SplitSide Before,
    SplitSide After,
    PrecedentSource Source)
{
    public bool HasBothSides() => Before.Rate is not null && After.Rate is not null;
}
