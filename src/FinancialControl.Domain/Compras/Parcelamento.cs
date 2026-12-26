using FinancialControl.Domain.Cartoes;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Domain.Compras;

/// <summary>Por que uma divisão em parcelas não é possível.</summary>
public enum ErroParcelamento
{
    /// <summary>O número de parcelas está fora de 1 a 48.</summary>
    QuantidadeInvalida,

    /// <summary>O total não dá R$ 0,01 para cada parcela.</summary>
    ValorInsuficiente,
}

/// <summary>
/// Regras de divisão de uma compra em parcelas e dos vencimentos de cada uma.
/// Tudo é feito em centavos inteiros, para a soma das parcelas ser sempre exatamente o total.
/// </summary>
public static class Parcelamento
{
    public const int MinimoParcelas = 1;
    public const int MaximoParcelas = 48;

    /// <summary>Menor valor de uma parcela: R$ 0,01.</summary>
    public const decimal ValorMinimoParcela = 0.01m;

    public static bool QuantidadeValida(int quantidade) => quantidade is >= MinimoParcelas and <= MaximoParcelas;

    /// <summary>Nulo se <paramref name="total"/> pode ser dividido em <paramref name="quantidade"/> parcelas.</summary>
    public static ErroParcelamento? Validar(decimal total, int quantidade)
    {
        if (!QuantidadeValida(quantidade)) return ErroParcelamento.QuantidadeInvalida;
        if (EmCentavos(total) < quantidade) return ErroParcelamento.ValorInsuficiente;
        return null;
    }

    /// <summary>
    /// Divide <paramref name="total"/> em <paramref name="quantidade"/> parcelas. Cada uma recebe o valor base
    /// (total em centavos ÷ quantidade, arredondado para baixo) e o resto, em centavos, vai todo para a 1ª.
    /// Ex.: R$ 100,00 em 3 = 33,34 + 33,33 + 33,33.
    /// </summary>
    /// <exception cref="ArgumentException">Se a divisão não for possível (ver <see cref="Validar"/>).</exception>
    public static IReadOnlyList<decimal> Dividir(decimal total, int quantidade)
    {
        if (Validar(total, quantidade) is { } erro)
            throw new ArgumentException($"Não é possível dividir {total} em {quantidade} parcelas: {erro}.");

        var centavos = EmCentavos(total);
        var basico = centavos / quantidade;
        var resto = centavos - basico * quantidade;

        var valores = new decimal[quantidade];
        for (var i = 0; i < quantidade; i++) valores[i] = DeCentavos(basico);
        valores[0] = DeCentavos(basico + resto);
        return valores;
    }

    /// <summary>
    /// Vencimentos das parcelas: a 1ª vence em <paramref name="primeiroVencimento"/>; a parcela k vence k-1 meses
    /// depois, no dia de vencimento do cartão (dia inexistente vira o último dia do mês).
    /// O mês de cada parcela é contado a partir do mês da 1ª, e o dia é sempre o do cartão, nunca o da
    /// parcela anterior: um vencimento no dia 31 cai em 28/02 e volta para 31/03.
    /// </summary>
    public static IReadOnlyList<DateOnly> Vencimentos(DateOnly primeiroVencimento, int diaVencimento, int quantidade)
    {
        if (!QuantidadeValida(quantidade))
            throw new ArgumentOutOfRangeException(nameof(quantidade), "O número de parcelas vai de 1 a 48.");

        var mesDaPrimeira = MesDeReferencia.De(primeiroVencimento);
        var vencimentos = new DateOnly[quantidade];
        vencimentos[0] = primeiroVencimento;
        for (var k = 1; k < quantidade; k++)
            vencimentos[k] = Cartao.DiaNoMes(diaVencimento, mesDaPrimeira.SomarMeses(k));
        return vencimentos;
    }

    internal static long EmCentavos(decimal valor) => (long)decimal.Round(valor * 100m, 0, MidpointRounding.AwayFromZero);

    // Multiplicar por 0,01m mantém sempre 2 casas (1 centavo vira 0,01; 100 centavos, 1,00).
    internal static decimal DeCentavos(long centavos) => centavos * 0.01m;
}
