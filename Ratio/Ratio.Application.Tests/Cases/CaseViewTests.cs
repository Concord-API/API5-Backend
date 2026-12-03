using Ratio.Application.Abstractions;
using Ratio.Application.Cases;

namespace Ratio.Application.Tests.Cases;

public class CaseViewTests
{
    private const string Number = "1000001-23.2024.8.26.0100";
    private const string SiteUrl = "https://esaj.tjsp.jus.br/cpopg/show.do?processo.codigo=1";
    private static readonly DateTimeOffset ExtractedAt = new(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);

    private static readonly CaseFields AllFields = new(
        "Procedimento Comum Cível",
        ["Planos de Saúde"],
        "5ª Vara Cível",
        "Maria Souza",
        new DateOnly(2024, 1, 10),
        new DateOnly(2025, 3, 5),
        "Procedente",
        "Arquivado");

    private static readonly IReadOnlyList<CaseMovement> Movements =
    [
        new(new DateOnly(2025, 3, 5), "Julgada procedente a ação"),
        new(new DateOnly(2024, 1, 10), "Distribuído livremente")
    ];

    private static CaseSiteRecord Found(string court = "TJSP", CaseFields? fields = null) =>
        new(Number, court, "Second", false, "found", fields ?? AllFields, Movements, SiteUrl, ExtractedAt);

    [Fact]
    public void Shows_every_published_field_and_the_movements_in_the_site_order()
    {
        var view = CaseView.From(Found());

        Assert.Equal(CaseAvailability.Available, view.Status);
        Assert.Equal(Number, view.CaseNumber);
        Assert.Equal("TJSP", view.Court);
        Assert.Equal("Second", view.CourtLevel);
        Assert.Equal(AllFields, view.Fields);
        Assert.Equal(Movements, view.Movements);
        Assert.Empty(view.MissingFields);
        Assert.Null(view.Message);
        Assert.Equal(new CaseSource("TJSP, consulta pública do e-SAJ", SiteUrl, ExtractedAt), view.Source);
    }

    [Fact]
    public void Flags_the_fields_the_site_does_not_publish_and_leaves_them_empty()
    {
        var fields = AllFields with { Subjects = [], Judge = null, DecisionResult = null };

        var view = CaseView.From(Found(fields: fields));

        Assert.Equal(CaseAvailability.Available, view.Status);
        Assert.Equal(fields, view.Fields);
        Assert.Equal(["subjects", "judge", "decisionResult"], view.MissingFields);
        Assert.Equal("O site do tribunal não publica estes campos para este processo.", view.Message);
    }

    [Fact]
    public void Exposes_nothing_of_a_case_sealed_in_the_sample()
    {
        var view = CaseView.From(Found() with { Sealed = true });

        AssertSealed(view);
    }

    [Fact]
    public void Exposes_nothing_of_a_case_the_site_shows_as_sealed()
    {
        var view = CaseView.From(Found() with { SiteStatus = "sealed", Fields = null, Movements = [] });

        AssertSealed(view);
    }

    [Theory]
    [InlineData("TJRJ", "Os dados deste processo não estão disponíveis no Ratio: a consulta pública do TJRJ só pode ser feita com captcha.")]
    [InlineData("TJMG", "Os dados deste processo não estão disponíveis no Ratio: a consulta pública do TJMG só pode ser feita com captcha.")]
    [InlineData("STJ", "Os dados deste processo não estão disponíveis no Ratio: a consulta processual do STJ bloqueia acesso automatizado.")]
    public void Returns_only_the_court_and_the_reason_for_a_court_without_a_source(string court, string message)
    {
        var view = CaseView.From(new CaseSiteRecord(Number, court, "Superior", false, null, null, [], null, null));

        Assert.Equal(new CaseDetail(null, court, null, CaseAvailability.SourceUnavailable, message, null, [], [], null), view with { Link = null });
        Assert.True(view.Link!.Direct);
    }

    [Fact]
    public void Says_when_the_site_did_not_find_the_case()
    {
        var view = CaseView.From(Found() with { SiteStatus = "not_found", Fields = null, Movements = [] });

        Assert.Equal(CaseAvailability.NotFoundOnSite, view.Status);
        Assert.Equal(Number, view.CaseNumber);
        Assert.Null(view.Fields);
        Assert.Equal("A consulta pública do TJSP não encontrou este processo.", view.Message);
        Assert.Equal(new CaseSource("TJSP, consulta pública do e-SAJ", SiteUrl, ExtractedAt), view.Source);
    }

    [Fact]
    public void Says_when_the_case_was_not_collected_yet()
    {
        var view = CaseView.From(new CaseSiteRecord(Number, "TJSP", "First", false, null, null, [], null, null));

        Assert.Equal(CaseAvailability.NotLoaded, view.Status);
        Assert.Equal(Number, view.CaseNumber);
        Assert.Equal("First", view.CourtLevel);
        Assert.Null(view.Fields);
        Assert.Null(view.Source);
        Assert.Equal("Os dados deste processo ainda não foram coletados do site do tribunal; eles entram na próxima carga.", view.Message);
    }

    private const string DataJudUrl = "https://api-publica.datajud.cnj.jus.br/api_publica_stj/_search";
    private static readonly DateTimeOffset DataJudExtractedAt = new(2026, 10, 25, 3, 4, 28, TimeSpan.Zero);

    private static readonly CaseDataJudRecord DataJud = new(
        new CaseFields(
            "Agravo em Recurso Especial",
            ["Atraso de vôo", "Indenização por Dano Moral"],
            "Quarta Turma",
            null,
            new DateOnly(2026, 6, 25),
            new DateOnly(2026, 10, 21),
            "Não-Provimento",
            null),
        [
            new(new DateOnly(2026, 10, 21), "Não-Provimento · Quarta Turma"),
            new(new DateOnly(2026, 6, 25), "Recebimento · Secretaria Judiciária")
        ],
        DataJudUrl,
        DataJudExtractedAt);

