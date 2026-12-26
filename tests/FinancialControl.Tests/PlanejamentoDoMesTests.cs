using FinancialControl.Domain.Cartoes;
using FinancialControl.Domain.Compras;
using FinancialControl.Domain.Despesas;
using FinancialControl.Domain.Faturas;
using FinancialControl.Domain.Planejamento;
using FinancialControl.Domain.Receitas;
using FinancialControl.Domain.Recorrencias;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Tests;

/// <summary>
/// Regras do planejamento mensal (US12), sem banco. Os valores esperados foram calculados à mão e ficam escritos nos
/// testes (com a conta no comentário); nenhum teste recalcula o resultado com o código testado.
/// </summary>
public class PlanejamentoDoMesTests
{
    private const string Usuario = "usuario-1";
    private static readonly DateOnly Hoje = new(2026, 12, 17);
    private static readonly MesDeReferencia Dezembro = new(2026, 12);
    private static readonly MesDeReferencia Novembro = new(2026, 11);
    private static readonly Guid CatReceita = Guid.NewGuid();
    private static readonly Guid Moradia = Guid.NewGuid();
    private static readonly Guid Lazer = Guid.NewGuid();
    private static readonly Guid Mercado = Guid.NewGuid();

    private static DateOnly D(int dia, int mes = 12, int ano = 2026) => new(ano, mes, dia);

    private static Despesa Despesa(decimal valor, DateOnly vencimento, Guid? categoria = null, string descricao = "Despesa") =>
        Domain.Despesas.Despesa.Criar(Usuario, descricao, categoria ?? Moradia, valor, vencimento);

    private static Despesa Paga(decimal valor, DateOnly vencimento, Guid? categoria = null)
    {
        var d = Despesa(valor, vencimento, categoria);
        d.MarcarComoPaga(D(10), Hoje);
        return d;
    }

    // =====================================================================================================
    // Comprometimento da renda
    // =====================================================================================================

    [Fact]
    public void Referencia_da_doc_receitas_5000_e_consumo_2300_75_comprometem_46_02_porcento()
    {
        var lancamentos = new LancamentosDoMes(Usuario, Dezembro, Hoje,
            [
                Receita.Criar(Usuario, "Salário", CatReceita, 3000.00m, D(5), StatusReceita.Recebida),
                Receita.Criar(Usuario, "Bônus", CatReceita, 2000.00m, D(20), StatusReceita.Prevista),
            ],
            [Paga(1200.50m, D(10)), Despesa(800.25m, D(20)), Despesa(300.00m, D(15))], [], []);
        var resumo = ResumoDoMes.De(lancamentos.Saldo, aportes: 0m);

        var c = ComprometimentoDaRenda.De(resumo);

        Assert.Equal(5000.00m, c.TotalReceitas);
        Assert.Equal(2300.75m, c.Consumo);              // 1200,50 + 800,25 + 300,00
        Assert.Equal(46.02m, c.PercentualConsumo);      // 2300,75 ÷ 5000 × 100 = 46,015
        Assert.Equal(NivelComprometimento.Normal, c.Nivel);
        Assert.False(c.SemReceita);
        Assert.Equal(2699.25m, resumo.SaldoProjetado);  // 5000 − 2300,75 − 0
    }

    [Fact]
    public void Exemplo_da_doc_receitas_5000_e_consumo_3000_comprometem_60_porcento() =>
        Assert.Equal(60.00m, ComprometimentoDaRenda.Calcular(5000.00m, 3000.00m, 0m).PercentualConsumo);

    [Theory]
    [InlineData(1000, 3000, 33.33)]   // 33,333...
    [InlineData(2, 3, 66.67)]         // 66,666...
    [InlineData(1, 7, 14.29)]         // 14,2857...
    [InlineData(1, 4000, 0.03)]       // 0,025: meio para longe do zero
    public void Percentual_de_consumo_arredonda_em_2_casas_para_longe_do_zero(int consumo, int receitas,
        double esperado) =>
        Assert.Equal((decimal)esperado, ComprometimentoDaRenda.Calcular(receitas, consumo, 0m).PercentualConsumo);

