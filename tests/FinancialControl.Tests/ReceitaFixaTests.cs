using FinancialControl.Domain.Receitas;
using FinancialControl.Domain.Recorrencias;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Tests;

/// <summary>
/// US11 parte 2, sem banco: regra "último dia útil" (sem feriados), mês de referência da receita fixa e as
/// ocorrências de receita. Datas, dias da semana e meses esperados escritos à mão.
/// </summary>
public class ReceitaFixaTests
{
    private const string Usuario = "usuario-1";
    private static readonly Guid Salario = new("0b6f4b3e-0001-4c3a-9a10-000000000001");
    private static readonly Guid Moradia = new("0b6f4b3e-0001-4c3a-9a10-000000000003");

    private static DateOnly D(int ano, int mes, int dia) => new(ano, mes, dia);
    private static MesDeReferencia M(string mes) => MesDeReferencia.Ler(mes);

    private static Recorrencia Receita(RegraDoDia regra, int? dia, DateOnly inicio,
        ReferenciaDaReceita referencia = ReferenciaDaReceita.MesmoMes, decimal valor = 3000m) =>
        Recorrencia.Criar(Usuario, TipoRecorrencia.Receita, "Salário", Salario, valor, regra, dia, inicio, null, null,
            referencia);

    // ---- Último dia útil ----

    /// <summary>Mês, último dia do mês, dia da semana desse último dia, resultado e dia da semana do resultado.</summary>
    public static TheoryData<string, DateOnly, DayOfWeek, DateOnly, DayOfWeek> UltimosDiasUteis() => new()
    {
        { "2026-12", D(2026, 12, 31), DayOfWeek.Thursday, D(2026, 12, 31), DayOfWeek.Thursday },
        { "2027-01", D(2027, 1, 31), DayOfWeek.Sunday, D(2027, 1, 29), DayOfWeek.Friday },
        { "2027-02", D(2027, 2, 28), DayOfWeek.Sunday, D(2027, 2, 26), DayOfWeek.Friday },
        { "2027-03", D(2027, 3, 31), DayOfWeek.Wednesday, D(2027, 3, 31), DayOfWeek.Wednesday },
        { "2027-04", D(2027, 4, 30), DayOfWeek.Friday, D(2027, 4, 30), DayOfWeek.Friday },
        { "2027-05", D(2027, 5, 31), DayOfWeek.Monday, D(2027, 5, 31), DayOfWeek.Monday },
        { "2027-07", D(2027, 7, 31), DayOfWeek.Saturday, D(2027, 7, 30), DayOfWeek.Friday },
        { "2028-02", D(2028, 2, 29), DayOfWeek.Tuesday, D(2028, 2, 29), DayOfWeek.Tuesday },
    };

    [Theory]
    [MemberData(nameof(UltimosDiasUteis))]
    public void Ultimo_dia_util_e_o_ultimo_dia_do_mes_fora_do_fim_de_semana(string mes, DateOnly ultimoDoMes,
        DayOfWeek diaDaSemanaDoUltimo, DateOnly esperado, DayOfWeek diaDaSemanaEsperado)
    {
        // Confere o calendário de verdade: o último dia do mês e os dias da semana escritos acima.
        Assert.Equal(ultimoDoMes, M(mes).SomarMeses(1).PrimeiroDia.AddDays(-1));
        Assert.Equal(diaDaSemanaDoUltimo, ultimoDoMes.DayOfWeek);
        Assert.Equal(diaDaSemanaEsperado, esperado.DayOfWeek);

        Assert.Equal(esperado, Recorrencia.UltimoDiaUtil(M(mes)));
    }

    [Fact]
    public void Feriado_nao_e_considerado_no_ultimo_dia_util()
    {
        // 31/12/2027 é sexta: mesmo sendo véspera de feriado em muitos lugares, é o último dia útil pela regra.
        Assert.Equal(DayOfWeek.Friday, D(2027, 12, 31).DayOfWeek);
        Assert.Equal(D(2027, 12, 31), Recorrencia.UltimoDiaUtil(M("2027-12")));
    }

    [Fact]
    public void Recorrencia_com_ultimo_dia_util_gera_as_datas_de_cada_mes_e_vale_para_despesa()
    {
        var despesa = Recorrencia.Criar(Usuario, TipoRecorrencia.Despesa, "Internet", Moradia, 100m,
            RegraDoDia.UltimoDiaUtil, null, D(2027, 1, 1), null, null, ReferenciaDaReceita.MesmoMes);

        Assert.Equal([D(2027, 1, 29), D(2027, 2, 26), D(2027, 3, 31)],
            despesa.Ocorrencias(M("2027-01"), M("2027-03")).Select(o => o.Data));
        Assert.Null(despesa.DiaDoMes);
    }

