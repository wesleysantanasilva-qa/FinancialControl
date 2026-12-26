using System.Security.Claims;
using FinancialControl.Application.Compras;
using FinancialControl.Application.Recorrencias;
using FinancialControl.Domain.Compras;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Web;

/// <param name="Vencimento">Data de vencimento da fatura em que a parcela entra.</param>
/// <param name="MesFatura">Mês da fatura da parcela (AAAA-MM do vencimento).</param>
/// <param name="Travada">Parcela de fatura paga: não aceita ajuste.</param>
/// <param name="PodeAjustar">
/// Se aceita ajuste manual: não travada e com parcela posterior não travada. A última e a da compra à vista, não.
/// </param>
public record ParcelaDto(int Numero, decimal Valor, DateOnly Vencimento, string MesFatura, bool Travada, bool PodeAjustar)
{
    public static ParcelaDto De(Compra c, Parcela p) =>
        new(p.Numero, p.Valor, p.Vencimento, p.MesFatura.ToString(), p.Travada, c.PodeAjustarParcela(p.Numero));
}

/// <param name="Valor">Valor total da compra (a soma das parcelas).</param>
/// <param name="VencimentoFatura">Vencimento da 1ª parcela.</param>
/// <param name="MesFatura">Mês da fatura da 1ª parcela (AAAA-MM do vencimento).</param>
/// <param name="MesFaturaAjustado">Ajuste manual do mês da 1ª parcela (AAAA-MM) ou nulo, se o cálculo é automático.</param>
/// <param name="QuantidadeParcelas">1 = à vista.</param>
/// <param name="Parcelas">Parcelas em ordem de número.</param>
/// <param name="RecorrenciaId">Recorrência que gerou a compra (ocorrência); nulo numa compra avulsa.</param>
/// <param name="AjustadaManualmente">Ocorrência editada à mão: preservada quando a recorrência é editada.</param>
public record CompraDto(Guid Id, string Descricao, Guid CategoriaId, decimal Valor, DateOnly DataCompra, Guid CartaoId,
    DateOnly VencimentoFatura, string MesFatura, string? MesFaturaAjustado, int QuantidadeParcelas,
    IReadOnlyList<ParcelaDto> Parcelas, Guid? RecorrenciaId, bool AjustadaManualmente)
{
    public static CompraDto De(Compra c) => new(c.Id, c.Descricao, c.CategoriaId, c.Valor, c.DataCompra, c.CartaoId,
        c.VencimentoFatura, c.MesFatura.ToString(), c.MesFaturaAjustado?.ToString(), c.QuantidadeParcelas,
        c.Parcelas.Select(p => ParcelaDto.De(c, p)).ToList(), c.RecorrenciaId, c.AjustadaManualmente);
}

/// <summary>
/// Mês da fatura chega como texto para que um valor inválido gere mensagem em português.
/// Nulo ou vazio: o vencimento é calculado pela data da compra e pelo cartão.
/// <paramref name="QuantidadeParcelas"/> nulo vale 1 (à vista).
/// Só no POST: <paramref name="RepetirTodoMes"/> verdadeiro cria uma compra recorrente da qual esta compra (à vista,
/// com data no mês atual) é a primeira ocorrência; <paramref name="RegraDoDia"/> só aceita "DiaFixo" (ou nulo) e
/// <paramref name="RepetirAte"/> é o fim opcional.
/// </summary>
public record CompraRequest(string? Descricao, Guid? CategoriaId, decimal? Valor, DateOnly? DataCompra, Guid? CartaoId,
    string? MesFatura, int? QuantidadeParcelas = null, bool? RepetirTodoMes = null, string? RegraDoDia = null,
    DateOnly? RepetirAte = null)
{
    public DadosCompra ParaDados() =>
        new(Descricao, CategoriaId, Valor, DataCompra, CartaoId, MesFatura, QuantidadeParcelas);

    public DadosRepeticao ParaRepeticao() => new(RepetirTodoMes, RegraDoDia, RepetirAte);
}

