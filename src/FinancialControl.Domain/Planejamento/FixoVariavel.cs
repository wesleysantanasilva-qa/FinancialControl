namespace FinancialControl.Domain.Planejamento;

/// <summary>
/// O consumo BRUTO do mês (antes dos estornos) dividido em fixo (despesas e compras que vieram de recorrências) e variável (o resto).
/// O percentual do variável é 100,00 − o do fixo, para os dois sempre somarem 100,00. Consumo zero: ambos nulos.
/// </summary>
public sealed record FixoVariavel(decimal Fixo, decimal? PercentualFixo, decimal Variavel, decimal? PercentualVariavel)
{
    public static FixoVariavel Calcular(decimal fixo, decimal consumo)
    {
        if (fixo < 0m || fixo > consumo)
            throw new ArgumentOutOfRangeException(nameof(fixo), "O fixo precisa estar entre zero e o consumo.");
        var percentualFixo = Percentual.De(fixo, consumo);
        return new FixoVariavel(Percentual.Arredondar(fixo), percentualFixo, Percentual.Arredondar(consumo - fixo),
            percentualFixo is { } p ? 100.00m - p : null);
    }
}
