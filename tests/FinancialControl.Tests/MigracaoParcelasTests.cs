using FinancialControl.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Testcontainers.PostgreSql;

namespace FinancialControl.Tests;

/// <summary>
/// Migration ParcelasDaCompra (US08): o banco é criado na versão anterior (AdicionaCompras), recebe compras e
/// passa pela migration. Cada compra deve virar 1 parcela com o mesmo valor e o mesmo vencimento.
/// Cada teste usa um banco descartável próprio.
/// </summary>
public class MigracaoParcelasTests : IAsyncLifetime
{
    private const string VersaoAnterior = "20261226133711_AdicionaCompras";
    private const string VersaoParcelas = "20261226143126_ParcelasDaCompra";

    private static readonly Guid Alimentacao = new("0b6f4b3e-0001-4c3a-9a10-000000000004");
    private static readonly Guid Cartao = new("7d4b0c3a-0000-4000-8000-000000000001");
    private static readonly Guid CompraNormal = new("7d4b0c3a-0000-4000-8000-0000000000a1");
    private static readonly Guid CompraAjustada = new("7d4b0c3a-0000-4000-8000-0000000000a2");
    private static readonly Guid CompraCentavos = new("7d4b0c3a-0000-4000-8000-0000000000a3");
    private const string Usuario = "usuario-migracao";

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

    private async Task<List<(Guid CompraId, int Numero, decimal Valor, DateOnly Vencimento, bool Travada)>> ParcelasAsync()
    {
        await using var conexao = new NpgsqlConnection(_db.GetConnectionString());
        await conexao.OpenAsync();
        await using var comando = new NpgsqlCommand(
            """SELECT "CompraId", "Numero", "Valor", "Vencimento", "Travada" FROM "Parcelas" ORDER BY "CompraId" """,
            conexao);
        await using var leitor = await comando.ExecuteReaderAsync();
        var parcelas = new List<(Guid, int, decimal, DateOnly, bool)>();
        while (await leitor.ReadAsync())
            parcelas.Add((leitor.GetGuid(0), leitor.GetInt32(1), leitor.GetDecimal(2),
                leitor.GetFieldValue<DateOnly>(3), leitor.GetBoolean(4)));
        return parcelas;
    }

    /// <summary>
    /// Três compras gravadas na versão anterior. Os vencimentos de propósito não batem com o cartão de hoje
    /// (10, 17): a migration deve copiar o que estava gravado, sem recalcular.
    /// </summary>
    private async Task InserirComprasDaVersaoAnteriorAsync()
    {
        await ExecutarAsync($"""
            INSERT INTO "AspNetUsers" ("Id", "UserName", "NormalizedUserName", "Email", "NormalizedEmail",
                "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount")
            VALUES ('{Usuario}', 'migracao@exemplo.com', 'MIGRACAO@EXEMPLO.COM', 'migracao@exemplo.com',
                'MIGRACAO@EXEMPLO.COM', TRUE, FALSE, FALSE, TRUE, 0);

            INSERT INTO "Cartoes" ("Id", "UsuarioId", "Nome", "NomeNormalizado", "DiaFechamento", "DiaVencimento", "Ativo")
            VALUES ('{Cartao}', '{Usuario}', 'Nubank', 'NUBANK', 10, 17, TRUE);

            INSERT INTO "Compras" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "DataCompra", "CartaoId",
                "VencimentoFatura", "MesFaturaAjustado")
            VALUES
                ('{CompraNormal}', '{Usuario}', 'Mercado', '{Alimentacao}', 250.00, '2026-12-09', '{Cartao}', '2026-12-17', NULL),
                ('{CompraAjustada}', '{Usuario}', 'Viagem', '{Alimentacao}', 1200.00, '2026-12-09', '{Cartao}', '2027-03-17', '2027-03'),
                ('{CompraCentavos}', '{Usuario}', 'Café', '{Alimentacao}', 0.01, '2026-11-30', '{Cartao}', '2026-12-05', NULL);
            """);
    }

