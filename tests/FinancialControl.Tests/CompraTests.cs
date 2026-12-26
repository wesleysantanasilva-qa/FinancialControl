using FinancialControl.Domain.Cartoes;
using FinancialControl.Domain.Compras;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Tests;

/// <summary>Vencimento da fatura e regras da compra. Os valores esperados foram escritos à mão.</summary>
public class CompraTests
{
    private const string Usuario = "usuario-1";
    private static readonly Guid Categoria = Guid.NewGuid();
    private static readonly DateOnly Hoje = new(2027, 6, 30);

    private static Cartao NovoCartao(int fechamento, int vencimento, string usuario = Usuario) =>
        Cartao.Criar(usuario, $"Cartão {fechamento}/{vencimento}", fechamento, vencimento);

    private static Compra NovaCompra(Cartao cartao, string data, string? ajuste = null) =>
        Compra.Criar(Usuario, "Mercado", Categoria, 100.00m, DateOnly.Parse(data), cartao, Hoje,
            ajuste is null ? null : MesDeReferencia.Ler(ajuste));

    // ---- Vencimento da fatura: a tabela da US07 ----

    [Theory]
    [InlineData(10, 17, "2026-12-09", "2026-12-17")] // antes do fechamento: fatura que fecha em dezembro
    [InlineData(10, 17, "2026-12-10", "2027-01-17")] // no dia do fechamento: fatura seguinte
    [InlineData(10, 17, "2026-12-11", "2027-01-17")] // depois do fechamento: fatura seguinte
    [InlineData(10, 17, "2026-12-31", "2027-01-17")] // último dia do ano
    [InlineData(10, 17, "2027-01-10", "2027-02-17")] // fechamento de janeiro
    [InlineData(25, 5, "2026-11-24", "2026-12-05")]  // vencimento < fechamento: mês seguinte ao fechamento
    [InlineData(25, 5, "2026-12-24", "2027-01-05")]  // virada de ano
    [InlineData(25, 5, "2026-12-25", "2027-02-05")]  // no fechamento: fecha em janeiro, vence em fevereiro
    [InlineData(15, 15, "2026-12-14", "2027-01-15")] // vencimento igual ao fechamento: mês seguinte
    [InlineData(31, 10, "2027-02-27", "2027-03-10")] // fechamento 31 vira 28/02: compra antes dele
    [InlineData(31, 10, "2027-02-28", "2027-04-10")] // no fechamento ajustado (28/02): fatura de março
    public void Vencimento_da_fatura_segue_a_tabela(int fechamento, int vencimento, string compra, string esperado) =>
        Assert.Equal(DateOnly.Parse(esperado), NovoCartao(fechamento, vencimento).VencimentoDaFatura(DateOnly.Parse(compra)));

    [Theory]
    [InlineData(31, 10, "2028-02-28", "2028-03-10")] // bissexto: fechamento em 29/02, 28/02 ainda é antes
    [InlineData(31, 10, "2028-02-29", "2028-04-10")] // bissexto: no fechamento
    [InlineData(10, 31, "2027-01-15", "2027-02-28")] // vencimento 31 em fevereiro vira 28
    [InlineData(10, 31, "2027-03-09", "2027-03-31")]
    [InlineData(1, 1, "2027-03-01", "2027-05-01")]   // fecha 01/04, vence 01/05
    [InlineData(1, 1, "2027-02-28", "2027-04-01")]   // fecha 01/03, vence 01/04
    public void Vencimento_da_fatura_nos_limites_de_dia(int fechamento, int vencimento, string compra, string esperado) =>
        Assert.Equal(DateOnly.Parse(esperado), NovoCartao(fechamento, vencimento).VencimentoDaFatura(DateOnly.Parse(compra)));

    // ---- Criar ----

    [Fact]
    public void Criar_calcula_o_vencimento_automaticamente()
    {
        var compra = NovaCompra(NovoCartao(10, 17), "2026-12-09");

        Assert.Equal(new DateOnly(2026, 12, 17), compra.VencimentoFatura);
        Assert.Equal(new MesDeReferencia(2026, 12), compra.MesFatura);
        Assert.Null(compra.MesFaturaAjustado);
    }

    [Fact]
    public void Ajuste_manual_usa_o_mes_informado_com_o_dia_de_vencimento_do_cartao()
    {
        var compra = NovaCompra(NovoCartao(10, 17), "2026-12-09", ajuste: "2027-02");

        Assert.Equal(new DateOnly(2027, 2, 17), compra.VencimentoFatura);
        Assert.Equal(new MesDeReferencia(2027, 2), compra.MesFaturaAjustado);
    }

    [Fact]
    public void Ajuste_manual_em_mes_sem_o_dia_de_vencimento_usa_o_ultimo_dia()
    {
        var compra = NovaCompra(NovoCartao(20, 31), "2026-12-09", ajuste: "2027-02");

        Assert.Equal(new DateOnly(2027, 2, 28), compra.VencimentoFatura);
    }

    [Fact]
    public void Compra_de_hoje_e_aceita_e_de_amanha_e_recusada()
    {
        var cartao = NovoCartao(10, 17);

        var deHoje = Compra.Criar(Usuario, "Hoje", Categoria, 1.00m, Hoje, cartao, Hoje);

        Assert.Equal(Hoje, deHoje.DataCompra);
        Assert.Throws<ArgumentException>(() =>
            Compra.Criar(Usuario, "Amanhã", Categoria, 1.00m, Hoje.AddDays(1), cartao, Hoje));
    }

