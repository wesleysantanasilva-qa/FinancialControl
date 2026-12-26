using System.Globalization;
using System.Security.Claims;
using FinancialControl.Application.Despesas;
using FinancialControl.Application.Recorrencias;
using FinancialControl.Domain.Despesas;

namespace FinancialControl.Web;

/// <summary>Status é a situação vista hoje pelo usuário: Pendente, Atrasada ou Paga.</summary>
public record DespesaDto(Guid Id, string Descricao, Guid CategoriaId, decimal Valor, DateOnly Vencimento,
    SituacaoDespesa Status, DateOnly? DataPagamento, Guid? RecorrenciaId, bool AjustadaManualmente)
{
    public static DespesaDto De(Despesa d, DateOnly hoje) =>
        new(d.Id, d.Descricao, d.CategoriaId, d.Valor, d.Vencimento, d.SituacaoEm(hoje), d.DataPagamento,
            d.RecorrenciaId, d.AjustadaManualmente);
}

/// <summary>
/// Só no POST: <paramref name="RepetirTodoMes"/> verdadeiro cria uma despesa fixa da qual esta despesa é a primeira
/// ocorrência; <paramref name="RegraDoDia"/> ("DiaFixo", padrão, ou "UltimoDiaUtil") e <paramref name="RepetirAte"/>
/// (fim opcional).
/// </summary>
public record DespesaRequest(string? Descricao, Guid? CategoriaId, decimal? Valor, DateOnly? Vencimento,
    bool? RepetirTodoMes = null, string? RegraDoDia = null, DateOnly? RepetirAte = null)
{
    public DadosDespesa ParaDados() => new(Descricao, CategoriaId, Valor, Vencimento);

    public DadosRepeticao ParaRepeticao() => new(RepetirTodoMes, RegraDoDia, RepetirAte);
}

/// <summary>Data do pagamento opcional: sem ela, vale hoje (data local do usuário).</summary>
public record PagamentoRequest(DateOnly? DataPagamento);

