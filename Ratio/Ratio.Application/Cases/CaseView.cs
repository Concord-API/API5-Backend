using Ratio.Application.Abstractions;

namespace Ratio.Application.Cases;

public static class CaseView
{
    private const string SealedMessage = "Este processo está em sigilo; o Ratio não expõe nenhum dado dele.";
    private const string MissingMessage = "O site do tribunal não publica estes campos para este processo.";
    private const string NotLoadedMessage =
        "Os dados deste processo ainda não foram coletados do site do tribunal; eles entram na próxima carga.";

    private static readonly Dictionary<string, string> SiteSources = new()
    {
        ["TJSP"] = "TJSP, consulta pública do e-SAJ"
    };

    private static readonly Dictionary<string, string> SourcelessReasons = new()
    {
        ["TJRJ"] = "a consulta pública do TJRJ só pode ser feita com captcha",
        ["TJMG"] = "a consulta pública do TJMG só pode ser feita com captcha",
        ["STJ"] = "a consulta processual do STJ bloqueia acesso automatizado"
    };

    private const string DataJudSourceName = "DataJud (CNJ)";
    private const string DataJudMissingMessage = "O DataJud (CNJ) não publica estes campos para este processo.";

    public static CaseDetail From(CaseSiteRecord record, CaseDataJudRecord? dataJud = null)
    {
        if (record.Sealed || record.SiteStatus == "sealed")
        {
            return new(null, null, null, CaseAvailability.Sealed, SealedMessage, null, [], [], null);
        }

        return Build(record, dataJud) with { Link = LinkOf(record) };
    }

    private static CaseLink? LinkOf(CaseSiteRecord record) =>
        OfficialLinks.For(record.Court, record.CaseNumber, record.OfficialLink, record.OfficialLinkType);

    private static CaseDetail Build(CaseSiteRecord record, CaseDataJudRecord? dataJud)
    {

        if (dataJud is not null && !FoundOnSite(record))
        {
            return FromDataJud(record, dataJud);
        }

        if (!SiteSources.TryGetValue(record.Court, out var sourceName))
        {
            return new(null, record.Court, null, CaseAvailability.SourceUnavailable, SourcelessMessage(record.Court), null, [], [], null);
        }

        if (record.SiteStatus is null || record.SourceUrl is null || record.ExtractedAt is null)
        {
            return new(record.CaseNumber, record.Court, record.CourtLevel, CaseAvailability.NotLoaded, NotLoadedMessage, null, [], [], null);
        }

        var source = new CaseSource(sourceName, record.SourceUrl, record.ExtractedAt.Value);

        if (record.SiteStatus != "found" || record.Fields is null)
        {
            return new(
                record.CaseNumber,
                record.Court,
                record.CourtLevel,
                CaseAvailability.NotFoundOnSite,
                $"A consulta pública do {record.Court} não encontrou este processo.",
                null,
                [],
                [],
                source);
        }

        var missing = MissingFields(record.Fields);

        return new(
            record.CaseNumber,
            record.Court,
            record.CourtLevel,
            CaseAvailability.Available,
            missing.Count == 0 ? null : MissingMessage,
            record.Fields,
            missing,
            record.Movements,
            source);
    }

    private static bool FoundOnSite(CaseSiteRecord record) =>
        SiteSources.ContainsKey(record.Court)
        && record.SiteStatus == "found"
        && record.Fields is not null
        && record.SourceUrl is not null
        && record.ExtractedAt is not null;

    private static CaseDetail FromDataJud(CaseSiteRecord record, CaseDataJudRecord dataJud)
    {
        var missing = MissingFields(dataJud.Fields);

        return new(
            record.CaseNumber,
            record.Court,
            record.CourtLevel,
            CaseAvailability.Available,
            missing.Count == 0 ? null : DataJudMissingMessage,
            dataJud.Fields,
            missing,
            dataJud.Movements,
            new CaseSource(DataJudSourceName, dataJud.SourceUrl, dataJud.ExtractedAt));
    }

    private static string SourcelessMessage(string court) =>
        "Os dados deste processo não estão disponíveis no Ratio: " +
        (SourcelessReasons.TryGetValue(court, out var reason)
            ? reason
            : $"o Ratio não tem fonte pública para os processos do {court}") + ".";

    private static IReadOnlyList<string> MissingFields(CaseFields fields)
    {
        List<string> missing = [];
        Add(missing, "caseClass", fields.CaseClass is null);
        Add(missing, "subjects", fields.Subjects.Count == 0);
        Add(missing, "judgingBody", fields.JudgingBody is null);
        Add(missing, "judge", fields.Judge is null);
        Add(missing, "filedAt", fields.FiledAt is null);
        Add(missing, "decisionDate", fields.DecisionDate is null);
        Add(missing, "decisionResult", fields.DecisionResult is null);
        Add(missing, "situation", fields.Situation is null);
        return missing;
    }

    private static void Add(List<string> missing, string field, bool isMissing)
    {
        if (isMissing)
        {
            missing.Add(field);
        }
    }
}
