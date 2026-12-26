namespace FinancialControl.Domain.Planejamento;

/// <summary>Faixa do percentual de consumo da renda.</summary>
public enum NivelComprometimento
{
    /// <summary>Até 70,00%.</summary>
    Normal,

    /// <summary>Acima de 70,00% e até 100,00%.</summary>
    Atencao,

    /// <summary>Acima de 100,00%: gasta mais do que recebe.</summary>
    Acima,
}

/// <summary>
/// Quanto da renda do mês o consumo compromete, e os investimentos à parte.
/// Sem receita no mês (total = 0), percentuais e nível são nulos e <see cref="SemReceita"/> é verdadeiro.
/// </summary>
public sealed record ComprometimentoDaRenda(
    decimal TotalReceitas,
    decimal Consumo,
    decimal? PercentualConsumo,
    NivelComprometimento? Nivel,
    decimal Aportes,
    decimal? PercentualInvestimentos)
{
    /// <summary>Maior percentual (já arredondado) ainda Normal.</summary>
    public const decimal LimiteNormal = 70.00m;

    /// <summary>Maior percentual (já arredondado) ainda em Atenção; acima disso é Acima da receita.</summary>
    public const decimal LimiteAtencao = 100.00m;

    public bool SemReceita => TotalReceitas == 0m;

    /// <summary>Nível de um percentual de consumo JÁ arredondado em 2 casas.</summary>
    public static NivelComprometimento NivelDe(decimal percentualArredondado) => percentualArredondado switch
    {
        <= LimiteNormal => NivelComprometimento.Normal,
        <= LimiteAtencao => NivelComprometimento.Atencao,
        _ => NivelComprometimento.Acima,
    };

    public static ComprometimentoDaRenda Calcular(decimal totalReceitas, decimal consumo, decimal aportes)
    {
        var percentual = Percentual.De(consumo, totalReceitas);
        return new ComprometimentoDaRenda(totalReceitas, consumo, percentual,
            percentual is { } p ? NivelDe(p) : null, aportes, Percentual.De(aportes, totalReceitas));
    }

    public static ComprometimentoDaRenda De(ResumoDoMes resumo) =>
        Calcular(resumo.TotalReceitas, resumo.Consumo, resumo.Aportes);
}
