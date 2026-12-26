using FinancialControl.Domain.Cartoes;
using FinancialControl.Domain.Compras;
using FinancialControl.Domain.Despesas;
using FinancialControl.Domain.Faturas;
using FinancialControl.Domain.Receitas;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Tests;

/// <summary>
/// Regras da fatura (US09), sem banco. Datas, valores e situações esperados escritos à mão.
/// Cenário base: cartão A (fechamento 10, vencimento 17), compra de 250,00 em 3x em 09/12/2026.
/// </summary>
public class FaturaTests
{
    private const string Usuario = "usuario-1";
    private static readonly Guid Alimentacao = new("0b6f4b3e-0001-4c3a-9a10-000000000004");

    private static readonly MesDeReferencia Dez2026 = new(2026, 12);
    private static readonly MesDeReferencia Jan2027 = new(2027, 1);
    private static readonly MesDeReferencia Fev2027 = new(2027, 2);
    private static readonly MesDeReferencia Mar2027 = new(2027, 3);

    private static DateOnly D(int ano, int mes, int dia) => new(ano, mes, dia);

    private static Compra CompraNo(Cartao cartao, decimal valor, int parcelas, DateOnly data, string descricao = "Geladeira",
        MesDeReferencia? mesFatura = null) =>
        Compra.Criar(cartao.UsuarioId, descricao, Alimentacao, valor, data, cartao, hoje: D(2027, 3, 31), mesFatura, parcelas);

    private static (Cartao Cartao, Compra Compra) CenarioBase()
    {
        var cartao = Cartao.Criar(Usuario, "Cartão A", 10, 17);
        return (cartao, CompraNo(cartao, 250.00m, 3, D(2026, 12, 9)));
    }

    private static Fatura FaturaDe(Cartao cartao, MesDeReferencia mes, params Compra[] compras) =>
        Fatura.Montar(cartao, mes, compras, pagamento: null)!;

    // ---- Datas e valor ----

    [Fact]
    public void Cenario_base_tem_tres_faturas_com_valor_fechamento_e_vencimento()
    {
        var (cartao, compra) = CenarioBase();

        var dez = FaturaDe(cartao, Dez2026, compra);
        var jan = FaturaDe(cartao, Jan2027, compra);
        var fev = FaturaDe(cartao, Fev2027, compra);

        Assert.Equal((83.34m, D(2026, 12, 10), D(2026, 12, 17)), (dez.Valor, dez.Fechamento, dez.Vencimento));
        Assert.Equal((83.33m, D(2027, 1, 10), D(2027, 1, 17)), (jan.Valor, jan.Fechamento, jan.Vencimento));
        Assert.Equal((83.33m, D(2027, 2, 10), D(2027, 2, 17)), (fev.Valor, fev.Fechamento, fev.Vencimento));
    }

    [Fact]
    public void Mes_sem_parcelas_nao_tem_fatura()
    {
        var (cartao, compra) = CenarioBase();

        Assert.Null(Fatura.Montar(cartao, new MesDeReferencia(2026, 11), [compra], null));
        Assert.Null(Fatura.Montar(cartao, Mar2027, [compra], null));
        Assert.Null(Fatura.Montar(cartao, Dez2026, [], null));
    }

    [Fact]
    public void Valor_da_fatura_e_a_soma_das_parcelas_de_varias_compras_do_cartao_no_mes()
    {
        var cartao = Cartao.Criar(Usuario, "Cartão A", 10, 17);
        var geladeira = CompraNo(cartao, 250.00m, 3, D(2026, 12, 9));
        var mercado = CompraNo(cartao, 120.55m, 1, D(2026, 12, 1), "Mercado");
        // 20/11 é depois do fechamento de 10/11: a 1ª parcela (0,01) já vence em 17/12, as outras em jan e fev.
        var tv = CompraNo(cartao, 0.03m, 3, D(2026, 11, 20), "TV");

        var dez = FaturaDe(cartao, Dez2026, geladeira, mercado, tv);

        // 83,34 + 120,55 + 0,01 = 203,90
        Assert.Equal(203.90m, dez.Valor);
        Assert.Equal(["TV", "Mercado", "Geladeira"], dez.Parcelas.Select(p => p.Compra.Descricao)); // por data da compra
        Assert.Equal([1, 1, 1], dez.Parcelas.Select(p => p.Parcela.Numero));
    }

