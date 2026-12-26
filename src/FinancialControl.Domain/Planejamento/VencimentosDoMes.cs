using System.Globalization;
using FinancialControl.Domain.Despesas;
using FinancialControl.Domain.Faturas;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Domain.Planejamento;

/// <summary>Na ordem de desempate: no mesmo vencimento, despesa vem antes de fatura.</summary>
public enum TipoVencimento
{
    Despesa,
    Fatura,
}

/// <summary>Situação de um item a pagar. Despesa: Pendente, Atrasada ou Paga; fatura: Aberta, Fechada, Atrasada ou Paga.</summary>
public enum StatusVencimento
{
    Pendente,
    Atrasada,
    Aberta,
    Fechada,
    Paga,
}

/// <param name="CartaoId">Só na fatura.</param>
/// <param name="CartaoNome">Só na fatura.</param>
public sealed record ItemDeVencimento(TipoVencimento Tipo, string Descricao, DateOnly Vencimento, decimal Valor,
    StatusVencimento Status, Guid? CartaoId = null, string? CartaoNome = null);

/// <summary>
/// O que falta pagar com vencimento no mês: despesas não pagas e faturas não pagas. Pagos e faturas de valor zero
/// ficam fora. Atrasados de meses anteriores não entram: cada item só aparece no mês do próprio vencimento.
/// </summary>
public sealed record VencimentosDoMes(decimal TotalAPagar, IReadOnlyList<ItemDeVencimento> Itens)
{
    /// <summary>Comparação de descrições no desempate: pt-BR, sem diferenciar maiúsculas.</summary>
    public static readonly StringComparer Nomes =
        StringComparer.Create(CultureInfo.GetCultureInfo("pt-BR"), CompareOptions.IgnoreCase);

    /// <summary>
    /// Filtra e ordena os candidatos: só não pagos, com valor maior que zero e vencimento no <paramref name="mes"/>.
    /// Ordem: vencimento crescente; empate: despesa antes de fatura; depois descrição.
    /// </summary>
    public static VencimentosDoMes Selecionar(MesDeReferencia mes, IEnumerable<ItemDeVencimento> candidatos)
    {
        var itens = candidatos
            .Where(i => i.Status != StatusVencimento.Paga && i.Valor > 0m && mes.Contem(i.Vencimento))
            .OrderBy(i => i.Vencimento).ThenBy(i => i.Tipo).ThenBy(i => i.Descricao, Nomes)
            .ToList();
        return new VencimentosDoMes(Percentual.Arredondar(itens.Sum(i => i.Valor)), itens);
    }

    /// <summary>Monta os vencimentos a partir das despesas e faturas do mês, vistas em <paramref name="hoje"/>.</summary>
    public static VencimentosDoMes Montar(MesDeReferencia mes, IEnumerable<Despesa> despesas,
        IEnumerable<Fatura> faturas, DateOnly hoje) =>
        Selecionar(mes, despesas.Select(d => DeDespesa(d, hoje)).Concat(faturas.Select(f => DeFatura(f, hoje))));

    private static ItemDeVencimento DeDespesa(Despesa d, DateOnly hoje) =>
        new(TipoVencimento.Despesa, d.Descricao, d.Vencimento, d.Valor, d.SituacaoEm(hoje) switch
        {
            SituacaoDespesa.Paga => StatusVencimento.Paga,
            SituacaoDespesa.Atrasada => StatusVencimento.Atrasada,
            _ => StatusVencimento.Pendente,
        });

    private static ItemDeVencimento DeFatura(Fatura f, DateOnly hoje) =>
        new(TipoVencimento.Fatura, $"Fatura {f.Cartao.Nome}", f.Vencimento, f.Valor, f.SituacaoEm(hoje) switch
        {
            SituacaoFatura.Paga => StatusVencimento.Paga,
            SituacaoFatura.Atrasada => StatusVencimento.Atrasada,
            SituacaoFatura.Fechada => StatusVencimento.Fechada,
            _ => StatusVencimento.Aberta,
        }, f.Cartao.Id, f.Cartao.Nome);
}
