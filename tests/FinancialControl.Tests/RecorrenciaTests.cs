using FinancialControl.Domain.Cartoes;
using FinancialControl.Domain.Compras;
using FinancialControl.Domain.Despesas;
using FinancialControl.Domain.Recorrencias;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Tests;

/// <summary>Regras de data e de geração da recorrência (US11 parte 1), sem banco. Esperados escritos à mão.</summary>
public class RecorrenciaTests
{
    private const string Usuario = "usuario-1";
    private static readonly Guid Moradia = new("0b6f4b3e-0001-4c3a-9a10-000000000003");

    private static Recorrencia Despesa(int dia, DateOnly inicio, DateOnly? fim = null, decimal valor = 100m) =>
        Recorrencia.Criar(Usuario, TipoRecorrencia.Despesa, "Internet", Moradia, valor, dia, inicio, fim, null);

    private static Recorrencia Compra(Cartao cartao, int dia, DateOnly inicio, decimal valor = 39.90m) =>
        Recorrencia.Criar(Usuario, TipoRecorrencia.CompraCartao, "Streaming", Moradia, valor, dia, inicio, null, cartao.Id);

    private static List<DateOnly> Datas(Recorrencia r, string de, string ate) =>
        r.Ocorrencias(MesDeReferencia.Ler(de), MesDeReferencia.Ler(ate)).Select(o => o.Data).ToList();

    private static DateOnly D(int ano, int mes, int dia) => new(ano, mes, dia);

    // ---- Datas das ocorrências ----

    [Fact]
    public void Dia_31_usa_o_ultimo_dia_dos_meses_curtos()
    {
        var r = Despesa(31, D(2027, 1, 31));

        Assert.Equal([D(2027, 1, 31), D(2027, 2, 28), D(2027, 3, 31), D(2027, 4, 30)], Datas(r, "2027-01", "2027-04"));
    }

    [Fact]
    public void Dia_31_em_fevereiro_de_ano_bissexto_cai_no_dia_29()
    {
        var r = Despesa(31, D(2028, 1, 31));

        Assert.Equal([D(2028, 1, 31), D(2028, 2, 29), D(2028, 3, 31)], Datas(r, "2028-01", "2028-03"));
    }

    [Fact]
    public void Dia_30_volta_ao_dia_original_depois_de_fevereiro()
    {
        var r = Despesa(30, D(2027, 1, 30));

        Assert.Equal([D(2027, 1, 30), D(2027, 2, 28), D(2027, 3, 30)], Datas(r, "2027-01", "2027-03"));
    }

    [Fact]
    public void Dia_anterior_ao_inicio_no_primeiro_mes_comeca_no_mes_seguinte()
    {
        var r = Despesa(15, D(2027, 1, 20));

        Assert.Null(r.OcorrenciaNoMes(MesDeReferencia.Ler("2027-01")));
        Assert.Equal([D(2027, 2, 15), D(2027, 3, 15)], Datas(r, "2027-01", "2027-03"));
    }

    [Fact]
    public void Ocorrencia_no_dia_do_fim_existe_e_as_depois_nao()
    {
        var r = Despesa(15, D(2027, 1, 15), fim: D(2027, 3, 15));

        Assert.Equal([D(2027, 1, 15), D(2027, 2, 15), D(2027, 3, 15)], Datas(r, "2027-01", "2027-12"));
    }

    [Fact]
    public void Ocorrencia_depois_do_fim_no_mesmo_mes_nao_existe()
    {
        var r = Despesa(20, D(2027, 1, 20), fim: D(2027, 3, 15));

        Assert.Equal([D(2027, 1, 20), D(2027, 2, 20)], Datas(r, "2027-01", "2027-12"));
    }

    [Fact]
    public void Busca_a_partir_de_um_mes_anterior_ao_inicio_comeca_no_inicio()
    {
        var r = Despesa(10, D(2027, 3, 10));

        Assert.Equal([D(2027, 3, 10), D(2027, 4, 10)], Datas(r, "2027-01", "2027-04"));
    }

    // ---- Janela ----

    [Fact]
    public void Janela_vai_ate_o_mes_atual_mais_24_meses()
    {
        Assert.Equal("2029-01", Recorrencia.LimiteDaJanela(D(2027, 1, 5)).ToString());
        Assert.Equal("2028-12", Recorrencia.LimiteDaJanela(D(2026, 12, 31)).ToString());
    }

    [Fact]
    public void Janela_com_inicio_no_mes_atual_tem_25_ocorrencias()
    {
        var r = Despesa(5, D(2027, 1, 5));
        var hoje = D(2027, 1, 5);

        var datas = r.Ocorrencias(MesDeReferencia.De(hoje), Recorrencia.LimiteDaJanela(hoje)).ToList();

        Assert.Equal(25, datas.Count);
        Assert.Equal(D(2027, 1, 5), datas[0].Data);
        Assert.Equal(D(2029, 1, 5), datas[^1].Data);
    }

