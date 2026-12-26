using static FinancialControl.Tests.BancoDeMigracao;

namespace FinancialControl.Tests;

/// <summary>
/// Migration OrigemRecorrente (US12): despesas e compras ainda ligadas a uma recorrência ficam marcadas como
/// "veio de recorrência" (gasto fixo); as avulsas, não. O Down apaga a coluna sem perder lançamentos.
/// Cada teste usa um banco descartável próprio e lê e grava só por SQL (<see cref="BancoDeMigracao"/>).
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

    private readonly BancoDeMigracao _banco = new();

    public Task InitializeAsync() => _banco.InitializeAsync();

    public Task DisposeAsync() => _banco.DisposeAsync();

    private Task<List<object?[]>> OrigemAsync(string tabela) => _banco.ConsultarAsync(
        $"""SELECT "Descricao", "VeioDeRecorrencia" FROM "{tabela}" ORDER BY "Descricao" """);

    /// <summary>Versão anterior: despesa e compra ligadas a recorrências, e uma despesa e uma compra avulsas.</summary>
    private async Task InserirDaVersaoAnteriorAsync()
    {
        await _banco.InserirUsuarioAsync(Usuario);
        await _banco.ExecutarAsync($"""
            INSERT INTO "Cartoes" ("Id", "UsuarioId", "Nome", "NomeNormalizado", "DiaFechamento", "DiaVencimento", "Ativo")
            VALUES ('{Cartao}', '{Usuario}', 'Cartão A', 'CARTÃO A', 25, 30, TRUE);

            INSERT INTO "Recorrencias" ("Id", "UsuarioId", "Tipo", "Descricao", "CategoriaId", "Valor", "RegraDoDia",
                "DiaDoMes", "ReferenciaDaReceita", "Inicio", "CartaoId")
            VALUES ('{Recorrencia}', '{Usuario}', 1, 'Aluguel', '{Moradia}', 1200.00, 1, 5, 1, '2027-03-01', NULL),
                   ('{RecorrenciaCompra}', '{Usuario}', 2, 'Assinatura', '{Moradia}', 30.00, 1, 5, 1, '2027-03-01',
                    '{Cartao}');

            INSERT INTO "Despesas" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "Vencimento", "Status",
                "RecorrenciaId", "MesOcorrencia", "AjustadaManualmente")
            VALUES (gen_random_uuid(), '{Usuario}', 'Aluguel', '{Moradia}', 1200.00, '2027-03-05', 1,
                    '{Recorrencia}', '2027-03', TRUE),
                   (gen_random_uuid(), '{Usuario}', 'Reparo', '{Moradia}', 300.00, '2027-03-10', 1, NULL, NULL, FALSE);

            INSERT INTO "Compras" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "DataCompra", "CartaoId",
                "RecorrenciaId", "MesOcorrencia", "AjustadaManualmente")
            VALUES (gen_random_uuid(), '{Usuario}', 'Assinatura', '{Moradia}', 30.00, '2027-03-05', '{Cartao}',
                    '{RecorrenciaCompra}', '2027-03', FALSE),
                   (gen_random_uuid(), '{Usuario}', 'Supermercado', '{Moradia}', 700.00, '2027-03-05', '{Cartao}',
                    NULL, NULL, FALSE);
            """);
    }

    [Fact]
    public async Task Lancamentos_ligados_a_recorrencia_ficam_marcados_como_fixos_e_os_avulsos_nao()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirDaVersaoAnteriorAsync();

        await _banco.MigrarParaAsync(VersaoOrigemRecorrente);

        Assert.Equal(Linhas(["Aluguel", true], ["Reparo", false]), await OrigemAsync("Despesas"));
        Assert.Equal(Linhas(["Assinatura", true], ["Supermercado", false]), await OrigemAsync("Compras"));
    }

    [Fact]
    public async Task Coluna_nova_e_booleana_obrigatoria_e_lancamento_gravado_sem_ela_fica_avulso()
    {
        await _banco.MigrarParaAsync(VersaoOrigemRecorrente);
        await InserirDaVersaoAnteriorAsync();

        Assert.Equal(("boolean", false), await _banco.ColunaAsync("Despesas", "VeioDeRecorrencia"));
        Assert.Equal(("boolean", false), await _banco.ColunaAsync("Compras", "VeioDeRecorrencia"));
        // Os INSERTs acima não informam a coluna: o padrão do banco é FALSE, mesmo com vínculo.
        Assert.Equal(Linhas(["Aluguel", false], ["Reparo", false]), await OrigemAsync("Despesas"));
    }

    [Fact]
    public async Task Excluir_a_recorrencia_depois_da_migration_anula_o_vinculo_mas_mantem_a_origem()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirDaVersaoAnteriorAsync();
        await _banco.MigrarParaAsync(VersaoOrigemRecorrente);

        await _banco.ExecutarAsync("""DELETE FROM "Recorrencias";""");

        Assert.Equal(
            Linhas(["Despesas", "Aluguel", null, true], ["Compras", "Assinatura", null, true]),
            await _banco.ConsultarAsync("""
                SELECT 'Despesas', "Descricao", "RecorrenciaId", "VeioDeRecorrencia" FROM "Despesas"
                WHERE "Descricao" = 'Aluguel'
                UNION ALL
                SELECT 'Compras', "Descricao", "RecorrenciaId", "VeioDeRecorrencia" FROM "Compras"
                WHERE "Descricao" = 'Assinatura'
                """));
    }

    [Fact]
    public async Task Down_apaga_a_coluna_sem_perder_lancamentos()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirDaVersaoAnteriorAsync();
        await _banco.MigrarParaAsync(VersaoOrigemRecorrente);

        await _banco.MigrarParaAsync(VersaoAnterior);

        Assert.False(await _banco.ColunaExisteAsync("Despesas", "VeioDeRecorrencia"));
        Assert.False(await _banco.ColunaExisteAsync("Compras", "VeioDeRecorrencia"));
        Assert.Equal(4L, await _banco.EscalarAsync(
            """SELECT (SELECT COUNT(*) FROM "Despesas") + (SELECT COUNT(*) FROM "Compras")"""));
    }
}
