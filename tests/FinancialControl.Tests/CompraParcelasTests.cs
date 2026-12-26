using FinancialControl.Domain.Cartoes;
using FinancialControl.Domain.Compras;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Tests;

/// <summary>
/// Ajuste manual de parcela, edição e trava das parcelas (US08), direto na entidade.
/// Os valores esperados foram escritos à mão.
/// </summary>
public class CompraParcelasTests
{
    private const string Usuario = "usuario-1";
    private static readonly Guid Categoria = Guid.NewGuid();
    private static readonly DateOnly Hoje = new(2026, 12, 17);
    private static readonly DateOnly Dia09 = new(2026, 12, 9);

    private static Cartao NovoCartao(int fechamento = 10, int vencimento = 17) =>
        Cartao.Criar(Usuario, "Cartão", fechamento, vencimento);

    private static Compra Compra(decimal valor, int parcelas, Cartao? cartao = null) =>
        Domain.Compras.Compra.Criar(Usuario, "Compra", Categoria, valor, Dia09, cartao ?? NovoCartao(), Hoje,
            quantidadeParcelas: parcelas);

    private static decimal[] Valores(Compra c) => c.Parcelas.Select(p => p.Valor).ToArray();

    // ---- Ajuste manual (compra de 250,00 em 3x = 83,34 / 83,33 / 83,33) ----

    [Fact]
    public void Ajustar_a_parcela_1_para_100_deixa_75_e_75_nas_seguintes()
    {
        var compra = Compra(250.00m, 3);

        Assert.Null(compra.AjustarParcela(1, 100.00m));

        Assert.Equal([100.00m, 75.00m, 75.00m], Valores(compra));
        Assert.Equal(250.00m, compra.Valor);
    }

    [Fact]
    public void Ajustar_a_parcela_2_para_83_passa_os_33_centavos_para_a_3()
    {
        var compra = Compra(250.00m, 3);

        Assert.Null(compra.AjustarParcela(2, 83.00m));

        Assert.Equal([83.34m, 83.00m, 83.66m], Valores(compra));
    }

    [Fact]
    public void Ajustar_a_ultima_parcela_e_recusado_e_nada_muda()
    {
        var compra = Compra(250.00m, 3);

        Assert.Equal(ErroAjusteParcela.SemParcelasPosteriores, compra.AjustarParcela(3, 80.00m));

        Assert.Equal([83.34m, 83.33m, 83.33m], Valores(compra));
    }

    [Fact]
    public void Ajustar_a_parcela_de_compra_a_vista_e_recusado()
    {
        var compra = Compra(250.00m, 1);

        Assert.Equal(ErroAjusteParcela.SemParcelasPosteriores, compra.AjustarParcela(1, 200.00m));
        Assert.Equal([250.00m], Valores(compra));
    }

    [Fact]
    public void Ajustar_a_parcela_2_para_250_deixaria_a_3_negativa_e_e_recusado()
    {
        var compra = Compra(250.00m, 3);

        Assert.Equal(ErroAjusteParcela.RedistribuicaoInvalida, compra.AjustarParcela(2, 250.00m));

        Assert.Equal([83.34m, 83.33m, 83.33m], Valores(compra));
    }

    [Fact]
    public void Ajuste_que_deixaria_a_seguinte_com_zero_e_recusado_e_com_um_centavo_e_aceito()
    {
        var compra = Compra(250.00m, 3);

        // 83,33 + 83,33 = 166,66: a parcela 2 com 166,66 zeraria a 3; com 166,65, a 3 fica com 0,01.
        Assert.Equal(ErroAjusteParcela.RedistribuicaoInvalida, compra.AjustarParcela(2, 166.66m));
        Assert.Null(compra.AjustarParcela(2, 166.65m));
        Assert.Equal([83.34m, 166.65m, 0.01m], Valores(compra));
    }

    [Fact]
    public void Diminuir_uma_parcela_reparte_a_diferenca_com_o_resto_na_primeira_seguinte()
    {
        var compra = Compra(100.00m, 4); // 25,00 x 4

        // Diferença de 5,00 em 3: 1,66 para cada e 0,02 de resto para a parcela 2.
        Assert.Null(compra.AjustarParcela(1, 20.00m));

        Assert.Equal([20.00m, 26.68m, 26.66m, 26.66m], Valores(compra));
    }

    [Fact]
    public void Aumentar_uma_parcela_tira_a_diferenca_das_seguintes_com_o_resto_na_primeira_delas()
    {
        var compra = Compra(100.00m, 4); // 25,00 x 4

        // Diferença de −5,00 em 3: −1,66 de cada e −0,02 de resto na parcela 2.
        Assert.Null(compra.AjustarParcela(1, 30.00m));

        Assert.Equal([30.00m, 23.32m, 23.34m, 23.34m], Valores(compra));
    }

