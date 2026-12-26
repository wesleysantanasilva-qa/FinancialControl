using FinancialControl.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Testcontainers.PostgreSql;

namespace FinancialControl.Tests;

/// <summary>
/// Migration Recorrencias (US11 parte 1): o banco é criado na versão anterior (PagamentosFatura), recebe uma
/// despesa e uma compra e passa pela migration. Os lançamentos existentes ficam avulsos (sem recorrência, não
/// ajustados); a tabela nova começa vazia; o índice único impede duas ocorrências no mesmo mês; excluir a
/// recorrência anula o vínculo das ocorrências. O Down apaga a tabela e as colunas novas sem perder lançamentos.
/// Cada teste usa um banco descartável próprio.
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
        (bool)(await ConsultarAsync("SELECT to_regclass('\"Recorrencias\"') IS NOT NULL"))[0][0]!;

    private async Task<bool> ColunaExisteAsync(string tabela, string coluna) =>
        (await ConsultarAsync($"""
            SELECT 1 FROM information_schema.columns WHERE table_name = '{tabela}' AND column_name = '{coluna}'
            """)).Count == 1;

    private Task<List<object?[]>> LancamentosAsync() => ConsultarAsync("""
        SELECT 'D', "Id", "Descricao", "Valor" FROM "Despesas"
        UNION ALL SELECT 'C', "Id", "Descricao", "Valor" FROM "Compras"
        ORDER BY 1, 2
        """);

    /// <summary>Despesa de 1500,00 e compra de 40,00 (cartão 10/17) gravadas na versão anterior.</summary>
    private Task InserirDaVersaoAnteriorAsync() => ExecutarAsync($"""
        INSERT INTO "AspNetUsers" ("Id", "UserName", "NormalizedUserName", "Email", "NormalizedEmail",
            "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount")
        VALUES ('{Usuario}', 'recorrencias@exemplo.com', 'RECORRENCIAS@EXEMPLO.COM', 'recorrencias@exemplo.com',
            'RECORRENCIAS@EXEMPLO.COM', TRUE, FALSE, FALSE, TRUE, 0);

        INSERT INTO "Cartoes" ("Id", "UsuarioId", "Nome", "NomeNormalizado", "DiaFechamento", "DiaVencimento", "Ativo")
        VALUES ('{Cartao}', '{Usuario}', 'Cartão A', 'CARTÃO A', 10, 17, TRUE);

        INSERT INTO "Despesas" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "Vencimento", "Status",
            "DataPagamento")
        VALUES ('{Despesa}', '{Usuario}', 'Aluguel', '{Moradia}', 1500.00, '2026-12-10', 1, NULL);

        INSERT INTO "Compras" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "DataCompra", "CartaoId",
            "MesFaturaAjustado")
        VALUES ('{Compra}', '{Usuario}', 'Livro', '{Moradia}', 40.00, '2026-12-09', '{Cartao}', NULL);

        INSERT INTO "Parcelas" ("Id", "CompraId", "Numero", "Valor", "Vencimento", "Travada")
        VALUES (gen_random_uuid(), '{Compra}', 1, 40.00, '2026-12-17', FALSE);
        """);

    /// <summary>Recorrência de despesa (dia 10, desde 10/01/2027) com a ocorrência de janeiro.</summary>
    private Task InserirRecorrenciaAsync() => ExecutarAsync($"""
        INSERT INTO "Recorrencias" ("Id", "UsuarioId", "Tipo", "Descricao", "CategoriaId", "Valor", "DiaDoMes",
            "Inicio", "Fim", "CartaoId")
        VALUES ('{Recorrencia}', '{Usuario}', 1, 'Internet', '{Moradia}', 100.00, 10, '2027-01-10', NULL, NULL);

        INSERT INTO "Despesas" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "Vencimento", "Status",
            "DataPagamento", "RecorrenciaId", "MesOcorrencia", "AjustadaManualmente")
        VALUES (gen_random_uuid(), '{Usuario}', 'Internet', '{Moradia}', 100.00, '2027-01-10', 1, NULL,
            '{Recorrencia}', '2027-01', FALSE);
        """);

    [Fact]
    public async Task Migration_cria_a_tabela_vazia_e_deixa_os_lancamentos_existentes_avulsos()
    {
        await MigrarParaAsync(VersaoAnterior);
        await InserirDaVersaoAnteriorAsync();
        var antes = await LancamentosAsync();

        await MigrarParaAsync(VersaoRecorrencias);

        Assert.True(await TabelaExisteAsync());
        Assert.Empty(await ConsultarAsync("""SELECT * FROM "Recorrencias" """));
        Assert.Equal(antes, await LancamentosAsync());
        Assert.Equal(new List<object?[]> { new object?[] { "D", null, null, false }, new object?[] { "C", null, null, false } },
            await ConsultarAsync("""
            SELECT 'D', "RecorrenciaId", "MesOcorrencia", "AjustadaManualmente" FROM "Despesas"
            UNION ALL SELECT 'C', "RecorrenciaId", "MesOcorrencia", "AjustadaManualmente" FROM "Compras"
            """));
    }

    [Fact]
    public async Task Depois_da_migration_a_aplicacao_le_a_recorrencia_e_as_ocorrencias()
    {
        await MigrarParaAsync(VersaoAnterior);
        await InserirDaVersaoAnteriorAsync();
        await MigrarParaAsync(VersaoRecorrencias);
        await InserirRecorrenciaAsync();
        // A aplicação roda sempre no esquema mais novo: aplica as migrations seguintes (ReceitasFixas acrescentou
        // colunas em Recorrencias; OrigemRecorrente, em Despesas e Compras) antes de ler pelo modelo atual.
        await MigrarParaAsync("20261226203552_OrigemRecorrente");

        await using var db = NovoContexto();
        var recorrencia = await db.Recorrencias.SingleAsync();
        var ocorrencia = await db.Despesas.SingleAsync(d => d.RecorrenciaId == Recorrencia);
        var avulsa = await db.Despesas.SingleAsync(d => d.Id == Despesa);

        Assert.Equal(("Internet", 100.00m, 10, new DateOnly(2027, 1, 10), (DateOnly?)null),
            (recorrencia.Descricao, recorrencia.Valor, recorrencia.DiaDoMes, recorrencia.Inicio, recorrencia.Fim));
        Assert.Equal(("2027-01", false), (ocorrencia.MesOcorrencia.ToString(), ocorrencia.AjustadaManualmente));
        Assert.False(avulsa.EhOcorrencia);
    }

    [Fact]
    public async Task Segunda_ocorrencia_da_mesma_recorrencia_no_mesmo_mes_e_recusada_pelo_indice_unico()
    {
        await MigrarParaAsync(VersaoAnterior);
        await InserirDaVersaoAnteriorAsync();
        await MigrarParaAsync(VersaoRecorrencias);
        await InserirRecorrenciaAsync();

        var erro = await Assert.ThrowsAsync<PostgresException>(() => ExecutarAsync($"""
            INSERT INTO "Despesas" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "Vencimento", "Status",
                "DataPagamento", "RecorrenciaId", "MesOcorrencia", "AjustadaManualmente")
            VALUES (gen_random_uuid(), '{Usuario}', 'Internet', '{Moradia}', 100.00, '2027-01-10', 1, NULL,
                '{Recorrencia}', '2027-01', FALSE);
            """));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, erro.SqlState);
    }

    [Theory]
    [InlineData(0, "100.00", "NULL")]
    [InlineData(32, "100.00", "NULL")]
    [InlineData(10, "0.00", "NULL")]
    [InlineData(10, "100.00", "'2027-01-09'")]
    public async Task Dia_valor_e_fim_invalidos_sao_recusados_pelo_banco(int dia, string valor, string fim)
    {
        await MigrarParaAsync(VersaoRecorrencias);
        await InserirDaVersaoAnteriorAsync();

        var erro = await Assert.ThrowsAsync<PostgresException>(() => ExecutarAsync($"""
            INSERT INTO "Recorrencias" ("Id", "UsuarioId", "Tipo", "Descricao", "CategoriaId", "Valor", "DiaDoMes",
                "Inicio", "Fim", "CartaoId")
            VALUES (gen_random_uuid(), '{Usuario}', 1, 'Internet', '{Moradia}', {valor}, {dia}, '2027-01-10', {fim}, NULL);
            """));

        Assert.Equal(PostgresErrorCodes.CheckViolation, erro.SqlState);
    }

    [Fact]
    public async Task Apagar_a_recorrencia_no_banco_anula_o_vinculo_e_mantem_a_ocorrencia()
    {
        await MigrarParaAsync(VersaoAnterior);
        await InserirDaVersaoAnteriorAsync();
        await MigrarParaAsync(VersaoRecorrencias);
        await InserirRecorrenciaAsync();

        await ExecutarAsync($"""DELETE FROM "Recorrencias" WHERE "Id" = '{Recorrencia}'""");

        Assert.Equal(new List<object?[]> { new object?[] { "Internet", null } }, await ConsultarAsync(
            """SELECT "Descricao", "RecorrenciaId" FROM "Despesas" WHERE "Vencimento" = '2027-01-10'"""));
    }

    [Fact]
    public async Task Desfazer_a_migration_apaga_a_tabela_e_as_colunas_sem_perder_lancamentos()
    {
        await MigrarParaAsync(VersaoAnterior);
        await InserirDaVersaoAnteriorAsync();
        await MigrarParaAsync(VersaoRecorrencias);
        await InserirRecorrenciaAsync();

        await MigrarParaAsync(VersaoAnterior);

        Assert.False(await TabelaExisteAsync());
        Assert.False(await ColunaExisteAsync("Despesas", "RecorrenciaId"));
        Assert.False(await ColunaExisteAsync("Despesas", "MesOcorrencia"));
        Assert.False(await ColunaExisteAsync("Compras", "AjustadaManualmente"));
        // As ocorrências já geradas continuam como despesas normais.
        Assert.Equal(new List<object?[]> { new object?[] { "Aluguel", 1500.00m }, new object?[] { "Internet", 100.00m } },
            await ConsultarAsync(
            """SELECT "Descricao", "Valor" FROM "Despesas" ORDER BY "Descricao" """));
        Assert.Single(await ConsultarAsync("""SELECT 1 FROM "Compras" """));
    }

    [Fact]
    public async Task Subir_de_novo_depois_do_down_funciona()
    {
        await MigrarParaAsync(VersaoAnterior);
        await MigrarParaAsync(VersaoRecorrencias);
        await MigrarParaAsync(VersaoAnterior);

        await MigrarParaAsync(VersaoRecorrencias);

        Assert.True(await TabelaExisteAsync());
    }
}
