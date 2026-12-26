using System.Security.Claims;
using FinancialControl.Application.Cartoes;
using FinancialControl.Domain.Cartoes;

namespace FinancialControl.Web;

public record CartaoDto(Guid Id, string Nome, int DiaFechamento, int DiaVencimento, bool Ativo)
{
    public static CartaoDto De(Cartao c) => new(c.Id, c.Nome, c.DiaFechamento, c.DiaVencimento, c.Ativo);
}

public record CartaoRequest(string? Nome, int? DiaFechamento, int? DiaVencimento);

public static class CartaoEndpoints
{
    public static void MapCartoes(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup("/cartoes").RequireAuthorization();

        // ?somenteAtivos=true é a lista usada para novas compras: cartões inativos ficam de fora.
        grupo.MapGet("/", async (bool? somenteAtivos, ClaimsPrincipal user, CartaoService servico, CancellationToken ct) =>
            (await servico.ListarAsync(UsuarioId(user), somenteAtivos ?? false, ct)).Select(CartaoDto.De));

        grupo.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal user, CartaoService servico, CancellationToken ct) =>
            await servico.ObterAsync(id, UsuarioId(user), ct) is { } c
                ? Results.Ok(CartaoDto.De(c))
                : Erro(ErroCartao.NaoEncontrado));

        grupo.MapPost("/", async (CartaoRequest req, ClaimsPrincipal user, CartaoService servico, CancellationToken ct) =>
        {
            var r = await servico.CriarAsync(UsuarioId(user), req.Nome, req.DiaFechamento, req.DiaVencimento, ct);
            return r.Sucesso
                ? Results.Created($"/cartoes/{r.Cartao!.Id}", CartaoDto.De(r.Cartao))
                : Erro(r.Erro!.Value);
        });

        grupo.MapPut("/{id:guid}", async (Guid id, CartaoRequest req, ClaimsPrincipal user, CartaoService servico, CancellationToken ct) =>
            Resposta(await servico.EditarAsync(id, UsuarioId(user), req.Nome, req.DiaFechamento, req.DiaVencimento, ct)));

        grupo.MapPost("/{id:guid}/inativar", async (Guid id, ClaimsPrincipal user, CartaoService servico, CancellationToken ct) =>
            Resposta(await servico.InativarAsync(id, UsuarioId(user), ct)));

        grupo.MapPost("/{id:guid}/reativar", async (Guid id, ClaimsPrincipal user, CartaoService servico, CancellationToken ct) =>
            Resposta(await servico.ReativarAsync(id, UsuarioId(user), ct)));

        grupo.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal user, CartaoService servico, CancellationToken ct) =>
        {
            var r = await servico.ExcluirAsync(id, UsuarioId(user), ct);
            return r.Sucesso ? Results.NoContent() : Erro(r.Erro!.Value);
        });
    }

    private static string UsuarioId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;

    private static IResult Resposta(ResultadoCartao r) =>
        r.Sucesso ? Results.Ok(CartaoDto.De(r.Cartao!)) : Erro(r.Erro!.Value);

    private static IResult Erro(ErroCartao erro) => erro switch
    {
        ErroCartao.NaoEncontrado => Results.Problem("Cartão não encontrado.", statusCode: 404),
        ErroCartao.NomeVazio => Results.Problem("Informe o nome do cartão.", statusCode: 400),
        ErroCartao.NomeLongo => Results.Problem(
            $"O nome do cartão tem no máximo {Cartao.TamanhoMaximoNome} caracteres.", statusCode: 400),
        ErroCartao.DiaFechamentoInvalido => Results.Problem(
            "Informe o dia de fechamento, de 1 a 31.", statusCode: 400),
        ErroCartao.DiaVencimentoInvalido => Results.Problem(
            "Informe o dia de vencimento, de 1 a 31.", statusCode: 400),
        ErroCartao.NomeRepetido => Results.Problem("Já existe um cartão com esse nome.", statusCode: 409),
        ErroCartao.TemCompras => Results.Problem(
            "Este cartão tem compras e não pode ser excluído. Você pode inativá-lo.", statusCode: 409),
        ErroCartao.TemRecorrencias => Results.Problem(
            "Este cartão tem recorrências e não pode ser excluído. Exclua as recorrências ou inative o cartão.",
            statusCode: 409),
        _ => Results.Problem(statusCode: 500),
    };
}