    [Fact]
    public void Ajuste_mantem_os_vencimentos()
    {
        var compra = Compra(250.00m, 3);

        compra.AjustarParcela(1, 100.00m);

        Assert.Equal([new DateOnly(2026, 12, 17), new DateOnly(2027, 1, 17), new DateOnly(2027, 2, 17)],
            compra.Parcelas.Select(p => p.Vencimento));
    }

    [Fact]
    public void Ajustes_seguidos_sempre_mantem_a_soma_igual_ao_total()
    {
        var compra = Compra(1000.00m, 5); // 200,00 x 5

        compra.AjustarParcela(1, 150.00m); // +50,00 em 4: 212,50 cada
        compra.AjustarParcela(3, 100.00m); // +112,50 em 2: 268,75 cada

        Assert.Equal([150.00m, 212.50m, 100.00m, 268.75m, 268.75m], Valores(compra));
    }

    [Fact]
    public void Ajustar_parcela_inexistente_e_recusado()
    {
        var compra = Compra(250.00m, 3);

        Assert.Equal(ErroAjusteParcela.ParcelaNaoEncontrada, compra.AjustarParcela(4, 10.00m));
        Assert.Equal(ErroAjusteParcela.ParcelaNaoEncontrada, compra.AjustarParcela(0, 10.00m));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1.00")]
    [InlineData("0.001")]
    public void Valor_invalido_no_ajuste_e_recusado(string valor) =>
        Assert.Throws<ArgumentException>(() =>
            Compra(250.00m, 3).AjustarParcela(1, decimal.Parse(valor, System.Globalization.CultureInfo.InvariantCulture)));

    // ---- Quais parcelas aceitam ajuste ----

    [Fact]
    public void Em_3x_so_a_1a_e_a_2a_parcela_aceitam_ajuste()
    {
        var compra = Compra(250.00m, 3);

        Assert.True(compra.PodeAjustarParcela(1));
        Assert.True(compra.PodeAjustarParcela(2));
        Assert.False(compra.PodeAjustarParcela(3));
    }

    [Fact]
    public void Compra_a_vista_nao_aceita_ajuste_de_parcela() =>
        Assert.False(Compra(250.00m, 1).PodeAjustarParcela(1));

    [Fact]
    public void Parcela_inexistente_nao_aceita_ajuste()
    {
        var compra = Compra(250.00m, 3);

        Assert.False(compra.PodeAjustarParcela(0));
        Assert.False(compra.PodeAjustarParcela(4));
    }

    [Fact]
    public void Parcela_travada_ou_sem_posterior_em_aberto_nao_aceita_ajuste()
    {
        var compra = Compra(250.00m, 4);
        compra.ObterParcela(1)!.Travar();
        compra.ObterParcela(4)!.Travar();

        Assert.False(compra.PodeAjustarParcela(1)); // travada
        Assert.True(compra.PodeAjustarParcela(2));  // a 3 recebe a diferença
        Assert.False(compra.PodeAjustarParcela(3)); // a única posterior (4) está travada
        Assert.False(compra.PodeAjustarParcela(4)); // travada e última
    }

    // ---- Parcela travada (fatura paga) ----

    [Fact]
    public void Parcela_travada_recusa_ajuste()
    {
        var compra = Compra(250.00m, 3);
        compra.ObterParcela(1)!.Travar();

        Assert.Equal(ErroAjusteParcela.ParcelaTravada, compra.AjustarParcela(1, 100.00m));
        Assert.Equal([83.34m, 83.33m, 83.33m], Valores(compra));
    }

    [Fact]
    public void Parcela_travada_nao_recebe_a_diferenca_de_outro_ajuste()
    {
        var compra = Compra(250.00m, 3);
        compra.ObterParcela(3)!.Travar();

        // Só a parcela 2 pode mudar: recebe toda a diferença de 3,34.
        Assert.Null(compra.AjustarParcela(1, 80.00m));

        Assert.Equal([80.00m, 86.67m, 83.33m], Valores(compra));
    }

    [Fact]
    public void Com_a_unica_seguinte_travada_o_ajuste_e_recusado()
    {
        var compra = Compra(250.00m, 3);
        compra.ObterParcela(3)!.Travar();

        Assert.Equal(ErroAjusteParcela.SemParcelasPosteriores, compra.AjustarParcela(2, 80.00m));
    }

    [Fact]
    public void Compra_com_parcela_travada_nao_pode_mudar_as_parcelas_na_edicao()
    {
        var cartao = NovoCartao();
        var compra = Compra(250.00m, 3, cartao);
        compra.ObterParcela(1)!.Travar();

        Assert.True(compra.TemParcelaTravada);
        Assert.Throws<InvalidOperationException>(() =>
            compra.Alterar("Compra", Categoria, 300.00m, Dia09, cartao, Hoje, quantidadeParcelas: 3));
        Assert.Throws<InvalidOperationException>(() =>
            compra.Alterar("Compra", Categoria, 250.00m, Dia09, cartao, Hoje, quantidadeParcelas: 2));
        Assert.Equal([83.34m, 83.33m, 83.33m], Valores(compra));
    }

    [Fact]
    public void Compra_com_parcela_travada_ainda_pode_mudar_descricao_e_categoria()
    {
        var cartao = NovoCartao();
        var compra = Compra(250.00m, 3, cartao);
        compra.ObterParcela(1)!.Travar();
        var outraCategoria = Guid.NewGuid();

        compra.Alterar("Novo nome", outraCategoria, 250.00m, Dia09, cartao, Hoje, quantidadeParcelas: 3);

        Assert.Equal("Novo nome", compra.Descricao);
        Assert.Equal(outraCategoria, compra.CategoriaId);
        Assert.True(compra.ObterParcela(1)!.Travada);
    }

    // ---- Edição ----

    [Fact]
    public void Editar_o_numero_de_parcelas_gera_as_parcelas_de_novo()
    {
        var cartao = NovoCartao();
        var compra = Compra(250.00m, 3, cartao);

        compra.Alterar("Compra", Categoria, 250.00m, Dia09, cartao, Hoje, quantidadeParcelas: 2);

        Assert.Equal([125.00m, 125.00m], Valores(compra));
        Assert.Equal([new DateOnly(2026, 12, 17), new DateOnly(2027, 1, 17)], compra.Parcelas.Select(p => p.Vencimento));
    }

    [Fact]
    public void Editar_a_data_gera_as_parcelas_com_os_novos_vencimentos()
    {
        var cartao = NovoCartao();
        var compra = Compra(250.00m, 3, cartao);

        // 10/12 é o dia do fechamento: a 1ª parcela vai para 17/01/2027.
        compra.Alterar("Compra", Categoria, 250.00m, new DateOnly(2026, 12, 10), cartao, Hoje, quantidadeParcelas: 3);

        Assert.Equal([new DateOnly(2027, 1, 17), new DateOnly(2027, 2, 17), new DateOnly(2027, 3, 17)],
            compra.Parcelas.Select(p => p.Vencimento));
    }

    [Fact]
    public void Editar_o_valor_desfaz_o_ajuste_manual_das_parcelas()
    {
        var cartao = NovoCartao();
        var compra = Compra(250.00m, 3, cartao);
        compra.AjustarParcela(1, 100.00m);

        compra.Alterar("Compra", Categoria, 100.00m, Dia09, cartao, Hoje, quantidadeParcelas: 3);

        Assert.Equal([33.34m, 33.33m, 33.33m], Valores(compra));
    }

    [Fact]
    public void Editar_so_a_descricao_mantem_o_ajuste_manual_das_parcelas()
    {
        var cartao = NovoCartao();
        var compra = Compra(250.00m, 3, cartao);
        compra.AjustarParcela(1, 100.00m);

        compra.Alterar("Outro nome", Categoria, 250.00m, Dia09, cartao, Hoje, quantidadeParcelas: 3);

        Assert.Equal([100.00m, 75.00m, 75.00m], Valores(compra));
    }

    [Fact]
    public void Mudar_o_fechamento_do_cartao_e_depois_o_numero_de_parcelas_mantem_a_1a_parcela()
    {
        var cartao = NovoCartao(10, 17);
        var compra = Compra(250.00m, 3, cartao); // 1ª em 17/12/2026
        cartao.Alterar(cartao.Nome, diaFechamento: 5, diaVencimento: 17);

        compra.Alterar("Compra", Categoria, 250.00m, Dia09, cartao, Hoje, quantidadeParcelas: 2);

        Assert.Equal([new DateOnly(2026, 12, 17), new DateOnly(2027, 1, 17)], compra.Parcelas.Select(p => p.Vencimento));
    }

    [Fact]
    public void Compra_com_valor_que_nao_cabe_nas_parcelas_e_recusada() =>
        Assert.Throws<ArgumentException>(() => Compra(0.05m, 6));

    [Fact]
    public void Compra_com_49_parcelas_e_recusada() =>
        Assert.Throws<ArgumentException>(() => Compra(100.00m, 49));

    [Fact]
    public void Ajuste_manual_do_mes_vale_para_a_1a_parcela()
    {
        var compra = Domain.Compras.Compra.Criar(Usuario, "Compra", Categoria, 90.00m, Dia09, NovoCartao(), Hoje,
            new MesDeReferencia(2027, 2), 3);

        Assert.Equal(new MesDeReferencia(2027, 2), compra.MesFatura);
        Assert.Equal([new DateOnly(2027, 2, 17), new DateOnly(2027, 3, 17), new DateOnly(2027, 4, 17)],
            compra.Parcelas.Select(p => p.Vencimento));
    }
}
