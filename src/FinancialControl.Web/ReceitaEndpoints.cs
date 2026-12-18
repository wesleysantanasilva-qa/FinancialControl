using System.Globalization;
using System.Security.Claims;
using FinancialControl.Application.Receitas;
using FinancialControl.Domain.Receitas;

namespace FinancialControl.Web;

public record ReceitaDto(Guid Id, string Descricao, Guid CategoriaId, decimal Valor, DateOnly Data, StatusReceita Status)
{
    public static ReceitaDto De(Receita r) => new(r.Id, r.Descricao, r.CategoriaId, r.Valor, r.Data, r.Status);
}

/// <summary>Status chega como texto para que um valor desconhecido gere mensagem em português.</summary>
public record ReceitaRequest(string? Descricao, Guid? CategoriaId, decimal? Valor, DateOnly? Data, string? Status)
{
    public DadosReceita ParaDados() => new(Descricao, CategoriaId, Valor, Data, Status);
}

public static class ReceitaEndpoints
{
    public static void MapReceitas(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup("/receitas").RequireAuthorization();

        // ?mes=AAAA-MM filtra pelo mês; sem o parâmetro, lista todas.
        grupo.MapGet("/", async (string? mes, ClaimsPrincipal user, ReceitaService servico, CancellationToken ct) =>
        {
            int? ano = null, numeroMes = null;
            if (!string.IsNullOrWhiteSpace(mes))
            {
                if (!DateOnly.TryParseExact(mes.Trim(), "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None,
                        out var inicio))
                    return Results.Problem("Mês inválido. Use o formato AAAA-MM.", statusCode: 400);
                (ano, numeroMes) = (inicio.Year, inicio.Month);
            }

            var receitas = await servico.ListarAsync(UsuarioId(user), ano, numeroMes, ct);
            return Results.Ok(receitas.Select(ReceitaDto.De));
        });

        grupo.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal user, ReceitaService servico, CancellationToken ct) =>
            await servico.ObterAsync(id, UsuarioId(user), ct) is { } r
                ? Results.Ok(ReceitaDto.De(r))
                : Erro(ErroReceita.NaoEncontrada));

        grupo.MapPost("/", async (ReceitaRequest req, ClaimsPrincipal user, ReceitaService servico, CancellationToken ct) =>
        {
            var r = await servico.CriarAsync(UsuarioId(user), req.ParaDados(), ct);
            return r.Sucesso
                ? Results.Created($"/receitas/{r.Receita!.Id}", ReceitaDto.De(r.Receita))
                : Erro(r.Erro!.Value);
        });

        grupo.MapPut("/{id:guid}", async (Guid id, ReceitaRequest req, ClaimsPrincipal user, ReceitaService servico, CancellationToken ct) =>
        {
            var r = await servico.EditarAsync(id, UsuarioId(user), req.ParaDados(), ct);
            return r.Sucesso ? Results.Ok(ReceitaDto.De(r.Receita!)) : Erro(r.Erro!.Value);
        });

        grupo.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal user, ReceitaService servico, CancellationToken ct) =>
        {
            var r = await servico.ExcluirAsync(id, UsuarioId(user), ct);
            return r.Sucesso ? Results.NoContent() : Erro(r.Erro!.Value);
        });
    }

    private static string UsuarioId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;

    private static IResult Erro(ErroReceita erro) => erro switch
    {
        ErroReceita.NaoEncontrada => Results.Problem("Receita não encontrada.", statusCode: 404),
        _ => Results.Problem(Mensagem(erro), statusCode: 400),
    };

    private static string Mensagem(ErroReceita erro) => erro switch
    {
        ErroReceita.DescricaoVazia => "Informe a descrição da receita.",
        ErroReceita.DescricaoLonga => $"A descrição deve ter no máximo {Receita.TamanhoMaximoDescricao} caracteres.",
        ErroReceita.CategoriaObrigatoria => "Informe a categoria da receita.",
        ErroReceita.CategoriaInvalida => "Categoria inválida: escolha uma categoria de receita.",
        ErroReceita.ValorObrigatorio => "Informe o valor da receita.",
        ErroReceita.ValorNaoPositivo => "O valor deve ser maior que zero.",
        ErroReceita.ValorComMaisDeDuasCasas => "O valor deve ter no máximo 2 casas decimais.",
        ErroReceita.ValorAcimaDoMaximo => "O valor está acima do máximo permitido (R$ 999.999.999.999,99).",
        ErroReceita.DataObrigatoria => "Informe a data da receita.",
        ErroReceita.StatusInvalido => "Status inválido: use Prevista ou Recebida.",
        _ => "Não foi possível salvar a receita.",
    };
}