/// <summary>Novo valor de uma parcela (ajuste manual).</summary>
public record AjusteParcelaRequest(decimal? Valor);

public static class CompraEndpoints
{
    public static void MapCompras(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup("/compras").RequireAuthorization();

        // ?mes=AAAA-MM filtra as compras com alguma parcela vencendo no mês; ?cartaoId= filtra pelo cartão.
        // Sem eles, lista todas.
        grupo.MapGet("/", async (string? mes, string? cartaoId, HttpContext http, ClaimsPrincipal user,
            RelogioDoUsuario relogio, CompraService servico,
            CancellationToken ct) =>
        {
            MesDeReferencia? mesFatura = null;
            if (!string.IsNullOrWhiteSpace(mes))
            {
                if (!MesDeReferencia.TentarLer(mes, out var lido))
                    return Results.Problem("Mês inválido. Use o formato AAAA-MM.", statusCode: 400);
                mesFatura = lido;
            }

            Guid? cartao = null;
            if (!string.IsNullOrWhiteSpace(cartaoId))
            {
                if (!Guid.TryParse(cartaoId.Trim(), out var lido))
                    return Results.Problem("Cartão inválido.", statusCode: 400);
                cartao = lido;
            }

            await RecorrenciaEndpoints.GarantirOcorrenciasAsync(http, user, relogio, ct);
            var compras = await servico.ListarAsync(UsuarioId(user), mesFatura, cartao, ct);
            return Results.Ok(compras.Select(CompraDto.De));
        });

        grupo.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal user, CompraService servico, CancellationToken ct) =>
            await servico.ObterAsync(id, UsuarioId(user), ct) is { } c
                ? Results.Ok(CompraDto.De(c))
                : Erro(ErroCompra.NaoEncontrada));

        grupo.MapPost("/", async (CompraRequest req, HttpContext http, ClaimsPrincipal user, RelogioDoUsuario relogio,
            CompraService servico, CancellationToken ct) =>
        {
            if (relogio.HojeDe(http) is not { } hoje) return FusoInvalido();
            var r = await servico.CriarAsync(UsuarioId(user), req.ParaDados(), req.ParaRepeticao(), hoje, ct);
            return r.Sucesso
                ? Results.Created($"/compras/{r.Compra!.Id}", CompraDto.De(r.Compra))
                : r.Repeticao is { } falha ? RepeticaoEndpoints.Erro(falha, "dataCompra") : Erro(r);
        });

        grupo.MapPut("/{id:guid}", async (Guid id, CompraRequest req, HttpContext http, ClaimsPrincipal user,
            RelogioDoUsuario relogio, CompraService servico, CancellationToken ct) =>
        {
            if (relogio.HojeDe(http) is not { } hoje) return FusoInvalido();
            if (req.ParaRepeticao().TemAlgumCampo) return RepeticaoEndpoints.SoNoPost();
            var r = await servico.EditarAsync(id, UsuarioId(user), req.ParaDados(), hoje, ct);
            return r.Sucesso ? Results.Ok(CompraDto.De(r.Compra!)) : Erro(r);
        });

        // Ajuste manual do valor de uma parcela; devolve a compra com todas as parcelas.
        grupo.MapPut("/{id:guid}/parcelas/{numero:int}", async (Guid id, int numero, AjusteParcelaRequest req,
            ClaimsPrincipal user, CompraService servico, CancellationToken ct) =>
        {
            var r = await servico.AjustarParcelaAsync(id, UsuarioId(user), numero, req.Valor, ct);
            return r.Sucesso ? Results.Ok(CompraDto.De(r.Compra!)) : Erro(r.Erro!.Value);
        });

        grupo.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal user, CompraService servico, CancellationToken ct) =>
        {
            var r = await servico.ExcluirAsync(id, UsuarioId(user), ct);
            return r.Sucesso ? Results.NoContent() : Erro(r.Erro!.Value);
        });
    }

    private static string UsuarioId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;

    private static IResult FusoInvalido() =>
        Results.Problem($"Fuso horário inválido no cabeçalho {RelogioDoUsuario.Cabecalho}.", statusCode: 400);

    /// <summary>Erro do resultado; na fatura paga, a mensagem traz o vencimento da próxima fatura em aberto.</summary>
    private static IResult Erro(ResultadoCompra r) =>
        r.Erro == ErroCompra.ParcelaEmFaturaPaga && r.ProximaFaturaEmAberto is { } proxima
            ? Results.Problem(FaturaPaga(proxima), statusCode: 409)
            : Erro(r.Erro!.Value);

    public static string FaturaPaga(DateOnly proximaFaturaEmAberto) =>
        "Uma parcela desta compra cairia numa fatura já paga deste cartão. Escolha outro mês da fatura " +
        "ou desfaça o pagamento dessa fatura antes. A próxima fatura em aberto vence em " +
        $"{proximaFaturaEmAberto.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)}.";

    private static IResult Erro(ErroCompra erro) => erro switch
    {
        ErroCompra.NaoEncontrada => Results.Problem("Compra não encontrada.", statusCode: 404),
        ErroCompra.OcorrenciaDeRecorrencia => Results.Problem(DespesaEndpoints.OcorrenciaDeRecorrencia, statusCode: 409),
        ErroCompra.ParcelaNaoEncontrada => Results.Problem("Parcela não encontrada.", statusCode: 404),
        ErroCompra.ParcelaTravada => Results.Problem(
            "Esta parcela está numa fatura já paga e não pode ser alterada.", statusCode: 409),
        ErroCompra.ParcelaEmFaturaPaga => Results.Problem(
            "Uma parcela desta compra cairia numa fatura já paga deste cartão. Escolha outro mês da fatura " +
            "ou desfaça o pagamento dessa fatura antes.", statusCode: 409),
        _ => Results.Problem(Mensagem(erro), statusCode: 400),
    };

    private static string Mensagem(ErroCompra erro) => erro switch
    {
        ErroCompra.DescricaoVazia => "Informe a descrição da compra.",
        ErroCompra.DescricaoLonga => $"A descrição deve ter no máximo {Compra.TamanhoMaximoDescricao} caracteres.",
        ErroCompra.CategoriaObrigatoria => "Informe a categoria da compra.",
        ErroCompra.CategoriaInvalida => "Categoria inválida: escolha uma categoria de despesa.",
        ErroCompra.ValorObrigatorio => "Informe o valor da compra.",
        ErroCompra.ValorNaoPositivo => "O valor deve ser maior que zero.",
        ErroCompra.ValorComMaisDeDuasCasas => "O valor deve ter no máximo 2 casas decimais.",
        ErroCompra.ValorAcimaDoMaximo => "O valor está acima do máximo permitido (R$ 999.999.999.999,99).",
        ErroCompra.DataObrigatoria => "Informe a data da compra.",
        ErroCompra.DataFutura => "A data da compra não pode ser futura.",
        ErroCompra.CartaoObrigatorio => "Informe o cartão da compra.",
        ErroCompra.CartaoInvalido => "Cartão inválido: escolha um dos seus cartões.",
        ErroCompra.CartaoInativo => "Este cartão está inativo e não aceita novas compras.",
        ErroCompra.MesFaturaInvalido => "Mês da fatura inválido. Use o formato AAAA-MM.",
        ErroCompra.QuantidadeParcelasInvalida =>
            $"O número de parcelas vai de {Parcelamento.MinimoParcelas} a {Parcelamento.MaximoParcelas}.",
        ErroCompra.ValorInsuficienteParaParcelas =>
            "O valor não dá para dividir nesse número de parcelas: cada parcela precisa ser de pelo menos R$ 0,01.",
        ErroCompra.SemParcelasPosteriores =>
            "Não há parcelas depois desta para receber a diferença. Ajuste uma parcela anterior ou edite a compra.",
        ErroCompra.RedistribuicaoInvalida =>
            "Com esse valor, alguma das parcelas seguintes ficaria abaixo de R$ 0,01.",
        _ => "Não foi possível salvar a compra.",
    };
}
