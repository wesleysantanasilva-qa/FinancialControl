using FinancialControl.Domain.Saldos;

namespace FinancialControl.Domain.Planejamento;

/// <summary>
/// Uma grandeza no mês atual e no anterior. Variação = diferença ÷ |anterior| × 100; nula se o anterior for zero
/// (sem base de comparação).
/// </summary>
public sealed record Variacao(decimal Atual, decimal Anterior)
{
    public decimal Diferenca => Percentual.Arredondar(Atual - Anterior);

    public decimal? VariacaoPercentual => Percentual.De(Diferenca, Math.Abs(Anterior));
}

/// <summary>Comparação do mês com o mês do calendário imediatamente anterior.</summary>
public sealed record ComparacaoMensal(MesDeReferencia MesAnterior, Variacao Receitas, Variacao Consumo,
    Variacao SaldoProjetado)
{
    public static ComparacaoMensal Comparar(ResumoDoMes atual, ResumoDoMes anterior)
    {
        if (anterior.Mes != atual.Mes.SomarMeses(-1))
            throw new ArgumentException("O resumo anterior precisa ser do mês imediatamente anterior.", nameof(anterior));
        return new ComparacaoMensal(anterior.Mes,
            new Variacao(atual.TotalReceitas, anterior.TotalReceitas),
            new Variacao(atual.Consumo, anterior.Consumo),
            new Variacao(atual.SaldoProjetado, anterior.SaldoProjetado));
    }
}