    [Fact]
    public void Compras_de_outro_cartao_nao_entram_na_fatura()
    {
        var (cartao, compra) = CenarioBase();
        var outro = Cartao.Criar(Usuario, "Cartão B", 10, 17);
        var doOutro = CompraNo(outro, 500.00m, 1, D(2026, 12, 9));

        var dez = FaturaDe(cartao, Dez2026, compra, doOutro);

        Assert.Equal(83.34m, dez.Valor);
        Assert.Single(dez.Parcelas);
        Assert.Null(Fatura.Montar(cartao, Dez2026, [doOutro], null));
    }

    [Fact]
    public void Cartao_B_vencimento_menor_que_fechamento_fecha_no_mes_anterior()
    {
        var cartao = Cartao.Criar(Usuario, "Cartão B", 25, 5);
        var compra = CompraNo(cartao, 90.00m, 3, D(2026, 12, 20));

        Assert.Equal([30.00m, 30.00m, 30.00m], compra.Parcelas.Select(p => p.Valor));
        Assert.Equal([D(2027, 1, 5), D(2027, 2, 5), D(2027, 3, 5)], compra.Parcelas.Select(p => p.Vencimento));
        var jan = FaturaDe(cartao, Jan2027, compra);
        Assert.Equal((30.00m, D(2026, 12, 25), D(2027, 1, 5)), (jan.Valor, jan.Fechamento, jan.Vencimento));
    }

    [Fact]
    public void Cartao_C_fechamento_31_em_fevereiro_vira_o_ultimo_dia()
    {
        var cartao = Cartao.Criar(Usuario, "Cartão C", 31, 10);
        var compra = CompraNo(cartao, 50.00m, 1, D(2027, 2, 15));

        var mar = FaturaDe(cartao, Mar2027, compra);

        Assert.Equal((D(2027, 2, 28), D(2027, 3, 10)), (mar.Fechamento, mar.Vencimento));
    }

    [Fact]
    public void Cartao_D_vencimento_31_em_fevereiro_vence_no_ultimo_dia_e_fecha_no_mesmo_mes()
    {
        var cartao = Cartao.Criar(Usuario, "Cartão D", 10, 31);
        var compra = CompraNo(cartao, 50.00m, 1, D(2027, 2, 5));

        var fev = FaturaDe(cartao, Fev2027, compra);

        Assert.Equal((D(2027, 2, 10), D(2027, 2, 28)), (fev.Fechamento, fev.Vencimento));
    }

    [Theory]
    [InlineData(10, 17, 2026, 12, "2026-12-10", "2026-12-17")] // vencimento > fechamento: mesmo mês
    [InlineData(25, 5, 2027, 1, "2026-12-25", "2027-01-05")]  // vencimento < fechamento: mês anterior (vira o ano)
    [InlineData(10, 10, 2027, 1, "2026-12-10", "2027-01-10")] // iguais: mês anterior
    [InlineData(31, 10, 2027, 3, "2027-02-28", "2027-03-10")] // fechamento 31 em fevereiro
    [InlineData(31, 10, 2028, 3, "2028-02-29", "2028-03-10")] // ano bissexto
    [InlineData(10, 31, 2027, 2, "2027-02-10", "2027-02-28")] // vencimento 31 em fevereiro
    [InlineData(31, 31, 2027, 5, "2027-04-30", "2027-05-31")] // 31 em abril vira 30
    [InlineData(1, 1, 2027, 1, "2026-12-01", "2027-01-01")]
    public void Datas_da_fatura_pelos_dias_do_cartao(int fechamento, int vencimento, int ano, int mes,
        string fechamentoEsperado, string vencimentoEsperado)
    {
        var cartao = Cartao.Criar(Usuario, "Cartão", fechamento, vencimento);

        var datas = Fatura.DatasDe(cartao, new MesDeReferencia(ano, mes));

        Assert.Equal(DateOnly.Parse(fechamentoEsperado), datas.Fechamento);
        Assert.Equal(DateOnly.Parse(vencimentoEsperado), datas.Vencimento);
    }

