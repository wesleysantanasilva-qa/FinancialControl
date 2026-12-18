using System.Globalization;
using FinancialControl.Domain.Despesas;
using FinancialControl.Domain.Receitas;

namespace FinancialControl.Tests;

public class DespesaTests
{
    private const string Usuario = "usuario-1";
    private static readonly Guid Categoria = Guid.NewGuid();
    private static readonly DateOnly Hoje = new(2026, 12, 17);

    private static decimal D(string valor) => decimal.Parse(valor, CultureInfo.InvariantCulture);

    private static Despesa Nova(DateOnly? vencimento = null) =>
        Despesa.Criar(Usuario, "Aluguel", Categoria, 1500m, vencimento ?? Hoje);

    // ---- Valor ----

    [Theory]
    [InlineData("0.01")]
    [InlineData("1")]
    [InlineData("1500.5")]
    [InlineData("10.100")] // zeros à direita não são casas a mais
    [InlineData("999999999999.99")]
    public void Valor_positivo_com_ate_2_casas_ate_o_maximo_e_aceito(string valor) =>
        Assert.Null(Despesa.ValidarValor(D(valor)));

    [Theory]
    [InlineData("0")]
    [InlineData("0.00")]
    [InlineData("-0.01")]
    [InlineData("-100")]
    public void Valor_zero_ou_negativo_e_recusado(string valor) =>
        Assert.Equal(ErroValor.NaoPositivo, Despesa.ValidarValor(D(valor)));

    [Theory]
    [InlineData("10.123")]
    [InlineData("0.001")]
    public void Valor_com_mais_de_2_casas_e_recusado(string valor) =>
        Assert.Equal(ErroValor.MaisDeDuasCasas, Despesa.ValidarValor(D(valor)));

    [Fact]
    public void Valor_um_centavo_acima_do_maximo_e_recusado() =>
        Assert.Equal(ErroValor.AcimaDoMaximo, Despesa.ValidarValor(Despesa.ValorMaximo + 0.01m));

