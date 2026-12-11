using Dapper;
using DbUp;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Ratio.Infrastructure.Migrations;
using System.Globalization;

namespace Ratio.Infrastructure.Tests.Migrations;

public sealed class IncrementalUpgradeTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string ScriptPrefix = "Ratio.Infrastructure.Migrations.Scripts.";

    [Fact]
    public async Task Applies_pending_migrations_and_preserves_existing_data()
    {
        var connectionString = await postgres.CreateDatabaseAsync();

        await ApplyMigrationsThroughAsync(connectionString, 27);

        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync();
            await connection.ExecuteAsync(
                "INSERT INTO dw.dim_theme (theme_name, subject_area, theme_key) VALUES (@Name, @Area, @Key)",
                new { Name = "Existing theme", Area = "CIVIL", Key = 900001L });
            await connection.ExecuteAsync(
                "INSERT INTO dw.dim_precedent (precedent_kind, precedent_number, thesis, status, source_url, extracted_at) " +
                "VALUES ('Tema', 952, 'O reajuste por faixa etária é válido.', 'Trânsito em Julgado', 'https://stj.jus.br', now())");
        }

        var appliedScripts = await new DatabaseMigrator(
            connectionString,
            NullLogger<DatabaseMigrator>.Instance).MigrateAsync(CancellationToken.None);

        Assert.Equal(
            [
                "Ratio.Infrastructure.Migrations.Scripts.V028__court_site_case.sql",
                "Ratio.Infrastructure.Migrations.Scripts.V029__theme_precedent_link.sql",
                "Ratio.Infrastructure.Migrations.Scripts.V030__keep_themes_with_every_search_term.sql",
                "Ratio.Infrastructure.Migrations.Scripts.V031__theme_shift.sql",
                "Ratio.Infrastructure.Migrations.Scripts.V032__keep_only_significant_theme_shifts.sql",
                "Ratio.Infrastructure.Migrations.Scripts.V033__guard_theme_shift_against_zero_judged.sql",
                "Ratio.Infrastructure.Migrations.Scripts.V034__related_repetitive_theme.sql",
                "Ratio.Infrastructure.Migrations.Scripts.V035__theme_precedent_split.sql"
            ],
            appliedScripts);

        await using var verification = new NpgsqlConnection(connectionString);
        await verification.OpenAsync();

        var preservedRows = await verification.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM dw.dim_theme WHERE theme_key = 900001");
        var journalRows = await verification.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM migrations.schema_versions WHERE scriptname IN ('Ratio.Infrastructure.Migrations.Scripts.V028__court_site_case.sql', 'Ratio.Infrastructure.Migrations.Scripts.V029__theme_precedent_link.sql')");
        var precedentRows = await verification.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM dw.dim_precedent WHERE precedent_kind = 'Tema' AND precedent_number = 952");
        var tableRows = await verification.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = 'dw' AND table_name IN ('case_site_detail', 'case_site_movement', 'bridge_theme_precedent')");

        Assert.Equal(1, preservedRows);
        Assert.Equal(2, journalRows);
        Assert.Equal(1, precedentRows);
        Assert.Equal(3, tableRows);
    }

    private static async Task ApplyMigrationsThroughAsync(string connectionString, int version)
    {
        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync();
            await connection.ExecuteAsync("CREATE SCHEMA IF NOT EXISTS migrations");
        }

        await Task.Run(() =>
        {
            var result = DeployChanges.To
                .PostgresqlDatabase(connectionString)
                .JournalToPostgresqlTable("migrations", "schema_versions")
                .WithScriptsEmbeddedInAssembly(
                    typeof(DatabaseMigrator).Assembly,
                    name => IsMigrationThroughVersion(name, version))
                .WithTransactionPerScript()
                .WithVariablesDisabled()
                .LogToNowhere()
                .Build()
                .PerformUpgrade();

            if (!result.Successful)
            {
                throw new InvalidOperationException(result.Error?.Message, result.Error);
            }
        });
    }

    private static bool IsMigrationThroughVersion(string name, int version)
    {
        if (!name.StartsWith(ScriptPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var fileName = name[ScriptPrefix.Length..];
        var migrationVersion = int.Parse(fileName.AsSpan(1, 3), CultureInfo.InvariantCulture);
        return migrationVersion <= version;
    }
}
