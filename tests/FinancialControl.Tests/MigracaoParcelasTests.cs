using Npgsql;
using static FinancialControl.Tests.BancoDeMigracao;

namespace FinancialControl.Tests;

/// <summary>
/// Migration ParcelasDaCompra (US08): o banco é criado na versão anterior (AdicionaCompras), recebe compras e
/// passa pela migration. Cada compra deve virar 1 parcela com o mesmo valor e o mesmo vencimento.
/// Cada teste usa um banco descartável próprio e lê e grava só por SQL (<see cref="BancoDeMigracao"/>).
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

    private readonly BancoDeMigracao _banco = new();

    public Task InitializeAsync() => _banco.InitializeAsync();

    public Task DisposeAsync() => _banco.DisposeAsync();

    private Task<List<object?[]>> ParcelasAsync() => _banco.ConsultarAsync("""
        SELECT "CompraId", "Numero", "Valor", "Vencimento"::text, "Travada" FROM "Parcelas" ORDER BY "CompraId"
        """);

    /// <summary>
    /// Três compras gravadas na versão anterior. Os vencimentos de propósito não batem com o cartão de hoje
    /// (10, 17): a migration deve copiar o que estava gravado, sem recalcular.
    /// </summary>
    private async Task InserirComprasDaVersaoAnteriorAsync()
    {
        await _banco.InserirUsuarioAsync(Usuario);
        await _banco.ExecutarAsync($"""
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
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirComprasDaVersaoAnteriorAsync();

        await _banco.MigrarParaAsync(VersaoParcelas);

        Assert.Equal(
            Linhas(
                [CompraNormal, 1, 250.00m, "2026-12-17", false],
                [CompraAjustada, 1, 1200.00m, "2027-03-17", false],
                [CompraCentavos, 1, 0.01m, "2026-12-05", false]),
            await ParcelasAsync());
    }

    [Fact]
    public async Task Depois_da_migration_as_compras_mantem_os_dados_e_o_vencimento_sai_da_compra()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirComprasDaVersaoAnteriorAsync();

        await _banco.MigrarParaAsync(VersaoParcelas);

        Assert.False(await _banco.ColunaExisteAsync("Compras", "VencimentoFatura"));
        Assert.Equal(
            Linhas(
                [CompraNormal, "Mercado", 250.00m, "2026-12-09", null, 1L],
                [CompraAjustada, "Viagem", 1200.00m, "2026-12-09", "2027-03", 1L],
                [CompraCentavos, "Café", 0.01m, "2026-11-30", null, 1L]),
            await _banco.ConsultarAsync("""
                SELECT c."Id", c."Descricao", c."Valor", c."DataCompra"::text, c."MesFaturaAjustado",
                    (SELECT COUNT(*) FROM "Parcelas" p WHERE p."CompraId" = c."Id")
                FROM "Compras" c ORDER BY c."Id"
                """));
    }

    [Fact]
    public async Task Migration_em_banco_sem_compras_nao_cria_parcelas()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);

        await _banco.MigrarParaAsync(VersaoParcelas);

        Assert.Empty(await ParcelasAsync());
    }

    [Fact]
    public async Task Migration_cria_o_indice_unico_por_compra_e_numero_da_parcela()
    {
        await _banco.MigrarParaAsync(VersaoParcelas);

        Assert.True(await _banco.IndiceUnicoExisteAsync("Parcelas", "CompraId", "Numero"));
        Assert.True(await _banco.RestricaoExisteAsync("Parcelas", "CK_Parcelas_Numero"));
        Assert.True(await _banco.RestricaoExisteAsync("Parcelas", "CK_Parcelas_Valor"));
    }

    [Theory]
    [InlineData(2, "10.00", PostgresErrorCodes.UniqueViolation)] // número repetido (a compra já tem a parcela 2)
    [InlineData(0, "10.00", PostgresErrorCodes.CheckViolation)]
    [InlineData(49, "10.00", PostgresErrorCodes.CheckViolation)]
    [InlineData(3, "0.00", PostgresErrorCodes.CheckViolation)]
    public async Task Parcela_repetida_fora_de_1_a_48_ou_sem_valor_e_recusada_pelo_banco(int numero, string valor,
        string erroEsperado)
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirComprasDaVersaoAnteriorAsync();
        await _banco.MigrarParaAsync(VersaoParcelas);
        await _banco.ExecutarAsync($"""
            INSERT INTO "Parcelas" ("Id", "CompraId", "Numero", "Valor", "Vencimento", "Travada")
            VALUES (gen_random_uuid(), '{CompraNormal}', 2, 10.00, '2027-01-17', FALSE);
            """);

        Assert.Equal(erroEsperado, await _banco.ErroAoExecutarAsync($"""
            INSERT INTO "Parcelas" ("Id", "CompraId", "Numero", "Valor", "Vencimento", "Travada")
            VALUES (gen_random_uuid(), '{CompraNormal}', {numero}, {valor}, '2027-02-17', FALSE);
            """));
    }

    [Fact]
    public async Task Desfazer_a_migration_devolve_o_vencimento_da_1a_parcela_para_a_compra()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirComprasDaVersaoAnteriorAsync();
        await _banco.MigrarParaAsync(VersaoParcelas);

        await _banco.MigrarParaAsync(VersaoAnterior);

        Assert.False(await _banco.TabelaExisteAsync("Parcelas"));
        Assert.Equal(
            Linhas(
                [CompraNormal, 250.00m, "2026-12-17"],
                [CompraAjustada, 1200.00m, "2027-03-17"],
                [CompraCentavos, 0.01m, "2026-12-05"]),
            await _banco.ConsultarAsync(
                """SELECT "Id", "Valor", "VencimentoFatura"::text FROM "Compras" ORDER BY "Id" """));
    }
}