    [Theory]
    [InlineData(10000, 7000, 70.00, NivelComprometimento.Normal)]
    [InlineData(10000, 7001, 70.01, NivelComprometimento.Atencao)]
    [InlineData(10000, 10000, 100.00, NivelComprometimento.Atencao)]
    [InlineData(10000, 10001, 100.01, NivelComprometimento.Acima)]
    [InlineData(1000, 1500, 150.00, NivelComprometimento.Acima)]
    [InlineData(100000, 70004, 70.00, NivelComprometimento.Normal)]   // 70,004 arredonda para 70,00 antes do nível
    [InlineData(100000, 70005, 70.01, NivelComprometimento.Atencao)]  // 70,005 arredonda para 70,01
    public void Nivel_usa_o_percentual_ja_arredondado(int receitas, int consumo, double percentual,
        NivelComprometimento nivel)
    {
        var c = ComprometimentoDaRenda.Calcular(receitas, consumo, 0m);
        Assert.Equal((decimal)percentual, c.PercentualConsumo);
        Assert.Equal(nivel, c.Nivel);
    }

    [Theory]
    [InlineData(500)]
    [InlineData(0)]
    public void Sem_receita_percentuais_e_nivel_sao_nulos_e_o_consumo_continua_em_reais(int consumo)
    {
        var c = ComprometimentoDaRenda.Calcular(0m, consumo, 0m);

        Assert.True(c.SemReceita);
        Assert.Null(c.PercentualConsumo);
        Assert.Null(c.Nivel);
        Assert.Null(c.PercentualInvestimentos);
        Assert.Equal((decimal)consumo, c.Consumo);
    }

    [Fact]
    public void Receita_sem_consumo_compromete_0_porcento_normal()
    {
        var c = ComprometimentoDaRenda.Calcular(3000.00m, 0m, 0m);
        Assert.Equal(0.00m, c.PercentualConsumo);
        Assert.Equal(NivelComprometimento.Normal, c.Nivel);
        Assert.Equal(0.00m, c.PercentualInvestimentos);
    }

    [Fact]
    public void Investimentos_ficam_a_parte_e_nao_entram_no_consumo()
    {
        // Fase 3: com aportes de 500,00 numa receita de 5.000,00 e consumo de 3.000,00.
        var resumo = new ResumoDoMes(Dezembro, 5000.00m, 2000.00m, 1000.00m, 500.00m);
        var c = ComprometimentoDaRenda.De(resumo);

        Assert.Equal(3000.00m, resumo.Consumo);
        Assert.Equal(60.00m, c.PercentualConsumo);      // 3000 ÷ 5000, sem os aportes
        Assert.Equal(10.00m, c.PercentualInvestimentos); // 500 ÷ 5000
        Assert.Equal(1500.00m, resumo.SaldoProjetado);   // 5000 − 3000 − 500
    }

    // =====================================================================================================
    // Vencimentos do mês
    // =====================================================================================================

    private static ItemDeVencimento ItemDespesa(string descricao, DateOnly vencimento, decimal valor,
        StatusVencimento status = StatusVencimento.Pendente) =>
        new(TipoVencimento.Despesa, descricao, vencimento, valor, status);

    private static ItemDeVencimento ItemFatura(string cartao, DateOnly vencimento, decimal valor,
        StatusVencimento status = StatusVencimento.Aberta) =>
        new(TipoVencimento.Fatura, $"Fatura {cartao}", vencimento, valor, status, Guid.NewGuid(), cartao);

