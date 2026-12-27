using FinancialControl.Domain.Cartoes;
using FinancialControl.Domain.Compras;
using FinancialControl.Domain.Despesas;
using FinancialControl.Domain.Faturas;
using FinancialControl.Domain.Planejamento;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Tests;

/// <summary>
/// Regras do estorno de compra no cartão (US10), sem banco: classificação das parcelas, crédito, abatimento dos
/// créditos nas faturas, quitação por crédito e efeito no planejamento. Valores esperados escritos à mão.
/// Cartão A: fecha dia 10 e vence dia 17.
/// </summary>
public class EstornoTests
{
    private const string Usuario = "usuario-1";
    private static readonly Guid Eletronicos = Guid.NewGuid();
    private static readonly Guid Mercado = Guid.NewGuid();
    private static readonly Guid Contas = Guid.NewGuid();

    private static readonly MesDeReferencia Dez2026 = new(2026, 12);
    private static readonly MesDeReferencia Jan2027 = new(2027, 1);
    private static readonly MesDeReferencia Fev2027 = new(2027, 2);
    private static readonly MesDeReferencia Mar2027 = new(2027, 3);
    private static readonly MesDeReferencia Abr2027 = new(2027, 4);
    private static readonly MesDeReferencia Mai2027 = new(2027, 5);

    private static DateOnly D(int ano, int mes, int dia) => new(ano, mes, dia);

    private static Cartao CartaoA() => Cartao.Criar(Usuario, "Cartão A", 10, 17);

    private static Compra CompraNo(Cartao cartao, decimal valor, DateOnly data, int parcelas = 1,
        string descricao = "Compra", Guid? categoria = null) =>
        Compra.Criar(Usuario, descricao, categoria ?? Eletronicos, valor, data, cartao, hoje: data, quantidadeParcelas: parcelas);

    /// <summary>Situação por mês; os meses não informados ficam Abertos.</summary>
    private static Func<MesDeReferencia, SituacaoFatura> Situacoes(params (MesDeReferencia Mes, SituacaoFatura Situacao)[] s) =>
        mes => s.Where(x => x.Mes == mes).Select(x => (SituacaoFatura?)x.Situacao).FirstOrDefault() ?? SituacaoFatura.Aberta;

    private static CreditoEstorno Credito(Cartao cartao, decimal valor, DateOnly aPartirDe, DateOnly? estornadaEm = null,
        string descricao = "TV") =>
        CreditoEstorno.Criar(Usuario, Guid.NewGuid(), descricao, cartao.Id, Eletronicos, valor,
            estornadaEm ?? D(2027, 3, 20), aPartirDe);

    // =====================================================================================================
    // Classificação das parcelas e crédito
    // =====================================================================================================

    [Fact]
    public void Compra_de_300_em_3x_com_a_1a_parcela_paga_remove_2_e_gera_credito_de_100()
    {
        var cartao = CartaoA();
        // 09/12/2026: parcelas de 100,00 em 17/12/2026, 17/01/2027 e 17/02/2027.
        var celular = CompraNo(cartao, 300.00m, D(2026, 12, 9), parcelas: 3, descricao: "Celular");

        var (c, credito) = celular.Estornar(D(2026, 12, 20), Situacoes((Dez2026, SituacaoFatura.Paga)), D(2027, 1, 17));

        Assert.Equal((2, 200.00m, 1, 100.00m), (c.Removidas.Count, c.ValorRemovido, c.Cobradas.Count, c.Credito));
        Assert.Equal([(1, 100.00m, D(2026, 12, 17))], celular.Parcelas.Select(p => (p.Numero, p.Valor, p.Vencimento)));
        Assert.True(celular.Estornada);
        Assert.Equal((D(2026, 12, 20), 100.00m, 2, 3),
            (celular.EstornadaEm!.Value, celular.CreditoGerado, celular.ParcelasRemovidas, celular.QuantidadeParcelas));
        Assert.NotNull(credito);
        Assert.Equal((celular.Id, cartao.Id, Eletronicos, 100.00m, D(2026, 12, 20), D(2027, 1, 17), "Celular"),
            (credito.CompraId, credito.CartaoId, credito.CategoriaId, credito.Valor, credito.EstornadaEm,
                credito.APartirDe, credito.DescricaoDaCompra));
    }

