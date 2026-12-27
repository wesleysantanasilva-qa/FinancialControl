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

/// <summary>Um crédito de estorno abatido da fatura.</summary>
/// <param name="CompraId">Compra estornada que gerou o crédito.</param>
/// <param name="Descricao">Descrição da compra estornada.</param>
/// <param name="EstornadaEm">Data do estorno.</param>
/// <param name="Valor">Quanto deste crédito foi abatido desta fatura (positivo; a tela mostra negativo).</param>
/// <param name="DeMesAnterior">O crédito começou a valer numa fatura de mês anterior (é a sobra que passou adiante).</param>
public record CreditoAplicadoDto(Guid CompraId, string Descricao, DateOnly EstornadaEm, decimal Valor, bool DeMesAnterior)
{
    public static CreditoAplicadoDto De(Fatura f, CreditoAplicado c) => new(c.Credito.CompraId,
        c.Credito.DescricaoDaCompra, c.Credito.EstornadaEm, c.Valor, c.Credito.MesAPartirDe.PrimeiroDia < f.Mes.PrimeiroDia);
}

/// <param name="Mes">Mês da fatura (AAAA-MM do vencimento).</param>
/// <param name="Valor">Valor LÍQUIDO (a pagar): valor bruto − crédito aplicado, nunca negativo.</param>
/// <param name="ValorBruto">Soma das parcelas da fatura.</param>
/// <param name="CreditoAplicado">Soma dos créditos de estorno abatidos.</param>
/// <param name="Situacao">Aberta, Fechada, Atrasada ou Paga, calculada com a data local do usuário.</param>
/// <param name="PodePagar">Só faturas Fechadas ou Atrasadas podem ser pagas.</param>
/// <param name="PodeDesfazerPagamento">Só faturas com pagamento registrado.</param>
/// <param name="QuitadaPorCredito">Paga sem pagamento: fechada com valor líquido 0,00 (créditos cobriram tudo).</param>
/// <param name="Creditos">Créditos de estorno abatidos, na ordem em que foram aplicados.</param>
public record FaturaDto(Guid CartaoId, string CartaoNome, bool CartaoAtivo, string Mes, DateOnly Fechamento,
    DateOnly Vencimento, decimal Valor, SituacaoFatura Situacao, DateOnly? DataPagamento, bool PodePagar,
    bool PodeDesfazerPagamento, IReadOnlyList<ParcelaDaFaturaDto> Parcelas, decimal ValorBruto, decimal CreditoAplicado,
    bool QuitadaPorCredito, IReadOnlyList<CreditoAplicadoDto> Creditos)
{
    public static FaturaDto De(Fatura f, DateOnly hoje) => new(f.Cartao.Id, f.Cartao.Nome, f.Cartao.Ativo,
        f.Mes.ToString(), f.Fechamento, f.Vencimento, f.Valor, f.SituacaoEm(hoje), f.Pagamento?.DataPagamento,
        f.PodePagar(hoje), f.Paga, f.Parcelas.Select(ParcelaDaFaturaDto.De).ToList(), f.ValorBruto, f.CreditoAplicado,
        f.QuitadaPorCreditoEm(hoje), f.CreditosAplicados.Select(c => CreditoAplicadoDto.De(f, c)).ToList());
}

/// <summary>Crédito de estorno que sobrou num cartão e será abatido das próximas faturas.</summary>
public record CreditoAUtilizarDto(Guid CartaoId, string CartaoNome, decimal Valor);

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

        // Crédito de estorno a utilizar por cartão (só os que têm sobra), independente do mês.
        grupo.MapGet("/creditos-a-utilizar", async (ClaimsPrincipal user, FaturaService servico, CancellationToken ct) =>
            Results.Ok((await servico.CreditosAUtilizarAsync(UsuarioId(user), ct))
                .Select(c => new CreditoAUtilizarDto(c.Cartao.Id, c.Cartao.Nome, c.Valor))));

        // Paga a fatura pelo valor líquido. Corpo opcional: { "dataPagamento": "AAAA-MM-DD" }; sem ele, paga hoje.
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
        ErroFatura.SemValorAPagar => Results.Problem("Fatura sem valor a pagar.", statusCode: 409),
        ErroFatura.NaoPaga => Results.Problem("Esta fatura não está paga: não há pagamento para desfazer.",
            statusCode: 409),
        ErroFatura.DataFutura => Results.Problem("A data do pagamento não pode ser futura.", statusCode: 400),
        _ => Results.Problem("Não foi possível concluir a operação.", statusCode: 400),
    };
}