    [Fact]
    public void Vencimentos_deixam_pagos_de_fora_e_somam_o_total_a_pagar()
    {
        var v = VencimentosDoMes.Selecionar(Dezembro,
        [
            ItemDespesa("Aluguel", D(5), 1200.00m, StatusVencimento.Paga),
            ItemDespesa("Reparo", D(8), 300.00m, StatusVencimento.Atrasada),
            ItemDespesa("Academia", D(20), 500.00m),
            ItemFatura("Nubank", D(17), 1000.00m, StatusVencimento.Fechada),
            ItemFatura("Inter", D(10), 450.00m, StatusVencimento.Paga),
        ]);

        Assert.Equal(["Reparo", "Fatura Nubank", "Academia"], v.Itens.Select(i => i.Descricao));
        Assert.Equal(1800.00m, v.TotalAPagar); // 300 + 1000 + 500
    }

    [Fact]
    public void Vencimentos_no_mesmo_dia_poe_despesa_antes_de_fatura_e_depois_ordenam_pela_descricao()
    {
        var v = VencimentosDoMes.Selecionar(Dezembro,
        [
            ItemFatura("Azul", D(10), 10.00m),
            ItemDespesa("internet", D(10), 20.00m),
            ItemDespesa("Água", D(10), 30.00m),
            ItemDespesa("Luz", D(9), 40.00m),
            ItemFatura("Amarelo", D(10), 50.00m),
        ]);

        Assert.Equal(["Luz", "Água", "internet", "Fatura Amarelo", "Fatura Azul"], v.Itens.Select(i => i.Descricao));
        Assert.Equal(150.00m, v.TotalAPagar); // 10 + 20 + 30 + 40 + 50
    }

    [Fact]
    public void Fatura_de_valor_zero_e_item_de_outro_mes_nao_aparecem()
    {
        var v = VencimentosDoMes.Selecionar(Dezembro,
        [
            ItemFatura("Zerada", D(10), 0.00m),
            ItemDespesa("Atrasada de novembro", D(28, 11), 99.00m, StatusVencimento.Atrasada),
            ItemDespesa("De janeiro", D(2, 1, 2027), 88.00m),
        ]);

        Assert.Empty(v.Itens);
        Assert.Equal(0.00m, v.TotalAPagar);
    }

    [Fact]
    public void Vencimentos_montados_das_despesas_e_faturas_trazem_status_e_cartao()
    {
        // Nubank: fecha dia 10 e vence dia 17 -> compra de 05/12 na fatura de dezembro, fechada em 17/12 (hoje).
        // Inter: fecha dia 20 e vence dia 28 -> compra de 05/12 na fatura de dezembro, ainda aberta.
        var nubank = Cartao.Criar(Usuario, "Nubank", 10, 17);
        var inter = Cartao.Criar(Usuario, "Inter", 20, 28);
        var c1 = Compra.Criar(Usuario, "Mercado", Mercado, 250.00m, D(5), nubank, Hoje);
        var c2 = Compra.Criar(Usuario, "Cinema", Lazer, 80.00m, D(5), inter, Hoje);
        // C6: fecha dia 10 e vence dia 15 -> fatura de dezembro atrasada em 17/12, e paga hoje.
        var c6 = Cartao.Criar(Usuario, "C6", 10, 15);
        var c3 = Compra.Criar(Usuario, "Livro", Lazer, 60.00m, D(1), c6, Hoje);
        var pagamento = Fatura.Montar(c6, Dezembro, [c3], null)!.Pagar(Hoje, Hoje);
        var faturas = new[]
        {
            Fatura.Montar(nubank, Dezembro, [c1], null)!,
            Fatura.Montar(inter, Dezembro, [c2], null)!,
            Fatura.Montar(c6, Dezembro, [c3], pagamento)!,
        };

        var v = VencimentosDoMes.Montar(Dezembro,
            [Despesa(100.00m, D(15), descricao: "Atrasada"), Despesa(200.00m, D(17), descricao: "Hoje"), Paga(300.00m, D(1))],
            faturas, Hoje);

        Assert.Equal(
        [
            ItemDespesa("Atrasada", D(15), 100.00m, StatusVencimento.Atrasada),
            ItemDespesa("Hoje", D(17), 200.00m),
            new ItemDeVencimento(TipoVencimento.Fatura, "Fatura Nubank", D(17), 250.00m, StatusVencimento.Fechada,
                nubank.Id, "Nubank"),
            new ItemDeVencimento(TipoVencimento.Fatura, "Fatura Inter", D(28), 80.00m, StatusVencimento.Aberta,
                inter.Id, "Inter"),
        ], v.Itens);
        Assert.Equal(630.00m, v.TotalAPagar); // 100 + 200 + 250 + 80
    }