    [Fact]
    public void Compra_de_100_em_3x_com_so_a_1a_cobrada_gera_credito_exato_de_33_34()
    {
        var cartao = CartaoA();
        // 33,34 + 33,33 + 33,33.
        var compra = CompraNo(cartao, 100.00m, D(2026, 12, 9), parcelas: 3);

        var (c, credito) = compra.Estornar(D(2026, 12, 20), Situacoes((Dez2026, SituacaoFatura.Paga)), D(2027, 1, 17));

        Assert.Equal((2, 66.66m, 33.34m), (c.Removidas.Count, c.ValorRemovido, c.Credito));
        Assert.Equal(33.34m, credito!.Valor);
    }

    [Fact]
    public void Todas_as_parcelas_em_faturas_abertas_sao_removidas_e_nao_ha_credito()
    {
        var cartao = CartaoA();
        var compra = CompraNo(cartao, 300.00m, D(2027, 3, 5), parcelas: 3);

        var (c, credito) = compra.Estornar(D(2027, 3, 8), Situacoes(), D(2027, 3, 17));

        Assert.Equal((3, 300.00m, 0, 0.00m), (c.Removidas.Count, c.ValorRemovido, c.Cobradas.Count, c.Credito));
        Assert.Null(credito);
        Assert.Empty(compra.Parcelas);
        Assert.Null(compra.VencimentoFatura);
        Assert.Null(compra.MesFatura);
        Assert.Equal((0.00m, 3, 3), (compra.CreditoGerado, compra.ParcelasRemovidas, compra.QuantidadeParcelas));
        Assert.True(compra.Estornada);
    }

    [Fact]
    public void Todas_as_parcelas_cobradas_geram_credito_do_total_sem_remover_nenhuma()
    {
        var cartao = CartaoA();
        var compra = CompraNo(cartao, 300.00m, D(2026, 12, 9), parcelas: 3);

        var (c, credito) = compra.Estornar(D(2027, 3, 20),
            Situacoes((Dez2026, SituacaoFatura.Paga), (Jan2027, SituacaoFatura.Paga), (Fev2027, SituacaoFatura.Paga)),
            D(2027, 4, 17));

        Assert.Equal((0, 0.00m, 3, 300.00m), (c.Removidas.Count, c.ValorRemovido, c.Cobradas.Count, c.Credito));
        Assert.Equal(300.00m, credito!.Valor);
        Assert.Equal(3, compra.Parcelas.Count);
    }

    [Fact]
    public void Parcelas_em_fatura_fechada_e_em_fatura_atrasada_contam_como_cobradas()
    {
        var cartao = CartaoA();
        var compra = CompraNo(cartao, 300.00m, D(2026, 12, 9), parcelas: 3);

        var c = compra.ClassificarEstorno(Situacoes((Dez2026, SituacaoFatura.Atrasada), (Jan2027, SituacaoFatura.Fechada)));

        Assert.Equal([1, 2], c.Cobradas.Select(p => p.Numero));
        Assert.Equal([3], c.Removidas.Select(p => p.Numero));
        Assert.Equal((200.00m, 100.00m), (c.Credito, c.ValorRemovido));
        Assert.False(compra.Estornada); // a classificação (prévia) não muda nada
        Assert.Equal(3, compra.Parcelas.Count);
    }

    [Fact]
    public void Parcela_travada_conta_como_cobrada_mesmo_que_a_situacao_venha_aberta()
    {
        var cartao = CartaoA();
        var compra = CompraNo(cartao, 300.00m, D(2026, 12, 9), parcelas: 3);
        compra.ObterParcela(1)!.Travar();

        var c = compra.ClassificarEstorno(Situacoes());

        Assert.Equal((1, 100.00m), (c.Cobradas.Count, c.Credito));
    }