    [Fact]
    public void Limite_maximo_e_o_mesmo_das_receitas() =>
        Assert.Equal(Receita.ValorMaximo, Despesa.ValorMaximo);

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("10.123")]
    [InlineData("1000000000000")]
    public void Valor_invalido_nao_cria_despesa_no_dominio(string valor) =>
        Assert.Throws<ArgumentException>(() => Despesa.Criar(Usuario, "Aluguel", Categoria, D(valor), Hoje));

    // ---- Demais campos ----

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Descricao_vazia_nao_cria_despesa_no_dominio(string descricao) =>
        Assert.Throws<ArgumentException>(() => Despesa.Criar(Usuario, descricao, Categoria, 10m, Hoje));

    [Fact]
    public void Descricao_com_201_caracteres_nao_cria_despesa_e_com_200_cria()
    {
        Assert.Throws<ArgumentException>(() => Despesa.Criar(Usuario, new string('a', 201), Categoria, 10m, Hoje));
        Assert.Equal(200, Despesa.Criar(Usuario, new string('a', 200), Categoria, 10m, Hoje).Descricao.Length);
    }

    [Fact]
    public void Categoria_vazia_nao_cria_despesa_no_dominio() =>
        Assert.Throws<ArgumentException>(() => Despesa.Criar(Usuario, "Aluguel", Guid.Empty, 10m, Hoje));

    [Fact]
    public void Descricao_e_aparada_ao_criar() =>
        Assert.Equal("Aluguel", Despesa.Criar(Usuario, "  Aluguel  ", Categoria, 10m, Hoje).Descricao);

    // ---- Status ----

    [Fact]
    public void Despesa_nasce_pendente_sem_data_de_pagamento()
    {
        var despesa = Nova();

        Assert.Equal(StatusDespesa.Pendente, despesa.Status);
        Assert.Null(despesa.DataPagamento);
    }

    [Fact]
    public void Marcar_como_paga_registra_a_data_do_pagamento()
    {
        var despesa = Nova();

        despesa.MarcarComoPaga(new DateOnly(2026, 12, 10), Hoje);

        Assert.Equal(StatusDespesa.Paga, despesa.Status);
        Assert.Equal(new DateOnly(2026, 12, 10), despesa.DataPagamento);
    }

    [Fact]
    public void Pagamento_com_data_de_hoje_e_aceito_e_de_amanha_e_recusado()
    {
        var despesa = Nova();

        Assert.Throws<ArgumentException>(() => despesa.MarcarComoPaga(Hoje.AddDays(1), Hoje));
        Assert.Equal(StatusDespesa.Pendente, despesa.Status);

        despesa.MarcarComoPaga(Hoje, Hoje);
        Assert.Equal(Hoje, despesa.DataPagamento);
    }

    [Fact]
    public void Pagar_de_novo_troca_a_data_do_pagamento()
    {
        var despesa = Nova();
        despesa.MarcarComoPaga(new DateOnly(2026, 12, 1), Hoje);

        despesa.MarcarComoPaga(new DateOnly(2026, 12, 5), Hoje);

        Assert.Equal(new DateOnly(2026, 12, 5), despesa.DataPagamento);
    }

    [Fact]
    public void Desfazer_pagamento_volta_a_pendente_e_apaga_a_data()
    {
        var despesa = Nova();
        despesa.MarcarComoPaga(Hoje, Hoje);

        despesa.DesfazerPagamento();

        Assert.Equal(StatusDespesa.Pendente, despesa.Status);
        Assert.Null(despesa.DataPagamento);
    }

    [Fact]
    public void Editar_despesa_paga_mantem_status_e_data_do_pagamento()
    {
        var despesa = Nova();
        despesa.MarcarComoPaga(Hoje, Hoje);

        despesa.Alterar("Aluguel de dezembro", Categoria, 1600m, Hoje.AddDays(3));

        Assert.Equal(StatusDespesa.Paga, despesa.Status);
        Assert.Equal(Hoje, despesa.DataPagamento);
    }

    // ---- Situação (atrasada calculada na leitura) ----

    [Fact]
    public void Pendente_que_venceu_ontem_aparece_atrasada() =>
        Assert.Equal(SituacaoDespesa.Atrasada, Nova(Hoje.AddDays(-1)).SituacaoEm(Hoje));

    [Fact]
    public void Pendente_que_vence_hoje_continua_pendente() =>
        Assert.Equal(SituacaoDespesa.Pendente, Nova(Hoje).SituacaoEm(Hoje));

    [Fact]
    public void Pendente_que_vence_amanha_continua_pendente() =>
        Assert.Equal(SituacaoDespesa.Pendente, Nova(Hoje.AddDays(1)).SituacaoEm(Hoje));

    [Fact]
    public void Paga_com_vencimento_passado_aparece_paga_e_nao_atrasada()
    {
        var despesa = Nova(Hoje.AddDays(-10));
        despesa.MarcarComoPaga(Hoje, Hoje);

        Assert.Equal(SituacaoDespesa.Paga, despesa.SituacaoEm(Hoje));
    }

    [Fact]
    public void Desfazer_pagamento_de_despesa_vencida_volta_a_aparecer_atrasada()
    {
        var despesa = Nova(Hoje.AddDays(-1));
        despesa.MarcarComoPaga(Hoje, Hoje);

        despesa.DesfazerPagamento();

        Assert.Equal(SituacaoDespesa.Atrasada, despesa.SituacaoEm(Hoje));
    }

    [Fact]
    public void Situacao_muda_com_o_dia_sem_alterar_o_status_gravado()
    {
        var despesa = Nova(Hoje);

        Assert.Equal(SituacaoDespesa.Pendente, despesa.SituacaoEm(Hoje));
        Assert.Equal(SituacaoDespesa.Atrasada, despesa.SituacaoEm(Hoje.AddDays(1)));
        Assert.Equal(StatusDespesa.Pendente, despesa.Status);
    }
}