    [Fact]
    public async Task Compras_existentes_viram_compras_de_1_parcela_com_o_mesmo_valor_e_vencimento()
    {
        await MigrarParaAsync(VersaoAnterior);
        await InserirComprasDaVersaoAnteriorAsync();

        await MigrarParaAsync(VersaoParcelas);

        Assert.Equal(
            [
                (CompraNormal, 1, 250.00m, new DateOnly(2026, 12, 17), false),
                (CompraAjustada, 1, 1200.00m, new DateOnly(2027, 3, 17), false),
                (CompraCentavos, 1, 0.01m, new DateOnly(2026, 12, 5), false),
            ],
            await ParcelasAsync());
    }

    [Fact]
    public async Task Depois_da_migration_as_compras_sao_lidas_pela_aplicacao_sem_mudar_nada()
    {
        await MigrarParaAsync(VersaoAnterior);
        await InserirComprasDaVersaoAnteriorAsync();
        await MigrarParaAsync(VersaoParcelas);

        await using var db = NovoContexto();
        // O modelo atual da aplicação só lê o banco na última versão (migrations seguintes adicionam colunas).
        await db.Database.MigrateAsync();
        var compras = await db.Compras.Include(c => c.Parcelas).OrderBy(c => c.Id).ToListAsync();

        Assert.Equal([CompraNormal, CompraAjustada, CompraCentavos], compras.Select(c => c.Id));
        Assert.Equal(["Mercado", "Viagem", "Café"], compras.Select(c => c.Descricao));
        Assert.Equal([250.00m, 1200.00m, 0.01m], compras.Select(c => c.Valor));
        Assert.Equal([1, 1, 1], compras.Select(c => c.QuantidadeParcelas));
        Assert.Equal([new DateOnly(2026, 12, 17), new DateOnly(2027, 3, 17), new DateOnly(2026, 12, 5)],
            compras.Select(c => c.VencimentoFatura));
        Assert.Equal(["", "2027-03", ""], compras.Select(c => c.MesFaturaAjustado?.ToString() ?? ""));
        Assert.Equal([new DateOnly(2026, 12, 9), new DateOnly(2026, 12, 9), new DateOnly(2026, 11, 30)],
            compras.Select(c => c.DataCompra));
    }

    [Fact]
    public async Task Migration_em_banco_sem_compras_nao_cria_parcelas()
    {
        await MigrarParaAsync(VersaoAnterior);

        await MigrarParaAsync(VersaoParcelas);

        Assert.Empty(await ParcelasAsync());
    }

    [Fact]
    public async Task Desfazer_a_migration_devolve_o_vencimento_da_1a_parcela_para_a_compra()
    {
        await MigrarParaAsync(VersaoAnterior);
        await InserirComprasDaVersaoAnteriorAsync();
        await MigrarParaAsync(VersaoParcelas);

        await MigrarParaAsync(VersaoAnterior);

        await using var conexao = new NpgsqlConnection(_db.GetConnectionString());
        await conexao.OpenAsync();
        await using var comando = new NpgsqlCommand(
            """SELECT "Id", "Valor", "VencimentoFatura" FROM "Compras" ORDER BY "Id" """, conexao);
        await using var leitor = await comando.ExecuteReaderAsync();
        var compras = new List<(Guid, decimal, DateOnly)>();
        while (await leitor.ReadAsync())
            compras.Add((leitor.GetGuid(0), leitor.GetDecimal(1), leitor.GetFieldValue<DateOnly>(2)));

        Assert.Equal(
            [
                (CompraNormal, 250.00m, new DateOnly(2026, 12, 17)),
                (CompraAjustada, 1200.00m, new DateOnly(2027, 3, 17)),
                (CompraCentavos, 0.01m, new DateOnly(2026, 12, 5)),
            ],
            compras);
    }
}
