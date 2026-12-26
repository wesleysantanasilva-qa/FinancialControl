namespace FinancialControl.Domain.Planejamento;

/// <summary>Percentuais do planejamento: sempre decimal, 2 casas, meio para longe do zero.</summary>
public static class Percentual
{
    public static decimal Arredondar(decimal valor) => decimal.Round(valor, 2, MidpointRounding.AwayFromZero);

    /// <summary><paramref name="parte"/> ÷ <paramref name="total"/> × 100, arredondado. Nulo se o total for zero.</summary>
    public static decimal? De(decimal parte, decimal total) =>
        total == 0m ? null : Arredondar(parte * 100m / total);
}
