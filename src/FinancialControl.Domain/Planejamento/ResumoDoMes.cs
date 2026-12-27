using FinancialControl.Domain.Saldos;

namespace FinancialControl.Domain.Planejamento;

/// <summary>
/// Os grandes números de um mês para o planejamento (usado para o mês consultado e para o anterior).
/// Receitas e consumo vêm do mesmo <see cref="SaldoDoMes"/> do /saldo, para os dois nunca divergirem.
/// </summary>
/// <param name="TotalReceitas">Previstas + recebidas, pelo mês de referência.</param>
/// <param name="ConsumoDespesas">Despesas do mês (pendentes, atrasadas e pagas), pelo vencimento.</param>
/// <param name="ConsumoFaturas">Valor líquido (bruto − créditos de estorno) das faturas que vencem no mês, qualquer situação.</param>
/// <param name="Aportes">Aportes em objetivos do mês (fase 3); não entram no consumo.</param>
public sealed record ResumoDoMes(MesDeReferencia Mes, decimal TotalReceitas, decimal ConsumoDespesas,
    decimal ConsumoFaturas, decimal Aportes)
{
    /// <summary>Despesas + faturas do mês. Compra no cartão só entra pela fatura.</summary>
    public decimal Consumo => Percentual.Arredondar(ConsumoDespesas + ConsumoFaturas);

    /// <summary>Total de receitas − consumo − aportes. Pode ser negativo.</summary>
    public decimal SaldoProjetado => Percentual.Arredondar(TotalReceitas - Consumo - Aportes);

    /// <summary>Monta o resumo a partir do saldo do mês e dos aportes.</summary>
    public static ResumoDoMes De(SaldoDoMes saldo, decimal aportes) =>
        new(saldo.Mes, saldo.TotalReceitas, saldo.TotalDespesas, saldo.FaturasCartao, Percentual.Arredondar(aportes));
}
