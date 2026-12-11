using System.Globalization;
using Ratio.Application.Abstractions;

namespace Ratio.Application.Unavailable;

public static class UnavailableBlocks
{
    private static readonly CultureInfo Portuguese = CultureInfo.GetCultureInfo("pt-BR");

    public static IReadOnlyList<UnavailableBlock> Sourceless { get; } =
    [
        new("caseLawCitation", UnavailableReason.SourceUnavailable,
            "A citação de acórdão depende do inteiro teor da decisão, e os tribunais do escopo bloqueiam a coleta desse texto."),
        new("citedDecisions", UnavailableReason.SourceUnavailable,
            "As decisões citadas dependem do inteiro teor, que os tribunais do escopo não liberam para coleta."),
        new("amountAwarded", UnavailableReason.SourceUnavailable,
            "O valor fixado não é campo estruturado no DataJud; ele só existe no inteiro teor da decisão."),
        new("reporterJudge", UnavailableReason.SourceUnavailable,
            "O DataJud não publica o relator.")
    ];

    public static IReadOnlyList<UnavailableBlock> SampleColumns { get; } =
    [
        .. Sourceless.Where(item => item.Block == "reporterJudge"),
        .. Sourceless.Where(item => item.Block == "amountAwarded")
    ];

    public static IReadOnlyList<UnavailableBlock> ForTheme(long judgedCount, bool hasSummary) =>
        hasSummary ? Sourceless : [.. Sourceless, Summary(judgedCount)];

    public static UnavailableBlock Summary(long judgedCount) =>
        judgedCount == 0
            ? new("summary", UnavailableReason.NotApplicable,
                "Este tema não tem decisões julgadas, então não há entendimento para descrever.")
            : new("summary", UnavailableReason.NotLoaded,
                "O texto deste tema ainda não foi gerado; ele sai na próxima carga.");

    public static UnavailableBlock RelatedDoctrine() =>
        new("relatedDoctrine", UnavailableReason.NotApplicable,
            "Não há doutrina relacionada a este tema acima do limiar de similaridade declarado.");

    public static UnavailableBlock ThemeShifts() =>
        new("themeShifts", UnavailableReason.NotApplicable,
            "Nenhum tema mudou de forma significativa entre 2021–2024 e 2025–2026.");

    public static UnavailableBlock PrecedentSplit(PrecedentSplit? split) =>
        split is null
            ? new("precedentSplit", UnavailableReason.NotApplicable,
                "Este tema não tem Tema repetitivo do STJ julgado com similaridade acima do limiar declarado.")
            : new("precedentSplit", UnavailableReason.NotApplicable,
                string.Format(
                    Portuguese,
                    "Há {0:N0} processos julgados antes de {1:dd/MM/yyyy} e {2:N0} depois; cada lado precisa de pelo menos {3:N0} para a comparação.",
                    split.Before.Judged,
                    split.Precedent.JudgedAt,
                    split.After.Judged,
                    split.MinJudged));
}
