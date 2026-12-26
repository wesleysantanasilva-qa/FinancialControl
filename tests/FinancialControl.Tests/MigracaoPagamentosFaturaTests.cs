using FinancialControl.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Testcontainers.PostgreSql;

namespace FinancialControl.Tests;

/// <summary>
/// Migration PagamentosFatura (US09): o banco é criado na versão anterior (ParcelasDaCompra), recebe uma compra
/// parcelada e passa pela migration. As parcelas não mudam; a tabela nova começa vazia e aceita um pagamento
/// por cartão e mês. O Down apaga a tabela e destrava as parcelas das faturas pagas.
/// Cada teste usa um banco descartável próprio.
/// </summary>
public class MigracaoPagamentosFaturaTests : IAsyncLifetime
{
    private const string VersaoAnterior = "20261226143126_ParcelasDaCompra";
    private const string VersaoPagamentos = "20261226153801_PagamentosFatura";

    private static readonly Guid Alimentacao = new("0b6f4b3e-0001-4c3a-9a10-000000000004");
    private static readonly Guid Cartao = new("8e5c1d4b-0000-4000-8000-000000000001");
    private static readonly Guid OutroCartao = new("8e5c1d4b-0000-4000-8000-000000000002");
    private static readonly Guid Compra = new("8e5c1d4b-0000-4000-8000-0000000000a1");
    private static readonly Guid CompraDoOutro = new("8e5c1d4b-0000-4000-8000-0000000000a2");
    private const string Usuario = "usuario-migracao-faturas";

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

    private async Task<List<object?[]>> ConsultarAsync(string sql)
    {
        await using var conexao = new NpgsqlConnection(_db.GetConnectionString());
        await conexao.OpenAsync();
        await using var comando = new NpgsqlCommand(sql, conexao);
        await using var leitor = await comando.ExecuteReaderAsync();
        var linhas = new List<object?[]>();
        while (await leitor.ReadAsync())
        {
            var linha = new object?[leitor.FieldCount];
            for (var i = 0; i < leitor.FieldCount; i++) linha[i] = leitor.IsDBNull(i) ? null : leitor.GetValue(i);
            linhas.Add(linha);
        }
        return linhas;
    }

    private async Task<bool> TabelaExisteAsync() =>
        (bool)(await ConsultarAsync("SELECT to_regclass('\"PagamentosFatura\"') IS NOT NULL"))[0][0]!;

    private Task<List<object?[]>> ParcelasAsync() => ConsultarAsync(
        """SELECT "CompraId", "Numero", "Valor", "Vencimento", "Travada" FROM "Parcelas" ORDER BY "CompraId", "Numero" """);

    /// <summary>
    /// Compra de 250,00 em 3x no cartão (10, 17), gravada na versão anterior, e uma de 40,00 à vista em outro
    /// cartão, também em dezembro.
    /// </summary>
    private async Task InserirCompraDaVersaoAnteriorAsync()
    {
        await ExecutarAsync($"""
            INSERT INTO "AspNetUsers" ("Id", "UserName", "NormalizedUserName", "Email", "NormalizedEmail",
                "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount")
            VALUES ('{Usuario}', 'faturas@exemplo.com', 'FATURAS@EXEMPLO.COM', 'faturas@exemplo.com',
                'FATURAS@EXEMPLO.COM', TRUE, FALSE, FALSE, TRUE, 0);

            INSERT INTO "Cartoes" ("Id", "UsuarioId", "Nome", "NomeNormalizado", "DiaFechamento", "DiaVencimento", "Ativo")
            VALUES ('{Cartao}', '{Usuario}', 'Cartão A', 'CARTÃO A', 10, 17, TRUE),
                   ('{OutroCartao}', '{Usuario}', 'Outro', 'OUTRO', 10, 17, TRUE);

            INSERT INTO "Compras" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "DataCompra", "CartaoId",
                "MesFaturaAjustado")
            VALUES ('{Compra}', '{Usuario}', 'Geladeira', '{Alimentacao}', 250.00, '2026-12-09', '{Cartao}', NULL),
                   ('{CompraDoOutro}', '{Usuario}', 'Livro', '{Alimentacao}', 40.00, '2026-12-09', '{OutroCartao}', NULL);

            INSERT INTO "Parcelas" ("Id", "CompraId", "Numero", "Valor", "Vencimento", "Travada")
            VALUES (gen_random_uuid(), '{Compra}', 1, 83.34, '2026-12-17', FALSE),
                   (gen_random_uuid(), '{Compra}', 2, 83.33, '2027-01-17', FALSE),
                   (gen_random_uuid(), '{Compra}', 3, 83.33, '2027-02-17', FALSE),
                   (gen_random_uuid(), '{CompraDoOutro}', 1, 40.00, '2026-12-17', FALSE);
            """);
    }