    [Theory]
    [InlineData("STJ")]
    [InlineData("TJRJ")]
    [InlineData("TJMG")]
    public void Shows_the_DataJud_data_of_a_court_without_a_site_source(string court)
    {
        var view = CaseView.From(new CaseSiteRecord(Number, court, "Superior", false, null, null, [], null, null), DataJud);

        Assert.Equal(CaseAvailability.Available, view.Status);
        Assert.Equal(Number, view.CaseNumber);
        Assert.Equal(court, view.Court);
        Assert.Equal(DataJud.Fields, view.Fields);
        Assert.Equal(DataJud.Movements, view.Movements);
        Assert.Equal(["judge", "situation"], view.MissingFields);
        Assert.Equal("O DataJud (CNJ) não publica estes campos para este processo.", view.Message);
        Assert.Equal(new CaseSource("DataJud (CNJ)", DataJudUrl, DataJudExtractedAt), view.Source);
    }

    [Fact]
    public void Shows_the_DataJud_data_while_the_site_has_not_been_collected()
    {
        var view = CaseView.From(new CaseSiteRecord(Number, "TJSP", "First", false, null, null, [], null, null), DataJud);

        Assert.Equal(CaseAvailability.Available, view.Status);
        Assert.Equal("DataJud (CNJ)", view.Source!.Name);
    }

    [Fact]
    public void Shows_the_DataJud_data_when_the_site_did_not_find_the_case()
    {
        var view = CaseView.From(Found() with { SiteStatus = "not_found", Fields = null, Movements = [] }, DataJud);

        Assert.Equal(CaseAvailability.Available, view.Status);
        Assert.Equal(DataJud.Fields, view.Fields);
    }

    [Fact]
    public void Prefers_the_court_site_over_the_DataJud()
    {
        var view = CaseView.From(Found(), DataJud);

        Assert.Equal(AllFields, view.Fields);
        Assert.Equal("TJSP, consulta pública do e-SAJ", view.Source!.Name);
    }

    [Fact]
    public void Exposes_nothing_of_a_sealed_case_even_with_DataJud_data()
    {
        AssertSealed(CaseView.From(Found() with { Sealed = true }, DataJud));
    }

    [Fact]
    public void Links_straight_to_the_case_on_the_court_site()
    {
        const string link = "https://esaj.tjsp.jus.br/cpopg/search.do?numeroDigitoAnoUnificado=1000001-23.2024";

        var view = CaseView.From(Found() with { OfficialLink = link, OfficialLinkType = "direto" });

        Assert.Equal(new CaseLink(link, true), view.Link);
    }

    [Fact]
    public void Links_straight_to_the_STJ_case_by_its_number()
    {
        var record = new CaseSiteRecord("1180991-08.2024.8.26.0100", "STJ", "Superior", false, null, null, [], null, null,
            "https://processo.stj.jus.br/processo/pesquisa/", "portal");

        Assert.Equal(
            new CaseLink("https://consulta-processo.web.stj.jus.br/resultados?nu=11809910820248260100", true),
            CaseView.From(record, DataJud).Link);
    }

    [Fact]
    public void Links_straight_to_the_TJRJ_case_by_its_number()
    {
        var record = new CaseSiteRecord("00287950620268190000", "TJRJ", "Second", false, null, null, [], null, null);

        Assert.Equal(
            new CaseLink(
                "https://www3.tjrj.jus.br/consultaprocessual/#/consultapublica?numProcessoCNJ=0028795-06.2026.8.19.0000",
                true),
            CaseView.From(record).Link);
    }

    [Fact]
    public void Links_to_the_TJMG_case_and_warns_about_its_verification_code()
    {
        var record = new CaseSiteRecord("1002704-34.2026.8.13.0514", "TJMG", "First", false, null, null, [], null, null);

        var link = CaseView.From(record).Link!;

        Assert.True(link.Direct);
        Assert.Contains("listaProcessos=10027043420268130514", link.Url);
        Assert.Contains("comrCodigo=514&", link.Url);
        Assert.Equal("O site do TJMG pede um código de verificação antes de mostrar o processo.", link.Notice);
    }

    [Fact]
    public void Sends_a_TJMG_PJe_case_to_the_PJe_search_since_it_has_no_direct_link()
    {
        var record = new CaseSiteRecord("5008020-04.2019.8.13.0223", "TJMG", "Second", false, null, null, [], null, null);

        var link = CaseView.From(record).Link!;

        Assert.False(link.Direct);
        Assert.Equal("https://pje-consulta-publica.tjmg.jus.br/pje/ConsultaPublica/listView.seam", link.Url);
        Assert.StartsWith("Processo do PJe do TJMG", link.Notice);
    }

    [Fact]
    public void Keeps_the_stored_link_of_a_court_it_cannot_build()
    {
        var record = new CaseSiteRecord(Number, "TRF1", "First", false, null, null, [], null, null, "https://portal.example/", "portal");

        Assert.Equal(new CaseLink("https://portal.example/", false), CaseView.From(record).Link);
    }

    [Fact]
    public void Gives_no_link_to_a_sealed_case()
    {
        var view = CaseView.From(Found() with { Sealed = true, OfficialLink = "https://esaj.tjsp.jus.br/", OfficialLinkType = "direto" });

        Assert.Null(view.Link);
    }

    private static void AssertSealed(CaseDetail view) =>
        Assert.Equal(
            new CaseDetail(null, null, null, CaseAvailability.Sealed, "Este processo está em sigilo; o Ratio não expõe nenhum dado dele.", null, [], [], null),
            view);
}
