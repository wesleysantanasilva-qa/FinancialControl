using FinancialControl.Domain.Compras;
using FinancialControl.Domain.Despesas;
using FinancialControl.Domain.Faturas;
using FinancialControl.Domain.Receitas;

namespace FinancialControl.Domain.Saldos;

/// <summary>
/// Saldo de um mês e os totais que o compõem.
/// Receitas entram pelo mês de referência, que por padrão é o mês da data; despesas, pelo mês do vencimento;
/// compras no cartão, parcela a parcela, pelo mês do vencimento de cada uma.
/// </summary>
/// <param name="ReceitasPrevistas">Receitas do mês ainda não recebidas (status Prevista).</param>
/// <param name="ReceitasRecebidas">Receitas do mês já recebidas.</param>
/// <param name="DespesasPendentes">Despesas do mês não pagas que ainda não venceram (ou vencem hoje).</param>
/// <param name="DespesasAtrasadas">Despesas do mês não pagas com vencimento anterior a hoje.</param>
/// <param name="DespesasPagas">Despesas do mês já pagas.</param>
/// <param name="FaturasCartao">
/// Total das faturas de cartão que vencem no mês, pelo valor LÍQUIDO (soma das parcelas do mês menos os créditos de
/// estorno abatidos). Compra à vista tem uma parcela com o valor inteiro; o total de uma compra parcelada nunca é
/// somado, só as parcelas do mês.
/// </param>
/// <param name="FaturasPagas">
/// Total das faturas de cartão pagas cujo mês (o do vencimento) é este, qualquer que seja a data do pagamento.
/// Só entra no realizado; o projetado usa o valor das faturas (<paramref name="FaturasCartao"/>).
/// </param>
public sealed record SaldoDoMes(
    MesDeReferencia Mes,
    decimal ReceitasPrevistas,
    decimal ReceitasRecebidas,
    decimal DespesasPendentes,
    decimal DespesasAtrasadas,
    decimal DespesasPagas,
    decimal FaturasCartao = 0m,
    decimal FaturasPagas = 0m)
{
    /// <summary>Todas as receitas do mês, qualquer status.</summary>
    public decimal TotalReceitas => Arredondar(ReceitasPrevistas + ReceitasRecebidas);

    /// <summary>Todas as despesas avulsas do mês, qualquer situação (inclusive atrasadas). Não inclui faturas.</summary>
    public decimal TotalDespesas => Arredondar(DespesasPendentes + DespesasAtrasadas + DespesasPagas);

    /// <summary>Todas as receitas do mês − todas as despesas do mês − faturas de cartão do mês. Pode ser negativo.</summary>
    public decimal SaldoProjetado => Arredondar(TotalReceitas - TotalDespesas - FaturasCartao);

    /// <summary>
    /// Receitas recebidas − despesas pagas − faturas de cartão pagas do mês. Pode ser negativo.
    /// A fatura paga entra uma vez em cada saldo: pelas parcelas no projetado e pelo pagamento no realizado.
    /// </summary>
    public decimal SaldoRealizado => Arredondar(ReceitasRecebidas - DespesasPagas - FaturasPagas);

    /// <summary>
    /// Calcula o saldo de <paramref name="mes"/> para <paramref name="usuarioId"/>.
    /// Lançamentos de outros usuários ou de outros meses são ignorados.
    /// <paramref name="hoje"/> (data local do usuário) separa despesas pendentes de atrasadas.
    /// <paramref name="pagamentosDeFatura"/> entram no realizado pelo mês da fatura, não pela data do pagamento.
    /// <paramref name="faturasDoMes"/>: as faturas do mês já com os créditos de estorno abatidos; com elas, o total de
    /// faturas é a soma dos valores LÍQUIDOS (<see cref="Fatura.Valor"/>). Sem elas (nulo), soma as parcelas das
    /// <paramref name="compras"/> que vencem no mês (o mesmo valor quando não há estorno).
    /// </summary>
    public static SaldoDoMes Calcular(string usuarioId, MesDeReferencia mes, IEnumerable<Receita> receitas,
        IEnumerable<Despesa> despesas, IEnumerable<Compra> compras, DateOnly hoje,
        IEnumerable<PagamentoFatura>? pagamentosDeFatura = null, IEnumerable<Fatura>? faturasDoMes = null)
    {
        decimal previstas = 0m, recebidas = 0m, pendentes = 0m, atrasadas = 0m, pagas = 0m, faturas = 0m,
            faturasPagas = 0m;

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

        if (faturasDoMes is null)
        {
            foreach (var c in compras)
            {
                if (!c.PertenceA(usuarioId)) continue;
                foreach (var p in c.Parcelas)
                    if (mes.Contem(p.Vencimento)) faturas += p.Valor;
            }
        }
        else
        {
            // O valor da fatura é o líquido (bruto − créditos de estorno), o mesmo da lista de faturas.
            foreach (var f in faturasDoMes)
                if (f.Cartao.PertenceA(usuarioId) && f.Mes == mes) faturas += f.Valor;
        }

        foreach (var pf in pagamentosDeFatura ?? [])
            if (pf.PertenceA(usuarioId) && pf.Mes == mes) faturasPagas += pf.ValorPago;

        return new SaldoDoMes(mes, Arredondar(previstas), Arredondar(recebidas), Arredondar(pendentes),
            Arredondar(atrasadas), Arredondar(pagas), Arredondar(faturas), Arredondar(faturasPagas));
    }

    private static decimal Arredondar(decimal valor) => decimal.Round(valor, 2, MidpointRounding.AwayFromZero);
}
