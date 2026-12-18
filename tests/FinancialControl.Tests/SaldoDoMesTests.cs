using FinancialControl.Domain.Despesas;
using FinancialControl.Domain.Receitas;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Tests;

/// <summary>
/// Os valores esperados foram calculados à mão e ficam escritos nos testes (com a conta no comentário).
/// Nenhum teste recalcula o resultado com o código testado.
/// </summary>
public class SaldoDoMesTests
{
    private const string Usuario = "usuario-1";
    private const string Outro = "usuario-2";
    private static readonly Guid Categoria = Guid.NewGuid();
    private static readonly DateOnly Hoje = new(2026, 12, 17);
    private static readonly MesDeReferencia Dezembro = new(2026, 12);
    private static readonly MesDeReferencia Janeiro = new(2027, 1);

    private static Receita Receita(decimal valor, DateOnly data, StatusReceita status, string usuario = Usuario) =>
        Domain.Receitas.Receita.Criar(usuario, "Receita", Categoria, valor, data, status);

    private static Receita Recebida(decimal valor, DateOnly? data = null, string usuario = Usuario) =>
        Receita(valor, data ?? new DateOnly(2026, 12, 5), StatusReceita.Recebida, usuario);

    private static Receita Prevista(decimal valor, DateOnly? data = null, string usuario = Usuario) =>
        Receita(valor, data ?? new DateOnly(2026, 12, 20), StatusReceita.Prevista, usuario);

    private static Despesa Pendente(decimal valor, DateOnly? vencimento = null, string usuario = Usuario) =>
        Despesa.Criar(usuario, "Despesa", Categoria, valor, vencimento ?? new DateOnly(2026, 12, 20));

    private static Despesa Atrasada(decimal valor, DateOnly? vencimento = null) =>
        Despesa.Criar(Usuario, "Despesa", Categoria, valor, vencimento ?? new DateOnly(2026, 12, 15));

    private static Despesa Paga(decimal valor, DateOnly? vencimento = null, string usuario = Usuario)
    {
        var d = Despesa.Criar(usuario, "Despesa", Categoria, valor, vencimento ?? new DateOnly(2026, 12, 10));
        d.MarcarComoPaga(new DateOnly(2026, 12, 10), Hoje);
        return d;
    }

    private static SaldoDoMes Calcular(MesDeReferencia mes, IEnumerable<Receita>? receitas = null,
        IEnumerable<Despesa>? despesas = null) =>
        SaldoDoMes.Calcular(Usuario, mes, receitas ?? [], despesas ?? [], Hoje);

    // ---- Cenário de referência ----

    [Fact]
    public void Cenario_de_referencia_da_projetado_2699_25_e_realizado_1799_50()
    {
        var saldo = Calcular(Dezembro,
            [Recebida(3000.00m), Prevista(2000.00m)],
            [Paga(1200.50m), Pendente(800.25m), Atrasada(300.00m)]);

        Assert.Equal(2000.00m, saldo.ReceitasPrevistas);
        Assert.Equal(3000.00m, saldo.ReceitasRecebidas);
        Assert.Equal(5000.00m, saldo.TotalReceitas);      // 3000,00 + 2000,00
        Assert.Equal(800.25m, saldo.DespesasPendentes);
        Assert.Equal(300.00m, saldo.DespesasAtrasadas);
        Assert.Equal(1200.50m, saldo.DespesasPagas);
        Assert.Equal(2300.75m, saldo.TotalDespesas);      // 1200,50 + 800,25 + 300,00
        Assert.Equal(2699.25m, saldo.SaldoProjetado);     // 5000,00 − 2300,75
        Assert.Equal(1799.50m, saldo.SaldoRealizado);     // 3000,00 − 1200,50
    }

    [Fact]
    public void Despesa_atrasada_entra_no_projetado_mas_nao_no_realizado()
    {
        var saldo = Calcular(Dezembro, [Recebida(1000.00m)], [Atrasada(300.00m)]);

        Assert.Equal(700.00m, saldo.SaldoProjetado);   // 1000,00 − 300,00
        Assert.Equal(1000.00m, saldo.SaldoRealizado);  // 1000,00 − 0
    }