    [Fact]
    public void Datas_da_fatura_batem_com_o_vencimento_calculado_para_a_compra()
    {
        // Compra no dia do fechamento vai para a fatura seguinte; um dia antes, para a que fecha nesse dia.
        var cartao = Cartao.Criar(Usuario, "Cartão A", 10, 17);
        var vespera = CompraNo(cartao, 10.00m, 1, D(2026, 12, 9));
        var noFechamento = CompraNo(cartao, 10.00m, 1, D(2026, 12, 10));

        Assert.Equal(D(2026, 12, 17), FaturaDe(cartao, Dez2026, vespera).Vencimento);
        Assert.Equal(D(2027, 1, 17), FaturaDe(cartao, Jan2027, noFechamento).Vencimento);
        Assert.Null(Fatura.Montar(cartao, Dez2026, [noFechamento], null));
    }

    // ---- Situação ----

    [Theory]
    [InlineData("2026-12-09", "Aberta")]
    [InlineData("2026-12-10", "Fechada")] // dia do fechamento
    [InlineData("2026-12-12", "Fechada")]
    [InlineData("2026-12-17", "Fechada")] // dia do vencimento: ainda não atrasada
    [InlineData("2026-12-18", "Atrasada")]
    [InlineData("2026-12-26", "Atrasada")]
    public void Situacao_da_fatura_de_dezembro_do_cartao_A(string hoje, string esperada)
    {
        var (cartao, compra) = CenarioBase();

        Assert.Equal(Enum.Parse<SituacaoFatura>(esperada), FaturaDe(cartao, Dez2026, compra).SituacaoEm(DateOnly.Parse(hoje)));
    }

    [Fact]
    public void Em_26_12_2026_janeiro_e_fevereiro_do_cartao_A_estao_abertas()
    {
        var (cartao, compra) = CenarioBase();
        var hoje = D(2026, 12, 26);

        Assert.Equal(SituacaoFatura.Atrasada, FaturaDe(cartao, Dez2026, compra).SituacaoEm(hoje));
        Assert.Equal(SituacaoFatura.Aberta, FaturaDe(cartao, Jan2027, compra).SituacaoEm(hoje));
        Assert.Equal(SituacaoFatura.Aberta, FaturaDe(cartao, Fev2027, compra).SituacaoEm(hoje));
    }

    [Theory]
    [InlineData("2026-12-24", "Aberta")]
    [InlineData("2026-12-25", "Fechada")]
    [InlineData("2026-12-26", "Fechada")]
    [InlineData("2027-01-05", "Fechada")]
    [InlineData("2027-01-06", "Atrasada")]
    public void Situacao_da_fatura_de_janeiro_do_cartao_B(string hoje, string esperada)
    {
        var cartao = Cartao.Criar(Usuario, "Cartão B", 25, 5);
        var compra = CompraNo(cartao, 90.00m, 3, D(2026, 12, 20));

        Assert.Equal(Enum.Parse<SituacaoFatura>(esperada), FaturaDe(cartao, Jan2027, compra).SituacaoEm(DateOnly.Parse(hoje)));
    }

    [Fact]
    public void Situacao_usa_os_dias_atuais_do_cartao_limitacao_conhecida()
    {
        // Compra lançada com fechamento 10: vence em 17/12. Depois o fechamento muda para 20 (vencimento 27):
        // a parcela não se move, mas o fechamento da fatura passa a ser 20/12 e a situação muda.
        var (cartao, compra) = CenarioBase();
        cartao.Alterar("Cartão A", 20, 27);

        var dez = FaturaDe(cartao, Dez2026, compra);

        Assert.Equal(D(2026, 12, 17), dez.Vencimento); // o gravado na parcela
        Assert.Equal(D(2026, 12, 20), dez.Fechamento);
        Assert.Equal(SituacaoFatura.Aberta, dez.SituacaoEm(D(2026, 12, 12)));
    }

