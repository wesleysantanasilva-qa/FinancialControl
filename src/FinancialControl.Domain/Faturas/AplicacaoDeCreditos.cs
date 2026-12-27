using FinancialControl.Domain.Saldos;

namespace FinancialControl.Domain.Faturas;

/// <summary>Parte de um crédito de estorno abatida de uma fatura.</summary>
public sealed record CreditoAplicado(CreditoEstorno Credito, decimal Valor);

/// <summary>
/// Uma fatura de um cartão antes dos créditos: mês, vencimento e valor bruto (soma das parcelas).
/// </summary>
/// <param name="LimiteDeCredito">
/// Quanto de crédito a fatura ainda aceita; nulo = até o valor bruto. Fatura paga usa o bruto − o valor pago, para
/// continuar com o mesmo abatimento que tinha quando foi paga (uma fatura paga nunca muda).
/// </param>
public sealed record FaturaBruta(MesDeReferencia Mes, DateOnly Vencimento, decimal ValorBruto,
    decimal? LimiteDeCredito = null);

/// <summary>
/// Abatimento dos créditos de estorno nas faturas de UM cartão, calculado sempre do zero e de forma determinística:
/// as faturas em ordem crescente de vencimento; em cada uma, os créditos elegíveis (a partir de ≤ vencimento da
/// fatura) com saldo, em ordem de criação, cada um até acabar o saldo ou a fatura chegar a zero. O que sobra de um
/// crédito passa para a fatura seguinte com parcelas; o que sobra depois da última é o crédito a utilizar.
/// </summary>
public sealed class AplicacaoDeCreditos
{
    private readonly Dictionary<MesDeReferencia, IReadOnlyList<CreditoAplicado>> _porMes;
    private readonly Dictionary<Guid, decimal> _saldos;

    private AplicacaoDeCreditos(Dictionary<MesDeReferencia, IReadOnlyList<CreditoAplicado>> porMes,
        Dictionary<Guid, decimal> saldos)
    {
        _porMes = porMes;
        _saldos = saldos;
    }

    /// <summary>Sem créditos: nada é abatido.</summary>
    public static AplicacaoDeCreditos Nenhuma { get; } = new([], []);

    /// <summary>Créditos abatidos da fatura do mês, na ordem em que foram aplicados (vazio se nenhum).</summary>
    public IReadOnlyList<CreditoAplicado> AplicadosEm(MesDeReferencia mes) => _porMes.GetValueOrDefault(mes) ?? [];

    /// <summary>Saldo que sobrou de um crédito depois de todas as faturas.</summary>
    public decimal SaldoDe(Guid creditoId) => _saldos.GetValueOrDefault(creditoId);

    /// <summary>Crédito de estorno a utilizar: a soma do que sobrou de todos os créditos.</summary>
    public decimal Pendente => Arredondar(_saldos.Values.Sum());

    /// <param name="faturas">Faturas do cartão que têm parcelas (fatura sem parcelas não existe e não recebe crédito).</param>
    /// <param name="creditos">Créditos do mesmo cartão.</param>
    public static AplicacaoDeCreditos Calcular(IEnumerable<FaturaBruta> faturas, IEnumerable<CreditoEstorno> creditos)
    {
        var ordenados = CreditoEstorno.EmOrdemDeCriacao(creditos).ToList();
        var saldos = ordenados.ToDictionary(c => c.Id, c => c.Valor);
        var porMes = new Dictionary<MesDeReferencia, IReadOnlyList<CreditoAplicado>>();

        foreach (var fatura in faturas.OrderBy(f => f.Vencimento).ThenBy(f => f.Mes.PrimeiroDia))
        {
            var aceita = Math.Max(0m, Math.Min(fatura.ValorBruto, fatura.LimiteDeCredito ?? fatura.ValorBruto));
            var aplicados = new List<CreditoAplicado>();
            foreach (var credito in ordenados)
            {
                if (aceita <= 0m) break;
                if (credito.APartirDe > fatura.Vencimento || saldos[credito.Id] <= 0m) continue;
                var valor = Math.Min(saldos[credito.Id], aceita);
                saldos[credito.Id] -= valor;
                aceita -= valor;
                aplicados.Add(new CreditoAplicado(credito, Arredondar(valor)));
            }
            if (aplicados.Count > 0) porMes[fatura.Mes] = aplicados;
        }
        return new AplicacaoDeCreditos(porMes, saldos);
    }

    private static decimal Arredondar(decimal valor) => decimal.Round(valor, 2, MidpointRounding.AwayFromZero);
}
