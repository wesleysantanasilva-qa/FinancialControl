using FinancialControl.Domain.Cartoes;
using FinancialControl.Domain.Compras;

namespace FinancialControl.Tests;

/// <summary>
/// Divisão em parcelas e vencimentos de cada parcela (US08). Os valores e datas esperados foram escritos à mão.
/// </summary>
public class ParcelamentoTests
{
    private const string Usuario = "usuario-1";
    private static readonly Guid Categoria = Guid.NewGuid();
    private static readonly DateOnly Hoje = new(2028, 6, 30);

    private static decimal[] D(params string[] valores) =>
        valores.Select(v => decimal.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();

    // ---- Divisão ----

    [Fact]
    public void Cem_reais_em_3_parcelas_da_33_34_33_33_33_33() =>
        Assert.Equal(D("33.34", "33.33", "33.33"), Parcelamento.Dividir(100.00m, 3));

    [Fact]
    public void Dez_reais_em_3_parcelas_da_3_34_3_33_3_33() =>
        Assert.Equal(D("3.34", "3.33", "3.33"), Parcelamento.Dividir(10.00m, 3));

    [Fact]
    public void Duzentos_e_cinquenta_reais_em_3_parcelas_da_83_34_83_33_83_33() =>
        Assert.Equal(D("83.34", "83.33", "83.33"), Parcelamento.Dividir(250.00m, 3));

    [Fact]
    public void Mil_reais_em_48_parcelas_da_20_99_e_47_parcelas_de_20_83()
    {
        var parcelas = Parcelamento.Dividir(1000.00m, 48);

        Assert.Equal(48, parcelas.Count);
        Assert.Equal(20.99m, parcelas[0]);
        Assert.All(parcelas.Skip(1), p => Assert.Equal(20.83m, p));
        Assert.Equal(47, parcelas.Skip(1).Count());
    }

    [Fact]
    public void Cinco_centavos_em_5_parcelas_da_cinco_de_um_centavo() =>
        Assert.Equal(D("0.01", "0.01", "0.01", "0.01", "0.01"), Parcelamento.Dividir(0.05m, 5));

    [Fact]
    public void Cinco_centavos_em_6_parcelas_e_recusado()
    {
        Assert.Equal(ErroParcelamento.ValorInsuficiente, Parcelamento.Validar(0.05m, 6));
        Assert.Throws<ArgumentException>(() => Parcelamento.Dividir(0.05m, 6));
    }

    [Fact]
    public void Uma_parcela_tem_o_valor_inteiro() =>
        Assert.Equal(D("250.00"), Parcelamento.Dividir(250.00m, 1));

    [Theory]
    [InlineData(0)]
    [InlineData(49)]
    [InlineData(-1)]
    public void Numero_de_parcelas_fora_de_1_a_48_e_recusado(int quantidade)
    {
        Assert.Equal(ErroParcelamento.QuantidadeInvalida, Parcelamento.Validar(100.00m, quantidade));
        Assert.Throws<ArgumentException>(() => Parcelamento.Dividir(100.00m, quantidade));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(48)]
    public void Limites_de_1_e_48_parcelas_sao_aceitos(int quantidade) =>
        Assert.Null(Parcelamento.Validar(100.00m, quantidade));

    [Fact]
    public void Quarenta_e_oito_centavos_em_48_parcelas_e_aceito_e_47_centavos_nao()
    {
        Assert.Null(Parcelamento.Validar(0.48m, 48));
        Assert.Equal(ErroParcelamento.ValorInsuficiente, Parcelamento.Validar(0.47m, 48));
    }

    [Fact]
    public void Parcelas_mantem_duas_casas_decimais() =>
        Assert.Equal(["1.00", "1.00"], Parcelamento.Dividir(2.00m, 2).Select(p => p.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    public static TheoryData<decimal> Totais => new()
    {
        0.01m, 0.02m, 0.47m, 0.48m, 0.49m, 1.00m, 9.99m, 10.00m, 33.33m, 99.99m, 100.00m, 100.01m, 250.00m,
        999.99m, 1000.00m, 1234.56m, 12345.67m, 50000.03m, 999999999999.99m,
    };

    /// <summary>Propriedade: para qualquer total e quantidade possíveis, a soma é exata e nenhuma parcela fica abaixo de 0,01.</summary>
    [Theory]
    [MemberData(nameof(Totais))]
    public void Soma_das_parcelas_e_sempre_o_total_e_nenhuma_fica_abaixo_de_um_centavo(decimal total)
    {
        for (var quantidade = 1; quantidade <= 48; quantidade++)
        {
            if (total * 100 < quantidade)
            {
                Assert.Equal(ErroParcelamento.ValorInsuficiente, Parcelamento.Validar(total, quantidade));
                continue;
            }

            var parcelas = Parcelamento.Dividir(total, quantidade);

            Assert.Equal(quantidade, parcelas.Count);
            Assert.Equal(total, parcelas.Sum());
            Assert.All(parcelas, p => Assert.True(p >= 0.01m, $"{total} em {quantidade}: parcela de {p}"));
            // A partir da 2ª, todas iguais; a 1ª só recebe o resto (menos de 1 centavo por parcela).
            Assert.All(parcelas.Skip(1), p => Assert.Equal(parcelas[^1], p));
            Assert.InRange(parcelas[0] - parcelas[^1], 0m, (quantidade - 1) * 0.01m);
        }
    }

    // ---- Vencimentos das parcelas ----

    private static IReadOnlyList<DateOnly> VencimentosDaCompra(int fechamento, int vencimento, string data,
        int parcelas, string? ajuste = null)
    {
        var cartao = Cartao.Criar(Usuario, "Cartão", fechamento, vencimento);
        var compra = Compra.Criar(Usuario, "Compra", Categoria, 1000.00m, DateOnly.Parse(data), cartao, Hoje,
            ajuste is null ? null : Domain.Saldos.MesDeReferencia.Ler(ajuste), parcelas);
        return compra.Parcelas.Select(p => p.Vencimento).ToList();
    }

    private static DateOnly[] Datas(params string[] datas) => datas.Select(DateOnly.Parse).ToArray();

    [Fact]
    public void Cartao_10_17_compra_09_12_2026_em_3x_vence_em_17_12_17_01_e_17_02() =>
        Assert.Equal(Datas("2026-12-17", "2027-01-17", "2027-02-17"), VencimentosDaCompra(10, 17, "2026-12-09", 3));

    [Fact]
    public void Cartao_25_5_compra_20_12_2026_em_3x_vence_em_05_01_05_02_e_05_03() =>
        Assert.Equal(Datas("2027-01-05", "2027-02-05", "2027-03-05"), VencimentosDaCompra(25, 5, "2026-12-20", 3));

    [Fact]
    public void Vencimento_31_cai_em_28_02_e_volta_para_31_03() =>
        Assert.Equal(Datas("2026-12-31", "2027-01-31", "2027-02-28", "2027-03-31"),
            VencimentosDaCompra(10, 31, "2026-12-09", 4));

    [Fact]
    public void Vencimento_29_em_ano_comum_cai_em_28_02_e_volta_para_29_03() =>
        Assert.Equal(Datas("2027-01-29", "2027-02-28", "2027-03-29"), VencimentosDaCompra(10, 29, "2027-01-05", 3));

    [Fact]
    public void Vencimento_29_em_ano_bissexto_fica_em_29_02() =>
        Assert.Equal(Datas("2028-01-29", "2028-02-29", "2028-03-29"), VencimentosDaCompra(10, 29, "2028-01-05", 3));

    [Fact]
    public void Vencimento_igual_ao_fechamento_cai_no_mes_seguinte_ao_do_fechamento()
    {
        // Compra em 14/12/2026, antes do fechamento (15/12): a fatura fecha em 15/12 e, como o vencimento (15)
        // é menor ou igual ao fechamento (15), vence no mês seguinte: 15/01/2027. A 2ª parcela, um mês depois.
        Assert.Equal(Datas("2027-01-15", "2027-02-15"), VencimentosDaCompra(15, 15, "2026-12-14", 2));
    }

    [Fact]
    public void Compra_no_fechamento_de_dezembro_cruza_a_virada_do_ano() =>
        // 10/12/2026 é o dia do fechamento: a 1ª parcela já vai para janeiro de 2027.
        Assert.Equal(Datas("2027-01-17", "2027-02-17", "2027-03-17"), VencimentosDaCompra(10, 17, "2026-12-10", 3));

    [Fact]
    public void Compra_em_48x_tem_a_ultima_parcela_47_meses_depois_da_primeira()
    {
        var vencimentos = VencimentosDaCompra(10, 17, "2026-12-09", 48);

        Assert.Equal(48, vencimentos.Count);
        Assert.Equal(new DateOnly(2026, 12, 17), vencimentos[0]);
        Assert.Equal(new DateOnly(2027, 1, 17), vencimentos[1]);   // virada do ano
        Assert.Equal(new DateOnly(2027, 12, 17), vencimentos[12]);
        Assert.Equal(new DateOnly(2030, 11, 17), vencimentos[47]); // dez/2026 + 47 meses = nov/2030
    }

    [Fact]
    public void Ajuste_manual_vale_para_a_1a_parcela_e_as_demais_acompanham() =>
        Assert.Equal(Datas("2027-03-31", "2027-04-30", "2027-05-31"),
            VencimentosDaCompra(10, 31, "2026-12-09", 3, ajuste: "2027-03"));

    [Fact]
    public void Parcelas_sao_numeradas_de_1_ate_o_total()
    {
        var compra = Compra.Criar(Usuario, "Compra", Categoria, 100.00m, new DateOnly(2026, 12, 9),
            Cartao.Criar(Usuario, "Cartão", 10, 17), Hoje, quantidadeParcelas: 4);

        Assert.Equal([1, 2, 3, 4], compra.Parcelas.Select(p => p.Numero));
        Assert.Equal(4, compra.QuantidadeParcelas);
        Assert.All(compra.Parcelas, p => Assert.False(p.Travada));
    }
}
