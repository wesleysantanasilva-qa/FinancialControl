using Npgsql;
using static FinancialControl.Tests.BancoDeMigracao;

namespace FinancialControl.Tests;

/// <summary>
/// Migration Recorrencias (US11 parte 1): o banco é criado na versão anterior (PagamentosFatura), recebe uma
/// despesa e uma compra e passa pela migration. Os lançamentos existentes ficam avulsos (sem recorrência, não
/// ajustados); a tabela nova começa vazia; o índice único impede duas ocorrências no mesmo mês; excluir a
/// recorrência anula o vínculo das ocorrências. O Down apaga a tabela e as colunas novas sem perder lançamentos.
/// Cada teste usa um banco descartável próprio e lê e grava só por SQL (<see cref="BancoDeMigracao"/>).
/// </summary>
public class MigracaoRecorrenciasTests : IAsyncLifetime
{
    private const string VersaoAnterior = "20261226153801_PagamentosFatura";
    private const string VersaoRecorrencias = "20261226164052_Recorrencias";

    private static readonly Guid Moradia = new("0b6f4b3e-0001-4c3a-9a10-000000000003");
    private static readonly Guid Cartao = new("9e5c1d4b-0000-4000-8000-000000000001");
    private static readonly Guid Despesa = new("9e5c1d4b-0000-4000-8000-0000000000d1");
    private static readonly Guid Compra = new("9e5c1d4b-0000-4000-8000-0000000000c1");
    private static readonly Guid Recorrencia = new("9e5c1d4b-0000-4000-8000-0000000000e1");
    private const string Usuario = "usuario-migracao-recorrencias";

    private readonly BancoDeMigracao _banco = new();

    public Task InitializeAsync() => _banco.InitializeAsync();

    public Task DisposeAsync() => _banco.DisposeAsync();

    private Task<List<object?[]>> LancamentosAsync() => _banco.ConsultarAsync("""
        SELECT 'D', "Id", "Descricao", "Valor" FROM "Despesas"
        UNION ALL SELECT 'C', "Id", "Descricao", "Valor" FROM "Compras"
        ORDER BY 1, 2
        """);

    /// <summary>Despesa de 1500,00 e compra de 40,00 (cartão 10/17) gravadas na versão anterior.</summary>
    private async Task InserirDaVersaoAnteriorAsync()
    {
        await _banco.InserirUsuarioAsync(Usuario);
        await _banco.ExecutarAsync($"""
            INSERT INTO "Cartoes" ("Id", "UsuarioId", "Nome", "NomeNormalizado", "DiaFechamento", "DiaVencimento", "Ativo")
            VALUES ('{Cartao}', '{Usuario}', 'Cartão A', 'CARTÃO A', 10, 17, TRUE);

            INSERT INTO "Despesas" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "Vencimento", "Status")
            VALUES ('{Despesa}', '{Usuario}', 'Aluguel', '{Moradia}', 1500.00, '2026-12-10', 1);

            INSERT INTO "Compras" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "DataCompra", "CartaoId")
            VALUES ('{Compra}', '{Usuario}', 'Livro', '{Moradia}', 40.00, '2026-12-09', '{Cartao}');

            INSERT INTO "Parcelas" ("Id", "CompraId", "Numero", "Valor", "Vencimento", "Travada")
            VALUES (gen_random_uuid(), '{Compra}', 1, 40.00, '2026-12-17', FALSE);
            """);
    }

    /// <summary>Recorrência de despesa (dia 10, desde 10/01/2027) com a ocorrência de janeiro.</summary>
    private Task InserirRecorrenciaAsync() => _banco.ExecutarAsync($"""
        INSERT INTO "Recorrencias" ("Id", "UsuarioId", "Tipo", "Descricao", "CategoriaId", "Valor", "DiaDoMes",
            "Inicio", "Fim")
        VALUES ('{Recorrencia}', '{Usuario}', 1, 'Internet', '{Moradia}', 100.00, 10, '2027-01-10', NULL);

        INSERT INTO "Despesas" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "Vencimento", "Status",
            "RecorrenciaId", "MesOcorrencia", "AjustadaManualmente")
        VALUES (gen_random_uuid(), '{Usuario}', 'Internet', '{Moradia}', 100.00, '2027-01-10', 1,
            '{Recorrencia}', '2027-01', FALSE);
        """);

