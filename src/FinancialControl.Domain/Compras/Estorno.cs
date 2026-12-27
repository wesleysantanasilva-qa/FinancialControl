using FinancialControl.Domain.Faturas;

namespace FinancialControl.Domain.Compras;

/// <summary>Por que o estorno de uma compra foi recusado.</summary>
public enum ErroEstorno
{
    JaEstornada,

    /// <summary>A data da compra é depois de hoje (ocorrência de recorrência futura).</summary>
    CompraFutura,
}

/// <summary>
/// O que um estorno total faz com as parcelas de uma compra, pelo estado da fatura de cada uma: em fatura Aberta, a
/// parcela é REMOVIDA (ainda não foi cobrada, some sem crédito); em fatura Fechada, Atrasada ou Paga, a parcela já foi
/// COBRADA, fica no histórico e gera crédito do seu valor.
/// </summary>
/// <param name="Credito">Soma exata das parcelas cobradas; zero não gera registro de crédito.</param>
public sealed record ClassificacaoDoEstorno(IReadOnlyList<Parcela> Removidas, IReadOnlyList<Parcela> Cobradas,
    decimal ValorRemovido, decimal Credito)
{
    /// <summary>Classifica cada parcela pela situação da fatura em que ela está.</summary>
    public static ClassificacaoDoEstorno Classificar(IEnumerable<(Parcela Parcela, SituacaoFatura Situacao)> parcelas)
    {
        var lista = parcelas.OrderBy(p => p.Parcela.Numero).ToList();
        var removidas = lista.Where(p => p.Situacao == SituacaoFatura.Aberta).Select(p => p.Parcela).ToList();
        var cobradas = lista.Where(p => p.Situacao != SituacaoFatura.Aberta).Select(p => p.Parcela).ToList();
        return new ClassificacaoDoEstorno(removidas, cobradas, Somar(removidas), Somar(cobradas));
    }

    private static decimal Somar(IEnumerable<Parcela> parcelas) =>
        decimal.Round(parcelas.Sum(p => p.Valor), 2, MidpointRounding.AwayFromZero);
}