public static class DespesaEndpoints
{
    public static void MapDespesas(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup("/despesas").RequireAuthorization();

        // ?mes=AAAA-MM filtra pelo mês do vencimento; sem o parâmetro, lista todas.
        grupo.MapGet("/", async (string? mes, HttpContext http, ClaimsPrincipal user, RelogioDoUsuario relogio,
            DespesaService servico, CancellationToken ct) =>
        {
            if (relogio.HojeDe(http) is not { } hoje) return FusoInvalido();

            int? ano = null, numeroMes = null;
            if (!string.IsNullOrWhiteSpace(mes))
            {
                if (!DateOnly.TryParseExact(mes.Trim(), "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None,
                        out var inicio))
                    return Results.Problem("Mês inválido. Use o formato AAAA-MM.", statusCode: 400);
                (ano, numeroMes) = (inicio.Year, inicio.Month);
            }

            await RecorrenciaEndpoints.GarantirOcorrenciasAsync(http, user, relogio, ct);
            var despesas = await servico.ListarAsync(UsuarioId(user), ano, numeroMes, ct);
            return Results.Ok(despesas.Select(d => DespesaDto.De(d, hoje)));
        });

        grupo.MapGet("/{id:guid}", async (Guid id, HttpContext http, ClaimsPrincipal user, RelogioDoUsuario relogio,
            DespesaService servico, CancellationToken ct) =>
        {
            if (relogio.HojeDe(http) is not { } hoje) return FusoInvalido();
            return await servico.ObterAsync(id, UsuarioId(user), ct) is { } d
                ? Results.Ok(DespesaDto.De(d, hoje))
                : Erro(ErroDespesa.NaoEncontrada);
        });

        grupo.MapPost("/", async (DespesaRequest req, HttpContext http, ClaimsPrincipal user, RelogioDoUsuario relogio,
            DespesaService servico, CancellationToken ct) =>
        {
            if (relogio.HojeDe(http) is not { } hoje) return FusoInvalido();
            var r = await servico.CriarAsync(UsuarioId(user), req.ParaDados(), req.ParaRepeticao(), hoje, ct);
            return r.Sucesso
                ? Results.Created($"/despesas/{r.Despesa!.Id}", DespesaDto.De(r.Despesa, hoje))
                : r.Repeticao is { } falha ? RepeticaoEndpoints.Erro(falha, "vencimento") : Erro(r.Erro!.Value);
        });

        grupo.MapPut("/{id:guid}", async (Guid id, DespesaRequest req, HttpContext http, ClaimsPrincipal user,
            RelogioDoUsuario relogio, DespesaService servico, CancellationToken ct) =>
        {
            if (relogio.HojeDe(http) is not { } hoje) return FusoInvalido();
            if (req.ParaRepeticao().TemAlgumCampo) return RepeticaoEndpoints.SoNoPost();
            var r = await servico.EditarAsync(id, UsuarioId(user), req.ParaDados(), ct);
            return r.Sucesso ? Results.Ok(DespesaDto.De(r.Despesa!, hoje)) : Erro(r.Erro!.Value);
        });

        grupo.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal user, DespesaService servico, CancellationToken ct) =>
        {
            var r = await servico.ExcluirAsync(id, UsuarioId(user), ct);
            return r.Sucesso ? Results.NoContent() : Erro(r.Erro!.Value);
        });

        // Marca como paga. Corpo opcional: { "dataPagamento": "AAAA-MM-DD" }; sem ele, paga hoje.
        grupo.MapPost("/{id:guid}/pagamento", async (Guid id, PagamentoRequest? req, HttpContext http,
            ClaimsPrincipal user, RelogioDoUsuario relogio, DespesaService servico, CancellationToken ct) =>
        {
            if (relogio.HojeDe(http) is not { } hoje) return FusoInvalido();
            var r = await servico.MarcarComoPagaAsync(id, UsuarioId(user), req?.DataPagamento, hoje, ct);
            return r.Sucesso ? Results.Ok(DespesaDto.De(r.Despesa!, hoje)) : Erro(r.Erro!.Value);
        });

        // Desfaz o pagamento: a despesa volta a pendente (ou atrasada, se já venceu).
        grupo.MapDelete("/{id:guid}/pagamento", async (Guid id, HttpContext http, ClaimsPrincipal user,
            RelogioDoUsuario relogio, DespesaService servico, CancellationToken ct) =>
        {
            if (relogio.HojeDe(http) is not { } hoje) return FusoInvalido();
            var r = await servico.DesfazerPagamentoAsync(id, UsuarioId(user), ct);
            return r.Sucesso ? Results.Ok(DespesaDto.De(r.Despesa!, hoje)) : Erro(r.Erro!.Value);
        });
    }

    /// <summary>Ocorrência de recorrência não é excluída sozinha ("pular um mês" é melhoria futura).</summary>
    public const string OcorrenciaDeRecorrencia = "Exclua ou edite a recorrência.";

    private static string UsuarioId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;

    private static IResult FusoInvalido() =>
        Results.Problem($"Fuso horário inválido no cabeçalho {RelogioDoUsuario.Cabecalho}.", statusCode: 400);

    private static IResult Erro(ErroDespesa erro) => erro switch
    {
        ErroDespesa.NaoEncontrada => Results.Problem("Despesa não encontrada.", statusCode: 404),
        ErroDespesa.OcorrenciaDeRecorrencia => Results.Problem(OcorrenciaDeRecorrencia, statusCode: 409),
        _ => Results.Problem(Mensagem(erro), statusCode: 400),
    };

    private static string Mensagem(ErroDespesa erro) => erro switch
    {
        ErroDespesa.DescricaoVazia => "Informe a descrição da despesa.",
        ErroDespesa.DescricaoLonga => $"A descrição deve ter no máximo {Despesa.TamanhoMaximoDescricao} caracteres.",
        ErroDespesa.CategoriaObrigatoria => "Informe a categoria da despesa.",
        ErroDespesa.CategoriaInvalida => "Categoria inválida: escolha uma categoria de despesa.",
        ErroDespesa.ValorObrigatorio => "Informe o valor da despesa.",
        ErroDespesa.ValorNaoPositivo => "O valor deve ser maior que zero.",
        ErroDespesa.ValorComMaisDeDuasCasas => "O valor deve ter no máximo 2 casas decimais.",
        ErroDespesa.ValorAcimaDoMaximo => "O valor está acima do máximo permitido (R$ 999.999.999.999,99).",
        ErroDespesa.VencimentoObrigatorio => "Informe o vencimento da despesa.",
        ErroDespesa.DataPagamentoFutura => "A data do pagamento não pode ser futura.",
        _ => "Não foi possível salvar a despesa.",
    };
}