    // =====================================================================================================
    // Comparação com o mês anterior
    // =====================================================================================================

    [Theory]
    [InlineData(4000, 5000, 1000, 25.00)]
    [InlineData(3600, 3000, -600, -16.67)]    // −600 ÷ 3600 = −16,666...
    [InlineData(400, 2000, 1600, 400.00)]
    [InlineData(-500, 250, 750, 150.00)]      // 750 ÷ |−500|
    [InlineData(1234, 1234, 0, 0.00)]
    [InlineData(3, 4, 1, 33.33)]
    [InlineData(7, 8, 1, 14.29)]
    [InlineData(4000, 3999, -1, -0.03)]       // −0,025: meio para longe do zero também no negativo
    public void Variacao_e_a_diferenca_sobre_o_valor_absoluto_do_anterior(int anterior, int atual, int diferenca,
        double variacao)
    {
        var v = new Variacao(atual, anterior);
        Assert.Equal((decimal)diferenca, v.Diferenca);
        Assert.Equal((decimal)variacao, v.VariacaoPercentual);
    }

    [Fact]
    public void Variacao_com_anterior_zero_fica_sem_base_de_comparacao()
    {
        var v = new Variacao(500.00m, 0m);
        Assert.Equal(500.00m, v.Diferenca);
        Assert.Null(v.VariacaoPercentual);
        Assert.Null(new Variacao(0m, 0m).VariacaoPercentual);
    }

    [Fact]
    public void Comparacao_traz_receitas_consumo_e_saldo_projetado_do_mes_anterior()
    {
        var atual = new ResumoDoMes(Dezembro, 5000.00m, 2000.00m, 1000.00m, 0m);
        var anterior = new ResumoDoMes(Novembro, 4000.00m, 3600.00m, 0m, 0m);

        var c = ComparacaoMensal.Comparar(atual, anterior);

        Assert.Equal(Novembro, c.MesAnterior);
        Assert.Equal((5000.00m, 4000.00m, 1000.00m, (decimal?)25.00m),
            (c.Receitas.Atual, c.Receitas.Anterior, c.Receitas.Diferenca, c.Receitas.VariacaoPercentual));
        Assert.Equal((3000.00m, 3600.00m, -600.00m, (decimal?)-16.67m),
            (c.Consumo.Atual, c.Consumo.Anterior, c.Consumo.Diferenca, c.Consumo.VariacaoPercentual));
        Assert.Equal((2000.00m, 400.00m, 1600.00m, (decimal?)400.00m),
            (c.SaldoProjetado.Atual, c.SaldoProjetado.Anterior, c.SaldoProjetado.Diferenca,
                c.SaldoProjetado.VariacaoPercentual));
    }

    [Fact]
    public void Comparacao_recusa_resumo_que_nao_e_do_mes_imediatamente_anterior() =>
        Assert.Throws<ArgumentException>(() => ComparacaoMensal.Comparar(
            new ResumoDoMes(Dezembro, 0m, 0m, 0m, 0m), new ResumoDoMes(new MesDeReferencia(2026, 10), 0m, 0m, 0m, 0m)));

    [Fact]
    public void Comparacao_de_janeiro_e_com_dezembro_do_ano_anterior()
    {
        var c = ComparacaoMensal.Comparar(new ResumoDoMes(new MesDeReferencia(2027, 1), 0m, 0m, 0m, 0m),
            new ResumoDoMes(Dezembro, 0m, 0m, 0m, 0m));
        Assert.Equal(Dezembro, c.MesAnterior);
    }

    // =====================================================================================================
    // Gastos por categoria
    // =====================================================================================================