    [Fact]
    public void Receita_prevista_entra_no_projetado_mas_nao_no_realizado()
    {
        var saldo = Calcular(Dezembro, [Prevista(450.00m)]);

        Assert.Equal(450.00m, saldo.SaldoProjetado);
        Assert.Equal(0.00m, saldo.SaldoRealizado);
    }

    // ---- Pendente x atrasada ----

    [Fact]
    public void Despesa_que_vence_hoje_e_pendente_e_a_de_ontem_e_atrasada()
    {
        var saldo = Calcular(Dezembro, despesas:
            [Pendente(10.00m, new DateOnly(2026, 12, 17)), Pendente(20.00m, new DateOnly(2026, 12, 16))]);

        Assert.Equal(10.00m, saldo.DespesasPendentes);
        Assert.Equal(20.00m, saldo.DespesasAtrasadas);
        Assert.Equal(-30.00m, saldo.SaldoProjetado);
    }

    [Fact]
    public void Despesa_paga_com_vencimento_passado_conta_como_paga_e_nao_atrasada()
    {
        var saldo = Calcular(Dezembro, despesas: [Paga(75.00m, new DateOnly(2026, 12, 1))]);

        Assert.Equal(75.00m, saldo.DespesasPagas);
        Assert.Equal(0.00m, saldo.DespesasAtrasadas);
        Assert.Equal(-75.00m, saldo.SaldoRealizado);
    }

    // ---- Centavos ----

    [Fact]
    public void Centavos_somam_sem_erro_de_arredondamento()
    {
        var saldo = Calcular(Dezembro, [Recebida(0.10m), Recebida(0.20m)]);

        Assert.Equal(0.30m, saldo.ReceitasRecebidas);
        Assert.Equal(0.30m, saldo.SaldoProjetado);
        Assert.Equal(0.30m, saldo.SaldoRealizado);
    }

    [Fact]
    public void Dez_despesas_de_10_centavos_somam_exatamente_1_real()
    {
        var despesas = Enumerable.Range(0, 10).Select(_ => Pendente(0.10m)).ToList();

        var saldo = Calcular(Dezembro, [Recebida(1.00m)], despesas);

        Assert.Equal(1.00m, saldo.DespesasPendentes);
        Assert.Equal(0.00m, saldo.SaldoProjetado);   // 1,00 − 1,00
    }

    [Fact]
    public void Centavos_na_subtracao_dao_resultado_exato()
    {
        var saldo = Calcular(Dezembro, [Recebida(0.30m)], [Paga(0.10m), Paga(0.20m)]);

        Assert.Equal(0.00m, saldo.SaldoRealizado);   // 0,30 − (0,10 + 0,20)
    }

    // ---- Negativo ----

    [Fact]
    public void Saldo_negativo_e_permitido()
    {
        var saldo = Calcular(Dezembro, [Recebida(100.00m)], [Paga(250.75m)]);

        Assert.Equal(-150.75m, saldo.SaldoProjetado);   // 100,00 − 250,75
        Assert.Equal(-150.75m, saldo.SaldoRealizado);
    }

    [Fact]
    public void Projetado_negativo_com_realizado_positivo()
    {
        var saldo = Calcular(Dezembro, [Recebida(500.00m)], [Paga(200.00m), Pendente(400.00m)]);

        Assert.Equal(-100.00m, saldo.SaldoProjetado);   // 500,00 − (200,00 + 400,00)
        Assert.Equal(300.00m, saldo.SaldoRealizado);    // 500,00 − 200,00
    }

    // ---- Mês vazio ----

    [Fact]
    public void Mes_sem_lancamentos_tem_tudo_zerado()
    {
        var saldo = Calcular(Dezembro);

        Assert.Equal(new SaldoDoMes(Dezembro, 0m, 0m, 0m, 0m, 0m), saldo);
        Assert.Equal(0m, saldo.TotalReceitas);
        Assert.Equal(0m, saldo.TotalDespesas);
        Assert.Equal(0m, saldo.SaldoProjetado);
        Assert.Equal(0m, saldo.SaldoRealizado);
    }