    [Fact]
    public void Ultimo_dia_util_antes_do_inicio_nao_existe_no_primeiro_mes()
    {
        var r = Receita(RegraDoDia.UltimoDiaUtil, null, D(2027, 1, 30));

        Assert.Null(r.OcorrenciaNoMes(M("2027-01"))); // 29/01 é antes do início
        Assert.Equal(D(2027, 2, 26), r.OcorrenciaNoMes(M("2027-02")));
        Assert.Equal(D(2027, 2, 26), r.ProximaOcorrencia(D(2027, 1, 30)));
    }

    [Fact]
    public void Ultimo_dia_util_com_dia_do_mes_informado_e_recusado_no_dominio()
    {
        Assert.Throws<ArgumentException>(() => Receita(RegraDoDia.UltimoDiaUtil, 10, D(2027, 1, 1)));
    }

    [Fact]
    public void Dia_fixo_sem_dia_do_mes_e_recusado_no_dominio()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Receita(RegraDoDia.DiaFixo, null, D(2027, 1, 1)));
    }

    [Theory]
    [InlineData("DiaFixo", RegraDoDia.DiaFixo)]
    [InlineData("ultimodiautil", RegraDoDia.UltimoDiaUtil)]
    [InlineData(" UltimoDiaUtil ", RegraDoDia.UltimoDiaUtil)]
    public void Regra_do_dia_e_lida_pelo_nome(string texto, RegraDoDia esperada)
    {
        Assert.True(Recorrencia.TentarLerRegra(texto, out var regra));
        Assert.Equal(esperada, regra);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("Ultimo")]
    [InlineData("DiaFixo,UltimoDiaUtil")]
    public void Regra_do_dia_desconhecida_ou_numerica_e_recusada(string texto)
    {
        Assert.False(Recorrencia.TentarLerRegra(texto, out _));
    }

    // ---- Mês de referência ----

    [Fact]
    public void Mes_seguinte_gera_receitas_com_referencia_no_mes_depois_da_data()
    {
        var r = Receita(RegraDoDia.UltimoDiaUtil, null, D(2027, 1, 1), ReferenciaDaReceita.MesSeguinte);

        var receitas = r.Ocorrencias(M("2027-01"), M("2027-04"))
            .Select(o => Domain.Receitas.Receita.CriarOcorrencia(r, o.Mes, o.Data)).ToList();

        Assert.Equal(
            [
                (D(2027, 1, 29), "2027-01", "2027-02"),
                (D(2027, 2, 26), "2027-02", "2027-03"),
                (D(2027, 3, 31), "2027-03", "2027-04"),
                (D(2027, 4, 30), "2027-04", "2027-05"),
            ],
            receitas.Select(x => (x.Data, x.MesOcorrencia.ToString(), x.MesEfetivo.ToString())));
        Assert.All(receitas, x => Assert.Equal(StatusReceita.Prevista, x.Status));
        Assert.All(receitas, x => Assert.Equal(3000m, x.Valor));
    }

    [Fact]
    public void Mes_seguinte_em_dezembro_vira_o_ano()
    {
        var r = Receita(RegraDoDia.UltimoDiaUtil, null, D(2027, 12, 1), ReferenciaDaReceita.MesSeguinte);

        Assert.Equal(M("2028-01"), r.ReferenciaDaOcorrencia(D(2027, 12, 31)));
    }

    [Fact]
    public void Mesmo_mes_dia_31_gera_referencia_no_proprio_mes()
    {
        var r = Receita(RegraDoDia.DiaFixo, 31, D(2027, 1, 31), valor: 500m);

        var receitas = r.Ocorrencias(M("2027-01"), M("2027-04"))
            .Select(o => Domain.Receitas.Receita.CriarOcorrencia(r, o.Mes, o.Data)).ToList();

        Assert.Equal(
            [
                (D(2027, 1, 31), "2027-01"), (D(2027, 2, 28), "2027-02"), (D(2027, 3, 31), "2027-03"),
                (D(2027, 4, 30), "2027-04"),
            ],
            receitas.Select(x => (x.Data, x.MesEfetivo.ToString())));
    }

    [Fact]
    public void Mes_seguinte_em_despesa_ou_compra_e_recusado_no_dominio()
    {
        Assert.Throws<ArgumentException>(() => Recorrencia.Criar(Usuario, TipoRecorrencia.Despesa, "Internet",
            Moradia, 100m, RegraDoDia.DiaFixo, 10, D(2027, 1, 10), null, null, ReferenciaDaReceita.MesSeguinte));
    }

    // ---- Ocorrência de receita ----

    [Fact]
    public void Ocorrencia_de_receita_nasce_prevista_ligada_a_recorrencia_e_nao_ajustada()
    {
        var r = Receita(RegraDoDia.DiaFixo, 5, D(2027, 1, 5));

        var receita = Domain.Receitas.Receita.CriarOcorrencia(r, M("2027-01"), D(2027, 1, 5));

        Assert.Equal((r.Id, (MesDeReferencia?)M("2027-01"), false, StatusReceita.Prevista, "Salário", Salario),
            (receita.RecorrenciaId!.Value, receita.MesOcorrencia, receita.AjustadaManualmente, receita.Status,
                receita.Descricao, receita.CategoriaId));
    }

    [Fact]
    public void Recorrencia_de_despesa_nao_gera_receita()
    {
        var despesa = Recorrencia.Criar(Usuario, TipoRecorrencia.Despesa, "Internet", Moradia, 100m, 10,
            D(2027, 1, 10), null, null);

        Assert.Throws<InvalidOperationException>(() =>
            Domain.Receitas.Receita.CriarOcorrencia(despesa, M("2027-01"), D(2027, 1, 10)));
    }

    [Fact]
    public void Marcar_a_ocorrencia_como_recebida_nao_a_marca_como_ajustada()
    {
        var r = Receita(RegraDoDia.DiaFixo, 5, D(2027, 1, 5));
        var receita = Domain.Receitas.Receita.CriarOcorrencia(r, M("2027-01"), D(2027, 1, 5));

        receita.Alterar("Salário", Salario, 3000m, D(2027, 1, 5), StatusReceita.Recebida, M("2027-01"));

        Assert.Equal(StatusReceita.Recebida, receita.Status);
        Assert.False(receita.AjustadaManualmente);
    }

    [Theory]
    [InlineData("Salário extra", 3000, 5, "2027-01")]
    [InlineData("Salário", 3100, 5, "2027-01")]
    [InlineData("Salário", 3000, 6, "2027-01")]
    [InlineData("Salário", 3000, 5, "2027-02")]
    public void Mudar_descricao_valor_data_ou_referencia_da_ocorrencia_a_marca_como_ajustada(string descricao,
        int valor, int dia, string referencia)
    {
        var r = Receita(RegraDoDia.DiaFixo, 5, D(2027, 1, 5));
        var receita = Domain.Receitas.Receita.CriarOcorrencia(r, M("2027-01"), D(2027, 1, 5));

        receita.Alterar(descricao, Salario, valor, D(2027, 1, dia), StatusReceita.Prevista, M(referencia));

        Assert.True(receita.AjustadaManualmente);
    }

    [Fact]
    public void Receita_avulsa_editada_nunca_fica_ajustada()
    {
        var receita = Domain.Receitas.Receita.Criar(Usuario, "Freela", Salario, 800m, D(2027, 1, 5));

        receita.Alterar("Freela", Salario, 900m, D(2027, 1, 5), StatusReceita.Prevista);

        Assert.False(receita.AjustadaManualmente);
        Assert.False(receita.EhOcorrencia);
    }

    [Fact]
    public void Desvincular_a_ocorrencia_a_deixa_como_receita_normal_e_mantem_a_referencia()
    {
        var r = Receita(RegraDoDia.UltimoDiaUtil, null, D(2027, 1, 1), ReferenciaDaReceita.MesSeguinte);
        var receita = Domain.Receitas.Receita.CriarOcorrencia(r, M("2027-01"), D(2027, 1, 29));
        receita.Alterar("Salário", Salario, 3100m, D(2027, 1, 29), StatusReceita.Prevista, M("2027-02"));

        receita.Desvincular();

        Assert.Equal((false, (MesDeReferencia?)null, false, "2027-02"),
            (receita.EhOcorrencia, receita.MesOcorrencia, receita.AjustadaManualmente, receita.MesEfetivo.ToString()));
    }
}
