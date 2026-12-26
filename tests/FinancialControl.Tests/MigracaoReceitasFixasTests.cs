using Npgsql;
using static FinancialControl.Tests.BancoDeMigracao;

namespace FinancialControl.Tests;

/// <summary>
/// Migration ReceitasFixas (US11 parte 2): o banco é criado na versão anterior (Recorrencias), recebe uma receita
/// avulsa e uma despesa fixa com ocorrência e passa pela migration. A recorrência existente fica com "Dia fixo" e
/// "Mesmo mês"; a receita existente fica avulsa (sem recorrência, não ajustada); o índice único impede duas
/// ocorrências de receita no mesmo mês; as restrições do banco recusam combinações inválidas; excluir a
/// recorrência anula o vínculo. O Down apaga as colunas novas sem perder lançamentos (o "Último dia útil" volta
/// como dia 31). Cada teste usa um banco descartável próprio e lê e grava só por SQL (<see cref="BancoDeMigracao"/>).
/// Valores gravados: Tipo 1 = despesa, 2 = compra, 3 = receita; RegraDoDia 1 = Dia fixo, 2 = Último dia útil;
/// ReferenciaDaReceita 1 = Mesmo mês, 2 = Mês seguinte; Status da receita 1 = Prevista, 2 = Recebida.
/// </summary>
public class MigracaoReceitasFixasTests : IAsyncLifetime
{
    private const string VersaoAnterior = "20261226164052_Recorrencias";
    private const string VersaoReceitasFixas = "20261226175559_ReceitasFixas";

    private static readonly Guid Salario = new("0b6f4b3e-0001-4c3a-9a10-000000000001");
    private static readonly Guid Moradia = new("0b6f4b3e-0001-4c3a-9a10-000000000003");
    private static readonly Guid Receita = new("7a1c2e3d-0000-4000-8000-0000000000a1");
    private static readonly Guid DespesaFixa = new("7a1c2e3d-0000-4000-8000-0000000000e1");
    private static readonly Guid ReceitaFixa = new("7a1c2e3d-0000-4000-8000-0000000000e2");
    private const string Usuario = "usuario-migracao-receitas-fixas";

    private readonly BancoDeMigracao _banco = new();

    public Task InitializeAsync() => _banco.InitializeAsync();

    public Task DisposeAsync() => _banco.DisposeAsync();

    /// <summary>
    /// Versão anterior: receita avulsa de 2500,00 (referência 2027-02) e despesa fixa dia 10 com a ocorrência de
    /// janeiro.
    /// </summary>
    private async Task InserirDaVersaoAnteriorAsync()
    {
        await _banco.InserirUsuarioAsync(Usuario);
        await _banco.ExecutarAsync($"""
            INSERT INTO "Receitas" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "Data", "Status", "MesReferencia")
            VALUES ('{Receita}', '{Usuario}', 'Salário', '{Salario}', 2500.00, '2027-01-29', 2, '2027-02');

            INSERT INTO "Recorrencias" ("Id", "UsuarioId", "Tipo", "Descricao", "CategoriaId", "Valor", "DiaDoMes",
                "Inicio")
            VALUES ('{DespesaFixa}', '{Usuario}', 1, 'Internet', '{Moradia}', 100.00, 10, '2027-01-10');

            INSERT INTO "Despesas" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "Vencimento", "Status",
                "RecorrenciaId", "MesOcorrencia", "AjustadaManualmente")
            VALUES (gen_random_uuid(), '{Usuario}', 'Internet', '{Moradia}', 100.00, '2027-01-10', 1,
                '{DespesaFixa}', '2027-01', FALSE);
            """);
    }

