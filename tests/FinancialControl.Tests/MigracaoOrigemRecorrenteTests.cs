using FinancialControl.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Testcontainers.PostgreSql;

namespace FinancialControl.Tests;

/// <summary>
/// Migration OrigemRecorrente (US12): despesas e compras ainda ligadas a uma recorrência ficam marcadas como
/// "veio de recorrência" (gasto fixo); as avulsas, não. O Down apaga a coluna sem perder lançamentos.
/// Cada teste usa um banco descartável próprio.
/// </summary>
public class MigracaoOrigemRecorrenteTests : IAsyncLifetime
{
    private const string VersaoAnterior = "20261226175559_ReceitasFixas";
    private const string VersaoOrigemRecorrente = "20261226203552_OrigemRecorrente";

    private static readonly Guid Moradia = new("0b6f4b3e-0001-4c3a-9a10-000000000003");
    private static readonly Guid Recorrencia = new("7a1c2e3d-0000-4000-8000-0000000000f1");
    private static readonly Guid RecorrenciaCompra = new("7a1c2e3d-0000-4000-8000-0000000000f2");
    private static readonly Guid Cartao = new("7a1c2e3d-0000-4000-8000-0000000000c1");
    private const string Usuario = "usuario-migracao-origem-recorrente";

    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:18").Build();

    public Task InitializeAsync() => _db.StartAsync();

    Task IAsyncLifetime.DisposeAsync() => _db.DisposeAsync().AsTask();