    // ---- Pagar e desfazer ----

    [Fact]
    public void Pagar_a_fatura_fechada_trava_so_as_parcelas_dela_e_grava_o_valor_total()
    {
        var (cartao, compra) = CenarioBase();
        var dez = FaturaDe(cartao, Dez2026, compra);

        var pagamento = dez.Pagar(D(2026, 12, 26), hoje: D(2026, 12, 26));

        Assert.Equal([true, false, false], compra.Parcelas.Select(p => p.Travada));
        Assert.Equal((cartao.Id, D(2026, 12, 1), D(2026, 12, 26), 83.34m, Usuario),
            (pagamento.CartaoId, pagamento.MesFatura, pagamento.DataPagamento, pagamento.ValorPago, pagamento.UsuarioId));
        var paga = Fatura.Montar(cartao, Dez2026, [compra], pagamento)!;
        Assert.Equal(SituacaoFatura.Paga, paga.SituacaoEm(D(2026, 12, 26)));
        Assert.False(paga.PodePagar(D(2026, 12, 26)));
    }

    [Fact]
    public void Fatura_fechada_e_atrasada_podem_ser_pagas_aberta_nao()
    {
        var (cartao, compra) = CenarioBase();
        var dez = FaturaDe(cartao, Dez2026, compra);

        Assert.Null(dez.ValidarPagamento(D(2026, 12, 12), hoje: D(2026, 12, 12))); // Fechada
        Assert.Null(dez.ValidarPagamento(D(2026, 12, 26), hoje: D(2026, 12, 26))); // Atrasada
        Assert.Equal(ErroPagamentoFatura.FaturaAberta, dez.ValidarPagamento(D(2026, 12, 9), hoje: D(2026, 12, 9)));
        Assert.Equal(ErroPagamentoFatura.FaturaAberta,
            FaturaDe(cartao, Jan2027, compra).ValidarPagamento(D(2026, 12, 26), hoje: D(2026, 12, 26)));
        Assert.Throws<InvalidOperationException>(() =>
            FaturaDe(cartao, Jan2027, compra).Pagar(D(2026, 12, 26), D(2026, 12, 26)));
        Assert.All(compra.Parcelas, p => Assert.False(p.Travada));
    }

    [Fact]
    public void Data_do_pagamento_pode_ser_hoje_ou_passada_mas_nao_futura()
    {
        var (cartao, compra) = CenarioBase();
        var dez = FaturaDe(cartao, Dez2026, compra);

        Assert.Null(dez.ValidarPagamento(D(2026, 12, 26), hoje: D(2026, 12, 26)));
        Assert.Null(dez.ValidarPagamento(D(2026, 11, 1), hoje: D(2026, 12, 26)));
        Assert.Equal(ErroPagamentoFatura.DataFutura, dez.ValidarPagamento(D(2026, 12, 27), hoje: D(2026, 12, 26)));
    }

    [Fact]
    public void Fatura_paga_recusa_novo_pagamento()
    {
        var (cartao, compra) = CenarioBase();
        var pagamento = FaturaDe(cartao, Dez2026, compra).Pagar(D(2026, 12, 26), D(2026, 12, 26));
        var paga = Fatura.Montar(cartao, Dez2026, [compra], pagamento)!;

        Assert.Equal(ErroPagamentoFatura.JaPaga, paga.ValidarPagamento(D(2026, 12, 26), D(2026, 12, 26)));
    }

    [Fact]
    public void Desfazer_pagamento_destrava_as_parcelas_e_a_situacao_volta_a_ser_calculada()
    {
        var (cartao, compra) = CenarioBase();
        var pagamento = FaturaDe(cartao, Dez2026, compra).Pagar(D(2026, 12, 26), D(2026, 12, 26));
        var paga = Fatura.Montar(cartao, Dez2026, [compra], pagamento)!;

        Assert.Same(pagamento, paga.DesfazerPagamento());

        Assert.All(compra.Parcelas, p => Assert.False(p.Travada));
        Assert.Equal(SituacaoFatura.Atrasada, FaturaDe(cartao, Dez2026, compra).SituacaoEm(D(2026, 12, 26)));
    }