    /// <summary>Receita fixa no último dia útil, mês seguinte, com a ocorrência de janeiro (29/01, referência 2027-02).</summary>
    private Task InserirReceitaFixaAsync() => _banco.ExecutarAsync($"""
        INSERT INTO "Recorrencias" ("Id", "UsuarioId", "Tipo", "Descricao", "CategoriaId", "Valor", "RegraDoDia",
            "DiaDoMes", "ReferenciaDaReceita", "Inicio")
        VALUES ('{ReceitaFixa}', '{Usuario}', 3, 'Salário fixo', '{Salario}', 3000.00, 2, NULL, 2, '2027-01-01');

        INSERT INTO "Receitas" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "Data", "Status",
            "MesReferencia", "RecorrenciaId", "MesOcorrencia", "AjustadaManualmente")
        VALUES (gen_random_uuid(), '{Usuario}', 'Salário fixo', '{Salario}', 3000.00, '2027-01-29', 1, '2027-02',
            '{ReceitaFixa}', '2027-01', FALSE);
        """);

    [Fact]
    public async Task Recorrencia_existente_fica_com_dia_fixo_e_mesmo_mes_e_a_receita_existente_fica_avulsa()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirDaVersaoAnteriorAsync();

        await _banco.MigrarParaAsync(VersaoReceitasFixas);