    private static (List<GastoLancado> Gastos, Dictionary<Guid, string> Nomes) Categorias(
        params (string Nome, decimal Valor)[] categorias)
    {
        var nomes = new Dictionary<Guid, string>();
        var gastos = new List<GastoLancado>();
        foreach (var (nome, valor) in categorias)
        {
            var id = Guid.NewGuid();
            nomes[id] = nome;
            gastos.Add(new GastoLancado(id, valor));
        }
        return (gastos, nomes);
    }

    [Fact]
    public void Com_8_categorias_mostra_as_6_maiores_e_agrupa_o_resto_em_outras_categorias()
    {
        var (gastos, nomes) = Categorias(("C1", 800), ("C2", 700), ("C3", 600), ("C4", 500), ("C5", 400),
            ("C6", 300), ("C7", 200), ("C8", 100)); // total 3.600,00

        var lista = GastosPorCategoria.Calcular(gastos, nomes);

        Assert.Equal(
        [
            ("C1", 800.00m, 22.22m), // 800 ÷ 3600 = 22,222...
            ("C2", 700.00m, 19.44m), // 19,444...
            ("C3", 600.00m, 16.67m), // 16,666...
            ("C4", 500.00m, 13.89m), // 13,888...
            ("C5", 400.00m, 11.11m), // 11,111...
            ("C6", 300.00m, 8.33m),  // 8,333...
            ("Outras categorias", 300.00m, 8.33m), // 200 + 100
        ], lista.Select(c => (c.Nome, c.Valor, c.Percentual)));
        Assert.Null(lista[^1].CategoriaId);
        Assert.All(lista.SkipLast(1), c => Assert.NotNull(c.CategoriaId));
    }

    [Fact]
    public void Com_exatamente_7_categorias_mostra_todas()
    {
        var (gastos, nomes) = Categorias(("C1", 800), ("C2", 700), ("C3", 600), ("C4", 500), ("C5", 400),
            ("C6", 300), ("C7", 200)); // total 3.500,00

        var lista = GastosPorCategoria.Calcular(gastos, nomes);

        Assert.Equal(
        [
            ("C1", 800.00m, 22.86m), // 22,857...
            ("C2", 700.00m, 20.00m),
            ("C3", 600.00m, 17.14m), // 17,142...
            ("C4", 500.00m, 14.29m), // 14,285...
            ("C5", 400.00m, 11.43m), // 11,428...
            ("C6", 300.00m, 8.57m),  // 8,571...
            ("C7", 200.00m, 5.71m),  // 5,714...
        ], lista.Select(c => (c.Nome, c.Valor, c.Percentual)));
    }

    [Fact]
    public void Outras_categorias_calcula_o_percentual_sobre_a_soma_dos_valores_e_nao_somando_percentuais()
    {
        // Seis de 100,00 e três de 1,00: total 603,00. Cada uma das pequenas tem 0,17% (0,1658...), mas o grupo
        // tem 3 ÷ 603 = 0,4975... = 0,50% (e não 0,51%).
        var (gastos, nomes) = Categorias(("A", 100), ("B", 100), ("C", 100), ("D", 100), ("E", 100), ("F", 100),
            ("G", 1), ("H", 1), ("I", 1));

        var lista = GastosPorCategoria.Calcular(gastos, nomes);

        Assert.Equal(7, lista.Count);
        Assert.All(lista.Take(6), c => Assert.Equal(16.58m, c.Percentual)); // 100 ÷ 603 = 16,583...
        Assert.Equal(("Outras categorias", 3.00m, 0.50m), (lista[6].Nome, lista[6].Valor, lista[6].Percentual));
    }

    [Fact]
    public void Empate_de_valor_ordena_pelo_nome()
    {
        var (gastos, nomes) = Categorias(("Lazer", 500), ("Casa", 500), ("Mercado", 600));

        Assert.Equal(["Mercado", "Casa", "Lazer"], GastosPorCategoria.Calcular(gastos, nomes).Select(c => c.Nome));
    }

