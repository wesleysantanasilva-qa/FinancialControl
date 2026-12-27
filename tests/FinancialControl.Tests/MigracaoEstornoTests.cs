using static FinancialControl.Tests.BancoDeMigracao;

namespace FinancialControl.Tests;

/// <summary>
/// Migration EstornoDeCompras (US10): o banco é criado na versão anterior (OrigemRecorrente), recebe uma compra
/// parcelada e passa pela migration. A compra existente fica não estornada, sem crédito e sem parcelas removidas; a
/// tabela de créditos começa vazia, com um crédito por compra e valor positivo. O Down apaga a tabela e as colunas.
/// Cada teste usa um banco descartável próprio e lê e grava só por SQL (<see cref="BancoDeMigracao"/>).
/// </summary>
public class MigracaoEstornoTests : IAsyncLifetime
{
    private const string VersaoAnterior = "20261226203552_OrigemRecorrente";
    private const string VersaoEstorno = "20261227122554_EstornoDeCompras";

    private static readonly Guid Alimentacao = new("0b6f4b3e-0001-4c3a-9a10-000000000004");
    private static readonly Guid Cartao = new("7c1d2e3f-0000-4000-8000-0000000000c1");
    private static readonly Guid Compra = new("7c1d2e3f-0000-4000-8000-0000000000a1");
    private const string Usuario = "usuario-migracao-estorno";

    private readonly BancoDeMigracao _banco = new();

    public Task InitializeAsync() => _banco.InitializeAsync();

    public Task DisposeAsync() => _banco.DisposeAsync();

    /// <summary>Compra de 300,00 em 3x no cartão (10, 17), gravada na versão anterior.</summary>
    private async Task InserirCompraAsync()
    {
        await _banco.InserirUsuarioAsync(Usuario);
        await _banco.ExecutarAsync($"""
            INSERT INTO "Cartoes" ("Id", "UsuarioId", "Nome", "NomeNormalizado", "DiaFechamento", "DiaVencimento", "Ativo")
            VALUES ('{Cartao}', '{Usuario}', 'Cartão A', 'CARTÃO A', 10, 17, TRUE);

            INSERT INTO "Compras" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "DataCompra", "CartaoId")
            VALUES ('{Compra}', '{Usuario}', 'Celular', '{Alimentacao}', 300.00, '2026-12-09', '{Cartao}');

            INSERT INTO "Parcelas" ("Id", "CompraId", "Numero", "Valor", "Vencimento", "Travada")
            VALUES (gen_random_uuid(), '{Compra}', 1, 100.00, '2026-12-17', FALSE),
                   (gen_random_uuid(), '{Compra}', 2, 100.00, '2027-01-17', FALSE),
                   (gen_random_uuid(), '{Compra}', 3, 100.00, '2027-02-17', FALSE);
            """);
    }

    private string InserirCredito(decimal valor, Guid? id = null) => $"""
        INSERT INTO "CreditosEstorno" ("Id", "UsuarioId", "CompraId", "DescricaoDaCompra", "CartaoId", "CategoriaId",
            "Valor", "EstornadaEm", "APartirDe")
        VALUES ('{id ?? Guid.NewGuid()}', '{Usuario}', '{Compra}', 'Celular', '{Cartao}', '{Alimentacao}',
            {valor.ToString(System.Globalization.CultureInfo.InvariantCulture)}, '2026-12-20', '2027-01-17');
        """;

    [Fact]
    public async Task Compra_existente_fica_nao_estornada_sem_credito_e_sem_parcelas_removidas()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirCompraAsync();

        await _banco.MigrarParaAsync(VersaoEstorno);

        Assert.Equal(Linhas([null, 0.00m, 0]), await _banco.ConsultarAsync(
            """SELECT "EstornadaEm", "CreditoGerado", "ParcelasRemovidas" FROM "Compras" """));
        Assert.Equal(3L, await _banco.EscalarAsync("""SELECT COUNT(*) FROM "Parcelas" """));
        Assert.True(await _banco.TabelaExisteAsync("CreditosEstorno"));
        Assert.Equal(0L, await _banco.EscalarAsync("""SELECT COUNT(*) FROM "CreditosEstorno" """));
    }

    [Fact]
    public async Task Migration_cria_as_colunas_da_compra_e_as_restricoes_do_credito()
    {
        await _banco.MigrarParaAsync(VersaoEstorno);

        Assert.Equal(("date", true), await _banco.ColunaAsync("Compras", "EstornadaEm"));
        Assert.Equal(("numeric", false), await _banco.ColunaAsync("Compras", "CreditoGerado"));
        Assert.Equal(("integer", false), await _banco.ColunaAsync("Compras", "ParcelasRemovidas"));
        Assert.Equal(("numeric", false), await _banco.ColunaAsync("CreditosEstorno", "Valor"));
        Assert.Equal(("date", false), await _banco.ColunaAsync("CreditosEstorno", "APartirDe"));
        Assert.True(await _banco.IndiceUnicoExisteAsync("CreditosEstorno", "CompraId"));
        Assert.True(await _banco.RestricaoExisteAsync("CreditosEstorno", "CK_CreditosEstorno_Valor"));
    }

    [Fact]
    public async Task Credito_de_valor_zero_e_recusado_pelo_banco()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirCompraAsync();
        await _banco.MigrarParaAsync(VersaoEstorno);

        Assert.Equal("23514", await _banco.ErroAoExecutarAsync(InserirCredito(0.00m)));
        await _banco.ExecutarAsync(InserirCredito(0.01m));
        Assert.Equal(1L, await _banco.EscalarAsync("""SELECT COUNT(*) FROM "CreditosEstorno" """));
    }

    [Fact]
    public async Task Segundo_credito_da_mesma_compra_e_recusado_pelo_indice_unico()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirCompraAsync();
        await _banco.MigrarParaAsync(VersaoEstorno);
        await _banco.ExecutarAsync(InserirCredito(100.00m));

        Assert.Equal("23505", await _banco.ErroAoExecutarAsync(InserirCredito(50.00m)));
    }

    [Fact]
    public async Task Down_apaga_a_tabela_de_creditos_e_as_colunas_e_mantem_a_compra()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirCompraAsync();
        await _banco.MigrarParaAsync(VersaoEstorno);
        await _banco.ExecutarAsync(InserirCredito(100.00m));

        await _banco.MigrarParaAsync(VersaoAnterior);

        Assert.False(await _banco.TabelaExisteAsync("CreditosEstorno"));
        Assert.False(await _banco.ColunaExisteAsync("Compras", "EstornadaEm"));
        Assert.False(await _banco.ColunaExisteAsync("Compras", "CreditoGerado"));
        Assert.False(await _banco.ColunaExisteAsync("Compras", "ParcelasRemovidas"));
        Assert.Equal(Linhas(["Celular", 300.00m]), await _banco.ConsultarAsync(
            """SELECT "Descricao", "Valor" FROM "Compras" """));
    }
}
