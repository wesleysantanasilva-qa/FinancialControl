using FinancialControl.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Testcontainers.PostgreSql;

namespace FinancialControl.Tests;

/// <summary>
/// Banco descartável (Testcontainers) para os testes de migration. Leva o esquema até uma migration pelo nome e
/// lê e grava só por SQL literal, com as colunas que o teste precisa. Os testes de migration nunca usam o
/// <see cref="AppDbContext"/> nem as entidades do modelo atual para ler ou gravar: colunas novas de migrations
/// posteriores não os afetam. O contexto aparece aqui só para obter o <see cref="IMigrator"/>, que aplica as
/// migrations já compiladas. A exceção são os testes de atualização completa, que sempre migram até a última
/// versão antes de ler pelo modelo (<see cref="MigrarAteAUltimaAsync"/> e <see cref="NovoContexto"/>).
/// </summary>
public sealed class BancoDeMigracao : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18").Build();

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    /// <summary>Aplica (ou desfaz) as migrations até a migration alvo, pelo nome completo (ex.: "20261226164052_Recorrencias").</summary>
    public async Task MigrarParaAsync(string migration)
    {
        await using var db = NovoContexto();
        await db.GetService<IMigrator>().MigrateAsync(migration);
    }

    /// <summary>
    /// Aplica todas as migrations até a ÚLTIMA. Só para os testes de atualização completa
    /// (<see cref="AtualizacaoCompletaTests"/>), que leem pela aplicação depois disso.
    /// </summary>
    public async Task MigrarAteAUltimaAsync()
    {
        await using var db = NovoContexto();
        await db.Database.MigrateAsync();
    }

    /// <summary>
    /// Contexto da aplicação (modelo atual). Só vale com o banco na última migration (<see cref="MigrarAteAUltimaAsync"/>);
    /// os testes de uma migration específica nunca o usam.
    /// </summary>
    public AppDbContext NovoContexto() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_container.GetConnectionString()).Options);

    /// <summary>Conexão aberta com o banco; quem chama a descarta.</summary>
    public async Task<NpgsqlConnection> AbrirConexaoAsync()
    {
        var conexao = new NpgsqlConnection(_container.GetConnectionString());
        await conexao.OpenAsync();
        return conexao;
    }

    /// <summary>Executa SQL literal (um ou mais comandos).</summary>
    public async Task ExecutarAsync(string sql)
    {
        await using var conexao = await AbrirConexaoAsync();
        await using var comando = new NpgsqlCommand(sql, conexao);
        await comando.ExecuteNonQueryAsync();
    }

    /// <summary>Linhas do SELECT, cada uma como array de valores (NULL vira null).</summary>
    public async Task<List<object?[]>> ConsultarAsync(string sql)
    {
        await using var conexao = await AbrirConexaoAsync();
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

    /// <summary>Linhas esperadas escritas à mão, no formato de <see cref="ConsultarAsync"/>: Linhas(["A", 1], ["B", 2]).</summary>
    public static List<object?[]> Linhas(params object?[][] linhas) => [.. linhas];

    /// <summary>Primeira coluna da primeira linha (NULL vira null).</summary>
    public async Task<object?> EscalarAsync(string sql)
    {
        await using var conexao = await AbrirConexaoAsync();
        await using var comando = new NpgsqlCommand(sql, conexao);
        var valor = await comando.ExecuteScalarAsync();
        return valor is DBNull ? null : valor;
    }

    /// <summary>Código SQLSTATE do erro do Postgres ao executar o SQL (ex.: <see cref="PostgresErrorCodes.CheckViolation"/>).</summary>
    public async Task<string> ErroAoExecutarAsync(string sql)
    {
        var erro = await Assert.ThrowsAsync<PostgresException>(() => ExecutarAsync(sql));
        return erro.SqlState;
    }

    /// <summary>Usuário mínimo do Identity (só as colunas obrigatórias), dono dos lançamentos do teste.</summary>
    public Task InserirUsuarioAsync(string id)
    {
        var email = $"{id}@exemplo.com";
        return ExecutarAsync($"""
            INSERT INTO "AspNetUsers" ("Id", "UserName", "NormalizedUserName", "Email", "NormalizedEmail",
                "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount")
            VALUES ('{id}', '{email}', '{email.ToUpperInvariant()}', '{email}', '{email.ToUpperInvariant()}',
                TRUE, FALSE, FALSE, TRUE, 0);
            """);
    }

    // Fatos de esquema (schema public).

    public async Task<bool> TabelaExisteAsync(string tabela) =>
        (long)(await EscalarAsync($"""
            SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = 'public' AND table_name = '{tabela}'
            """))! == 1;

    public async Task<bool> ColunaExisteAsync(string tabela, string coluna) =>
        await ColunaAsync(tabela, coluna) is not null;

    /// <summary>
    /// Tipo (como o information_schema descreve: "boolean", "uuid", "character varying", "numeric"...) e se aceita
    /// NULL; null quando a coluna não existe.
    /// </summary>
    public async Task<(string Tipo, bool Anulavel)?> ColunaAsync(string tabela, string coluna)
    {
        var linhas = await ConsultarAsync($"""
            SELECT data_type, is_nullable FROM information_schema.columns
            WHERE table_schema = 'public' AND table_name = '{tabela}' AND column_name = '{coluna}'
            """);
        return linhas.Count == 0 ? null : ((string)linhas[0][0]!, (string)linhas[0][1]! == "YES");
    }

    /// <summary>Restrição da tabela pelo nome (CHECK, FOREIGN KEY, PRIMARY KEY...), pelo information_schema.</summary>
    public async Task<bool> RestricaoExisteAsync(string tabela, string restricao) =>
        (long)(await EscalarAsync($"""
            SELECT COUNT(*) FROM information_schema.table_constraints
            WHERE table_schema = 'public' AND table_name = '{tabela}' AND constraint_name = '{restricao}'
            """))! == 1;

    /// <summary>
    /// Se existe índice ÚNICO na tabela exatamente com estas colunas, nesta ordem. O EF cria índice único com
    /// CREATE UNIQUE INDEX, que o information_schema não lista: a consulta vai ao pg_catalog.
    /// </summary>
    public async Task<bool> IndiceUnicoExisteAsync(string tabela, params string[] colunas)
    {
        var lista = string.Join(",", colunas);
        return (long)(await EscalarAsync($"""
            SELECT COUNT(*) FROM pg_index i
            JOIN pg_class t ON t.oid = i.indrelid
            JOIN pg_namespace n ON n.oid = t.relnamespace
            WHERE n.nspname = 'public' AND t.relname = '{tabela}' AND i.indisunique AND NOT i.indisprimary
              AND (SELECT string_agg(a.attname, ',' ORDER BY k.ordem)
                   FROM unnest(i.indkey) WITH ORDINALITY AS k(attnum, ordem)
                   JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = k.attnum) = '{lista}'
            """))! == 1;
    }
}