    [Fact]
    public void Lancamentos_da_mesma_categoria_somam_e_categoria_sem_valor_nao_aparece()
    {
        var nomes = new Dictionary<Guid, string> { [Moradia] = "Moradia", [Lazer] = "Lazer", [Mercado] = "Mercado" };
        var gastos = new[] { new GastoLancado(Moradia, 1200.00m), new GastoLancado(Moradia, 300.00m),
            new GastoLancado(Lazer, 500.00m) };

        var lista = GastosPorCategoria.Calcular(gastos, nomes);

        Assert.Equal([("Moradia", 1500.00m, 75.00m), ("Lazer", 500.00m, 25.00m)],
            lista.Select(c => (c.Nome, c.Valor, c.Percentual)));
    }

    [Fact]
    public void Consumo_zero_da_lista_de_categorias_vazia() =>
        Assert.Empty(GastosPorCategoria.Calcular([], new Dictionary<Guid, string> { [Moradia] = "Moradia" }));

    // =====================================================================================================
    // Fixo × variável
    // =====================================================================================================

    [Theory]
    [InlineData(1, 4000, 0.03, 99.97)]      // 1 ÷ 4000 = 0,025 -> 0,03; variável = 100 − 0,03
    [InlineData(2000, 3000, 66.67, 33.33)]
    [InlineData(0, 3000, 0.00, 100.00)]
    [InlineData(3000, 3000, 100.00, 0.00)]
    public void Percentual_do_variavel_e_100_menos_o_do_fixo(int fixo, int consumo, double pFixo, double pVariavel)
    {
        var fv = FixoVariavel.Calcular(fixo, consumo);
        Assert.Equal((decimal)fixo, fv.Fixo);
        Assert.Equal((decimal)(consumo - fixo), fv.Variavel);
        Assert.Equal((decimal)pFixo, fv.PercentualFixo);
        Assert.Equal((decimal)pVariavel, fv.PercentualVariavel);
    }

    [Fact]
    public void Consumo_zero_deixa_os_percentuais_de_fixo_e_variavel_nulos()
    {
        var fv = FixoVariavel.Calcular(0m, 0m);
        Assert.Equal((0.00m, 0.00m), (fv.Fixo, fv.Variavel));
        Assert.Null(fv.PercentualFixo);
        Assert.Null(fv.PercentualVariavel);
    }

    // =====================================================================================================
    // Lançamentos do mês (despesas + faturas, fixo e categorias)
    // =====================================================================================================

    [Fact]
    public void Faturas_entram_pelas_parcelas_do_mes_com_a_categoria_de_cada_compra_e_recorrencias_contam_como_fixo()
    {
        // Cartão fecha dia 10 e vence dia 17. Compras de 05/12 caem na fatura de dezembro.
        var cartao = Cartao.Criar(Usuario, "Cartão A", 10, 17);
        var aluguel = Recorrencia.Criar(Usuario, TipoRecorrencia.Despesa, "Aluguel", Moradia, 1200.00m, 5, D(1), null, null);
        var assinatura = Recorrencia.Criar(Usuario, TipoRecorrencia.CompraCartao, "Assinatura", Lazer, 300.00m, 5, D(1),
            null, cartao.Id);
        var despesaFixa = Domain.Despesas.Despesa.CriarOcorrencia(aluguel, Dezembro, D(5));
        var compraFixa = Compra.CriarOcorrencia(assinatura, Dezembro, D(5), cartao);
        // Recorrências excluídas: as ocorrências ficam desvinculadas, mas continuam fixas.
        despesaFixa.Desvincular();
        compraFixa.Desvincular();
        var mercado = Compra.Criar(Usuario, "Supermercado", Mercado, 700.00m, D(5), cartao, Hoje);
        // Parcelada em 3x de 100,00: só a parcela de dezembro (a 1ª) entra.
        var tv = Compra.Criar(Usuario, "TV", Lazer, 300.00m, D(5), cartao, Hoje, quantidadeParcelas: 3);
        // Cai na fatura de janeiro (compra no dia do fechamento): não entra.
        var janeiro = Compra.Criar(Usuario, "Janeiro", Mercado, 400.00m, D(10), cartao, Hoje);

        var l = new LancamentosDoMes(Usuario, Dezembro, Hoje, [],
            [despesaFixa, Despesa(300.00m, D(8), Moradia, "Reparo")], [compraFixa, mercado, tv, janeiro], []);

        Assert.False(despesaFixa.EhOcorrencia);
        Assert.Equal(1500.00m, l.Saldo.TotalDespesas);   // 1200 + 300
        Assert.Equal(1100.00m, l.Saldo.FaturasCartao);   // 300 + 700 + 100
        Assert.Equal(1500.00m, l.Fixo);                  // aluguel 1200 + assinatura 300
        var nomes = new Dictionary<Guid, string> { [Moradia] = "Moradia", [Lazer] = "Lazer", [Mercado] = "Mercado" };
        Assert.Equal([("Moradia", 1500.00m), ("Mercado", 700.00m), ("Lazer", 400.00m)],
            GastosPorCategoria.Calcular(l.Gastos, nomes).Select(c => (c.Nome, c.Valor)));
        var fatura = Assert.Single(l.Faturas([cartao]));
        Assert.Equal(1100.00m, fatura.Valor);
    }

