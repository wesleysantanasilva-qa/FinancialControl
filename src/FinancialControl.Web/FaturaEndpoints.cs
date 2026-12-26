using System.Security.Claims;
using FinancialControl.Application.Faturas;
using FinancialControl.Domain.Faturas;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Web;

/// <param name="Numero">Número da parcela.</param>
/// <param name="TotalParcelas">Total de parcelas da compra (1 = à vista).</param>
/// <param name="RecorrenciaId">Compra recorrente que gerou a compra (ocorrência); nulo numa compra avulsa.</param>
public record ParcelaDaFaturaDto(Guid CompraId, string Descricao, int Numero, int TotalParcelas, decimal Valor,
    DateOnly DataCompra, Guid? RecorrenciaId)
{
    public static ParcelaDaFaturaDto De(ParcelaDaFatura p) => new(p.Compra.Id, p.Compra.Descricao, p.Parcela.Numero,
        p.Compra.QuantidadeParcelas, p.Parcela.Valor, p.Compra.DataCompra, p.Compra.RecorrenciaId);
}

/// <param name="Mes">Mês da fatura (AAAA-MM do vencimento).</param>
/// <param name="Valor">Soma das parcelas da fatura.</param>
/// <param name="Situacao">Aberta, Fechada, Atrasada ou Paga, calculada com a data local do usuário.</param>
/// <param name="PodePagar">Só faturas Fechadas ou Atrasadas podem ser pagas.</param>
/// <param name="PodeDesfazerPagamento">Só faturas pagas.</param>
public record FaturaDto(Guid CartaoId, string CartaoNome, bool CartaoAtivo, string Mes, DateOnly Fechamento,
    DateOnly Vencimento, decimal Valor, SituacaoFatura Situacao, DateOnly? DataPagamento, bool PodePagar,
    bool PodeDesfazerPagamento, IReadOnlyList<ParcelaDaFaturaDto> Parcelas)
{
    public static FaturaDto De(Fatura f, DateOnly hoje) => new(f.Cartao.Id, f.Cartao.Nome, f.Cartao.Ativo,
        f.Mes.ToString(), f.Fechamento, f.Vencimento, f.Valor, f.SituacaoEm(hoje), f.Pagamento?.DataPagamento,
        f.PodePagar(hoje), f.Paga, f.Parcelas.Select(ParcelaDaFaturaDto.De).ToList());
}

/// <summary>Data do pagamento opcional: sem ela, vale hoje (data local do usuário).</summary>
public record PagamentoFaturaRequest(DateOnly? DataPagamento);

public static class FaturaEndpoints
{
    public static void MapFaturas(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup("/faturas").RequireAuthorization();

        // ?mes=AAAA-MM (obrigatório) e ?cartaoId= opcional. Só aparecem faturas com parcelas.
        grupo.MapGet("/", async (string? mes, string? cartaoId, HttpContext http, ClaimsPrincipal user,
            RelogioDoUsuario relogio, FaturaService servico, CancellationToken ct) =>
        {
            if (relogio.HojeDe(http) is not { } hoje) return FusoInvalido();
            if (string.IsNullOrWhiteSpace(mes))
                return Results.Problem("Informe o mês da fatura (formato AAAA-MM).", statusCode: 400);
            if (!MesDeReferencia.TentarLer(mes, out var referencia)) return MesInvalido();

            Guid? cartao = null;
            if (!string.IsNullOrWhiteSpace(cartaoId))
            {
                if (!Guid.TryParse(cartaoId.Trim(), out var lido))
                    return Results.Problem("Cartão inválido.", statusCode: 400);
                cartao = lido;
            }

            await RecorrenciaEndpoints.GarantirOcorrenciasAsync(http, user, relogio, ct);
            var (faturas, erro) = await servico.ListarAsync(UsuarioId(user), referencia, cartao, ct);
            return erro is { } e ? Erro(e) : Results.Ok(faturas.Select(f => FaturaDto.De(f, hoje)));
        });

        // Paga a fatura pelo valor total. Corpo opcional: { "dataPagamento": "AAAA-MM-DD" }; sem ele, paga hoje.
        grupo.MapPost("/{cartaoId:guid}/{mes}/pagamento", async (Guid cartaoId, string mes,
            PagamentoFaturaRequest? req, HttpContext http, ClaimsPrincipal user, RelogioDoUsuario relogio,
            FaturaService servico, CancellationToken ct) =>
        {
            if (relogio.HojeDe(http) is not { } hoje) return FusoInvalido();
            if (!MesDeReferencia.TentarLer(mes, out var referencia)) return MesInvalido();
            var r = await servico.PagarAsync(UsuarioId(user), cartaoId, referencia, req?.DataPagamento, hoje, ct);
            return r.Sucesso ? Results.Ok(FaturaDto.De(r.Fatura!, hoje)) : Erro(r.Erro!.Value);
        });

        // Desfaz o pagamento (correção de engano): as parcelas são destravadas.
        grupo.MapDelete("/{cartaoId:guid}/{mes}/pagamento", async (Guid cartaoId, string mes, HttpContext http,
            ClaimsPrincipal user, RelogioDoUsuario relogio, FaturaService servico, CancellationToken ct) =>
        {
            if (relogio.HojeDe(http) is not { } hoje) return FusoInvalido();
            if (!MesDeReferencia.TentarLer(mes, out var referencia)) return MesInvalido();
            var r = await servico.DesfazerPagamentoAsync(UsuarioId(user), cartaoId, referencia, ct);
            return r.Sucesso ? Results.Ok(FaturaDto.De(r.Fatura!, hoje)) : Erro(r.Erro!.Value);
        });
    }

    private static string UsuarioId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;

    private static IResult FusoInvalido() =>
        Results.Problem($"Fuso horário inválido no cabeçalho {RelogioDoUsuario.Cabecalho}.", statusCode: 400);

    private static IResult MesInvalido() => Results.Problem("Mês inválido. Use o formato AAAA-MM.", statusCode: 400);

    private static IResult Erro(ErroFatura erro) => erro switch
    {
        ErroFatura.CartaoNaoEncontrado => Results.Problem("Cartão não encontrado.", statusCode: 404),
        ErroFatura.NaoEncontrada => Results.Problem("Este cartão não tem fatura neste mês.", statusCode: 404),
        ErroFatura.FaturaAberta => Results.Problem(
            "Esta fatura ainda está aberta e recebe compras. Ela só pode ser paga a partir do dia do fechamento.",
            statusCode: 409),
        ErroFatura.JaPaga => Results.Problem("Esta fatura já está paga.", statusCode: 409),
        ErroFatura.NaoPaga => Results.Problem("Esta fatura não está paga: não há pagamento para desfazer.",
            statusCode: 409),
        ErroFatura.DataFutura => Results.Problem("A data do pagamento não pode ser futura.", statusCode: 400),
        _ => Results.Problem("Não foi possível concluir a operação.", statusCode: 400),
    };
}
