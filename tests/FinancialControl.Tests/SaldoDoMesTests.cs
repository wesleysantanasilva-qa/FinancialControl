using FinancialControl.Domain.Cartoes;
using FinancialControl.Domain.Compras;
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
        SaldoDoMes.Calcular(Usuario, mes, receitas ?? [], despesas ?? [], [], Hoje);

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

    [Fact]
    public void Ler_aceita_AAAA_MM_e_lanca_para_formato_invalido()
    {
        Assert.Equal(Janeiro, MesDeReferencia.Ler("2027-01"));
        Assert.Throws<FormatException>(() => MesDeReferencia.Ler("2027-1"));
    }

    // ---- Mês de referência das receitas ----

    private static readonly MesDeReferencia Fevereiro = new(2027, 2);

    private static Receita ComReferencia(decimal valor, DateOnly data, StatusReceita status, MesDeReferencia? referencia,
        string usuario = Usuario) =>
        Domain.Receitas.Receita.Criar(usuario, "Receita", Categoria, valor, data, status, referencia);

    [Fact]
    public void Receita_recebida_em_31_01_com_referencia_2027_02_entra_em_fevereiro_e_nao_em_janeiro()
    {
        Receita[] receitas = [ComReferencia(5000.00m, new DateOnly(2027, 1, 31), StatusReceita.Recebida, Fevereiro)];

        var fevereiro = Calcular(Fevereiro, receitas);
        var janeiro = Calcular(Janeiro, receitas);

        Assert.Equal(5000.00m, fevereiro.ReceitasRecebidas);
        Assert.Equal(5000.00m, fevereiro.SaldoProjetado);
        Assert.Equal(5000.00m, fevereiro.SaldoRealizado);
        Assert.Equal(0m, janeiro.TotalReceitas);
        Assert.Equal(0m, janeiro.SaldoProjetado);
        Assert.Equal(0m, janeiro.SaldoRealizado);
    }

    [Fact]
    public void Receita_de_31_01_sem_referencia_entra_em_janeiro_e_nao_em_fevereiro()
    {
        Receita[] receitas = [ComReferencia(5000.00m, new DateOnly(2027, 1, 31), StatusReceita.Recebida, null)];

        Assert.Equal(5000.00m, Calcular(Janeiro, receitas).SaldoRealizado);
        Assert.Equal(0m, Calcular(Fevereiro, receitas).SaldoRealizado);
    }

    [Fact]
    public void Receita_de_31_12_com_referencia_2027_01_entra_em_janeiro_e_nao_em_dezembro()
    {
        Receita[] receitas = [ComReferencia(4200.00m, new DateOnly(2026, 12, 31), StatusReceita.Prevista, Janeiro)];

        var janeiro = Calcular(Janeiro, receitas);
        var dezembro = Calcular(Dezembro, receitas);

        Assert.Equal(4200.00m, janeiro.ReceitasPrevistas);
        Assert.Equal(4200.00m, janeiro.SaldoProjetado);
        Assert.Equal(0m, janeiro.SaldoRealizado);
        Assert.Equal(0m, dezembro.TotalReceitas);
    }

    [Fact]
    public void Saldo_de_fevereiro_combina_receitas_por_referencia_e_pela_data()
    {
        var saldo = Calcular(Fevereiro,
            [
                ComReferencia(5000.00m, new DateOnly(2027, 1, 31), StatusReceita.Recebida, Fevereiro),
                ComReferencia(1500.00m, new DateOnly(2027, 1, 31), StatusReceita.Prevista, Fevereiro),
                ComReferencia(250.00m, new DateOnly(2027, 2, 15), StatusReceita.Recebida, null),
                ComReferencia(999.99m, new DateOnly(2027, 2, 28), StatusReceita.Recebida, new MesDeReferencia(2027, 3)),
            ],
            [Pendente(300.00m, new DateOnly(2027, 2, 10))]);

        Assert.Equal(1500.00m, saldo.ReceitasPrevistas);
        Assert.Equal(5250.00m, saldo.ReceitasRecebidas);   // 5000,00 + 250,00 (a de 28/02 é de março)
        Assert.Equal(6750.00m, saldo.TotalReceitas);       // 1500,00 + 5250,00
        Assert.Equal(6450.00m, saldo.SaldoProjetado);      // 6750,00 − 300,00
        Assert.Equal(5250.00m, saldo.SaldoRealizado);      // 5250,00 − 0
    }

    [Fact]
    public void Receita_com_referencia_de_outro_usuario_e_ignorada()
    {
        var saldo = Calcular(Fevereiro,
        [
            ComReferencia(5000.00m, new DateOnly(2027, 1, 31), StatusReceita.Recebida, Fevereiro, Outro),
            ComReferencia(1200.00m, new DateOnly(2027, 1, 31), StatusReceita.Recebida, Fevereiro),
        ]);

        Assert.Equal(1200.00m, saldo.TotalReceitas);
    }

    // ---- Faturas de cartão (US07) ----

    private static readonly Cartao Cartao10e17 = Cartao.Criar(Usuario, "Cartão", 10, 17);

    private static Compra CompraNoCartao(decimal valor, string data, string usuario = Usuario, Cartao? cartao = null) =>
        Compra.Criar(usuario, "Compra", Categoria, valor, DateOnly.Parse(data),
            cartao ?? (usuario == Usuario ? Cartao10e17 : Cartao.Criar(usuario, "Cartão", 10, 17)), Hoje);

    private static SaldoDoMes CalcularComCompras(MesDeReferencia mes, IEnumerable<Receita> receitas,
        IEnumerable<Despesa> despesas, IEnumerable<Compra> compras) =>
        SaldoDoMes.Calcular(Usuario, mes, receitas, despesas, compras, Hoje);

    [Fact]
    public void Cenario_de_referencia_com_compra_de_250_no_cartao_da_projetado_2449_25_e_realizado_1799_50()
    {
        var saldo = CalcularComCompras(Dezembro,
            [Recebida(3000.00m), Prevista(2000.00m)],
            [Paga(1200.50m), Pendente(800.25m), Atrasada(300.00m)],
            [CompraNoCartao(250.00m, "2026-12-09")]); // cartão (10, 17): fatura vence 17/12/2026

        Assert.Equal(250.00m, saldo.FaturasCartao);
        Assert.Equal(2300.75m, saldo.TotalDespesas);      // a compra não é despesa avulsa
        Assert.Equal(2449.25m, saldo.SaldoProjetado);     // 5000,00 − 2300,75 − 250,00
        Assert.Equal(1799.50m, saldo.SaldoRealizado);     // 3000,00 − 1200,50: fatura ainda não é paga
    }

    [Fact]
    public void Compra_entra_no_mes_do_vencimento_da_fatura_e_nao_no_mes_da_compra()
    {
        // 10/12/2026 é o dia do fechamento: vai para a fatura que vence em 17/01/2027.
        var compras = new[] { CompraNoCartao(80.00m, "2026-12-10") };

        var dezembro = CalcularComCompras(Dezembro, [], [], compras);
        var janeiro = CalcularComCompras(Janeiro, [], [], compras);

        Assert.Equal(0m, dezembro.FaturasCartao);
        Assert.Equal(0m, dezembro.SaldoProjetado);
        Assert.Equal(80.00m, janeiro.FaturasCartao);
        Assert.Equal(-80.00m, janeiro.SaldoProjetado);
        Assert.Equal(0m, janeiro.SaldoRealizado);
    }

    [Fact]
    public void Compras_da_mesma_fatura_somam_os_centavos_sem_erro()
    {
        var saldo = CalcularComCompras(Dezembro, [Recebida(1.00m)], [],
            [CompraNoCartao(0.10m, "2026-12-01"), CompraNoCartao(0.20m, "2026-12-09")]);

        Assert.Equal(0.30m, saldo.FaturasCartao);
        Assert.Equal(0.70m, saldo.SaldoProjetado);        // 1,00 − 0,30
    }

    [Fact]
    public void Compras_de_outro_usuario_nao_entram_nas_faturas()
    {
        var saldo = CalcularComCompras(Dezembro, [], [], [CompraNoCartao(500.00m, "2026-12-09", usuario: Outro)]);

        Assert.Equal(0m, saldo.FaturasCartao);
        Assert.Equal(0m, saldo.SaldoProjetado);
    }

    // ---- Compras parceladas (US08) ----

    private static readonly MesDeReferencia Marco = new(2027, 3);

    private static Compra CompraParcelada(decimal valor, int parcelas, string data = "2026-12-09") =>
        Compra.Criar(Usuario, "Compra", Categoria, valor, DateOnly.Parse(data), Cartao10e17, Hoje,
            quantidadeParcelas: parcelas);

    [Fact]
    public void Cenario_de_referencia_com_250_em_3x_so_tira_a_1a_parcela_de_dezembro()
    {
        var saldo = CalcularComCompras(Dezembro,
            [Recebida(3000.00m), Prevista(2000.00m)],
            [Paga(1200.50m), Pendente(800.25m), Atrasada(300.00m)],
            [CompraParcelada(250.00m, 3)]); // 83,34 em 17/12/2026, 83,33 em 17/01 e 83,33 em 17/02/2027

        Assert.Equal(83.34m, saldo.FaturasCartao);
        Assert.Equal(2615.91m, saldo.SaldoProjetado);     // 5000,00 − 2300,75 − 83,34
        Assert.Equal(1799.50m, saldo.SaldoRealizado);     // 3000,00 − 1200,50: o cartão não entra
    }

    [Fact]
    public void Parcelas_seguintes_entram_cada_uma_no_mes_do_seu_vencimento()
    {
        var compras = new[] { CompraParcelada(250.00m, 3) };

        var janeiro = CalcularComCompras(Janeiro, [], [], compras);
        var fevereiro = CalcularComCompras(Fevereiro, [], [], compras);
        var marco = CalcularComCompras(Marco, [], [], compras);

        Assert.Equal(83.33m, janeiro.FaturasCartao);
        Assert.Equal(-83.33m, janeiro.SaldoProjetado);
        Assert.Equal(0m, janeiro.SaldoRealizado);
        Assert.Equal(83.33m, fevereiro.FaturasCartao);
        Assert.Equal(-83.33m, fevereiro.SaldoProjetado);
        Assert.Equal(0m, marco.FaturasCartao);
    }

    [Fact]
    public void Compra_a_vista_continua_dando_projetado_2449_25()
    {
        var saldo = CalcularComCompras(Dezembro,
            [Recebida(3000.00m), Prevista(2000.00m)],
            [Paga(1200.50m), Pendente(800.25m), Atrasada(300.00m)],
            [CompraParcelada(250.00m, 1)]);

        Assert.Equal(250.00m, saldo.FaturasCartao);
        Assert.Equal(2449.25m, saldo.SaldoProjetado);
    }

    [Fact]
    public void Parcelas_de_compras_diferentes_no_mesmo_mes_se_somam()
    {
        // 100,00 em 2x: 50,00 em 17/12 e 17/01. 30,00 em 3x comprada em 10/12: 10,00 em 17/01, 17/02 e 17/03.
        var compras = new[] { CompraParcelada(100.00m, 2), CompraParcelada(30.00m, 3, "2026-12-10") };

        Assert.Equal(50.00m, CalcularComCompras(Dezembro, [], [], compras).FaturasCartao);
        Assert.Equal(60.00m, CalcularComCompras(Janeiro, [], [], compras).FaturasCartao);  // 50,00 + 10,00
        Assert.Equal(10.00m, CalcularComCompras(Fevereiro, [], [], compras).FaturasCartao);
    }

    [Fact]
    public void Parcela_ajustada_entra_no_saldo_com_o_valor_ajustado()
    {
        var compra = CompraParcelada(250.00m, 3);
        compra.AjustarParcela(1, 100.00m); // 100,00 / 75,00 / 75,00

        Assert.Equal(100.00m, CalcularComCompras(Dezembro, [], [], [compra]).FaturasCartao);
        Assert.Equal(75.00m, CalcularComCompras(Janeiro, [], [], [compra]).FaturasCartao);
    }
}
