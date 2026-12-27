using FinancialControl.Application.Compras;
using FinancialControl.Domain.Cartoes;
using FinancialControl.Domain.Compras;
using FinancialControl.Domain.Faturas;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Application.Faturas;

public interface ICreditoEstornoRepositorio
{
    /// <summary>Créditos de estorno do usuário nos cartões informados.</summary>
    Task<List<CreditoEstorno>> ListarAsync(string usuarioId, IReadOnlyCollection<Guid> cartaoIds,
        CancellationToken ct = default);
}

/// <summary>As faturas de um cartão que tem créditos de estorno, já com os abatimentos, e o crédito que sobrou.</summary>
/// <param name="Faturas">Faturas do cartão a partir do mês do crédito mais antigo, em ordem de mês.</param>
public sealed record FaturasComCredito(Cartao Cartao, IReadOnlyList<Fatura> Faturas, AplicacaoDeCreditos Aplicacao)
{
    /// <summary>Crédito de estorno a utilizar nas próximas faturas do cartão.</summary>
    public decimal CreditoAUtilizar => Aplicacao.Pendente;

    public Fatura? DoMes(MesDeReferencia mes) => Faturas.FirstOrDefault(f => f.Mes == mes);
}

/// <summary>
/// Monta as faturas com os créditos de estorno abatidos. É a ÚNICA montagem de fatura com valor líquido: lista de
/// faturas, pagamento, /saldo e /planejamento passam por aqui. Só os cartões que têm créditos fazem o cálculo
/// completo (todas as faturas desde o crédito mais antigo), com um número fixo de consultas (sem N+1); os outros
/// usam só as compras do mês.
/// </summary>
public class CalculoDeFaturas(ICompraRepositorio compras, IPagamentoFaturaRepositorio pagamentos,
    ICreditoEstornoRepositorio creditos)
{
    /// <summary>
    /// Para cada cartão de <paramref name="cartoes"/> que tem crédito de estorno: as faturas com os abatimentos e o
    /// crédito a utilizar. Cartões sem crédito não aparecem.
    /// </summary>
    public async Task<Dictionary<Guid, FaturasComCredito>> ComCreditosAsync(string usuarioId,
        IEnumerable<Cartao> cartoes, CancellationToken ct = default)
    {
        var porId = cartoes.Where(c => c.PertenceA(usuarioId)).ToDictionary(c => c.Id);
        if (porId.Count == 0) return [];
        var todos = await creditos.ListarAsync(usuarioId, porId.Keys, ct);
        if (todos.Count == 0) return [];

        var ids = todos.Select(c => c.CartaoId).Distinct().ToList();
        var inicio = MesDeReferencia.De(todos.Min(c => c.APartirDe));
        var dosCartoes = await compras.ListarDosCartoesAsync(usuarioId, ids, inicio.PrimeiroDia, ct);
        var pagos = await pagamentos.ListarDosCartoesAsync(usuarioId, ids, ct);

        var resultado = new Dictionary<Guid, FaturasComCredito>();
        foreach (var id in ids)
        {
            var cartao = porId[id];
            var doCartao = dosCartoes.Where(c => c.CartaoId == id).ToList();
            var meses = doCartao.SelectMany(c => c.Parcelas).Select(p => p.MesFatura)
                .Where(m => m.PrimeiroDia >= inicio.PrimeiroDia).Distinct().OrderBy(m => m.PrimeiroDia).ToList();
            var brutas = meses
                .Select(m => Fatura.Montar(cartao, m, doCartao, pagos.FirstOrDefault(p => p.CartaoId == id && p.Mes == m)))
                .OfType<Fatura>()
                .ToList();
            var aplicacao = AplicacaoDeCreditos.Calcular(brutas.Select(f => f.ParaCredito()),
                todos.Where(c => c.CartaoId == id));
            var faturas = brutas
                .Select(f => Fatura.Montar(cartao, f.Mes, doCartao, f.Pagamento, aplicacao.AplicadosEm(f.Mes))!)
                .ToList();
            resultado[id] = new FaturasComCredito(cartao, faturas, aplicacao);
        }
        return resultado;
    }

    /// <summary>
    /// Faturas do <paramref name="mes"/>, uma por cartão de <paramref name="cartoes"/> com parcelas no mês, na ordem dos
    /// cartões, com os créditos abatidos. <paramref name="comprasDoMes"/> e <paramref name="pagamentosDoMes"/> são as
    /// compras com parcela no mês e os pagamentos do mês (já lidos por quem chama).
    /// </summary>
    public async Task<List<Fatura>> DoMesAsync(string usuarioId, MesDeReferencia mes, IReadOnlyList<Cartao> cartoes,
        IReadOnlyList<Compra> comprasDoMes, IReadOnlyList<PagamentoFatura> pagamentosDoMes,
        CancellationToken ct = default)
    {
        var comCredito = await ComCreditosAsync(usuarioId, cartoes, ct);
        return cartoes
            .Select(c => comCredito.GetValueOrDefault(c.Id)?.DoMes(mes)
                // Cartão sem crédito, ou mês anterior ao crédito mais antigo: nada a abater.
                ?? Fatura.Montar(c, mes, comprasDoMes, pagamentosDoMes.FirstOrDefault(p => p.CartaoId == c.Id)))
            .OfType<Fatura>()
            .ToList();
    }

    /// <summary>
    /// Meses das faturas quitadas por crédito em <paramref name="hoje"/>, por cartão (só cartões com crédito). As
    /// parcelas desses meses ficam bloqueadas como as de fatura paga.
    /// </summary>
    public async Task<Dictionary<Guid, IReadOnlySet<MesDeReferencia>>> MesesQuitadosAsync(string usuarioId,
        IEnumerable<Cartao> cartoes, DateOnly hoje, CancellationToken ct = default)
    {
        var comCredito = await ComCreditosAsync(usuarioId, cartoes, ct);
        return comCredito.ToDictionary(x => x.Key, x => (IReadOnlySet<MesDeReferencia>)x.Value.Faturas
            .Where(f => f.QuitadaPorCreditoEm(hoje)).Select(f => f.Mes).ToHashSet());
    }
}