    [Fact]
    public void Desfazer_pagamento_de_fatura_nao_paga_e_recusado()
    {
        var (cartao, compra) = CenarioBase();

        Assert.Throws<InvalidOperationException>(() => FaturaDe(cartao, Dez2026, compra).DesfazerPagamento());
    }

    [Fact]
    public void Parcela_de_fatura_paga_nao_aceita_ajuste_e_a_compra_nao_muda_as_parcelas()
    {
        var (cartao, compra) = CenarioBase();
        FaturaDe(cartao, Dez2026, compra).Pagar(D(2026, 12, 26), D(2026, 12, 26));

        Assert.Equal(ErroAjusteParcela.ParcelaTravada, compra.AjustarParcela(1, 100.00m));
        Assert.True(compra.TemParcelaTravada);
        Assert.Throws<InvalidOperationException>(() =>
            compra.Alterar("Geladeira", Alimentacao, 300.00m, D(2026, 12, 9), cartao, D(2026, 12, 26), null, 3));

        compra.Alterar("Geladeira nova", Alimentacao, 250.00m, D(2026, 12, 9), cartao, D(2026, 12, 26), null, 3);
        Assert.Equal("Geladeira nova", compra.Descricao);
        Assert.Equal([83.34m, 83.33m, 83.33m], compra.Parcelas.Select(p => p.Valor));
    }

    [Fact]
    public void Pagamento_de_outra_fatura_e_recusado_ao_montar()
    {
        var (cartao, compra) = CenarioBase();
        var pagamentoDez = FaturaDe(cartao, Dez2026, compra).Pagar(D(2026, 12, 26), D(2026, 12, 26));

        Assert.Throws<ArgumentException>(() => Fatura.Montar(cartao, Jan2027, [compra], pagamentoDez));
    }
}

/// <summary>Saldo do mês com faturas pagas (US09). Valores esperados escritos à mão.</summary>
public class SaldoComFaturasPagasTests
{
    private const string Usuario = "usuario-1";
    private static readonly Guid Salario = new("0b6f4b3e-0001-4c3a-9a10-000000000001");
    private static readonly Guid Moradia = new("0b6f4b3e-0001-4c3a-9a10-000000000003");
    private static readonly Guid Alimentacao = new("0b6f4b3e-0001-4c3a-9a10-000000000004");
    private static readonly DateOnly Hoje = new(2026, 12, 26);
    private static readonly MesDeReferencia Dez2026 = new(2026, 12);
    private static readonly MesDeReferencia Jan2027 = new(2027, 1);

    /// <summary>
    /// Cenário de referência: receitas 3.000,00 recebida + 2.000,00 prevista; despesas 1.200,50 paga,
    /// 800,25 pendente e 300,00 atrasada; compra de 250,00 em 3x no cartão A (10, 17) em 09/12/2026.
    /// </summary>
    private static (List<Receita>, List<Despesa>, Cartao, Compra) Cenario()
    {
        var recebida = Receita.Criar(Usuario, "Salário", Salario, 3000.00m, new DateOnly(2026, 12, 5), StatusReceita.Recebida);
        var prevista = Receita.Criar(Usuario, "Bônus", Salario, 2000.00m, new DateOnly(2026, 12, 20), StatusReceita.Prevista);
        var paga = Despesa.Criar(Usuario, "Aluguel", Moradia, 1200.50m, new DateOnly(2026, 12, 10));
        paga.MarcarComoPaga(new DateOnly(2026, 12, 10), Hoje);
        var pendente = Despesa.Criar(Usuario, "Luz", Moradia, 800.25m, new DateOnly(2026, 12, 28));
        var atrasada = Despesa.Criar(Usuario, "Água", Moradia, 300.00m, new DateOnly(2026, 12, 15));
        var cartao = Cartao.Criar(Usuario, "Cartão A", 10, 17);
        var compra = Compra.Criar(Usuario, "Geladeira", Alimentacao, 250.00m, new DateOnly(2026, 12, 9), cartao, Hoje,
            quantidadeParcelas: 3);
        return ([recebida, prevista], [paga, pendente, atrasada], cartao, compra);
    }