    [Fact]
    public void Previa_e_estorno_dao_a_mesma_classificacao()
    {
        var cartao = CartaoA();
        var compra = CompraNo(cartao, 100.00m, D(2026, 12, 9), parcelas: 3);
        var situacao = Situacoes((Dez2026, SituacaoFatura.Paga));

        var previa = compra.ClassificarEstorno(situacao);
        var (real, _) = compra.Estornar(D(2026, 12, 20), situacao, D(2027, 1, 17));

        Assert.Equal((previa.ValorRemovido, previa.Credito, previa.Removidas.Count, previa.Cobradas.Count),
            (real.ValorRemovido, real.Credito, real.Removidas.Count, real.Cobradas.Count));
    }

    [Fact]
    public void Compra_ja_estornada_nao_pode_ser_estornada_de_novo()
    {
        var cartao = CartaoA();
        var compra = CompraNo(cartao, 50.00m, D(2027, 3, 5));
        compra.Estornar(D(2027, 3, 8), Situacoes(), D(2027, 3, 17));

        Assert.Equal(ErroEstorno.JaEstornada, compra.ValidarEstorno(D(2027, 3, 8)));
        Assert.Throws<InvalidOperationException>(() => compra.Estornar(D(2027, 3, 8), Situacoes(), D(2027, 3, 17)));
    }

    [Fact]
    public void Compra_com_data_depois_de_hoje_nao_pode_ser_estornada_mas_a_de_hoje_pode()
    {
        var cartao = CartaoA();
        var compra = CompraNo(cartao, 50.00m, D(2027, 3, 5));

        Assert.Equal(ErroEstorno.CompraFutura, compra.ValidarEstorno(D(2027, 3, 4)));
        Assert.Null(compra.ValidarEstorno(D(2027, 3, 5)));
    }

    [Fact]
    public void Compra_estornada_nao_pode_ser_alterada_nem_ter_parcela_ajustada()
    {
        var cartao = CartaoA();
        var compra = CompraNo(cartao, 300.00m, D(2026, 12, 9), parcelas: 3);
        compra.Estornar(D(2026, 12, 20), Situacoes((Dez2026, SituacaoFatura.Paga)), D(2027, 1, 17));

        Assert.False(compra.PodeAjustarParcela(1));
        Assert.Throws<InvalidOperationException>(() => compra.AjustarParcela(1, 50.00m));
        Assert.Throws<InvalidOperationException>(() =>
            compra.Alterar("Outra", Eletronicos, 300.00m, D(2026, 12, 9), cartao, D(2026, 12, 20), quantidadeParcelas: 3));
    }