    [Fact]
    public void Mes_sem_lancamentos_proprios_tem_saldo_zero_mesmo_com_lancamentos_em_outros_meses()
    {
        var saldo = Calcular(new MesDeReferencia(2026, 11), [Recebida(3000.00m)], [Paga(1200.50m)]);

        Assert.Equal(0m, saldo.SaldoProjetado);
        Assert.Equal(0m, saldo.SaldoRealizado);
    }

    // ---- Virada de mês ----

    [Fact]
    public void Receita_em_31_12_e_despesa_em_01_01_caem_em_meses_diferentes()
    {
        Receita[] receitas = [Prevista(500.00m, new DateOnly(2026, 12, 31))];
        Despesa[] despesas = [Pendente(200.00m, new DateOnly(2027, 1, 1))];

        var dezembro = Calcular(Dezembro, receitas, despesas);
        var janeiro = Calcular(Janeiro, receitas, despesas);

        Assert.Equal(500.00m, dezembro.TotalReceitas);
        Assert.Equal(0m, dezembro.TotalDespesas);
        Assert.Equal(500.00m, dezembro.SaldoProjetado);

        Assert.Equal(0m, janeiro.TotalReceitas);
        Assert.Equal(200.00m, janeiro.TotalDespesas);
        Assert.Equal(-200.00m, janeiro.SaldoProjetado);
    }

    [Fact]
    public void Despesa_entra_pelo_mes_do_vencimento_e_nao_pelo_do_pagamento()
    {
        // Vence em 05/01/2027, mas foi paga antes, em 10/12/2026.
        var paga = Paga(90.00m, new DateOnly(2027, 1, 5));

        Assert.Equal(0m, Calcular(Dezembro, despesas: [paga]).DespesasPagas);
        Assert.Equal(90.00m, Calcular(Janeiro, despesas: [paga]).DespesasPagas);
    }

    // ---- Isolamento ----

    [Fact]
    public void Lancamentos_de_outro_usuario_nao_entram_na_conta()
    {
        var saldo = Calcular(Dezembro,
            [Recebida(1000.00m), Recebida(9999.99m, usuario: Outro), Prevista(8888.88m, usuario: Outro)],
            [Pendente(400.00m), Paga(7777.77m, usuario: Outro), Pendente(6666.66m, usuario: Outro)]);

        Assert.Equal(1000.00m, saldo.TotalReceitas);
        Assert.Equal(400.00m, saldo.TotalDespesas);
        Assert.Equal(600.00m, saldo.SaldoProjetado);   // 1000,00 − 400,00
        Assert.Equal(1000.00m, saldo.SaldoRealizado);
    }

    // ---- Mês de referência ----

    [Theory]
    [InlineData("2026-12", 2026, 12)]
    [InlineData("2027-01", 2027, 1)]
    [InlineData(" 2026-02 ", 2026, 2)]
    [InlineData("0001-01", 1, 1)]
    [InlineData("9999-12", 9999, 12)]
    public void Mes_no_formato_AAAA_MM_e_aceito(string texto, int ano, int mes)
    {
        Assert.True(MesDeReferencia.TentarLer(texto, out var lido));
        Assert.Equal(new MesDeReferencia(ano, mes), lido);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("2026-13")]
    [InlineData("2026-00")]
    [InlineData("2026-1")]
    [InlineData("26-12")]
    [InlineData("02026-12")]
    [InlineData("2026/12")]
    [InlineData("12-2026")]
    [InlineData("2026-12-01")]
    [InlineData("0000-01")]
    [InlineData("abcd-ef")]
    [InlineData("+202-12")]
    [InlineData("２０２６-12")] // dígitos de largura total
    [InlineData("dezembro")]
    public void Mes_fora_do_formato_e_recusado(string? texto) =>
        Assert.False(MesDeReferencia.TentarLer(texto, out _));

    [Fact]
    public void Mes_de_referencia_vira_texto_AAAA_MM() =>
        Assert.Equal("2027-01", Janeiro.ToString());

    [Fact]
    public void Mes_de_uma_data_e_o_do_calendario() =>
        Assert.Equal(Janeiro, MesDeReferencia.De(new DateOnly(2027, 1, 31)));
}
