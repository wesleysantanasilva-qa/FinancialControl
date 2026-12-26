using FinancialControl.Domain.Cartoes;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Tests;

public class CartaoTests
{
    private const string Usuario = "usuario-1";

    // ---- Data real do dia no mês: valores esperados escritos à mão ----

    [Theory]
    // Dia 28: existe em todos os meses.
    [InlineData(28, 2027, 2, "2027-02-28")]
    [InlineData(28, 2028, 2, "2028-02-28")]
    [InlineData(28, 2027, 4, "2027-04-28")]
    [InlineData(28, 2027, 1, "2027-01-28")]
    // Dia 29: some só no fevereiro comum.
    [InlineData(29, 2027, 2, "2027-02-28")]
    [InlineData(29, 2028, 2, "2028-02-29")]
    [InlineData(29, 2027, 4, "2027-04-29")]
    [InlineData(29, 2027, 1, "2027-01-29")]
    // Dia 30: some nos dois fevereiros.
    [InlineData(30, 2027, 2, "2027-02-28")]
    [InlineData(30, 2028, 2, "2028-02-29")]
    [InlineData(30, 2027, 4, "2027-04-30")]
    [InlineData(30, 2027, 1, "2027-01-30")]
    // Dia 31: some em fevereiro e nos meses de 30 dias.
    [InlineData(31, 2027, 2, "2027-02-28")]
    [InlineData(31, 2028, 2, "2028-02-29")]
    [InlineData(31, 2027, 4, "2027-04-30")]
    [InlineData(31, 2027, 11, "2027-11-30")]
    [InlineData(31, 2027, 1, "2027-01-31")]
    [InlineData(31, 2027, 12, "2027-12-31")]
    // Primeiro dia: nunca muda.
    [InlineData(1, 2027, 2, "2027-02-01")]
    public void Dia_que_nao_existe_no_mes_usa_o_ultimo_dia(int dia, int ano, int mes, string esperado) =>
        Assert.Equal(DateOnly.Parse(esperado), Cartao.DiaNoMes(dia, new MesDeReferencia(ano, mes)));

    [Fact]
    public void Datas_do_cartao_em_fevereiro_bissexto_ajustam_so_o_dia_que_nao_existe()
    {
        var cartao = Cartao.Criar(Usuario, "Nubank", diaFechamento: 31, diaVencimento: 10);

        var datas = cartao.DatasNoMes(new MesDeReferencia(2028, 2));

        Assert.Equal(new DateOnly(2028, 2, 29), datas.Fechamento);
        Assert.Equal(new DateOnly(2028, 2, 10), datas.Vencimento);
    }

    [Fact]
    public void Datas_do_cartao_em_fevereiro_comum_ajustam_fechamento_e_vencimento()
    {
        var cartao = Cartao.Criar(Usuario, "Inter", diaFechamento: 29, diaVencimento: 30);

        var datas = cartao.DatasNoMes(new MesDeReferencia(2027, 2));

        Assert.Equal(new DateOnly(2027, 2, 28), datas.Fechamento);
        Assert.Equal(new DateOnly(2027, 2, 28), datas.Vencimento);
    }

    [Fact]
    public void Datas_do_cartao_em_mes_de_30_dias_mantem_dias_validos()
    {
        var cartao = Cartao.Criar(Usuario, "Itaú", diaFechamento: 30, diaVencimento: 31);

        var datas = cartao.DatasNoMes(new MesDeReferencia(2027, 6));

        Assert.Equal(new DateOnly(2027, 6, 30), datas.Fechamento);
        Assert.Equal(new DateOnly(2027, 6, 30), datas.Vencimento);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(32)]
    [InlineData(-1)]
    public void Dia_fora_de_1_a_31_e_recusado_no_calculo_de_datas(int dia) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Cartao.DiaNoMes(dia, new MesDeReferencia(2027, 1)));

    // ---- Regras da entidade ----

    [Theory]
    [InlineData(1, 1)]
    [InlineData(31, 31)]
    [InlineData(5, 15)]
    public void Dias_de_1_a_31_sao_aceitos(int fechamento, int vencimento)
    {
        var cartao = Cartao.Criar(Usuario, "Nubank", fechamento, vencimento);

        Assert.Equal(fechamento, cartao.DiaFechamento);
        Assert.Equal(vencimento, cartao.DiaVencimento);
        Assert.True(cartao.Ativo);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(32, 10)]
    [InlineData(10, 0)]
    [InlineData(10, 32)]
    public void Dia_fora_de_1_a_31_nao_cria_cartao(int fechamento, int vencimento) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Cartao.Criar(Usuario, "Nubank", fechamento, vencimento));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Nome_vazio_nao_cria_cartao(string nome) =>
        Assert.Throws<ArgumentException>(() => Cartao.Criar(Usuario, nome, 5, 15));

    [Theory]
    [InlineData("  Nubank  ", "NUBANK")]
    [InlineData("nubank", "NUBANK")]
    [InlineData("Cartão Itaú ", "CARTÃO ITAÚ")]
    public void Normaliza_aparando_e_ignorando_maiusculas(string nome, string esperado) =>
        Assert.Equal(esperado, Cartao.NormalizarNome(nome));

    [Fact]
    public void Nome_e_gravado_sem_espacos_nas_pontas()
    {
        var cartao = Cartao.Criar(Usuario, "  Nubank  ", 5, 15);

        Assert.Equal("Nubank", cartao.Nome);
        Assert.Equal("NUBANK", cartao.NomeNormalizado);
    }

    [Fact]
    public void Inativar_e_reativar_mudam_so_a_situacao()
    {
        var cartao = Cartao.Criar(Usuario, "Nubank", 5, 15);

        cartao.Inativar();
        Assert.False(cartao.Ativo);

        cartao.Reativar();
        Assert.True(cartao.Ativo);
        Assert.Equal("Nubank", cartao.Nome);
        Assert.Equal(5, cartao.DiaFechamento);
        Assert.Equal(15, cartao.DiaVencimento);
    }
}
