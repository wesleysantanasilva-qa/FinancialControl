using Npgsql;
using static FinancialControl.Tests.BancoDeMigracao;

namespace FinancialControl.Tests;

/// <summary>
/// Migration PagamentosFatura (US09): o banco é criado na versão anterior (ParcelasDaCompra), recebe uma compra
/// parcelada e passa pela migration. As parcelas não mudam; a tabela nova começa vazia e aceita um pagamento
/// por cartão e mês. O Down apaga a tabela e destrava as parcelas das faturas pagas.
/// Cada teste usa um banco descartável próprio e lê e grava só por SQL (<see cref="BancoDeMigracao"/>).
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

    private readonly BancoDeMigracao _banco = new();

    public Task InitializeAsync() => _banco.InitializeAsync();

    public Task DisposeAsync() => _banco.DisposeAsync();

    private Task<List<object?[]>> ParcelasAsync() => _banco.ConsultarAsync("""
        SELECT "CompraId", "Numero", "Valor", "Vencimento"::text, "Travada" FROM "Parcelas" ORDER BY "CompraId", "Numero"
        """);

    /// <summary>
    /// Compra de 250,00 em 3x no cartão (10, 17), gravada na versão anterior, e uma de 40,00 à vista em outro
    /// cartão, também em dezembro.
    /// </summary>
    private async Task InserirCompraDaVersaoAnteriorAsync()
    {
        await _banco.InserirUsuarioAsync(Usuario);
        await _banco.ExecutarAsync($"""
            INSERT INTO "Cartoes" ("Id", "UsuarioId", "Nome", "NomeNormalizado", "DiaFechamento", "DiaVencimento", "Ativo")
            VALUES ('{Cartao}', '{Usuario}', 'Cartão A', 'CARTÃO A', 10, 17, TRUE),
                   ('{OutroCartao}', '{Usuario}', 'Outro', 'OUTRO', 10, 17, TRUE);

            INSERT INTO "Compras" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "DataCompra", "CartaoId")
            VALUES ('{Compra}', '{Usuario}', 'Geladeira', '{Alimentacao}', 250.00, '2026-12-09', '{Cartao}'),
                   ('{CompraDoOutro}', '{Usuario}', 'Livro', '{Alimentacao}', 40.00, '2026-12-09', '{OutroCartao}');

            INSERT INTO "Parcelas" ("Id", "CompraId", "Numero", "Valor", "Vencimento", "Travada")
            VALUES (gen_random_uuid(), '{Compra}', 1, 83.34, '2026-12-17', FALSE),
                   (gen_random_uuid(), '{Compra}', 2, 83.33, '2027-01-17', FALSE),
                   (gen_random_uuid(), '{Compra}', 3, 83.33, '2027-02-17', FALSE),
                   (gen_random_uuid(), '{CompraDoOutro}', 1, 40.00, '2026-12-17', FALSE);
            """);
    }

    /// <summary>Paga a fatura de dezembro do cartão como a aplicação faz: grava o pagamento e trava a parcela.</summary>
    private Task PagarDezembroAsync() => _banco.ExecutarAsync($"""
        INSERT INTO "PagamentosFatura" ("Id", "UsuarioId", "CartaoId", "MesFatura", "DataPagamento", "ValorPago")
        VALUES (gen_random_uuid(), '{Usuario}', '{Cartao}', '2026-12-01', '2026-12-26', 83.34);
        UPDATE "Parcelas" SET "Travada" = TRUE WHERE "CompraId" = '{Compra}' AND "Numero" = 1;
        UPDATE "Parcelas" SET "Travada" = TRUE WHERE "CompraId" = '{CompraDoOutro}';
        """);

    [Fact]
    public async Task Migration_cria_a_tabela_vazia_e_nao_muda_as_parcelas()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirCompraDaVersaoAnteriorAsync();
        var antes = await ParcelasAsync();

        await _banco.MigrarParaAsync(VersaoPagamentos);

        Assert.True(await _banco.TabelaExisteAsync("PagamentosFatura"));
        Assert.Equal(0L, await _banco.EscalarAsync("""SELECT COUNT(*) FROM "PagamentosFatura" """));
        Assert.Equal(antes, await ParcelasAsync());
    }

    [Fact]
    public async Task Migration_cria_o_indice_unico_por_cartao_e_mes_e_as_restricoes_do_mes_e_do_valor()
    {
        await _banco.MigrarParaAsync(VersaoPagamentos);

        Assert.True(await _banco.IndiceUnicoExisteAsync("PagamentosFatura", "CartaoId", "MesFatura"));
        Assert.True(await _banco.RestricaoExisteAsync("PagamentosFatura", "CK_PagamentosFatura_MesFatura"));
        Assert.True(await _banco.RestricaoExisteAsync("PagamentosFatura", "CK_PagamentosFatura_ValorPago"));
        Assert.Equal(("date", false), await _banco.ColunaAsync("PagamentosFatura", "MesFatura"));
        Assert.Equal(("numeric", false), await _banco.ColunaAsync("PagamentosFatura", "ValorPago"));
    }

    [Fact]
    public async Task Depois_da_migration_o_pagamento_gravado_fica_com_cartao_mes_data_e_valor()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirCompraDaVersaoAnteriorAsync();
        await _banco.MigrarParaAsync(VersaoPagamentos);
        await PagarDezembroAsync();

        Assert.Equal(
            Linhas([Cartao, "2026-12-01", "2026-12-26", 83.34m, Usuario]),
            await _banco.ConsultarAsync("""
                SELECT "CartaoId", "MesFatura"::text, "DataPagamento"::text, "ValorPago", "UsuarioId"
                FROM "PagamentosFatura"
                """));
    }

    [Fact]
    public async Task Segundo_pagamento_do_mesmo_cartao_e_mes_e_recusado_pelo_indice_unico()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirCompraDaVersaoAnteriorAsync();
        await _banco.MigrarParaAsync(VersaoPagamentos);
        await PagarDezembroAsync();

        Assert.Equal(PostgresErrorCodes.UniqueViolation, await _banco.ErroAoExecutarAsync($"""
            INSERT INTO "PagamentosFatura" ("Id", "UsuarioId", "CartaoId", "MesFatura", "DataPagamento", "ValorPago")
            VALUES (gen_random_uuid(), '{Usuario}', '{Cartao}', '2026-12-01', '2026-12-27', 83.34);
            """));
    }

    [Theory]
    [InlineData("2026-12-17", "83.34")] // mês da fatura fora do 1º dia
    [InlineData("2026-12-01", "0.00")]  // valor pago zero
    public async Task Mes_fora_do_primeiro_dia_ou_valor_zero_e_recusado_pelo_banco(string mesFatura, string valor)
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirCompraDaVersaoAnteriorAsync();
        await _banco.MigrarParaAsync(VersaoPagamentos);

        Assert.Equal(PostgresErrorCodes.CheckViolation, await _banco.ErroAoExecutarAsync($"""
            INSERT INTO "PagamentosFatura" ("Id", "UsuarioId", "CartaoId", "MesFatura", "DataPagamento", "ValorPago")
            VALUES (gen_random_uuid(), '{Usuario}', '{Cartao}', '{mesFatura}', '2026-12-26', {valor});
            """));
    }

    [Fact]
    public async Task Desfazer_a_migration_apaga_a_tabela_e_destrava_so_as_parcelas_das_faturas_pagas()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirCompraDaVersaoAnteriorAsync();
        await _banco.MigrarParaAsync(VersaoPagamentos);
        await PagarDezembroAsync();

        await _banco.MigrarParaAsync(VersaoAnterior);

        Assert.False(await _banco.TabelaExisteAsync("PagamentosFatura"));
        // A parcela 1 da Geladeira (fatura paga) é destravada. A do Livro estava travada sem pagamento
        // registrado (só possível mexendo no banco): o Down não a toca.
        Assert.Equal(
            Linhas(
                [Compra, 1, 83.34m, "2026-12-17", false],
                [Compra, 2, 83.33m, "2027-01-17", false],
                [Compra, 3, 83.33m, "2027-02-17", false],
                [CompraDoOutro, 1, 40.00m, "2026-12-17", true]),
            await ParcelasAsync());
    }

    [Fact]
    public async Task Subir_de_novo_depois_do_down_funciona()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await _banco.MigrarParaAsync(VersaoPagamentos);
        await _banco.MigrarParaAsync(VersaoAnterior);

        await _banco.MigrarParaAsync(VersaoPagamentos);

        Assert.True(await _banco.TabelaExisteAsync("PagamentosFatura"));
    }
}
