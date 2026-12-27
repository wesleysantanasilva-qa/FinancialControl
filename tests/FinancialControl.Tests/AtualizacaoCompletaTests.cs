using FinancialControl.Domain.Despesas;
using FinancialControl.Domain.Receitas;
using FinancialControl.Domain.Recorrencias;
using Microsoft.EntityFrameworkCore;

namespace FinancialControl.Tests;

/// <summary>
/// Atualização completa: dados legados gravados por SQL na migration mais antiga que já tem todas as tabelas
/// principais (Recorrencias: despesas, receitas, cartões, compras, parcelas e recorrências) sobem até a ÚLTIMA
/// migration e são lidos pela aplicação (modelo atual). Como o destino é sempre a última versão, coluna nova de
/// uma migration futura não quebra estes testes. Cada teste usa um banco descartável próprio.
/// </summary>
public class AtualizacaoCompletaTests : IAsyncLifetime
{
    private const string VersaoLegada = "20261226164052_Recorrencias";

    private static readonly Guid Salario = new("0b6f4b3e-0001-4c3a-9a10-000000000001");
    private static readonly Guid Moradia = new("0b6f4b3e-0001-4c3a-9a10-000000000003");
    private static readonly Guid Alimentacao = new("0b6f4b3e-0001-4c3a-9a10-000000000004");
    private static readonly Guid Cartao = new("5a2b3c4d-0000-4000-8000-0000000000c1");
    private static readonly Guid Recorrencia = new("5a2b3c4d-0000-4000-8000-0000000000e1");
    private static readonly Guid Ocorrencia = new("5a2b3c4d-0000-4000-8000-0000000000d3");
    private static readonly Guid Compra = new("5a2b3c4d-0000-4000-8000-0000000000a1");
    private const string Usuario = "usuario-atualizacao-completa";

    private readonly BancoDeMigracao _banco = new();

    public Task InitializeAsync() => _banco.InitializeAsync();

    public Task DisposeAsync() => _banco.DisposeAsync();

    /// <summary>
    /// Na versão legada: despesa paga (Conta de luz, 180,45) e pendente (Condomínio, 650,00); receita recebida
    /// (Salário, 5000,00, sem mês de referência); recorrência de despesa (Internet, 99,90, dia 10) com a ocorrência
    /// de janeiro; compra de 1000,00 em 3x no cartão (fechamento 10, vencimento 17).
    /// </summary>
    private async Task MigrarComDadosLegadosAteAUltimaAsync()
    {
        await _banco.MigrarParaAsync(VersaoLegada);
        await _banco.InserirUsuarioAsync(Usuario);
        await _banco.ExecutarAsync($"""
            INSERT INTO "Despesas" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "Vencimento", "Status",
                "DataPagamento")
            VALUES (gen_random_uuid(), '{Usuario}', 'Conta de luz', '{Moradia}', 180.45, '2026-12-05', 2, '2026-12-04'),
                   (gen_random_uuid(), '{Usuario}', 'Condomínio', '{Moradia}', 650.00, '2026-12-15', 1, NULL);

            INSERT INTO "Receitas" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "Data", "Status")
            VALUES (gen_random_uuid(), '{Usuario}', 'Salário', '{Salario}', 5000.00, '2026-12-05', 2);

            INSERT INTO "Recorrencias" ("Id", "UsuarioId", "Tipo", "Descricao", "CategoriaId", "Valor", "DiaDoMes",
                "Inicio")
            VALUES ('{Recorrencia}', '{Usuario}', 1, 'Internet', '{Moradia}', 99.90, 10, '2027-01-10');

            INSERT INTO "Despesas" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "Vencimento", "Status",
                "RecorrenciaId", "MesOcorrencia", "AjustadaManualmente")
            VALUES ('{Ocorrencia}', '{Usuario}', 'Internet', '{Moradia}', 99.90, '2027-01-10', 1,
                '{Recorrencia}', '2027-01', FALSE);

            INSERT INTO "Cartoes" ("Id", "UsuarioId", "Nome", "NomeNormalizado", "DiaFechamento", "DiaVencimento", "Ativo")
            VALUES ('{Cartao}', '{Usuario}', 'Cartão A', 'CARTÃO A', 10, 17, TRUE);

            INSERT INTO "Compras" ("Id", "UsuarioId", "Descricao", "CategoriaId", "Valor", "DataCompra", "CartaoId")
            VALUES ('{Compra}', '{Usuario}', 'Notebook', '{Alimentacao}', 1000.00, '2026-12-09', '{Cartao}');

            INSERT INTO "Parcelas" ("Id", "CompraId", "Numero", "Valor", "Vencimento", "Travada")
            VALUES (gen_random_uuid(), '{Compra}', 1, 333.34, '2026-12-17', FALSE),
                   (gen_random_uuid(), '{Compra}', 2, 333.33, '2027-01-17', FALSE),
                   (gen_random_uuid(), '{Compra}', 3, 333.33, '2027-02-17', FALSE);
            """);

        await _banco.MigrarAteAUltimaAsync();
    }

