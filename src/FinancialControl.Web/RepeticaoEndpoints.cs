using System.Globalization;
using FinancialControl.Application.Recorrencias;

namespace FinancialControl.Web;

/// <summary>
/// Respostas de erro de "Repetir todo mês" nos POSTs de receitas, despesas e compras. Além da mensagem
/// (<c>detail</c>), o ProblemDetails traz <c>campo</c>: o nome do campo do corpo a que o erro se refere (ex.:
/// "data", "vencimento", "dataCompra", "mesReferencia", "repetirAte", "quantidadeParcelas", "regraDoDia"), para a
/// tela mostrar a mensagem junto dele; nulo quando não se refere a um campo.
/// </summary>
public static class RepeticaoEndpoints
{
    public const string SoAoCriar =
        "\"Repetir todo mês\" só vale ao criar. Para mudar a recorrência, use a tela de Recorrências.";

    /// <summary>Os campos de repetição só valem no POST: num PUT, 400 (em vez de ignorá-los em silêncio).</summary>
    public static IResult SoNoPost() => Problema(SoAoCriar, null);

    /// <param name="campoDaData">Nome do campo da data no corpo: "data", "vencimento" ou "dataCompra".</param>
    public static IResult Erro(FalhaRepeticao falha, string campoDaData) => falha.Erro switch
    {
        ErroRepeticao.Conflito => Results.Problem(
            "A recorrência foi alterada ao mesmo tempo por outra operação. Tente de novo.", statusCode: 409),
        ErroRepeticao.CamposSemRepetir => Problema(
            "Os campos regraDoDia e repetirAte só valem com repetirTodoMes verdadeiro.", null),
        ErroRepeticao.RegraDoDiaInvalida => Problema("Regra do dia inválida. Use DiaFixo ou UltimoDiaUtil.", "regraDoDia"),
        ErroRepeticao.SoDiaFixoNaCompra => Problema(
            "Compra recorrente no cartão só aceita \"Dia fixo\".", "regraDoDia"),
        ErroRepeticao.SoAVista => Problema(
            "Para repetir todo mês, a compra deve ser à vista (1 parcela).", "quantidadeParcelas"),
        ErroRepeticao.DataAnteriorAoMesAtual => Problema(
            "Para repetir todo mês, a data deve ser a partir do mês atual.", campoDaData),
        ErroRepeticao.DataForaDoMesAtual => Problema(
            "Para repetir todo mês, a data da compra deve ser no mês atual.", campoDaData),
        ErroRepeticao.DataNaoEhUltimoDiaUtil => Problema(
            $"Com \"Último dia útil\", a data deve ser o último dia útil do mês ({Formatar(falha.DataCorreta!.Value)}).",
            campoDaData),
        ErroRepeticao.MesDeReferenciaForaDaRegra => Problema(
            "Para repetir todo mês, o mês de referência deve ser o mesmo mês ou o mês seguinte da data.",
            "mesReferencia"),
        ErroRepeticao.RepetirAteAntesDaData => Problema(
            "\"Repetir até\" não pode ser anterior à data do lançamento.", "repetirAte"),
        ErroRepeticao.FaturaPaga => Problema(
            "Uma parcela desta compra cairia numa fatura já paga deste cartão. Escolha outro mês da fatura " +
            $"ou desfaça o pagamento dessa fatura antes. A próxima fatura em aberto vence em {Formatar(falha.DataCorreta!.Value)}.",
            "mesFatura"),
        _ => Problema("Não foi possível repetir todo mês.", null),
    };

    private static string Formatar(DateOnly data) => data.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static IResult Problema(string detalhe, string? campo) =>
        Results.Problem(detalhe, statusCode: 400, extensions: new Dictionary<string, object?> { ["campo"] = campo });
}
