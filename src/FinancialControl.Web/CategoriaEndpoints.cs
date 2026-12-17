using System.Security.Claims;
using FinancialControl.Application.Categorias;
using FinancialControl.Domain.Categorias;

namespace FinancialControl.Web;

public record CategoriaDto(Guid Id, string Nome, TipoCategoria Tipo, bool Padrao)
{
    public static CategoriaDto De(Categoria c) => new(c.Id, c.Nome, c.Tipo, c.Padrao);
}

public record NovaCategoriaRequest(string? Nome, TipoCategoria? Tipo);

public record RenomearCategoriaRequest(string? Nome);

public static class CategoriaEndpoints
{
    public static void MapCategorias(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup("/categorias").RequireAuthorization();

        grupo.MapGet("/", async (ClaimsPrincipal user, CategoriaService servico, CancellationToken ct) =>
            (await servico.ListarAsync(UsuarioId(user), ct)).Select(CategoriaDto.De));

        grupo.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal user, CategoriaService servico, CancellationToken ct) =>
            await servico.ObterAsync(id, UsuarioId(user), ct) is { } c
                ? Results.Ok(CategoriaDto.De(c))
                : Erro(ErroCategoria.NaoEncontrada, null));

        grupo.MapPost("/", async (NovaCategoriaRequest req, ClaimsPrincipal user, CategoriaService servico, CancellationToken ct) =>
        {
            if (req.Tipo is not { } tipo || !Enum.IsDefined(tipo))
                return Results.Problem("Informe o tipo da categoria: Receita ou Despesa.", statusCode: 400);

            var r = await servico.CriarAsync(UsuarioId(user), req.Nome, tipo, ct);
            return r.Sucesso
                ? Results.Created($"/categorias/{r.Categoria!.Id}", CategoriaDto.De(r.Categoria))
                : Erro(r.Erro!.Value, tipo);
        });

        grupo.MapPut("/{id:guid}", async (Guid id, RenomearCategoriaRequest req, ClaimsPrincipal user, CategoriaService servico, CancellationToken ct) =>
        {
            var r = await servico.RenomearAsync(id, UsuarioId(user), req.Nome, ct);
            return r.Sucesso ? Results.Ok(CategoriaDto.De(r.Categoria!)) : Erro(r.Erro!.Value, r.Categoria?.Tipo);
        });

        grupo.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal user, CategoriaService servico, CancellationToken ct) =>
        {
            var r = await servico.ExcluirAsync(id, UsuarioId(user), ct);
            return r.Sucesso ? Results.NoContent() : Erro(r.Erro!.Value, null);
        });
    }

    private static string UsuarioId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;

    private static IResult Erro(ErroCategoria erro, TipoCategoria? tipo) => erro switch
    {
        ErroCategoria.NaoEncontrada => Results.Problem("Categoria não encontrada.", statusCode: 404),
        ErroCategoria.NomeVazio => Results.Problem("Informe o nome da categoria.", statusCode: 400),
        ErroCategoria.NomeRepetido => Results.Problem(
            tipo switch
            {
                TipoCategoria.Receita => "Já existe uma categoria de receita com esse nome.",
                TipoCategoria.Despesa => "Já existe uma categoria de despesa com esse nome.",
                _ => "Já existe uma categoria desse tipo com esse nome.",
            }, statusCode: 409),
        ErroCategoria.CategoriaPadrao => Results.Problem(
            "Categorias padrão não podem ser renomeadas nem excluídas.", statusCode: 403),
        ErroCategoria.EmUso => Results.Problem(
            "Esta categoria está em uso e não pode ser excluída.", statusCode: 409),
        _ => Results.Problem(statusCode: 500),
    };
}