    [Fact]
    public void Lancamentos_de_outro_usuario_e_de_outro_mes_sao_ignorados()
    {
        var outro = Domain.Despesas.Despesa.Criar("usuario-2", "Outro", Moradia, 999.00m, D(10));
        var l = new LancamentosDoMes(Usuario, Dezembro, Hoje, [], [outro, Despesa(50.00m, D(30, 11))], [], []);

        Assert.Empty(l.Despesas);
        Assert.Empty(l.Gastos);
        Assert.Equal(0.00m, l.Fixo);
    }

    [Fact]
    public void Planejamento_montado_mantem_as_invariantes_de_categorias_e_fixo_variavel()
    {
        var cartao = Cartao.Criar(Usuario, "Cartão A", 10, 17);
        var aluguel = Recorrencia.Criar(Usuario, TipoRecorrencia.Despesa, "Aluguel", Moradia, 1200.00m, 5, D(1), null, null);
        var atual = new LancamentosDoMes(Usuario, Dezembro, Hoje,
            [Receita.Criar(Usuario, "Salário", CatReceita, 4000.00m, D(5), StatusReceita.Recebida)],
            [Domain.Despesas.Despesa.CriarOcorrencia(aluguel, Dezembro, D(5)), Despesa(333.33m, D(20), Lazer)],
            [Compra.Criar(Usuario, "Supermercado", Mercado, 466.67m, D(5), cartao, Hoje)], []);
        var resumo = ResumoDoMes.De(atual.Saldo, 0m);
        var anterior = new ResumoDoMes(Novembro, 0m, 0m, 0m, 0m);
        var nomes = new Dictionary<Guid, string> { [Moradia] = "Moradia", [Lazer] = "Lazer", [Mercado] = "Mercado" };

        var p = PlanejamentoDoMes.Montar(atual, resumo, anterior, [cartao], nomes);

        Assert.Equal(2000.00m, p.Resumo.Consumo);        // 1200 + 333,33 + 466,67
        Assert.Equal(50.00m, p.Comprometimento.PercentualConsumo);
        Assert.Equal(2000.00m, p.Categorias.Sum(c => c.Valor));
        Assert.Equal((1200.00m, 800.00m), (p.FixoVariavel.Fixo, p.FixoVariavel.Variavel));
        Assert.Equal((60.00m, 40.00m), (p.FixoVariavel.PercentualFixo!.Value, p.FixoVariavel.PercentualVariavel!.Value));
        Assert.Null(p.Comparacao.Receitas.VariacaoPercentual); // anterior sem dados: sem base
        Assert.Equal(2000.00m, p.Vencimentos.TotalAPagar);      // tudo em aberto: 1200 + 333,33 + 466,67
    }
}