    /// <summary>Paga a fatura de dezembro do cartão como a aplicação faz: grava o pagamento e trava a parcela.</summary>
    private Task PagarDezembroAsync() => ExecutarAsync($"""
        INSERT INTO "PagamentosFatura" ("Id", "UsuarioId", "CartaoId", "MesFatura", "DataPagamento", "ValorPago")
        VALUES (gen_random_uuid(), '{Usuario}', '{Cartao}', '2026-12-01', '2026-12-26', 83.34);
        UPDATE "Parcelas" SET "Travada" = TRUE WHERE "CompraId" = '{Compra}' AND "Numero" = 1;
        UPDATE "Parcelas" SET "Travada" = TRUE WHERE "CompraId" = '{CompraDoOutro}';
        """);

    [Fact]
    public async Task Migration_cria_a_tabela_vazia_e_nao_muda_as_parcelas()
    {
        await MigrarParaAsync(VersaoAnterior);
        await InserirCompraDaVersaoAnteriorAsync();
        var antes = await ParcelasAsync();

        await MigrarParaAsync(VersaoPagamentos);

        Assert.True(await TabelaExisteAsync());
        Assert.Empty(await ConsultarAsync("""SELECT * FROM "PagamentosFatura" """));
        Assert.Equal(antes, await ParcelasAsync());
    }

    [Fact]
    public async Task Depois_da_migration_a_aplicacao_le_e_grava_pagamentos()
    {
        await MigrarParaAsync(VersaoAnterior);
        await InserirCompraDaVersaoAnteriorAsync();
        await MigrarParaAsync(VersaoPagamentos);
        await PagarDezembroAsync();

        await using var db = NovoContexto();
        var pagamento = await db.PagamentosFatura.SingleAsync();

        Assert.Equal((Cartao, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 26), 83.34m, Usuario),
            (pagamento.CartaoId, pagamento.MesFatura, pagamento.DataPagamento, pagamento.ValorPago, pagamento.UsuarioId));
        Assert.Equal("2026-12", pagamento.Mes.ToString());
    }

    [Fact]
    public async Task Segundo_pagamento_do_mesmo_cartao_e_mes_e_recusado_pelo_indice_unico()
    {
        await MigrarParaAsync(VersaoAnterior);
        await InserirCompraDaVersaoAnteriorAsync();
        await MigrarParaAsync(VersaoPagamentos);
        await PagarDezembroAsync();

        var erro = await Assert.ThrowsAsync<PostgresException>(() => ExecutarAsync($"""
            INSERT INTO "PagamentosFatura" ("Id", "UsuarioId", "CartaoId", "MesFatura", "DataPagamento", "ValorPago")
            VALUES (gen_random_uuid(), '{Usuario}', '{Cartao}', '2026-12-01', '2026-12-27', 83.34);
            """));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, erro.SqlState);
    }

    [Fact]
    public async Task Mes_da_fatura_precisa_ser_o_primeiro_dia_do_mes()
    {
        await MigrarParaAsync(VersaoAnterior);
        await InserirCompraDaVersaoAnteriorAsync();
        await MigrarParaAsync(VersaoPagamentos);

        var erro = await Assert.ThrowsAsync<PostgresException>(() => ExecutarAsync($"""
            INSERT INTO "PagamentosFatura" ("Id", "UsuarioId", "CartaoId", "MesFatura", "DataPagamento", "ValorPago")
            VALUES (gen_random_uuid(), '{Usuario}', '{Cartao}', '2026-12-17', '2026-12-26', 83.34);
            """));

        Assert.Equal(PostgresErrorCodes.CheckViolation, erro.SqlState);
    }

    [Fact]
    public async Task Desfazer_a_migration_apaga_a_tabela_e_destrava_so_as_parcelas_das_faturas_pagas()
    {
        await MigrarParaAsync(VersaoAnterior);
        await InserirCompraDaVersaoAnteriorAsync();
        await MigrarParaAsync(VersaoPagamentos);
        await PagarDezembroAsync();

        await MigrarParaAsync(VersaoAnterior);

        Assert.False(await TabelaExisteAsync());
        var parcelas = await ParcelasAsync();
        // A parcela 1 da Geladeira (fatura paga) é destravada. A do Livro estava travada sem pagamento
        // registrado (só possível mexendo no banco): o Down não a toca.
        Assert.Equal(
            [
                (Compra, 1, 83.34m, new DateOnly(2026, 12, 17), false),
                (Compra, 2, 83.33m, new DateOnly(2027, 1, 17), false),
                (Compra, 3, 83.33m, new DateOnly(2027, 2, 17), false),
                (CompraDoOutro, 1, 40.00m, new DateOnly(2026, 12, 17), true),
            ],
            parcelas.Select(p => ((Guid)p[0]!, (int)p[1]!, (decimal)p[2]!,
                p[3] is DateOnly d ? d : DateOnly.FromDateTime((DateTime)p[3]!), (bool)p[4]!)));
    }

    [Fact]
    public async Task Subir_de_novo_depois_do_down_funciona()
    {
        await MigrarParaAsync(VersaoAnterior);
        await MigrarParaAsync(VersaoPagamentos);
        await MigrarParaAsync(VersaoAnterior);

        await MigrarParaAsync(VersaoPagamentos);

        Assert.True(await TabelaExisteAsync());
    }
}
