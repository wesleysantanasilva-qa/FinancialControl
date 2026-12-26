using FinancialControl.Domain.Recorrencias;
using FinancialControl.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Testcontainers.PostgreSql;

namespace FinancialControl.Tests;

/// <summary>
/// Migration ReceitasFixas (US11 parte 2): o banco é criado na versão anterior (Recorrencias), recebe uma receita
/// avulsa e uma despesa fixa com ocorrência e passa pela migration. A recorrência existente fica com "Dia fixo" e
/// "Mesmo mês"; a receita existente fica avulsa (sem recorrência, não ajustada); o índice único impede duas
/// ocorrências de receita no mesmo mês; as restrições do banco recusam combinações inválidas; excluir a
/// recorrência anula o vínculo. O Down apaga as colunas novas sem perder lançamentos (o "Último dia útil" volta
/// como dia 31). Cada teste usa um banco descartável próprio.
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

    private async Task<bool> ColunaExisteAsync(string tabela, string coluna) =>
        (await ConsultarAsync($"""
            SELECT 1 FROM information_schema.columns WHERE table_name = '{tabela}' AND column_name = '{coluna}'
            """)).Count == 1;

    /// <summary>
    /// Versão anterior: receita avulsa de 2500,00 (referência 2027-02) e despesa fixa dia 10 com a ocorrência de
    /// janeiro.
    /// </summary>
    private Task InserirDaVersaoAnteriorAsync() => ExecutarAsync($"""
        INSERT INTO "AspNetUsers" ("Id", "UserName", "NormalizedUserName", "Email", "NormalizedEmail",
            "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount")
        VALUES ('{Usuario}', 'receitasfixas@exemplo.com', 'RECEITASFIXAS@EXEMPLO.COM', 'receitasfixas@exemplo.com',
            'RECEITASFIXAS@EXEMPLO.COM', TRUE, FALSE, FALSE, TRUE, 0);

        INSERT INTO "Receitas" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "Data", "Status", "MesReferencia")
        VALUES ('{Receita}', '{Usuario}', 'Salário', '{Salario}', 2500.00, '2027-01-29', 2, '2027-02');

        INSERT INTO "Recorrencias" ("Id", "UsuarioId", "Tipo", "Descricao", "CategoriaId", "Valor", "DiaDoMes",
            "Inicio", "Fim", "CartaoId")
        VALUES ('{DespesaFixa}', '{Usuario}', 1, 'Internet', '{Moradia}', 100.00, 10, '2027-01-10', NULL, NULL);

        INSERT INTO "Despesas" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "Vencimento", "Status",
            "DataPagamento", "RecorrenciaId", "MesOcorrencia", "AjustadaManualmente")
        VALUES (gen_random_uuid(), '{Usuario}', 'Internet', '{Moradia}', 100.00, '2027-01-10', 1, NULL,
            '{DespesaFixa}', '2027-01', FALSE);
        """);

    /// <summary>Receita fixa no último dia útil, mês seguinte, com a ocorrência de janeiro (29/01, referência 2027-02).</summary>
    private Task InserirReceitaFixaAsync() => ExecutarAsync($"""
        INSERT INTO "Recorrencias" ("Id", "UsuarioId", "Tipo", "Descricao", "CategoriaId", "Valor", "RegraDoDia",
            "DiaDoMes", "ReferenciaDaReceita", "Inicio", "Fim", "CartaoId")
        VALUES ('{ReceitaFixa}', '{Usuario}', 3, 'Salário fixo', '{Salario}', 3000.00, 2, NULL, 2, '2027-01-01', NULL, NULL);

        INSERT INTO "Receitas" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "Data", "Status",
            "MesReferencia", "RecorrenciaId", "MesOcorrencia", "AjustadaManualmente")
        VALUES (gen_random_uuid(), '{Usuario}', 'Salário fixo', '{Salario}', 3000.00, '2027-01-29', 1, '2027-02',
            '{ReceitaFixa}', '2027-01', FALSE);
        """);

    [Fact]
    public async Task Recorrencia_existente_fica_com_dia_fixo_e_mesmo_mes_e_a_receita_existente_fica_avulsa()
    {
        await MigrarParaAsync(VersaoAnterior);
        await InserirDaVersaoAnteriorAsync();

        await MigrarParaAsync(VersaoReceitasFixas);

        Assert.Equal(new List<object?[]> { new object?[] { 1, 10, 1 } }, await ConsultarAsync(
            """SELECT "RegraDoDia", "DiaDoMes", "ReferenciaDaReceita" FROM "Recorrencias" """));
        Assert.Equal(new List<object?[]> { new object?[] { "Salário", 2500.00m, "2027-02", null, null, false } },
            await ConsultarAsync("""
            SELECT "Descricao", "Valor", "MesReferencia", "RecorrenciaId", "MesOcorrencia", "AjustadaManualmente"
            FROM "Receitas"
            """));
    }

    [Fact]
    public async Task Depois_da_migration_a_aplicacao_le_a_receita_fixa_e_a_ocorrencia()
    {
        await MigrarParaAsync(VersaoAnterior);
        await InserirDaVersaoAnteriorAsync();
        await MigrarParaAsync(VersaoReceitasFixas);
        await InserirReceitaFixaAsync();

        await using var db = NovoContexto();
        var fixa = await db.Recorrencias.SingleAsync(r => r.Id == ReceitaFixa);
        var despesaFixa = await db.Recorrencias.SingleAsync(r => r.Id == DespesaFixa);
        var ocorrencia = await db.Receitas.SingleAsync(r => r.RecorrenciaId == ReceitaFixa);
        var avulsa = await db.Receitas.SingleAsync(r => r.Id == Receita);

        Assert.Equal((TipoRecorrencia.Receita, RegraDoDia.UltimoDiaUtil, (int?)null, ReferenciaDaReceita.MesSeguinte),
            (fixa.Tipo, fixa.RegraDoDia, fixa.DiaDoMes, fixa.ReferenciaDaReceita));
        Assert.Equal((RegraDoDia.DiaFixo, (int?)10, ReferenciaDaReceita.MesmoMes),
            (despesaFixa.RegraDoDia, despesaFixa.DiaDoMes, despesaFixa.ReferenciaDaReceita));
        Assert.Equal(("2027-01", "2027-02", false),
            (ocorrencia.MesOcorrencia.ToString(), ocorrencia.MesEfetivo.ToString(), ocorrencia.AjustadaManualmente));
        Assert.False(avulsa.EhOcorrencia);
    }

    [Fact]
    public async Task Segunda_ocorrencia_da_mesma_receita_fixa_no_mesmo_mes_e_recusada_pelo_indice_unico()
    {
        await MigrarParaAsync(VersaoReceitasFixas);
        await InserirDaVersaoAnteriorAsync();
        await InserirReceitaFixaAsync();

        // Mesmo mês da ocorrência (2027-01), ainda que com outra data e outra referência.
        var erro = await Assert.ThrowsAsync<PostgresException>(() => ExecutarAsync($"""
            INSERT INTO "Receitas" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "Data", "Status",
                "MesReferencia", "RecorrenciaId", "MesOcorrencia", "AjustadaManualmente")
            VALUES (gen_random_uuid(), '{Usuario}', 'Salário fixo', '{Salario}', 3000.00, '2027-01-15', 1, '2027-01',
                '{ReceitaFixa}', '2027-01', FALSE);
            """));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, erro.SqlState);
    }

    [Theory]
    [InlineData(1, 2, "10", 1)]   // último dia útil com dia informado
    [InlineData(1, 1, "NULL", 1)] // dia fixo sem dia
    [InlineData(1, 1, "32", 1)]   // dia fixo fora de 1 a 31
    [InlineData(1, 3, "10", 1)]   // regra desconhecida
    [InlineData(1, 1, "10", 2)]   // "mês seguinte" em despesa fixa
    [InlineData(2, 1, "10", 2)]   // "mês seguinte" em compra recorrente
    [InlineData(3, 1, "10", 3)]   // referência desconhecida
    public async Task Combinacoes_invalidas_de_regra_dia_e_referencia_sao_recusadas_pelo_banco(int tipo, int regra,
        string diaDoMes, int referencia)
    {
        await MigrarParaAsync(VersaoReceitasFixas);
        await InserirDaVersaoAnteriorAsync();

        var erro = await Assert.ThrowsAsync<PostgresException>(() => ExecutarAsync($"""
            INSERT INTO "Recorrencias" ("Id", "UsuarioId", "Tipo", "Descricao", "CategoriaId", "Valor", "RegraDoDia",
                "DiaDoMes", "ReferenciaDaReceita", "Inicio", "Fim", "CartaoId")
            VALUES (gen_random_uuid(), '{Usuario}', {tipo}, 'Inválida', '{Moradia}', 100.00, {regra}, {diaDoMes},
                {referencia}, '2027-01-10', NULL, NULL);
            """));

        Assert.Equal(PostgresErrorCodes.CheckViolation, erro.SqlState);
    }

    [Fact]
    public async Task Apagar_a_receita_fixa_no_banco_anula_o_vinculo_e_mantem_a_receita()
    {
        await MigrarParaAsync(VersaoReceitasFixas);
        await InserirDaVersaoAnteriorAsync();
        await InserirReceitaFixaAsync();

        await ExecutarAsync($"""DELETE FROM "Recorrencias" WHERE "Id" = '{ReceitaFixa}'""");

        Assert.Equal(new List<object?[]> { new object?[] { "Salário fixo", null, "2027-02" } }, await ConsultarAsync(
            """SELECT "Descricao", "RecorrenciaId", "MesReferencia" FROM "Receitas" WHERE "Descricao" = 'Salário fixo'"""));
    }

    [Fact]
    public async Task Desfazer_a_migration_apaga_as_colunas_sem_perder_lancamentos_e_o_ultimo_dia_util_vira_dia_31()
    {
        await MigrarParaAsync(VersaoAnterior);
        await InserirDaVersaoAnteriorAsync();
        await MigrarParaAsync(VersaoReceitasFixas);
        await InserirReceitaFixaAsync();

        await MigrarParaAsync(VersaoAnterior);

        Assert.False(await ColunaExisteAsync("Recorrencias", "RegraDoDia"));
        Assert.False(await ColunaExisteAsync("Recorrencias", "ReferenciaDaReceita"));
        Assert.False(await ColunaExisteAsync("Receitas", "RecorrenciaId"));
        Assert.False(await ColunaExisteAsync("Receitas", "MesOcorrencia"));
        Assert.False(await ColunaExisteAsync("Receitas", "AjustadaManualmente"));
        Assert.Equal(new List<object?[]> { new object?[] { "Internet", 10 }, new object?[] { "Salário fixo", 31 } },
            await ConsultarAsync("""SELECT "Descricao", "DiaDoMes" FROM "Recorrencias" ORDER BY "Descricao" """));
        // As receitas (avulsa e ocorrência já gerada) continuam, com o mês de referência.
        Assert.Equal(
            new List<object?[]>
            {
                new object?[] { "Salário", 2500.00m, "2027-02" }, new object?[] { "Salário fixo", 3000.00m, "2027-02" },
            },
            await ConsultarAsync("""SELECT "Descricao", "Valor", "MesReferencia" FROM "Receitas" ORDER BY "Descricao" """));
        // A restrição antiga do dia volta a valer.
        var erro = await Assert.ThrowsAsync<PostgresException>(() =>
            ExecutarAsync("""UPDATE "Recorrencias" SET "DiaDoMes" = NULL WHERE "Descricao" = 'Internet'"""));
        Assert.Equal(PostgresErrorCodes.NotNullViolation, erro.SqlState);
    }

    [Fact]
    public async Task Subir_de_novo_depois_do_down_funciona()
    {
        await MigrarParaAsync(VersaoAnterior);
        await MigrarParaAsync(VersaoReceitasFixas);
        await MigrarParaAsync(VersaoAnterior);

        await MigrarParaAsync(VersaoReceitasFixas);

        Assert.True(await ColunaExisteAsync("Recorrencias", "RegraDoDia"));
        Assert.True(await ColunaExisteAsync("Receitas", "RecorrenciaId"));
    }
}