    private AppDbContext NovoContexto() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_db.GetConnectionString()).Options);

    private async Task MigrarParaAsync(string versao)
    {
        await using var db = NovoContexto();
        await db.GetService<IMigrator>().MigrateAsync(versao);
    }

    private async Task ExecutarAsync(string sql)
    {
        await using var conexao = new NpgsqlConnection(_db.GetConnectionString());
        await conexao.OpenAsync();
        await using var comando = new NpgsqlCommand(sql, conexao);
        await comando.ExecuteNonQueryAsync();
    }

    private async Task<List<(string Descricao, bool Fixo)>> OrigemAsync(string tabela)
    {
        await using var conexao = new NpgsqlConnection(_db.GetConnectionString());
        await conexao.OpenAsync();
        await using var comando = new NpgsqlCommand(
            $"""SELECT "Descricao", "VeioDeRecorrencia" FROM "{tabela}" ORDER BY "Descricao" """, conexao);
        await using var leitor = await comando.ExecuteReaderAsync();
        var linhas = new List<(string, bool)>();
        while (await leitor.ReadAsync()) linhas.Add((leitor.GetString(0), leitor.GetBoolean(1)));
        return linhas;
    }

    /// <summary>Versão anterior: despesa e compra ligadas a recorrências, e uma despesa e uma compra avulsas.</summary>
    private Task InserirDaVersaoAnteriorAsync() => ExecutarAsync($"""
        INSERT INTO "AspNetUsers" ("Id", "UserName", "NormalizedUserName", "Email", "NormalizedEmail",
            "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount")
        VALUES ('{Usuario}', 'origem@exemplo.com', 'ORIGEM@EXEMPLO.COM', 'origem@exemplo.com',
            'ORIGEM@EXEMPLO.COM', TRUE, FALSE, FALSE, TRUE, 0);

        INSERT INTO "Cartoes" ("Id", "UsuarioId", "Nome", "NomeNormalizado", "DiaFechamento", "DiaVencimento", "Ativo")
        VALUES ('{Cartao}', '{Usuario}', 'Cartão A', 'CARTÃO A', 25, 30, TRUE);

        INSERT INTO "Recorrencias" ("Id", "UsuarioId", "Tipo", "Descricao", "CategoriaId", "Valor", "RegraDoDia",
            "DiaDoMes", "ReferenciaDaReceita", "Inicio", "Fim", "CartaoId")
        VALUES ('{Recorrencia}', '{Usuario}', 1, 'Aluguel', '{Moradia}', 1200.00, 1, 5, 1, '2027-03-01', NULL, NULL),
               ('{RecorrenciaCompra}', '{Usuario}', 2, 'Assinatura', '{Moradia}', 30.00, 1, 5, 1, '2027-03-01', NULL,
                '{Cartao}');

        INSERT INTO "Despesas" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "Vencimento", "Status",
            "DataPagamento", "RecorrenciaId", "MesOcorrencia", "AjustadaManualmente")
        VALUES (gen_random_uuid(), '{Usuario}', 'Aluguel', '{Moradia}', 1200.00, '2027-03-05', 1, NULL,
                '{Recorrencia}', '2027-03', TRUE),
               (gen_random_uuid(), '{Usuario}', 'Reparo', '{Moradia}', 300.00, '2027-03-10', 1, NULL, NULL, NULL, FALSE);

        INSERT INTO "Compras" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "DataCompra", "CartaoId",
            "MesFaturaAjustado", "RecorrenciaId", "MesOcorrencia", "AjustadaManualmente")
        VALUES (gen_random_uuid(), '{Usuario}', 'Assinatura', '{Moradia}', 30.00, '2027-03-05', '{Cartao}', NULL,
                '{RecorrenciaCompra}', '2027-03', FALSE),
               (gen_random_uuid(), '{Usuario}', 'Supermercado', '{Moradia}', 700.00, '2027-03-05', '{Cartao}', NULL,
                NULL, NULL, FALSE);
        """);

    [Fact]
    public async Task Lancamentos_ligados_a_recorrencia_ficam_marcados_como_fixos_e_os_avulsos_nao()
    {
        await MigrarParaAsync(VersaoAnterior);
        await InserirDaVersaoAnteriorAsync();

        await MigrarParaAsync(VersaoOrigemRecorrente);

        Assert.Equal([("Aluguel", true), ("Reparo", false)], await OrigemAsync("Despesas"));
        Assert.Equal([("Assinatura", true), ("Supermercado", false)], await OrigemAsync("Compras"));
    }

    [Fact]
    public async Task Excluir_a_recorrencia_depois_da_migration_anula_o_vinculo_mas_mantem_a_origem()
    {
        await MigrarParaAsync(VersaoAnterior);
        await InserirDaVersaoAnteriorAsync();
        await MigrarParaAsync(VersaoOrigemRecorrente);

        await ExecutarAsync("""DELETE FROM "Recorrencias";""");

        await using var db = NovoContexto();
        var aluguel = await db.Despesas.SingleAsync(d => d.Descricao == "Aluguel");
        Assert.Null(aluguel.RecorrenciaId);
        Assert.True(aluguel.VeioDeRecorrencia);
        var assinatura = await db.Compras.SingleAsync(c => c.Descricao == "Assinatura");
        Assert.Null(assinatura.RecorrenciaId);
        Assert.True(assinatura.VeioDeRecorrencia);
    }

    [Fact]
    public async Task Down_apaga_a_coluna_sem_perder_lancamentos()
    {
        await MigrarParaAsync(VersaoAnterior);
        await InserirDaVersaoAnteriorAsync();
        await MigrarParaAsync(VersaoOrigemRecorrente);

        await MigrarParaAsync(VersaoAnterior);

        await using var conexao = new NpgsqlConnection(_db.GetConnectionString());
        await conexao.OpenAsync();
        await using var colunas = new NpgsqlCommand("""
            SELECT COUNT(*) FROM information_schema.columns WHERE column_name = 'VeioDeRecorrencia'
            """, conexao);
        Assert.Equal(0L, await colunas.ExecuteScalarAsync());
        await using var total = new NpgsqlCommand(
            """SELECT (SELECT COUNT(*) FROM "Despesas") + (SELECT COUNT(*) FROM "Compras")""", conexao);
        Assert.Equal(4L, await total.ExecuteScalarAsync());
    }
}