    [Fact]
    public async Task Despesas_legadas_mantem_status_valores_e_a_ocorrencia_ganha_a_marca_de_recorrencia()
    {
        await MigrarComDadosLegadosAteAUltimaAsync();

        await using var db = _banco.NovoContexto();
        var despesas = await db.Despesas.OrderBy(d => d.Descricao).ToListAsync();

        Assert.Equal(
            [
                ("Condomínio", StatusDespesa.Pendente, 650.00m, (DateOnly?)null, false),
                ("Conta de luz", StatusDespesa.Paga, 180.45m, new DateOnly(2026, 12, 4), false),
                ("Internet", StatusDespesa.Pendente, 99.90m, null, true),
            ],
            despesas.Select(d => (d.Descricao, d.Status, d.Valor, d.DataPagamento, d.VeioDeRecorrencia)));
        var ocorrencia = despesas.Single(d => d.Id == Ocorrencia);
        Assert.Equal((Recorrencia, "2027-01", false, new DateOnly(2027, 1, 10)),
            (ocorrencia.RecorrenciaId, ocorrencia.MesOcorrencia?.ToString(), ocorrencia.AjustadaManualmente,
                ocorrencia.Vencimento));
    }

    [Fact]
    public async Task Receita_legada_continua_recebida_com_o_valor_e_o_mes_da_data()
    {
        await MigrarComDadosLegadosAteAUltimaAsync();

        await using var db = _banco.NovoContexto();
        var receita = await db.Receitas.SingleAsync();

        Assert.Equal(("Salário", StatusReceita.Recebida, 5000.00m, "2026-12", (Guid?)null, false),
            (receita.Descricao, receita.Status, receita.Valor, receita.MesEfetivo.ToString(), receita.RecorrenciaId,
                receita.AjustadaManualmente));
    }

    [Fact]
    public async Task Recorrencia_legada_fica_com_dia_fixo_e_mesmo_mes()
    {
        await MigrarComDadosLegadosAteAUltimaAsync();

        await using var db = _banco.NovoContexto();
        var recorrencia = await db.Recorrencias.SingleAsync();

        Assert.Equal(
            (TipoRecorrencia.Despesa, "Internet", 99.90m, RegraDoDia.DiaFixo, (int?)10, ReferenciaDaReceita.MesmoMes,
                new DateOnly(2027, 1, 10), (DateOnly?)null),
            (recorrencia.Tipo, recorrencia.Descricao, recorrencia.Valor, recorrencia.RegraDoDia, recorrencia.DiaDoMes,
                recorrencia.ReferenciaDaReceita, recorrencia.Inicio, recorrencia.Fim));
    }

    [Fact]
    public async Task Compra_legada_mantem_as_parcelas_e_a_soma_e_igual_ao_total()
    {
        await MigrarComDadosLegadosAteAUltimaAsync();

        await using var db = _banco.NovoContexto();
        var compra = await db.Compras.Include(c => c.Parcelas).SingleAsync();
        var parcelas = compra.Parcelas.OrderBy(p => p.Numero).ToList();

        Assert.Equal(("Notebook", 1000.00m, 3, false), (compra.Descricao, compra.Valor, compra.QuantidadeParcelas,
            compra.VeioDeRecorrencia));
        Assert.Equal(
            [
                (1, 333.34m, new DateOnly(2026, 12, 17), false),
                (2, 333.33m, new DateOnly(2027, 1, 17), false),
                (3, 333.33m, new DateOnly(2027, 2, 17), false),
            ],
            parcelas.Select(p => (p.Numero, p.Valor, p.Vencimento, p.Travada)));
        Assert.Equal(1000.00m, parcelas.Sum(p => p.Valor));
        Assert.Equal(new DateOnly(2026, 12, 17), compra.VencimentoFatura);
    }

    [Fact]
    public async Task Compra_legada_fica_nao_estornada_e_sem_creditos_depois_da_atualizacao()
    {
        await MigrarComDadosLegadosAteAUltimaAsync();

        await using var db = _banco.NovoContexto();
        var compra = await db.Compras.Include(c => c.Parcelas).SingleAsync();

        Assert.Equal((false, (DateOnly?)null, 0.00m, 0, 3),
            (compra.Estornada, compra.EstornadaEm, compra.CreditoGerado, compra.ParcelasRemovidas,
                compra.QuantidadeParcelas));
        Assert.Empty(await db.CreditosEstorno.ToListAsync());
    }
}