    // ---- Próxima ocorrência ----

    [Theory]
    [InlineData("2027-01-05", "2027-01-10")]
    [InlineData("2027-01-10", "2027-01-10")]
    [InlineData("2027-01-11", "2027-02-10")]
    [InlineData("2027-03-20", "2027-04-10")]
    public void Proxima_ocorrencia_e_a_primeira_de_hoje_em_diante(string hoje, string esperada)
    {
        var r = Despesa(10, D(2027, 1, 10));

        Assert.Equal(DateOnly.Parse(esperada), r.ProximaOcorrencia(DateOnly.Parse(hoje)));
    }

    [Fact]
    public void Proxima_ocorrencia_com_inicio_futuro_respeita_o_inicio()
    {
        var r = Despesa(15, D(2027, 6, 20));

        Assert.Equal(D(2027, 7, 15), r.ProximaOcorrencia(D(2027, 1, 5)));
    }

    [Fact]
    public void Sem_proxima_ocorrencia_depois_do_fim()
    {
        var r = Despesa(10, D(2027, 1, 10), fim: D(2027, 2, 10));

        Assert.Null(r.ProximaOcorrencia(D(2027, 2, 11)));
    }

    // ---- Validações ----

    [Theory]
    [InlineData("2026-12-31", false)]
    [InlineData("2027-01-01", true)]
    [InlineData("2027-01-04", true)]
    [InlineData("2029-05-10", true)]
    public void Inicio_nao_pode_ser_anterior_ao_primeiro_dia_do_mes_atual(string inicio, bool valido)
    {
        Assert.Equal(valido, Recorrencia.InicioValido(DateOnly.Parse(inicio), D(2027, 1, 5)));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("2027-01-10", true)]
    [InlineData("2027-01-09", false)]
    public void Fim_nao_pode_ser_anterior_ao_inicio(string? fim, bool valido)
    {
        Assert.Equal(valido, Recorrencia.FimValido(D(2027, 1, 10), fim is null ? null : DateOnly.Parse(fim)));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(31, true)]
    [InlineData(32, false)]
    public void Dia_do_mes_vai_de_1_a_31(int dia, bool valido) => Assert.Equal(valido, Recorrencia.DiaValido(dia));

    [Fact]
    public void Compra_recorrente_sem_cartao_e_recusada()
    {
        Assert.Throws<ArgumentException>(() => Recorrencia.Criar(Usuario, TipoRecorrencia.CompraCartao, "Streaming",
            Moradia, 39.90m, 5, D(2027, 1, 5), null, null));
    }

    [Fact]
    public void Despesa_fixa_ignora_o_cartao()
    {
        var r = Recorrencia.Criar(Usuario, TipoRecorrencia.Despesa, "Internet", Moradia, 100m, 5, D(2027, 1, 5), null,
            Guid.NewGuid());

        Assert.Null(r.CartaoId);
    }

    // ---- Ocorrências de compra: fatura e vencimento pelas regras do cartão ----

    [Theory]
    [InlineData(5, "2027-01-05", "2027-01-05", "2027-01-17")]
    [InlineData(5, "2027-01-05", "2027-02-05", "2027-02-17")]
    [InlineData(15, "2027-01-15", "2027-01-15", "2027-02-17")]
    [InlineData(15, "2027-01-15", "2027-02-15", "2027-03-17")]
    [InlineData(15, "2027-01-15", "2027-03-15", "2027-04-17")]
    public void Ocorrencia_de_compra_segue_fechamento_10_e_vencimento_17(int dia, string inicio, string data,
        string vencimento)
    {
        var cartao = Cartao.Criar(Usuario, "Nubank", 10, 17);
        var r = Compra(cartao, dia, DateOnly.Parse(inicio));
        var d = DateOnly.Parse(data);

        var compra = Domain.Compras.Compra.CriarOcorrencia(r, MesDeReferencia.De(d), d, cartao);

        Assert.Equal(d, compra.DataCompra);
        Assert.Equal(DateOnly.Parse(vencimento), compra.VencimentoFatura);
        Assert.Equal(1, compra.QuantidadeParcelas);
        Assert.Equal(39.90m, compra.Valor);
        Assert.Equal(r.Id, compra.RecorrenciaId);
    }

    [Fact]
    public void Ocorrencia_de_compra_com_vencimento_31_em_fevereiro_vence_no_dia_28()
    {
        var cartao = Cartao.Criar(Usuario, "Nubank", 10, 31);
        var r = Compra(cartao, 5, D(2027, 2, 5));

        var compra = Domain.Compras.Compra.CriarOcorrencia(r, MesDeReferencia.Ler("2027-02"), D(2027, 2, 5), cartao);

        Assert.Equal(D(2027, 2, 28), compra.VencimentoFatura);
    }