    [Fact]
    public void Cartao_inativo_nao_recebe_compra()
    {
        var cartao = NovoCartao(10, 17);
        cartao.Inativar();

        Assert.Throws<InvalidOperationException>(() => NovaCompra(cartao, "2026-12-09"));
    }

    [Fact]
    public void Cartao_de_outro_usuario_e_recusado()
    {
        var deOutro = NovoCartao(10, 17, usuario: "usuario-2");

        Assert.Throws<ArgumentException>(() => NovaCompra(deOutro, "2026-12-09"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Descricao_vazia_e_recusada(string descricao) =>
        Assert.Throws<ArgumentException>(() =>
            Compra.Criar(Usuario, descricao, Categoria, 1.00m, Hoje, NovoCartao(10, 17), Hoje));

    [Fact]
    public void Descricao_com_200_caracteres_e_aceita_e_com_201_e_recusada()
    {
        var cartao = NovoCartao(10, 17);

        Assert.Equal(200, Compra.Criar(Usuario, new string('a', 200), Categoria, 1.00m, Hoje, cartao, Hoje)
            .Descricao.Length);
        Assert.Throws<ArgumentException>(() =>
            Compra.Criar(Usuario, new string('a', 201), Categoria, 1.00m, Hoje, cartao, Hoje));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-0.01")]
    [InlineData("10.001")]
    [InlineData("1000000000000.00")]
    public void Valor_invalido_e_recusado(string valor) =>
        Assert.Throws<ArgumentException>(() =>
            Compra.Criar(Usuario, "Mercado", Categoria, decimal.Parse(valor, System.Globalization.CultureInfo.InvariantCulture),
                Hoje, NovoCartao(10, 17), Hoje));

    [Fact]
    public void Valor_maximo_e_aceito() =>
        Assert.Equal(999_999_999_999.99m,
            Compra.Criar(Usuario, "Mercado", Categoria, 999_999_999_999.99m, Hoje, NovoCartao(10, 17), Hoje).Valor);

    // ---- Alterar ----

    [Fact]
    public void Alterar_a_data_recalcula_a_fatura()
    {
        var cartao = NovoCartao(10, 17);
        var compra = NovaCompra(cartao, "2026-12-09");

        compra.Alterar("Mercado", Categoria, 100.00m, new DateOnly(2026, 12, 10), cartao, Hoje);

        Assert.Equal(new DateOnly(2027, 1, 17), compra.VencimentoFatura);
    }

    [Fact]
    public void Alterar_o_cartao_recalcula_a_fatura()
    {
        var compra = NovaCompra(NovoCartao(10, 17), "2026-12-09");

        compra.Alterar("Mercado", Categoria, 100.00m, new DateOnly(2026, 12, 9), NovoCartao(25, 5), Hoje);

        Assert.Equal(new DateOnly(2027, 1, 5), compra.VencimentoFatura); // fecha 25/12, vence 05/01
    }

    [Fact]
    public void Com_ajuste_manual_alterar_a_data_mantem_o_mes_da_fatura()
    {
        var cartao = NovoCartao(10, 17);
        var compra = NovaCompra(cartao, "2026-12-09", ajuste: "2027-03");

        compra.Alterar("Mercado", Categoria, 100.00m, new DateOnly(2026, 12, 20), cartao, Hoje,
            new MesDeReferencia(2027, 3));

        Assert.Equal(new DateOnly(2027, 3, 17), compra.VencimentoFatura);
    }

    [Fact]
    public void Remover_o_ajuste_manual_volta_ao_calculo_automatico()
    {
        var cartao = NovoCartao(10, 17);
        var compra = NovaCompra(cartao, "2026-12-09", ajuste: "2027-03");

        compra.Alterar("Mercado", Categoria, 100.00m, new DateOnly(2026, 12, 9), cartao, Hoje);

        Assert.Equal(new DateOnly(2026, 12, 17), compra.VencimentoFatura);
        Assert.Null(compra.MesFaturaAjustado);
    }

    [Fact]
    public void Mudar_o_fechamento_do_cartao_nao_move_a_compra_ja_lancada()
    {
        var cartao = NovoCartao(10, 17);
        var compra = NovaCompra(cartao, "2026-12-09");
        cartao.Alterar(cartao.Nome, diaFechamento: 5, diaVencimento: 17);

        compra.Alterar("Mercado corrigido", Categoria, 120.00m, new DateOnly(2026, 12, 9), cartao, Hoje);

        Assert.Equal(new DateOnly(2026, 12, 17), compra.VencimentoFatura);
        Assert.Equal("Mercado corrigido", compra.Descricao);
    }

    [Fact]
    public void Compra_em_cartao_que_ficou_inativo_pode_ser_editada_mas_nao_trocar_para_outro_inativo()
    {
        var cartao = NovoCartao(10, 17);
        var compra = NovaCompra(cartao, "2026-12-09");
        cartao.Inativar();
        var outroInativo = NovoCartao(25, 5);
        outroInativo.Inativar();

        compra.Alterar("Mercado", Categoria, 50.00m, new DateOnly(2026, 12, 9), cartao, Hoje);

        Assert.Equal(50.00m, compra.Valor);
        Assert.Throws<InvalidOperationException>(() =>
            compra.Alterar("Mercado", Categoria, 50.00m, new DateOnly(2026, 12, 9), outroInativo, Hoje));
    }
}
