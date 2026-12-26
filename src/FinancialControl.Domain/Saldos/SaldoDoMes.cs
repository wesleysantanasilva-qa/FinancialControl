using FinancialControl.Domain.Despesas;
using FinancialControl.Domain.Receitas;

namespace FinancialControl.Domain.Saldos;

/// <summary>
/// Saldo de um mês e os totais que o compõem.
/// Receitas entram pelo mês de referência, que por padrão é o mês da data; despesas, pelo mês do vencimento.
/// </summary>
/// <param name="ReceitasPrevistas">Receitas do mês ainda não recebidas (status Prevista).</param>
/// <param name="ReceitasRecebidas">Receitas do mês já recebidas.</param>
/// <param name="DespesasPendentes">Despesas do mês não pagas que ainda não venceram (ou vencem hoje).</param>
/// <param name="DespesasAtrasadas">Despesas do mês não pagas com vencimento anterior a hoje.</param>
/// <param name="DespesasPagas">Despesas do mês já pagas.</param>
public sealed record SaldoDoMes(
    MesDeReferencia Mes,
    decimal ReceitasPrevistas,
    decimal ReceitasRecebidas,
    decimal DespesasPendentes,
    decimal DespesasAtrasadas,
    decimal DespesasPagas)
{
    /// <summary>Todas as receitas do mês, qualquer status.</summary>
    public decimal TotalReceitas => Arredondar(ReceitasPrevistas + ReceitasRecebidas);

    /// <summary>Todas as despesas do mês, qualquer situação (inclusive atrasadas).</summary>
    public decimal TotalDespesas => Arredondar(DespesasPendentes + DespesasAtrasadas + DespesasPagas);

    /// <summary>Todas as receitas do mês − todas as despesas do mês. Pode ser negativo.</summary>
    public decimal SaldoProjetado => Arredondar(TotalReceitas - TotalDespesas);

    /// <summary>Receitas recebidas − despesas pagas. Pode ser negativo.</summary>
    public decimal SaldoRealizado => Arredondar(ReceitasRecebidas - DespesasPagas);

    /// <summary>
    /// Calcula o saldo de <paramref name="mes"/> para <paramref name="usuarioId"/>.
    /// Lançamentos de outros usuários ou de outros meses são ignorados.
    /// <paramref name="hoje"/> (data local do usuário) separa despesas pendentes de atrasadas.
    /// </summary>
    public static SaldoDoMes Calcular(string usuarioId, MesDeReferencia mes, IEnumerable<Receita> receitas,
        IEnumerable<Despesa> despesas, DateOnly hoje)
    {
        decimal previstas = 0m, recebidas = 0m, pendentes = 0m, atrasadas = 0m, pagas = 0m;

        foreach (var r in receitas)
        {
            if (!r.PertenceA(usuarioId) || r.MesEfetivo != mes) continue;
            if (r.Status == StatusReceita.Recebida) recebidas += r.Valor;
            else previstas += r.Valor;
        }

        foreach (var d in despesas)
        {
            if (!d.PertenceA(usuarioId) || !mes.Contem(d.Vencimento)) continue;
            switch (d.SituacaoEm(hoje))
            {
                case SituacaoDespesa.Paga: pagas += d.Valor; break;
                case SituacaoDespesa.Atrasada: atrasadas += d.Valor; break;
                default: pendentes += d.Valor; break;
            }
        }

        return new SaldoDoMes(mes, Arredondar(previstas), Arredondar(recebidas), Arredondar(pendentes),
            Arredondar(atrasadas), Arredondar(pagas));
    }

    private static decimal Arredondar(decimal valor) => decimal.Round(valor, 2, MidpointRounding.AwayFromZero);
}
