using System.Security.Claims;
using FinancialControl.Application.Usuarios;
using FinancialControl.Domain.Usuarios;

namespace FinancialControl.Web;

public record UsuarioDto(string Id, string Email, string Papel, bool Bloqueado)
{
    public static UsuarioDto De(ContaDeUsuario c) => new(c.Id, c.Email, c.Papel, c.Bloqueado);
}

/// <summary>Papel opcional: sem ele, o usuário nasce como Usuario.</summary>
public record NovoUsuarioRequest(string? Email, string? Senha, string? Papel);

public record SenhaRequest(string? Senha);

public record PapelRequest(string? Papel);

/// <summary>Administração de usuários. Só para o papel Admin.</summary>
public static class AdminUsuariosEndpoints
{
    public static void MapAdminUsuarios(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup("/admin/usuarios").RequireAuthorization(p => p.RequireRole(Papeis.Admin));

        grupo.MapGet("/", async (AdminUsuariosService servico, CancellationToken ct) =>
            Results.Ok((await servico.ListarAsync(ct)).Select(UsuarioDto.De)));

        grupo.MapPost("/", async (NovoUsuarioRequest req, AdminUsuariosService servico, CancellationToken ct) =>
        {
            var r = await servico.CriarAsync(req.Email, req.Senha, req.Papel, ct);
            return r.Sucesso ? Results.Created($"/admin/usuarios/{r.Conta!.Id}", UsuarioDto.De(r.Conta)) : Erro(r);
        });

        grupo.MapPost("/{id}/bloquear", async (string id, ClaimsPrincipal user, AdminUsuariosService servico,
            CancellationToken ct) => Resposta(await servico.BloquearAsync(id, IdDe(user), ct)));

        grupo.MapPost("/{id}/desbloquear", async (string id, AdminUsuariosService servico, CancellationToken ct) =>
            Resposta(await servico.DesbloquearAsync(id, ct)));

        grupo.MapPost("/{id}/senha", async (string id, SenhaRequest req, AdminUsuariosService servico,
            CancellationToken ct) =>
        {
            var r = await servico.RedefinirSenhaAsync(id, req.Senha, ct);
            return r.Sucesso ? Results.NoContent() : Erro(r);
        });

        grupo.MapPut("/{id}/papel", async (string id, PapelRequest req, AdminUsuariosService servico,
            CancellationToken ct) => Resposta(await servico.DefinirPapelAsync(id, req.Papel, ct)));
    }

    private static string IdDe(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;

    private static IResult Resposta(ResultadoUsuario r) => r.Sucesso ? Results.Ok(UsuarioDto.De(r.Conta!)) : Erro(r);

    private static IResult Erro(ResultadoUsuario r) => r.Erro switch
    {
        ErroUsuario.NaoEncontrado => Results.Problem("Usuário não encontrado.", statusCode: 404),
        ErroUsuario.BloquearASiMesmo => Results.Problem("Você não pode bloquear a si mesmo.", statusCode: 409),
        ErroUsuario.UltimoAdmin => Results.Problem(
            "Não é possível remover o último administrador ativo.", statusCode: 409),
        ErroUsuario.EmailObrigatorio => Results.Problem("Informe o e-mail.", statusCode: 400),
        ErroUsuario.SenhaObrigatoria => Results.Problem("Informe a senha.", statusCode: 400),
        ErroUsuario.PapelInvalido => Results.Problem("Papel inválido: use Admin ou Usuario.", statusCode: 400),
        _ => Results.Problem(string.Join(" ", r.Mensagens), statusCode: 400),
    };
}
