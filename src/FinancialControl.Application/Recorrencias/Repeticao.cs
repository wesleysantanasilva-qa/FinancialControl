using FinancialControl.Domain.Recorrencias;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Application.Recorrencias;

/// <summary>
/// Campos opcionais de "Repetir todo mês" nos POSTs de receitas, despesas e compras no cartão. Sem
/// <see cref="RepetirTodoMes"/> verdadeiro, nada muda (e os outros dois campos são recusados, para não serem
/// ignorados em silêncio). <see cref="RegraDoDia"/>: "DiaFixo" (padrão, quando nulo) ou "UltimoDiaUtil" (só na
/// receita e na despesa). <see cref="RepetirAte"/>: data de fim opcional da recorrência (inclusive).
/// </summary>
public sealed record DadosRepeticao(bool? RepetirTodoMes, string? RegraDoDia, DateOnly? RepetirAte)
{
    public static readonly DadosRepeticao Nenhuma = new(null, null, null);

    public bool Repetir => RepetirTodoMes == true;

    /// <summary>Algum campo de recorrência foi enviado (mesmo com <see cref="RepetirTodoMes"/> falso, os outros contam).</summary>
    public bool TemAlgumCampo => Repetir || RegraDoDia is not null || RepetirAte is not null;

    /// <summary>Regra do dia ou repetir até enviados sem marcar repetir todo mês.</summary>
    public bool CamposSemRepetir => !Repetir && (RegraDoDia is not null || RepetirAte is not null);
}

public enum ErroRepeticao
{
    /// <summary>Regra do dia ou "repetir até" enviados sem repetir todo mês.</summary>
    CamposSemRepetir,
    RegraDoDiaInvalida,

    /// <summary>Compra no cartão só repete no dia fixo.</summary>
    SoDiaFixoNaCompra,

    /// <summary>Compra parcelada não repete todo mês.</summary>
    SoAVista,

    /// <summary>Receita ou despesa com data em mês anterior ao atual.</summary>
    DataAnteriorAoMesAtual,

    /// <summary>Compra com data fora do mês atual.</summary>
    DataForaDoMesAtual,

    /// <summary>"Último dia útil" com uma data que não é o último dia útil do mês dela (ver a data correta).</summary>
    DataNaoEhUltimoDiaUtil,

    /// <summary>Receita com mês de referência que não é o mesmo mês nem o seguinte ao da data.</summary>
    MesDeReferenciaForaDaRegra,
    RepetirAteAntesDaData,

    /// <summary>Outra requisição gravou ao mesmo tempo (índice único recorrência + mês).</summary>
    Conflito,

    /// <summary>
    /// A compra do formulário (1ª ocorrência) cairia numa fatura já paga do cartão. A data é o vencimento da
    /// próxima fatura em aberto do cartão.
    /// </summary>
    FaturaPaga,
}

/// <param name="DataCorreta">
/// Em <see cref="ErroRepeticao.DataNaoEhUltimoDiaUtil"/>, o último dia útil do mês da data; em
/// <see cref="ErroRepeticao.FaturaPaga"/>, o vencimento da próxima fatura em aberto do cartão.
/// </param>
public sealed record FalhaRepeticao(ErroRepeticao Erro, DateOnly? DataCorreta = null);

/// <summary>Regras de data de "Repetir todo mês", por tipo. Ver <see cref="Validar"/>.</summary>
public static class RegrasDeRepeticao
{
    /// <summary>A regra do dia e o mês de referência da recorrência que nasce do lançamento.</summary>
    public sealed record Regras(RegraDoDia Regra, ReferenciaDaReceita Referencia);

    /// <summary>
    /// Valida "Repetir todo mês" para um lançamento de <paramref name="tipo"/> com <paramref name="data"/>
    /// (data da receita, vencimento da despesa ou data da compra) e devolve as regras da recorrência.
    /// </summary>
    /// <remarks>
    /// Receita e despesa: data no mês atual ou em mês futuro; "Dia fixo" (padrão) ou "Último dia útil", que exige a
    /// data igual ao último dia útil do mês dela (sem feriados). Receita: o mês de referência (nulo = mês da data)
    /// deve ser o mesmo mês da data ("Mesmo mês") ou o seguinte ("Mês seguinte"). Compra no cartão: só "Dia fixo",
    /// só à vista e com data no mês atual. Em todos, "repetir até" não pode ser anterior à data.
    /// </remarks>
    public static (Regras? Regras, FalhaRepeticao? Falha) Validar(TipoRecorrencia tipo, DadosRepeticao dados,
        DateOnly data, DateOnly hoje, MesDeReferencia? mesReferencia = null, int quantidadeParcelas = 1)
    {
        if (dados.CamposSemRepetir) return Falhou(ErroRepeticao.CamposSemRepetir);

        var regra = RegraDoDia.DiaFixo;
        if (dados.RegraDoDia is not null && !Recorrencia.TentarLerRegra(dados.RegraDoDia, out regra))
            return Falhou(ErroRepeticao.RegraDoDiaInvalida);

        var mesDaData = MesDeReferencia.De(data);
        var mesAtual = MesDeReferencia.De(hoje);
        if (tipo == TipoRecorrencia.CompraCartao)
        {
            if (regra != RegraDoDia.DiaFixo) return Falhou(ErroRepeticao.SoDiaFixoNaCompra);
            if (quantidadeParcelas != 1) return Falhou(ErroRepeticao.SoAVista);
            if (mesDaData != mesAtual) return Falhou(ErroRepeticao.DataForaDoMesAtual);
        }
        else if (Recorrencia.Comparar(mesDaData, mesAtual) < 0) return Falhou(ErroRepeticao.DataAnteriorAoMesAtual);

        if (regra == RegraDoDia.UltimoDiaUtil && Recorrencia.UltimoDiaUtil(mesDaData) is var correta && correta != data)
            return (null, new FalhaRepeticao(ErroRepeticao.DataNaoEhUltimoDiaUtil, correta));

        var referencia = ReferenciaDaReceita.MesmoMes;
        if (tipo == TipoRecorrencia.Receita && mesReferencia is { } mesRef)
        {
            if (mesRef == mesDaData) referencia = ReferenciaDaReceita.MesmoMes;
            else if (mesRef == mesDaData.SomarMeses(1)) referencia = ReferenciaDaReceita.MesSeguinte;
            else return Falhou(ErroRepeticao.MesDeReferenciaForaDaRegra);
        }

        if (dados.RepetirAte is { } ate && ate < data) return Falhou(ErroRepeticao.RepetirAteAntesDaData);

        return (new Regras(regra, referencia), null);
    }

    private static (Regras?, FalhaRepeticao?) Falhou(ErroRepeticao erro) => (null, new FalhaRepeticao(erro));
}