    [Fact]
    public void Dezembro_antes_do_pagamento_projetado_2615_91_realizado_1799_50()
    {
        var (receitas, despesas, _, compra) = Cenario();

        var saldo = SaldoDoMes.Calcular(Usuario, Dez2026, receitas, despesas, [compra], Hoje, []);

        Assert.Equal((83.34m, 0.00m, 2615.91m, 1799.50m),
            (saldo.FaturasCartao, saldo.FaturasPagas, saldo.SaldoProjetado, saldo.SaldoRealizado));
    }

    [Fact]
    public void Dezembro_depois_de_pagar_a_fatura_projetado_igual_e_realizado_1716_16()
    {
        var (receitas, despesas, cartao, compra) = Cenario();
        var pagamento = Fatura.Montar(cartao, Dez2026, [compra], null)!.Pagar(Hoje, Hoje);

        var saldo = SaldoDoMes.Calcular(Usuario, Dez2026, receitas, despesas, [compra], Hoje, [pagamento]);

        Assert.Equal((83.34m, 83.34m, 2615.91m, 1716.16m),
            (saldo.FaturasCartao, saldo.FaturasPagas, saldo.SaldoProjetado, saldo.SaldoRealizado));
    }

    [Fact]
    public void Fatura_paga_entra_no_mes_do_vencimento_e_nao_no_mes_do_pagamento()
    {
        // Fatura de janeiro/2027 paga em 26/12/2026: entra no realizado de janeiro, não no de dezembro.
        var cartao = Cartao.Criar(Usuario, "Cartão B", 25, 5);
        var compra = Compra.Criar(Usuario, "Mercado", Alimentacao, 90.00m, new DateOnly(2026, 12, 20), cartao, Hoje,
            quantidadeParcelas: 3);
        var pagamento = Fatura.Montar(cartao, Jan2027, [compra], null)!.Pagar(Hoje, Hoje);

        var dez = SaldoDoMes.Calcular(Usuario, Dez2026, [], [], [compra], Hoje, [pagamento]);
        var jan = SaldoDoMes.Calcular(Usuario, Jan2027, [], [], [compra], Hoje, [pagamento]);

        Assert.Equal((0.00m, 0.00m, 0.00m), (dez.FaturasPagas, dez.SaldoProjetado, dez.SaldoRealizado));
        Assert.Equal((30.00m, 30.00m, -30.00m, -30.00m),
            (jan.FaturasCartao, jan.FaturasPagas, jan.SaldoProjetado, jan.SaldoRealizado));
    }

    [Fact]
    public void Janeiro_sem_outros_lancamentos_projetado_menos_83_33_e_realizado_zero()
    {
        var (receitas, despesas, cartao, compra) = Cenario();
        var pagamento = Fatura.Montar(cartao, Dez2026, [compra], null)!.Pagar(Hoje, Hoje);

        var saldo = SaldoDoMes.Calcular(Usuario, Jan2027, receitas, despesas, [compra], Hoje, [pagamento]);

        Assert.Equal((-83.33m, 0.00m), (saldo.SaldoProjetado, saldo.SaldoRealizado));
    }

    [Fact]
    public void Pagamento_de_fatura_de_outro_usuario_nao_entra_no_saldo()
    {
        var outro = Cartao.Criar("usuario-2", "Cartão", 10, 17);
        var compra = Compra.Criar("usuario-2", "TV", Alimentacao, 500.00m, new DateOnly(2026, 12, 9), outro, Hoje);
        var pagamento = Fatura.Montar(outro, Dez2026, [compra], null)!.Pagar(Hoje, Hoje);

        var saldo = SaldoDoMes.Calcular(Usuario, Dez2026, [], [], [compra], Hoje, [pagamento]);

        Assert.Equal((0.00m, 0.00m, 0.00m), (saldo.FaturasCartao, saldo.FaturasPagas, saldo.SaldoRealizado));
    }
}