        Assert.Equal(Linhas([1, 10, 1]), await _banco.ConsultarAsync(
            """SELECT "RegraDoDia", "DiaDoMes", "ReferenciaDaReceita" FROM "Recorrencias" """));
        Assert.Equal(Linhas(["Salário", 2500.00m, "2027-02", null, null, false]), await _banco.ConsultarAsync("""
            SELECT "Descricao", "Valor", "MesReferencia", "RecorrenciaId", "MesOcorrencia", "AjustadaManualmente"
            FROM "Receitas"
            """));
    }

    [Fact]
    public async Task Migration_torna_o_dia_anulavel_e_cria_o_indice_unico_e_as_restricoes_novas()
    {
        await _banco.MigrarParaAsync(VersaoReceitasFixas);

        Assert.Equal(("integer", true), await _banco.ColunaAsync("Recorrencias", "DiaDoMes"));
        Assert.Equal(("integer", false), await _banco.ColunaAsync("Recorrencias", "RegraDoDia"));
        Assert.Equal(("integer", false), await _banco.ColunaAsync("Recorrencias", "ReferenciaDaReceita"));
        Assert.Equal(("uuid", true), await _banco.ColunaAsync("Receitas", "RecorrenciaId"));
        Assert.Equal(("character varying", true), await _banco.ColunaAsync("Receitas", "MesOcorrencia"));
        Assert.Equal(("boolean", false), await _banco.ColunaAsync("Receitas", "AjustadaManualmente"));
        Assert.True(await _banco.IndiceUnicoExisteAsync("Receitas", "RecorrenciaId", "MesOcorrencia"));
        Assert.True(await _banco.RestricaoExisteAsync("Recorrencias", "CK_Recorrencias_DiaDoMes"));
        Assert.True(await _banco.RestricaoExisteAsync("Recorrencias", "CK_Recorrencias_ReferenciaDaReceita"));
        Assert.True(await _banco.RestricaoExisteAsync("Receitas", "FK_Receitas_Recorrencias_RecorrenciaId"));
    }

    [Fact]
    public async Task Depois_da_migration_o_banco_guarda_a_receita_fixa_no_ultimo_dia_util_e_a_ocorrencia()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirDaVersaoAnteriorAsync();
        await _banco.MigrarParaAsync(VersaoReceitasFixas);
        await InserirReceitaFixaAsync();

        Assert.Equal(
            Linhas([DespesaFixa, 1, 1, 10, 1], [ReceitaFixa, 3, 2, null, 2]),
            await _banco.ConsultarAsync("""
                SELECT "Id", "Tipo", "RegraDoDia", "DiaDoMes", "ReferenciaDaReceita" FROM "Recorrencias"
                ORDER BY "Tipo"
                """));
        Assert.Equal(
            Linhas(["Salário", null, null, "2027-02", false], ["Salário fixo", ReceitaFixa, "2027-01", "2027-02", false]),
            await _banco.ConsultarAsync("""
                SELECT "Descricao", "RecorrenciaId", "MesOcorrencia", "MesReferencia", "AjustadaManualmente"
                FROM "Receitas" ORDER BY "Descricao"
                """));
    }

    [Fact]
    public async Task Segunda_ocorrencia_da_mesma_receita_fixa_no_mesmo_mes_e_recusada_pelo_indice_unico()
    {
        await _banco.MigrarParaAsync(VersaoReceitasFixas);
        await InserirDaVersaoAnteriorAsync();
        await InserirReceitaFixaAsync();

        // Mesmo mês da ocorrência (2027-01), ainda que com outra data e outra referência.
        Assert.Equal(PostgresErrorCodes.UniqueViolation, await _banco.ErroAoExecutarAsync($"""
            INSERT INTO "Receitas" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "Data", "Status",
                "MesReferencia", "RecorrenciaId", "MesOcorrencia", "AjustadaManualmente")
            VALUES (gen_random_uuid(), '{Usuario}', 'Salário fixo', '{Salario}', 3000.00, '2027-01-15', 1, '2027-01',
                '{ReceitaFixa}', '2027-01', FALSE);
            """));
    }

    [Theory]
    [InlineData(1, 2, "10", 1)]   // último dia útil com dia informado
    [InlineData(1, 1, "NULL", 1)] // dia fixo sem dia
    [InlineData(1, 1, "32", 1)]   // dia fixo fora de 1 a 31
    [InlineData(1, 1, "0", 1)]    // dia fixo fora de 1 a 31 (abaixo)
    [InlineData(1, 3, "10", 1)]   // regra desconhecida
    [InlineData(1, 1, "10", 2)]   // "mês seguinte" em despesa fixa
    [InlineData(2, 1, "10", 2)]   // "mês seguinte" em compra recorrente
    [InlineData(3, 1, "10", 3)]   // referência desconhecida
    public async Task Combinacoes_invalidas_de_regra_dia_e_referencia_sao_recusadas_pelo_banco(int tipo, int regra,
        string diaDoMes, int referencia)
    {
        await _banco.MigrarParaAsync(VersaoReceitasFixas);
        await InserirDaVersaoAnteriorAsync();

        Assert.Equal(PostgresErrorCodes.CheckViolation, await _banco.ErroAoExecutarAsync($"""
            INSERT INTO "Recorrencias" ("Id", "UsuarioId", "Tipo", "Descricao", "CategoriaId", "Valor", "RegraDoDia",
                "DiaDoMes", "ReferenciaDaReceita", "Inicio")
            VALUES (gen_random_uuid(), '{Usuario}', {tipo}, 'Inválida', '{Moradia}', 100.00, {regra}, {diaDoMes},
                {referencia}, '2027-01-10');
            """));
    }

    [Theory]
    [InlineData(1, 1, "10", 1)]   // despesa fixa, dia fixo, mesmo mês
    [InlineData(1, 2, "NULL", 1)] // despesa fixa no último dia útil
    [InlineData(3, 2, "NULL", 2)] // receita fixa no último dia útil, mês seguinte
    [InlineData(3, 1, "31", 2)]   // receita fixa dia 31, mês seguinte
    public async Task Combinacoes_validas_de_regra_dia_e_referencia_sao_aceitas_pelo_banco(int tipo, int regra,
        string diaDoMes, int referencia)
    {
        await _banco.MigrarParaAsync(VersaoReceitasFixas);
        await InserirDaVersaoAnteriorAsync();
        var categoria = tipo == 3 ? Salario : Moradia;

        await _banco.ExecutarAsync($"""
            INSERT INTO "Recorrencias" ("Id", "UsuarioId", "Tipo", "Descricao", "CategoriaId", "Valor", "RegraDoDia",
                "DiaDoMes", "ReferenciaDaReceita", "Inicio")
            VALUES (gen_random_uuid(), '{Usuario}', {tipo}, 'Válida', '{categoria}', 100.00, {regra}, {diaDoMes},
                {referencia}, '2027-01-10');
            """);

        Assert.Equal(1L, await _banco.EscalarAsync("""SELECT COUNT(*) FROM "Recorrencias" WHERE "Descricao" = 'Válida'"""));
    }

    [Fact]
    public async Task Apagar_a_receita_fixa_no_banco_anula_o_vinculo_e_mantem_a_receita()
    {
        await _banco.MigrarParaAsync(VersaoReceitasFixas);
        await InserirDaVersaoAnteriorAsync();
        await InserirReceitaFixaAsync();

        await _banco.ExecutarAsync($"""DELETE FROM "Recorrencias" WHERE "Id" = '{ReceitaFixa}'""");

        Assert.Equal(Linhas(["Salário fixo", null, "2027-02"]), await _banco.ConsultarAsync(
            """SELECT "Descricao", "RecorrenciaId", "MesReferencia" FROM "Receitas" WHERE "Descricao" = 'Salário fixo'"""));
    }

    [Fact]
    public async Task Desfazer_a_migration_apaga_as_colunas_sem_perder_lancamentos_e_o_ultimo_dia_util_vira_dia_31()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await InserirDaVersaoAnteriorAsync();
        await _banco.MigrarParaAsync(VersaoReceitasFixas);
        await InserirReceitaFixaAsync();

        await _banco.MigrarParaAsync(VersaoAnterior);

        Assert.False(await _banco.ColunaExisteAsync("Recorrencias", "RegraDoDia"));
        Assert.False(await _banco.ColunaExisteAsync("Recorrencias", "ReferenciaDaReceita"));
        Assert.False(await _banco.ColunaExisteAsync("Receitas", "RecorrenciaId"));
        Assert.False(await _banco.ColunaExisteAsync("Receitas", "MesOcorrencia"));
        Assert.False(await _banco.ColunaExisteAsync("Receitas", "AjustadaManualmente"));
        Assert.False(await _banco.RestricaoExisteAsync("Recorrencias", "CK_Recorrencias_ReferenciaDaReceita"));
        Assert.Equal(("integer", false), await _banco.ColunaAsync("Recorrencias", "DiaDoMes"));
        Assert.Equal(Linhas(["Internet", 10], ["Salário fixo", 31]),
            await _banco.ConsultarAsync("""SELECT "Descricao", "DiaDoMes" FROM "Recorrencias" ORDER BY "Descricao" """));
        // As receitas (avulsa e ocorrência já gerada) continuam, com o mês de referência.
        Assert.Equal(Linhas(["Salário", 2500.00m, "2027-02"], ["Salário fixo", 3000.00m, "2027-02"]),
            await _banco.ConsultarAsync("""SELECT "Descricao", "Valor", "MesReferencia" FROM "Receitas" ORDER BY "Descricao" """));
        // As restrições antigas do dia voltam a valer.
        Assert.Equal(PostgresErrorCodes.NotNullViolation, await _banco.ErroAoExecutarAsync(
            """UPDATE "Recorrencias" SET "DiaDoMes" = NULL WHERE "Descricao" = 'Internet'"""));
        Assert.Equal(PostgresErrorCodes.CheckViolation, await _banco.ErroAoExecutarAsync(
            """UPDATE "Recorrencias" SET "DiaDoMes" = 32 WHERE "Descricao" = 'Internet'"""));
    }

    [Fact]
    public async Task Subir_de_novo_depois_do_down_funciona()
    {
        await _banco.MigrarParaAsync(VersaoAnterior);
        await _banco.MigrarParaAsync(VersaoReceitasFixas);
        await _banco.MigrarParaAsync(VersaoAnterior);

        await _banco.MigrarParaAsync(VersaoReceitasFixas);

        Assert.True(await _banco.ColunaExisteAsync("Recorrencias", "RegraDoDia"));
        Assert.True(await _banco.ColunaExisteAsync("Receitas", "RecorrenciaId"));
    }
}
