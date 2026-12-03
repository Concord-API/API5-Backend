using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Ratio.Application.Abstractions;
using Ratio.Infrastructure.Migrations;
using Ratio.Infrastructure.Persistence;

namespace Ratio.Infrastructure.Tests.Persistence;

public class CaseDetailReaderTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const string Collected = "10000012320248260100";
    private const string NotCollected = "10000036720248260100";
    private const string Sealed = "10000048920248260100";
    private const string RioCase = "00000011220248190001";
    private const string SiteUrl = "https://esaj.tjsp.jus.br/cpopg/show.do?processo.codigo=1";

    private const string WarehouseData =
        "INSERT INTO dw.dim_court (court_code, court_name, state_uf) VALUES " +
        "('TJSP', 'Tribunal de Justiça de São Paulo', 'SP'), ('TJRJ', 'Tribunal de Justiça do Rio de Janeiro', 'RJ'); " +
        "INSERT INTO dw.dim_case (case_number, case_number_formatted, court_sk, court_level, secrecy_level, source, extracted_at) " +
        "SELECT v.number, v.formatted, c.court_sk, v.level, v.secrecy, 'datajud', '2026-10-01T10:00:00Z' FROM (VALUES " +
        "('" + Collected + "', '1000001-23.2024.8.26.0100', 'TJSP', 'First', 0), " +
        "('" + NotCollected + "', '1000003-67.2024.8.26.0100', 'TJSP', 'First', 0), " +
        "('" + Sealed + "', '1000004-89.2024.8.26.0100', 'TJSP', 'First', 2), " +
        "('" + RioCase + "', '0000001-12.2024.8.19.0001', 'TJRJ', 'First', 0)) " +
        "AS v(number, formatted, court, level, secrecy) JOIN dw.dim_court c ON c.court_code = v.court; " +
        "INSERT INTO dw.case_site_detail (case_sk, status, case_class, subjects, judging_body, judge, filed_at, " +
        "decision_date, decision_result, situation, source, source_url, extracted_at) " +
        "SELECT case_sk, 'found', 'Procedimento Comum Cível', ARRAY['Planos de Saúde'], '5ª Vara Cível', NULL, " +
        "'2024-01-10', '2025-03-05', 'Procedente', 'Arquivado', 'esaj_tjsp_1', '" + SiteUrl + "', '2026-11-20T10:00:00Z' " +
        "FROM dw.dim_case WHERE case_number = '" + Collected + "'; " +
        "INSERT INTO dw.case_site_movement (case_sk, seq, moved_at, description) " +
        "SELECT case_sk, m.seq, m.moved_at, m.description FROM dw.dim_case CROSS JOIN (VALUES " +
        "(1, DATE '2025-03-05', 'Julgada procedente a ação'), (2, DATE '2024-01-10', 'Distribuído livremente')) " +
        "AS m(seq, moved_at, description) WHERE case_number = '" + Collected + "';";

    private NpgsqlDataSource _dataSource = null!;
    private CaseDetailReader _reader = null!;

    public async Task InitializeAsync()
    {
        var database = await postgres.CreateDatabaseAsync();
        await new DatabaseMigrator(database, NullLogger<DatabaseMigrator>.Instance).MigrateAsync(CancellationToken.None);
        _dataSource = NpgsqlDataSource.Create(database);
        _reader = new CaseDetailReader(_dataSource);
        await using var command = _dataSource.CreateCommand(WarehouseData);
        await command.ExecuteNonQueryAsync();
    }

    public Task DisposeAsync() => _dataSource.DisposeAsync().AsTask();

    [Fact]
    public async Task Reads_the_site_details_and_the_movements_in_the_site_order()
    {
        var detail = await _reader.GetAsync(Collected, CancellationToken.None);

        Assert.NotNull(detail);
        Assert.Equal(CaseAvailability.Available, detail.Status);
        Assert.Equal("1000001-23.2024.8.26.0100", detail.CaseNumber);
        Assert.Equal("TJSP", detail.Court);
        Assert.Equal("First", detail.CourtLevel);
        Assert.NotNull(detail.Fields);
        Assert.Equal("Procedimento Comum Cível", detail.Fields.CaseClass);
        Assert.Equal(["Planos de Saúde"], detail.Fields.Subjects);
        Assert.Equal("5ª Vara Cível", detail.Fields.JudgingBody);
        Assert.Null(detail.Fields.Judge);
        Assert.Equal(new DateOnly(2024, 1, 10), detail.Fields.FiledAt);
        Assert.Equal(new DateOnly(2025, 3, 5), detail.Fields.DecisionDate);
        Assert.Equal("Procedente", detail.Fields.DecisionResult);
        Assert.Equal("Arquivado", detail.Fields.Situation);
        Assert.Equal(["judge"], detail.MissingFields);
        Assert.Equal(
            [new CaseMovement(new DateOnly(2025, 3, 5), "Julgada procedente a ação"),
             new CaseMovement(new DateOnly(2024, 1, 10), "Distribuído livremente")],
            detail.Movements);
        Assert.Equal(
            new CaseSource("TJSP, consulta pública do e-SAJ", SiteUrl, new DateTimeOffset(2026, 11, 20, 10, 0, 0, TimeSpan.Zero)),
            detail.Source);
    }

    [Fact]
    public async Task Says_a_case_of_a_court_with_a_source_was_not_collected_yet()
    {
        var detail = await _reader.GetAsync(NotCollected, CancellationToken.None);

        Assert.Equal(CaseAvailability.NotLoaded, detail!.Status);
        Assert.Equal("1000003-67.2024.8.26.0100", detail.CaseNumber);
    }

    [Fact]
    public async Task Exposes_nothing_of_a_sealed_case()
    {
        var detail = await _reader.GetAsync(Sealed, CancellationToken.None);

        Assert.Equal(CaseAvailability.Sealed, detail!.Status);
        Assert.Null(detail.CaseNumber);
        Assert.Null(detail.Court);
    }

    [Fact]
    public async Task Returns_only_the_court_and_the_reason_for_a_court_without_a_source()
    {
        var detail = await _reader.GetAsync(RioCase, CancellationToken.None);

        Assert.Equal(CaseAvailability.SourceUnavailable, detail!.Status);
        Assert.Equal("TJRJ", detail.Court);
        Assert.Null(detail.CaseNumber);
    }

    private const string StjCase = "11809910820248260100";

    private const string DataJudData =
        "INSERT INTO dw.dim_court (court_code, court_name, state_uf) VALUES ('STJ', 'Superior Tribunal de Justiça', 'DF'); " +
        "INSERT INTO dw.dim_case_class (class_name) VALUES ('Agravo em Recurso Especial'); " +
        "INSERT INTO dw.dim_case (case_number, case_number_formatted, court_sk, case_class_sk, court_level, secrecy_level, filed_at, source, extracted_at, source_link, source_link_type) " +
        "SELECT '" + StjCase + "', '1180991-08.2024.8.26.0100', c.court_sk, cc.case_class_sk, 'Superior', 0, '2026-06-25', 'datajud', '2026-10-25T03:04:28Z', " +
        "'https://processo.stj.jus.br/processo/pesquisa/', 'portal' " +
        "FROM dw.dim_court c, dw.dim_case_class cc WHERE c.court_code = 'STJ'; " +
        "INSERT INTO dw.dim_subject (subject_name, subject_code) VALUES ('Indenização por Dano Moral', 7779), ('Atraso de vôo', 4829); " +
        "INSERT INTO dw.bridge_case_subject (case_sk, subject_sk) SELECT dc.case_sk, s.subject_sk FROM dw.dim_case dc, dw.dim_subject s WHERE dc.case_number = '" + StjCase + "'; " +
        "INSERT INTO dw.dim_judging_body (court_sk, body_name) SELECT court_sk, b.name FROM dw.dim_court, " +
        "(VALUES (convert_from(convert_to('SECRETARIA JUDICIÁRIA', 'UTF8'), 'LATIN1')), ('Quarta Turma')) AS b(name) WHERE court_code = 'STJ'; " +
        "INSERT INTO dw.dim_decision_outcome (outcome_code, outcome_label, counts_in_metric) VALUES ('Denied', 'Improcedente', true), ('Other', 'Outro', false); " +
        "INSERT INTO dw.dim_movement (movement_code, movement_name, outcome_sk, code_verified, polarity_reference) " +
        "SELECT 239, 'Não-Provimento', outcome_sk, true, 'pretensao_recorrente' FROM dw.dim_decision_outcome WHERE outcome_code = 'Denied'; " +
        "INSERT INTO dw.dim_movement (movement_code, movement_name, outcome_sk, code_verified) " +
        "SELECT v.code, v.name, outcome_sk, false FROM dw.dim_decision_outcome, (VALUES (132, 'Recebimento'), (26, 'Distribuição')) AS v(code, name) " +
        "WHERE outcome_code = 'Other'; " +
        "INSERT INTO dw.fact_case_event (case_sk, court_sk, judging_body_sk, movement_sk, occurred_at, source_url, extracted_at, natural_key) " +
        "SELECT dc.case_sk, dc.court_sk, jb.judging_body_sk, m.movement_sk, e.at, " +
        "'https://api-publica.datajud.cnj.jus.br/api_publica_stj/_search', '2026-10-25T03:04:28Z', 'stj:' || e.code " +
        "FROM (VALUES (132, TIMESTAMPTZ '2026-06-25T10:18:25Z', 'SECRETARIA'), (26, TIMESTAMPTZ '2026-07-06T12:45:08Z', 'Quarta'), " +
        "(239, TIMESTAMPTZ '2026-10-21T10:10:00Z', 'Quarta')) AS e(code, at, body) " +
        "JOIN dw.dim_movement m ON m.movement_code = e.code " +
        "JOIN dw.dim_judging_body jb ON jb.body_name LIKE e.body || '%' " +
        "CROSS JOIN dw.dim_case dc WHERE dc.case_number = '" + StjCase + "';";

    [Fact]
    public async Task Reads_the_DataJud_data_of_a_case_without_a_site_source()
    {
        await using (var command = _dataSource.CreateCommand(DataJudData))
        {
            await command.ExecuteNonQueryAsync();
        }

        var detail = await _reader.GetAsync(StjCase, CancellationToken.None);

        Assert.Equal(CaseAvailability.Available, detail!.Status);
        Assert.Equal("1180991-08.2024.8.26.0100", detail.CaseNumber);
        Assert.Equal("STJ", detail.Court);
        var fields = detail.Fields!;
        Assert.Equal("Agravo em Recurso Especial", fields.CaseClass);
        Assert.Equal(["Atraso de vôo", "Indenização por Dano Moral"], fields.Subjects);
        Assert.Equal("Quarta Turma", fields.JudgingBody);
        Assert.Null(fields.Judge);
        Assert.Equal(new DateOnly(2026, 6, 25), fields.FiledAt);
        Assert.Equal(new DateOnly(2026, 10, 21), fields.DecisionDate);
        Assert.Equal("Não-Provimento", fields.DecisionResult);
        Assert.Null(fields.Situation);
        Assert.Equal(["judge", "situation"], detail.MissingFields);
        Assert.Equal(
            [
                "Não-Provimento · Quarta Turma",
                "Distribuição · Quarta Turma",
                "Recebimento · SECRETARIA JUDICIÁRIA"
            ],
            detail.Movements.Select(movement => movement.Description));
        Assert.Equal(new DateOnly(2026, 10, 21), detail.Movements[0].Date);
        Assert.Equal("DataJud (CNJ)", detail.Source!.Name);
        Assert.Equal(new DateTimeOffset(2026, 10, 25, 3, 4, 28, TimeSpan.Zero), detail.Source.ExtractedAt);
        Assert.True(detail.Link!.Direct);
        Assert.Equal("https://consulta-processo.web.stj.jus.br/resultados?nu=11809910820248260100", detail.Link.Url);
    }

    [Fact]
    public async Task Returns_null_for_a_case_outside_the_sample()
    {
        Assert.Null(await _reader.GetAsync("99999999999999999999", CancellationToken.None));
    }
}