    [Fact]
    public void Credito_de_valor_zero_ou_negativo_nao_existe()
    {
        var cartao = CartaoA();
        Assert.Throws<ArgumentOutOfRangeException>(() => Credito(cartao, 0.00m, D(2027, 4, 17)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Credito(cartao, -1.00m, D(2027, 4, 17)));
    }

    // =====================================================================================================
    // Aplicação dos créditos nas faturas
    // =====================================================================================================

    [Fact]
    public void Bruto_600_com_credito_500_aplica_500_e_o_liquido_e_100()
    {
        var cartao = CartaoA();
        var compra = CompraNo(cartao, 600.00m, D(2027, 3, 15)); // fatura 17/04/2027
        var credito = Credito(cartao, 500.00m, D(2027, 4, 17));
        var bruta = Fatura.Montar(cartao, Abr2027, [compra], null)!;

        var aplicacao = AplicacaoDeCreditos.Calcular([bruta.ParaCredito()], [credito]);
        var fatura = Fatura.Montar(cartao, Abr2027, [compra], null, aplicacao.AplicadosEm(Abr2027))!;

        Assert.Equal((600.00m, 500.00m, 100.00m), (fatura.ValorBruto, fatura.CreditoAplicado, fatura.Valor));
        Assert.Equal([(credito.Id, 500.00m)], fatura.CreditosAplicados.Select(c => (c.Credito.Id, c.Valor)));
        Assert.Equal(0.00m, aplicacao.Pendente);
    }

    [Fact]
    public void Credito_de_500_sobre_bruto_200_zera_a_fatura_e_os_300_restantes_vao_para_a_seguinte_de_400()
    {
        var credito = Credito(CartaoA(), 500.00m, D(2027, 4, 17));

        var a = AplicacaoDeCreditos.Calcular(
            [new FaturaBruta(Mai2027, D(2027, 5, 17), 400.00m), new FaturaBruta(Abr2027, D(2027, 4, 17), 200.00m)],
            [credito]);

        Assert.Equal(200.00m, a.AplicadosEm(Abr2027).Sum(c => c.Valor)); // líquido 200 − 200 = 0,00
        Assert.Equal(300.00m, a.AplicadosEm(Mai2027).Sum(c => c.Valor)); // líquido 400 − 300 = 100,00
        Assert.Equal((0.00m, 0.00m), (a.SaldoDe(credito.Id), a.Pendente));
    }

    [Fact]
    public void Dois_creditos_sao_aplicados_por_ordem_de_criacao_e_a_sobra_fica_no_segundo()
    {
        var cartao = CartaoA();
        var creditoA = Credito(cartao, 300.00m, D(2027, 4, 17), estornadaEm: D(2027, 3, 18), descricao: "Compra A");
        var creditoB = Credito(cartao, 200.00m, D(2027, 4, 17), estornadaEm: D(2027, 3, 19), descricao: "Compra B");

        // A ordem em que os créditos chegam não importa: vale a data do estorno.
        var a = AplicacaoDeCreditos.Calcular([new FaturaBruta(Abr2027, D(2027, 4, 17), 400.00m)], [creditoB, creditoA]);

        Assert.Equal([("Compra A", 300.00m), ("Compra B", 100.00m)],
            a.AplicadosEm(Abr2027).Select(c => (c.Credito.DescricaoDaCompra, c.Valor)));
        Assert.Equal((0.00m, 100.00m, 100.00m), (a.SaldoDe(creditoA.Id), a.SaldoDe(creditoB.Id), a.Pendente));
    }

    [Fact]
    public void Sem_creditos_o_liquido_e_igual_ao_bruto()
    {
        var cartao = CartaoA();
        var compra = CompraNo(cartao, 250.00m, D(2027, 3, 15));

        var a = AplicacaoDeCreditos.Calcular([Fatura.Montar(cartao, Abr2027, [compra], null)!.ParaCredito()], []);
        var fatura = Fatura.Montar(cartao, Abr2027, [compra], null, a.AplicadosEm(Abr2027))!;

        Assert.Equal((250.00m, 0.00m, 250.00m), (fatura.ValorBruto, fatura.CreditoAplicado, fatura.Valor));
        Assert.Empty(fatura.CreditosAplicados);
        Assert.Equal(0.00m, a.Pendente);
    }

    [Fact]
    public void Credito_a_partir_de_um_vencimento_posterior_nao_e_aplicado_na_fatura_anterior()
    {
        var credito = Credito(CartaoA(), 100.00m, D(2027, 4, 17));

        var a = AplicacaoDeCreditos.Calcular(
            [new FaturaBruta(Mar2027, D(2027, 3, 17), 300.00m), new FaturaBruta(Abr2027, D(2027, 4, 17), 300.00m)],
            [credito]);

        Assert.Empty(a.AplicadosEm(Mar2027));
        Assert.Equal(100.00m, a.AplicadosEm(Abr2027).Single().Valor);
    }

    [Fact]
    public void Credito_que_sobra_sem_fatura_posterior_fica_a_utilizar()
    {
        var credito = Credito(CartaoA(), 500.00m, D(2027, 3, 17));

        var a = AplicacaoDeCreditos.Calcular([new FaturaBruta(Mar2027, D(2027, 3, 17), 300.00m)], [credito]);

        Assert.Equal(300.00m, a.AplicadosEm(Mar2027).Single().Valor);
        Assert.Equal(200.00m, a.Pendente);
    }

    [Fact]
    public void Credito_sem_nenhuma_fatura_fica_todo_a_utilizar()
    {
        var credito = Credito(CartaoA(), 120.00m, D(2027, 3, 17));

        Assert.Equal(120.00m, AplicacaoDeCreditos.Calcular([], [credito]).Pendente);
        Assert.Equal(0.00m, AplicacaoDeCreditos.Nenhuma.Pendente);
    }

    [Fact]
    public void Fatura_paga_antes_do_credito_nao_recebe_abatimento_e_a_paga_com_credito_mantem_o_que_tinha()
    {
        var cartao = CartaoA();
        var antiga = CompraNo(cartao, 300.00m, D(2027, 3, 5));    // fatura 17/03/2027, paga por 300,00
        var nova = CompraNo(cartao, 600.00m, D(2027, 3, 15));     // fatura 17/04/2027, paga por 100,00 (500 de crédito)
        var marco = Fatura.Montar(cartao, Mar2027, [antiga], null)!;
        var pagoMarco = marco.Pagar(D(2027, 3, 17), D(2027, 3, 17));
        var credito = Credito(cartao, 800.00m, D(2027, 3, 17));
        var abrilAntes = AplicacaoDeCreditos.Calcular(
            [new FaturaBruta(Abr2027, D(2027, 4, 17), 600.00m)], [Credito(cartao, 500.00m, D(2027, 4, 17))]);
        var pagoAbril = Fatura.Montar(cartao, Abr2027, [nova], null, abrilAntes.AplicadosEm(Abr2027))!
            .Pagar(D(2027, 5, 1), D(2027, 5, 1));

        var a = AplicacaoDeCreditos.Calcular(
            [
                Fatura.Montar(cartao, Mar2027, [antiga], pagoMarco)!.ParaCredito(),
                Fatura.Montar(cartao, Abr2027, [nova], pagoAbril)!.ParaCredito(),
            ], [credito]);

        Assert.Equal(100.00m, pagoAbril.ValorPago);         // pagou o líquido: 600 − 500
        Assert.Empty(a.AplicadosEm(Mar2027));                // paga por 300: limite 300 − 300 = 0
        Assert.Equal(500.00m, a.AplicadosEm(Abr2027).Single().Valor); // limite 600 − 100 = 500
        Assert.Equal(300.00m, a.Pendente);                  // 800 − 500
    }

    // =====================================================================================================
    // Quitação por crédito
    // =====================================================================================================

    private static Fatura FaturaComCredito(Cartao cartao, MesDeReferencia mes, Compra compra, decimal credito,
        DateOnly aPartirDe)
    {
        var c = Credito(cartao, credito, aPartirDe);
        var a = AplicacaoDeCreditos.Calcular([Fatura.Montar(cartao, mes, [compra], null)!.ParaCredito()], [c]);
        return Fatura.Montar(cartao, mes, [compra], null, a.AplicadosEm(mes))!;
    }

    [Fact]
    public void Fatura_fechada_com_bruto_300_e_liquido_zero_e_quitada_por_credito()
    {
        var cartao = CartaoA();
        var cafe = CompraNo(cartao, 300.00m, D(2027, 3, 1)); // fatura 17/03/2027, fecha 10/03
        var fatura = FaturaComCredito(cartao, Mar2027, cafe, 500.00m, D(2027, 3, 17));
        var hoje = D(2027, 3, 11);

        Assert.Equal((300.00m, 300.00m, 0.00m), (fatura.ValorBruto, fatura.CreditoAplicado, fatura.Valor));
        Assert.True(fatura.QuitadaPorCreditoEm(hoje));
        Assert.Equal(SituacaoFatura.Paga, fatura.SituacaoEm(hoje));
        Assert.False(fatura.Paga); // sem registro de pagamento
        Assert.False(fatura.PodePagar(hoje));
        Assert.True(fatura.BloqueiaParcelasEm(hoje));
        Assert.Equal(ErroPagamentoFatura.SemValorAPagar, fatura.ValidarPagamento(hoje, hoje));
        Assert.Throws<InvalidOperationException>(() => fatura.Pagar(hoje, hoje));
    }

    [Fact]
    public void Fatura_aberta_com_liquido_zero_continua_aberta()
    {
        var cartao = CartaoA();
        var cafe = CompraNo(cartao, 300.00m, D(2027, 3, 1));
        var fatura = FaturaComCredito(cartao, Mar2027, cafe, 500.00m, D(2027, 3, 17));
        var hoje = D(2027, 3, 8);

        Assert.Equal(0.00m, fatura.Valor);
        Assert.False(fatura.QuitadaPorCreditoEm(hoje));
        Assert.Equal(SituacaoFatura.Aberta, fatura.SituacaoEm(hoje));
        Assert.False(fatura.BloqueiaParcelasEm(hoje));
        Assert.Equal(ErroPagamentoFatura.FaturaAberta, fatura.ValidarPagamento(hoje, hoje));
    }

    [Fact]
    public void Fatura_vencida_so_fica_atrasada_com_liquido_maior_que_zero()
    {
        var cartao = CartaoA();
        var hoje = D(2027, 3, 20); // depois do vencimento 17/03
        var quitada = FaturaComCredito(cartao, Mar2027, CompraNo(cartao, 300.00m, D(2027, 3, 1)), 300.00m, D(2027, 3, 17));
        var comSaldo = FaturaComCredito(cartao, Mar2027, CompraNo(cartao, 300.00m, D(2027, 3, 1)), 299.99m, D(2027, 3, 17));

        Assert.Equal(SituacaoFatura.Paga, quitada.SituacaoEm(hoje));
        Assert.Equal(SituacaoFatura.Atrasada, comSaldo.SituacaoEm(hoje));
        Assert.Equal(0.01m, comSaldo.Valor);
    }

    [Fact]
    public void Pagar_fatura_com_credito_grava_o_valor_liquido()
    {
        var cartao = CartaoA();
        var fatura = FaturaComCredito(cartao, Abr2027, CompraNo(cartao, 600.00m, D(2027, 3, 15)), 500.00m, D(2027, 4, 17));

        var pagamento = fatura.Pagar(D(2027, 4, 12), D(2027, 4, 12));

        Assert.Equal(100.00m, pagamento.ValorPago);
    }

    [Fact]
    public void Parcelas_de_fatura_quitada_por_credito_nao_podem_ser_ajustadas()
    {
        var cartao = CartaoA();
        var compra = CompraNo(cartao, 300.00m, D(2026, 12, 9), parcelas: 3);
        var bloqueados = new HashSet<MesDeReferencia> { Dez2026 };

        Assert.True(compra.PodeAjustarParcela(1));
        Assert.False(compra.PodeAjustarParcela(1, bloqueados));
        Assert.True(compra.PodeAjustarParcela(2, bloqueados));
    }

    // =====================================================================================================
    // Saldo e planejamento com estorno
    // =====================================================================================================

    [Fact]
    public void Planejamento_de_abril_do_cenario_A_usa_o_liquido_no_consumo_e_o_bruto_nas_categorias()
    {
        var cartao = CartaoA();
        var hoje = D(2027, 3, 20);
        var mercado = CompraNo(cartao, 200.00m, D(2027, 3, 15), descricao: "Mercado do mês", categoria: Mercado);
        var notebook = CompraNo(cartao, 800.00m, D(2027, 3, 15), parcelas: 2, descricao: "Notebook");
        var luz = Despesa.Criar(Usuario, "Luz", Contas, 150.00m, D(2027, 4, 20));
        var credito = Credito(cartao, 500.00m, D(2027, 4, 17));
        var brutas = new[] { Abr2027, Mai2027 }
            .Select(m => Fatura.Montar(cartao, m, [mercado, notebook], null)!).ToList();
        var a = AplicacaoDeCreditos.Calcular(brutas.Select(f => f.ParaCredito()), [credito]);
        var abril = Fatura.Montar(cartao, Abr2027, [mercado, notebook], null, a.AplicadosEm(Abr2027))!;
        var receita = Domain.Receitas.Receita.Criar(Usuario, "Salário", Guid.NewGuid(), 1000.00m, D(2027, 4, 5),
            Domain.Receitas.StatusReceita.Prevista);

        var l = new LancamentosDoMes(Usuario, Abr2027, hoje, [receita], [luz], [mercado, notebook], [], [abril]);
        var resumo = ResumoDoMes.De(l.Saldo, 0m);
        var nomes = new Dictionary<Guid, string> { [Eletronicos] = "Eletrônicos", [Mercado] = "Mercado", [Contas] = "Contas" };
        var p = PlanejamentoDoMes.Montar(l, resumo, new ResumoDoMes(Mar2027, 0m, 0m, 0m, 0m), [cartao], nomes);

        Assert.Equal((150.00m, 100.00m, 250.00m), (resumo.ConsumoDespesas, resumo.ConsumoFaturas, resumo.Consumo));
        Assert.Equal(750.00m, resumo.SaldoProjetado);           // 1000 − 250
        Assert.Equal(100.00m, l.Saldo.FaturasCartao);           // líquido: 600 − 500
        Assert.Equal(25.00m, p.Comprometimento.PercentualConsumo);
        Assert.Equal([("Eletrônicos", 400.00m, 53.33m), ("Mercado", 200.00m, 26.67m), ("Contas", 150.00m, 20.00m)],
            p.Categorias.Select(c => (c.Nome, c.Valor, c.Percentual)));
        Assert.Equal((750.00m, 500.00m), (p.TotalBruto, p.Estornos));
        Assert.Equal((0.00m, 0.00m, 750.00m, 100.00m),
            (p.FixoVariavel.Fixo, p.FixoVariavel.PercentualFixo!.Value, p.FixoVariavel.Variavel,
                p.FixoVariavel.PercentualVariavel!.Value));
        Assert.Equal([("Fatura Cartão A", 100.00m), ("Luz", 150.00m)],
            p.Vencimentos.Itens.Select(i => (i.Descricao, i.Valor)));
        Assert.Equal(250.00m, p.Vencimentos.TotalAPagar);
        // Invariantes: categorias = bruto; fixo + variável = bruto; bruto − estornos = consumo.
        Assert.Equal(p.TotalBruto, p.Categorias.Sum(c => c.Valor));
        Assert.Equal(p.TotalBruto, p.FixoVariavel.Fixo + p.FixoVariavel.Variavel);
        Assert.Equal(resumo.Consumo, p.TotalBruto - p.Estornos);
    }

    [Fact]
    public void Fatura_quitada_por_credito_sai_dos_vencimentos_e_conta_zero_no_saldo()
    {
        var cartao = CartaoA();
        var hoje = D(2027, 3, 11);
        var cafe = CompraNo(cartao, 300.00m, D(2027, 3, 1), descricao: "Café", categoria: Mercado);
        var marco = FaturaComCredito(cartao, Mar2027, cafe, 500.00m, D(2027, 3, 17));

        var l = new LancamentosDoMes(Usuario, Mar2027, hoje, [], [], [cafe], [], [marco]);
        var p = PlanejamentoDoMes.Montar(l, ResumoDoMes.De(l.Saldo, 0m), new ResumoDoMes(Fev2027, 0m, 0m, 0m, 0m),
            [cartao], new Dictionary<Guid, string> { [Mercado] = "Mercado" });

        Assert.Equal(0.00m, l.Saldo.FaturasCartao);
        Assert.Empty(p.Vencimentos.Itens);
        Assert.Equal((300.00m, 300.00m), (p.TotalBruto, p.Estornos));
        Assert.Equal([("Mercado", 300.00m, 100.00m)], p.Categorias.Select(c => (c.Nome, c.Valor, c.Percentual)));
    }

    [Fact]
    public void Saldo_com_faturas_usa_o_valor_liquido_e_sem_faturas_soma_as_parcelas()
    {
        var cartao = CartaoA();
        var compra = CompraNo(cartao, 600.00m, D(2027, 3, 15));
        var abril = FaturaComCredito(cartao, Abr2027, compra, 500.00m, D(2027, 4, 17));

        var comFaturas = SaldoDoMes.Calcular(Usuario, Abr2027, [], [], [compra], D(2027, 3, 20), [], [abril]);
        var semFaturas = SaldoDoMes.Calcular(Usuario, Abr2027, [], [], [compra], D(2027, 3, 20), []);

        Assert.Equal((100.00m, -100.00m), (comFaturas.FaturasCartao, comFaturas.SaldoProjetado));
        Assert.Equal(600.00m, semFaturas.FaturasCartao);
    }
}
