using System.Security.Claims;
using FinancialControl.Application.Compras;
using FinancialControl.Domain.Compras;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Web;

/// <param name="VencimentoFatura">Data de vencimento da fatura em que a compra entra.</param>
/// <param name="MesFatura">Mês da fatura (AAAA-MM do vencimento).</param>
/// <param name="MesFaturaAjustado">Ajuste manual do mês da fatura (AAAA-MM) ou nulo, se o cálculo é automático.</param>
public record CompraDto(Guid Id, string Descricao, Guid CategoriaId, decimal Valor, DateOnly DataCompra, Guid CartaoId,
    DateOnly VencimentoFatura, string MesFatura, string? MesFaturaAjustado)
{
    public static CompraDto De(Compra c) => new(c.Id, c.Descricao, c.CategoriaId, c.Valor, c.DataCompra, c.CartaoId,
        c.VencimentoFatura, c.MesFatura.ToString(), c.MesFaturaAjustado?.ToString());
}

/// <summary>
/// Mês da fatura chega como texto para que um valor inválido gere mensagem em português.
/// Nulo ou vazio: o vencimento é calculado pela data da compra e pelo cartão.
/// </summary>
public record CompraRequest(string? Descricao, Guid? CategoriaId, decimal? Valor, DateOnly? DataCompra, Guid? CartaoId,
    string? MesFatura)
{
    public DadosCompra ParaDados() => new(Descricao, CategoriaId, Valor, DataCompra, CartaoId, MesFatura);
}

public static class CompraEndpoints
{
    public static void MapCompras(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup("/compras").RequireAuthorization();

        // ?mes=AAAA-MM filtra pelo mês do vencimento da fatura; ?cartaoId= filtra pelo cartão. Sem eles, lista todas.
        grupo.MapGet("/", async (string? mes, string? cartaoId, ClaimsPrincipal user, CompraService servico,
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
            var r = await servico.CriarAsync(UsuarioId(user), req.ParaDados(), hoje, ct);
            return r.Sucesso
                ? Results.Created($"/compras/{r.Compra!.Id}", CompraDto.De(r.Compra))
                : Erro(r.Erro!.Value);
        });

        grupo.MapPut("/{id:guid}", async (Guid id, CompraRequest req, HttpContext http, ClaimsPrincipal user,
            RelogioDoUsuario relogio, CompraService servico, CancellationToken ct) =>
        {
            if (relogio.HojeDe(http) is not { } hoje) return FusoInvalido();
            var r = await servico.EditarAsync(id, UsuarioId(user), req.ParaDados(), hoje, ct);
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

    private static IResult Erro(ErroCompra erro) => erro switch
    {
        ErroCompra.NaoEncontrada => Results.Problem("Compra não encontrada.", statusCode: 404),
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
        _ => "Não foi possível salvar a compra.",
    };
}