    [Fact]
    public async Task Migration_cria_a_tabela_vazia_e_deixa_os_lancamentos_existentes_avulsos()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirDaVersaoAnteriorAsync();
        var antes = await LancamentosAsync();

        await _banco.MigrarParaAsync(VersaoRecorrencias);

        Assert.True(await _banco.TabelaExisteAsync("Recorrencias"));
        Assert.Equal(0L, await _banco.EscalarAsync("""SELECT COUNT(*) FROM "Recorrencias" """));
        Assert.Equal(antes, await LancamentosAsync());
        Assert.Equal(Linhas(["D", null, null, false], ["C", null, null, false]), await _banco.ConsultarAsync("""
            SELECT 'D', "RecorrenciaId", "MesOcorrencia", "AjustadaManualmente" FROM "Despesas"
            UNION ALL SELECT 'C', "RecorrenciaId", "MesOcorrencia", "AjustadaManualmente" FROM "Compras"
            """));
    }

    [Fact]
    public async Task Migration_cria_as_colunas_de_ocorrencia_e_os_indices_unicos_por_recorrencia_e_mes()
    {
        await _banco.MigrarParaAsync(VersaoRecorrencias);

        foreach (var tabela in new[] { "Despesas", "Compras" })
        {
            Assert.Equal(("uuid", true), await _banco.ColunaAsync(tabela, "RecorrenciaId"));
            Assert.Equal(("character varying", true), await _banco.ColunaAsync(tabela, "MesOcorrencia"));
            Assert.Equal(("boolean", false), await _banco.ColunaAsync(tabela, "AjustadaManualmente"));
            Assert.True(await _banco.IndiceUnicoExisteAsync(tabela, "RecorrenciaId", "MesOcorrencia"));
            Assert.True(await _banco.RestricaoExisteAsync(tabela, $"FK_{tabela}_Recorrencias_RecorrenciaId"));
        }
        Assert.Equal(("integer", false), await _banco.ColunaAsync("Recorrencias", "DiaDoMes"));
        Assert.True(await _banco.RestricaoExisteAsync("Recorrencias", "CK_Recorrencias_DiaDoMes"));
        Assert.True(await _banco.RestricaoExisteAsync("Recorrencias", "CK_Recorrencias_Fim"));
        Assert.True(await _banco.RestricaoExisteAsync("Recorrencias", "CK_Recorrencias_Valor"));
    }

    [Fact]
    public async Task Depois_da_migration_o_banco_guarda_a_recorrencia_e_liga_a_ocorrencia_a_ela()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirDaVersaoAnteriorAsync();
        await _banco.MigrarParaAsync(VersaoRecorrencias);

        await InserirRecorrenciaAsync();

        Assert.Equal(Linhas(["Internet", 100.00m, 10, "2027-01-10", null]), await _banco.ConsultarAsync(
            """SELECT "Descricao", "Valor", "DiaDoMes", "Inicio"::text, "Fim" FROM "Recorrencias" """));
        Assert.Equal(
            Linhas(["Aluguel", null, null, false], ["Internet", Recorrencia, "2027-01", false]),
            await _banco.ConsultarAsync("""
                SELECT "Descricao", "RecorrenciaId", "MesOcorrencia", "AjustadaManualmente" FROM "Despesas"
                ORDER BY "Descricao"
                """));
    }

    [Fact]
    public async Task Segunda_ocorrencia_da_mesma_recorrencia_no_mesmo_mes_e_recusada_pelo_indice_unico()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirDaVersaoAnteriorAsync();
        await _banco.MigrarParaAsync(VersaoRecorrencias);
        await InserirRecorrenciaAsync();

        Assert.Equal(PostgresErrorCodes.UniqueViolation, await _banco.ErroAoExecutarAsync($"""
            INSERT INTO "Despesas" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "Vencimento", "Status",
                "RecorrenciaId", "MesOcorrencia", "AjustadaManualmente")
            VALUES (gen_random_uuid(), '{Usuario}', 'Internet', '{Moradia}', 100.00, '2027-01-10', 1,
                '{Recorrencia}', '2027-01', FALSE);
            """));
    }

    [Fact]
    public async Task Ocorrencias_da_mesma_recorrencia_em_meses_diferentes_sao_aceitas()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirDaVersaoAnteriorAsync();
        await _banco.MigrarParaAsync(VersaoRecorrencias);
        await InserirRecorrenciaAsync();

        await _banco.ExecutarAsync($"""
            INSERT INTO "Despesas" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "Vencimento", "Status",
                "RecorrenciaId", "MesOcorrencia", "AjustadaManualmente")
            VALUES (gen_random_uuid(), '{Usuario}', 'Internet', '{Moradia}', 100.00, '2027-02-10', 1,
                '{Recorrencia}', '2027-02', FALSE);
            """);

        Assert.Equal(2L, await _banco.EscalarAsync(
            $"""SELECT COUNT(*) FROM "Despesas" WHERE "RecorrenciaId" = '{Recorrencia}'"""));
    }

    [Theory]
    [InlineData(0, "100.00", "NULL")]
    [InlineData(32, "100.00", "NULL")]
    [InlineData(10, "0.00", "NULL")]
    [InlineData(10, "100.00", "'2027-01-09'")]
    public async Task Dia_valor_e_fim_invalidos_sao_recusados_pelo_banco(int dia, string valor, string fim)
    {
        await _banco.MigrarParaAsync(VersaoRecorrencias);
        await InserirDaVersaoAnteriorAsync();

        Assert.Equal(PostgresErrorCodes.CheckViolation, await _banco.ErroAoExecutarAsync($"""
            INSERT INTO "Recorrencias" ("Id", "UsuarioId", "Tipo", "Descricao", "CategoriaId", "Valor", "DiaDoMes",
                "Inicio", "Fim")
            VALUES (gen_random_uuid(), '{Usuario}', 1, 'Internet', '{Moradia}', {valor}, {dia}, '2027-01-10', {fim});
            """));
    }

    [Fact]
    public async Task Apagar_a_recorrencia_no_banco_anula_o_vinculo_e_mantem_a_ocorrencia()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirDaVersaoAnteriorAsync();
        await _banco.MigrarParaAsync(VersaoRecorrencias);
        await InserirRecorrenciaAsync();

        await _banco.ExecutarAsync($"""DELETE FROM "Recorrencias" WHERE "Id" = '{Recorrencia}'""");

        Assert.Equal(Linhas(["Internet", null]), await _banco.ConsultarAsync(
            """SELECT "Descricao", "RecorrenciaId" FROM "Despesas" WHERE "Vencimento" = '2027-01-10'"""));
    }

    [Fact]
    public async Task Desfazer_a_migration_apaga_a_tabela_e_as_colunas_sem_perder_lancamentos()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirDaVersaoAnteriorAsync();
        await _banco.MigrarParaAsync(VersaoRecorrencias);
        await InserirRecorrenciaAsync();

        await _banco.MigrarParaAsync(VersaoAnterior);

        Assert.False(await _banco.TabelaExisteAsync("Recorrencias"));
        foreach (var tabela in new[] { "Despesas", "Compras" })
        {
            Assert.False(await _banco.ColunaExisteAsync(tabela, "RecorrenciaId"));
            Assert.False(await _banco.ColunaExisteAsync(tabela, "MesOcorrencia"));
            Assert.False(await _banco.ColunaExisteAsync(tabela, "AjustadaManualmente"));
        }
        // As ocorrências já geradas continuam como despesas normais.
        Assert.Equal(Linhas(["Aluguel", 1500.00m], ["Internet", 100.00m]),
            await _banco.ConsultarAsync("""SELECT "Descricao", "Valor" FROM "Despesas" ORDER BY "Descricao" """));
        Assert.Equal(1L, await _banco.EscalarAsync("""SELECT COUNT(*) FROM "Compras" """));
    }

    [Fact]
    public async Task Subir_de_novo_depois_do_down_funciona()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await _banco.MigrarParaAsync(VersaoRecorrencias);
        await _banco.MigrarParaAsync(VersaoAnterior);

        await _banco.MigrarParaAsync(VersaoRecorrencias);

        Assert.True(await _banco.TabelaExisteAsync("Recorrencias"));
    }
}