    [Fact]
    public void Ocorrencia_de_compra_aceita_data_futura_mas_compra_avulsa_nao()
    {
        var cartao = Cartao.Criar(Usuario, "Nubank", 10, 17);
        var r = Compra(cartao, 5, D(2027, 1, 5));

        var futura = Domain.Compras.Compra.CriarOcorrencia(r, MesDeReferencia.Ler("2028-06"), D(2028, 6, 5), cartao);

        Assert.Equal(D(2028, 6, 5), futura.DataCompra);
        Assert.Throws<ArgumentException>(() => Domain.Compras.Compra.Criar(Usuario, "Avulsa", Moradia, 10m,
            D(2028, 6, 5), cartao, hoje: D(2027, 1, 5)));
    }

    [Fact]
    public void Ocorrencia_de_compra_com_cartao_inativo_e_recusada()
    {
        var cartao = Cartao.Criar(Usuario, "Nubank", 10, 17);
        var r = Compra(cartao, 5, D(2027, 1, 5));
        cartao.Inativar();

        Assert.Throws<InvalidOperationException>(() =>
            Domain.Compras.Compra.CriarOcorrencia(r, MesDeReferencia.Ler("2027-01"), D(2027, 1, 5), cartao));
    }

    [Fact]
    public void Editar_ocorrencia_de_compra_futura_mantendo_a_data_e_aceito_e_marca_como_ajustada()
    {
        var cartao = Cartao.Criar(Usuario, "Nubank", 10, 17);
        var r = Compra(cartao, 5, D(2027, 1, 5));
        var compra = Domain.Compras.Compra.CriarOcorrencia(r, MesDeReferencia.Ler("2027-03"), D(2027, 3, 5), cartao);

        compra.Alterar("Streaming", Moradia, 44.90m, D(2027, 3, 5), cartao, hoje: D(2027, 1, 5));

        Assert.Equal(44.90m, compra.Valor);
        Assert.True(compra.AjustadaManualmente);
        Assert.False(compra.AceitaDataNaEdicao(D(2027, 3, 6), D(2027, 1, 5)));
    }

    // ---- Ocorrências de despesa ----

    [Fact]
    public void Ocorrencia_de_despesa_nasce_pendente_com_vencimento_na_data()
    {
        var r = Despesa(10, D(2027, 1, 10));

        var despesa = Domain.Despesas.Despesa.CriarOcorrencia(r, MesDeReferencia.Ler("2027-02"), D(2027, 2, 10));

        Assert.Equal((StatusDespesa.Pendente, D(2027, 2, 10), 100m, "Internet", r.Id, "2027-02", false),
            (despesa.Status, despesa.Vencimento, despesa.Valor, despesa.Descricao, despesa.RecorrenciaId,
                despesa.MesOcorrencia.ToString(), despesa.AjustadaManualmente));
    }

    [Fact]
    public void Editar_ocorrencia_de_despesa_marca_como_ajustada()
    {
        var r = Despesa(10, D(2027, 1, 10));
        var despesa = Domain.Despesas.Despesa.CriarOcorrencia(r, MesDeReferencia.Ler("2027-04"), D(2027, 4, 10));

        despesa.Alterar("Internet", Moradia, 90m, D(2027, 4, 10));

        Assert.True(despesa.AjustadaManualmente);
    }

    [Fact]
    public void Salvar_ocorrencia_sem_mudar_nada_nao_marca_como_ajustada()
    {
        var r = Despesa(10, D(2027, 1, 10));
        var despesa = Domain.Despesas.Despesa.CriarOcorrencia(r, MesDeReferencia.Ler("2027-04"), D(2027, 4, 10));

        despesa.Alterar(" Internet ", Moradia, 100m, D(2027, 4, 10));

        Assert.False(despesa.AjustadaManualmente);
    }

    [Fact]
    public void Editar_despesa_avulsa_nunca_marca_como_ajustada()
    {
        var despesa = Domain.Despesas.Despesa.Criar(Usuario, "Aluguel", Moradia, 1500m, D(2027, 1, 10));

        despesa.Alterar("Aluguel", Moradia, 1600m, D(2027, 1, 10));

        Assert.False(despesa.AjustadaManualmente);
    }

    [Fact]
    public void Desvincular_deixa_a_despesa_como_registro_normal()
    {
        var r = Despesa(10, D(2027, 1, 10));
        var despesa = Domain.Despesas.Despesa.CriarOcorrencia(r, MesDeReferencia.Ler("2027-01"), D(2027, 1, 10));
        despesa.Alterar("Internet", Moradia, 90m, D(2027, 1, 10));

        despesa.Desvincular();

        Assert.Equal((null, null, false), (despesa.RecorrenciaId, despesa.MesOcorrencia, despesa.AjustadaManualmente));
        Assert.Equal(90m, despesa.Valor);
    }
}
