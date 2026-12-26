using FinancialControl.Domain.Receitas;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Tests;

public class ReceitaTests
{
    private const string Usuario = "usuario-1";
    private static readonly Guid Categoria = Guid.NewGuid();
    private static readonly DateOnly Data = new(2026, 12, 17);

    // ---- Valor ----

    [Theory]
    [InlineData("0.01")]
    [InlineData("1")]
    [InlineData("1500.5")]
    [InlineData("1500.50")]
    [InlineData("10.100")] // zeros à direita não são casas a mais
    [InlineData("999999999999.99")]
    public void Valor_positivo_com_ate_2_casas_e_aceito(string valor) =>
        Assert.Null(Receita.ValidarValor(decimal.Parse(valor, System.Globalization.CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("0")]
    [InlineData("0.00")]
    [InlineData("-0.01")]
    [InlineData("-100")]
    public void Valor_zero_ou_negativo_e_recusado(string valor) =>
        Assert.Equal(ErroValor.NaoPositivo,
            Receita.ValidarValor(decimal.Parse(valor, System.Globalization.CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("10.123")]
    [InlineData("0.001")]
    [InlineData("1500.555")]
    public void Valor_com_mais_de_2_casas_e_recusado(string valor) =>
        Assert.Equal(ErroValor.MaisDeDuasCasas,
            Receita.ValidarValor(decimal.Parse(valor, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Valor_acima_do_maximo_e_recusado() =>
        Assert.Equal(ErroValor.AcimaDoMaximo, Receita.ValidarValor(Receita.ValorMaximo + 0.01m));

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("10.123")]
    public void Valor_invalido_nao_cria_receita_no_dominio(string valor) =>
        Assert.Throws<ArgumentException>(() => Receita.Criar(Usuario, "Salário", Categoria,
            decimal.Parse(valor, System.Globalization.CultureInfo.InvariantCulture), Data));

    // ---- Status ----

    [Fact]
    public void Receita_nasce_como_prevista_sem_status_informado()
    {
        var receita = Receita.Criar(Usuario, "Salário", Categoria, 1000m, Data);

        Assert.Equal(StatusReceita.Prevista, receita.Status);
    }

    [Fact]
    public void Receita_pode_nascer_como_recebida_quando_informado()
    {
        var receita = Receita.Criar(Usuario, "Salário", Categoria, 1000m, Data, StatusReceita.Recebida);

        Assert.Equal(StatusReceita.Recebida, receita.Status);
    }

    [Theory]
    [InlineData("Prevista", StatusReceita.Prevista)]
    [InlineData("Recebida", StatusReceita.Recebida)]
    [InlineData("recebida", StatusReceita.Recebida)]
    [InlineData("  PREVISTA ", StatusReceita.Prevista)]
    public void Status_prevista_ou_recebida_e_aceito(string texto, StatusReceita esperado)
    {
        Assert.True(Receita.TentarLerStatus(texto, out var status));
        Assert.Equal(esperado, status);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("Paga")]
    [InlineData("1")]
    [InlineData("99")]
    [InlineData("Prevista,Recebida")]
    public void Status_desconhecido_e_recusado(string? texto) =>
        Assert.False(Receita.TentarLerStatus(texto, out _));

    [Fact]
    public void Status_fora_do_enum_nao_cria_receita_no_dominio() =>
        Assert.Throws<ArgumentException>(() =>
            Receita.Criar(Usuario, "Salário", Categoria, 1000m, Data, (StatusReceita)99));

    // ---- Demais campos ----

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Descricao_vazia_nao_cria_receita_no_dominio(string descricao) =>
        Assert.Throws<ArgumentException>(() => Receita.Criar(Usuario, descricao, Categoria, 1000m, Data));

    [Fact]
    public void Categoria_vazia_nao_cria_receita_no_dominio() =>
        Assert.Throws<ArgumentException>(() => Receita.Criar(Usuario, "Salário", Guid.Empty, 1000m, Data));

    [Fact]
    public void Descricao_e_aparada_ao_criar() =>
        Assert.Equal("Salário", Receita.Criar(Usuario, "  Salário  ", Categoria, 1000m, Data).Descricao);

    // ---- Mês de referência ----

    [Fact]
    public void Sem_mes_de_referencia_a_receita_vale_pelo_mes_da_data()
    {
        var receita = Receita.Criar(Usuario, "Salário", Categoria, 5000m, new DateOnly(2027, 1, 31));

        Assert.Null(receita.MesReferencia);
        Assert.Equal(new MesDeReferencia(2027, 1), receita.MesEfetivo);
    }

    [Fact]
    public void Receita_de_31_01_com_referencia_2027_02_vale_por_fevereiro()
    {
        var receita = Receita.Criar(Usuario, "Salário", Categoria, 5000m, new DateOnly(2027, 1, 31),
            StatusReceita.Recebida, new MesDeReferencia(2027, 2));

        Assert.Equal(new MesDeReferencia(2027, 2), receita.MesReferencia);
        Assert.Equal(new MesDeReferencia(2027, 2), receita.MesEfetivo);
        Assert.Equal(new DateOnly(2027, 1, 31), receita.Data);
    }

    [Fact]
    public void Receita_de_31_12_com_referencia_2027_01_vale_por_janeiro_do_ano_seguinte()
    {
        var receita = Receita.Criar(Usuario, "Salário", Categoria, 5000m, new DateOnly(2026, 12, 31),
            StatusReceita.Prevista, new MesDeReferencia(2027, 1));

        Assert.Equal(new MesDeReferencia(2027, 1), receita.MesEfetivo);
    }

    [Fact]
    public void Alterar_sem_mes_de_referencia_remove_a_referencia()
    {
        var receita = Receita.Criar(Usuario, "Salário", Categoria, 5000m, new DateOnly(2027, 1, 31),
            StatusReceita.Recebida, new MesDeReferencia(2027, 2));

        receita.Alterar("Salário", Categoria, 5000m, new DateOnly(2027, 1, 31), StatusReceita.Recebida);

        Assert.Null(receita.MesReferencia);
        Assert.Equal(new MesDeReferencia(2027, 1), receita.MesEfetivo);
    }
}
