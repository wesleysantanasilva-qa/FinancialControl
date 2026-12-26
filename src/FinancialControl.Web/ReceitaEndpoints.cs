using System.Globalization;
using System.Security.Claims;
using FinancialControl.Application.Receitas;
using FinancialControl.Application.Recorrencias;
using FinancialControl.Domain.Receitas;

namespace FinancialControl.Web;

/// <param name="MesReferencia">Mês de referência informado (AAAA-MM) ou nulo.</param>
/// <param name="MesEfetivo">Mês em que a receita entra na lista e no saldo: o de referência ou o da data.</param>
/// <param name="RecorrenciaId">Receita fixa que gerou a receita (ocorrência); nulo numa receita avulsa.</param>
/// <param name="AjustadaManualmente">Ocorrência editada à mão: preservada quando a recorrência é editada.</param>
public record ReceitaDto(Guid Id, string Descricao, Guid CategoriaId, decimal Valor, DateOnly Data, StatusReceita Status,
    string? MesReferencia, string MesEfetivo, Guid? RecorrenciaId, bool AjustadaManualmente)
{
    public static ReceitaDto De(Receita r) => new(r.Id, r.Descricao, r.CategoriaId, r.Valor, r.Data, r.Status,
        r.MesReferencia?.ToString(), r.MesEfetivo.ToString(), r.RecorrenciaId, r.AjustadaManualmente);
}

/// <summary>
/// Status e mês de referência chegam como texto para que um valor inválido gere mensagem em português.
/// Mês de referência nulo ou vazio: vale o mês da data.
/// Só no POST: <paramref name="RepetirTodoMes"/> verdadeiro cria uma receita fixa da qual esta receita é a primeira
/// ocorrência; <paramref name="RegraDoDia"/> ("DiaFixo", padrão, ou "UltimoDiaUtil") e <paramref name="RepetirAte"/>
/// (fim opcional). O mês de referência define a regra da recorrência (mesmo mês ou mês seguinte).
/// </summary>
public record ReceitaRequest(string? Descricao, Guid? CategoriaId, decimal? Valor, DateOnly? Data, string? Status,
    string? MesReferencia, bool? RepetirTodoMes = null, string? RegraDoDia = null, DateOnly? RepetirAte = null)
{
    public DadosReceita ParaDados() => new(Descricao, CategoriaId, Valor, Data, Status, MesReferencia);

    public DadosRepeticao ParaRepeticao() => new(RepetirTodoMes, RegraDoDia, RepetirAte);
}

public static class ReceitaEndpoints
{
    public static void MapReceitas(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup("/receitas").RequireAuthorization();

        // ?mes=AAAA-MM filtra pelo mês de referência (ou o da data, sem referência); sem o parâmetro, lista todas.
        grupo.MapGet("/", async (string? mes, HttpContext http, ClaimsPrincipal user, RelogioDoUsuario relogio,
            ReceitaService servico, CancellationToken ct) =>
        {
            int? ano = null, numeroMes = null;
            if (!string.IsNullOrWhiteSpace(mes))
            {
                if (!DateOnly.TryParseExact(mes.Trim(), "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None,
                        out var inicio))
                    return Results.Problem("Mês inválido. Use o formato AAAA-MM.", statusCode: 400);
                (ano, numeroMes) = (inicio.Year, inicio.Month);
            }

            // Receitas fixas: garante as ocorrências da janela antes de listar (idempotente).
            await RecorrenciaEndpoints.GarantirOcorrenciasAsync(http, user, relogio, ct);
            var receitas = await servico.ListarAsync(UsuarioId(user), ano, numeroMes, ct);
            return Results.Ok(receitas.Select(ReceitaDto.De));
        });

        grupo.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal user, ReceitaService servico, CancellationToken ct) =>
            await servico.ObterAsync(id, UsuarioId(user), ct) is { } r
                ? Results.Ok(ReceitaDto.De(r))
                : Erro(ErroReceita.NaoEncontrada));

        grupo.MapPost("/", async (ReceitaRequest req, HttpContext http, ClaimsPrincipal user, RelogioDoUsuario relogio,
            ReceitaService servico, CancellationToken ct) =>
        {
            // O "hoje" do usuário só é preciso para repetir todo mês: sem repetição, o fuso nem é lido (como antes).
            var repeticao = req.ParaRepeticao();
            DateOnly? hoje = null;
            if (repeticao.TemAlgumCampo)
            {
                if (relogio.HojeDe(http) is not { } dia) return FusoInvalido();
                hoje = dia;
            }
            var r = await servico.CriarAsync(UsuarioId(user), req.ParaDados(), repeticao, hoje, ct);
            return r.Sucesso
                ? Results.Created($"/receitas/{r.Receita!.Id}", ReceitaDto.De(r.Receita))
                : Erro(r);
        });

        grupo.MapPut("/{id:guid}", async (Guid id, ReceitaRequest req, ClaimsPrincipal user, ReceitaService servico, CancellationToken ct) =>
        {
            if (req.ParaRepeticao().TemAlgumCampo) return RepeticaoEndpoints.SoNoPost();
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

    private static IResult FusoInvalido() =>
        Results.Problem($"Fuso horário inválido no cabeçalho {RelogioDoUsuario.Cabecalho}.", statusCode: 400);

    private static IResult Erro(ResultadoReceita r) =>
        r.Repeticao is { } falha ? RepeticaoEndpoints.Erro(falha, "data") : Erro(r.Erro!.Value);

    private static IResult Erro(ErroReceita erro) => erro switch
    {
        ErroReceita.NaoEncontrada => Results.Problem("Receita não encontrada.", statusCode: 404),
        ErroReceita.OcorrenciaDeRecorrencia => Results.Problem(DespesaEndpoints.OcorrenciaDeRecorrencia, statusCode: 409),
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
        ErroReceita.MesReferenciaInvalido => "Mês de referência inválido. Use o formato AAAA-MM.",
        _ => "Não foi possível salvar a receita.",
    };
}
