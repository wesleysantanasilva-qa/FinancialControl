using System.Security.Claims;
using FinancialControl.Application.Recorrencias;
using FinancialControl.Domain.Recorrencias;

namespace FinancialControl.Web;

/// <param name="Tipo">"Despesa", "CompraCartao" ou "Receita".</param>
/// <param name="RegraDoDia">"DiaFixo" ou "UltimoDiaUtil".</param>
/// <param name="DiaDoMes">Dia do mês no dia fixo; nulo no último dia útil.</param>
/// <param name="MesDeReferencia">"MesmoMes" ou "MesSeguinte" na receita fixa; nulo nos outros tipos.</param>
/// <param name="CartaoId">Cartão das compras recorrentes; nulo nos outros tipos.</param>
/// <param name="ProximaOcorrencia">
/// A ocorrência gravada de menor data de hoje em diante; sem nenhuma gravada, a primeira pela regra (ex.: início além
/// da janela). Nulo se não há mais.
/// </param>
/// <param name="ProximaFaturaVencimento">
/// Só na compra recorrente: vencimento da fatura da próxima ocorrência gravada (com um eventual ajuste manual) ou,
/// sem nenhuma gravada, calculado pela regra de fatura do cartão. Nulo nos outros tipos ou sem próxima ocorrência.
/// </param>
public record RecorrenciaDto(Guid Id, TipoRecorrencia Tipo, string Descricao, Guid CategoriaId, decimal Valor,
    RegraDoDia RegraDoDia, int? DiaDoMes, ReferenciaDaReceita? MesDeReferencia, DateOnly Inicio, DateOnly? Fim,
    Guid? CartaoId, DateOnly? ProximaOcorrencia, DateOnly? ProximaFaturaVencimento = null)
{
    public static RecorrenciaDto De(Recorrencia r, DateOnly? proxima, DateOnly? proximaFatura = null) => new(r.Id,
        r.Tipo, r.Descricao, r.CategoriaId, r.Valor, r.RegraDoDia, r.DiaDoMes,
        r.Tipo == TipoRecorrencia.Receita ? r.ReferenciaDaReceita : null, r.Inicio, r.Fim, r.CartaoId, proxima,
        proximaFatura);
}

/// <summary>
/// Resposta de criar e editar: a recorrência e, quando houver, os meses (AAAA-MM) de ocorrências puladas porque
/// cairiam numa fatura já paga, com um aviso em português.
/// </summary>
public record RecorrenciaSalvaDto(Guid Id, TipoRecorrencia Tipo, string Descricao, Guid CategoriaId, decimal Valor,
    RegraDoDia RegraDoDia, int? DiaDoMes, ReferenciaDaReceita? MesDeReferencia, DateOnly Inicio, DateOnly? Fim,
    Guid? CartaoId, DateOnly? ProximaOcorrencia, IReadOnlyList<string> MesesPulados, string? Aviso,
    DateOnly? ProximaFaturaVencimento = null)
{
    public static RecorrenciaSalvaDto De(ResultadoRecorrencia resultado, (DateOnly? Data, DateOnly? Fatura) proxima)
    {
        var r = RecorrenciaDto.De(resultado.Recorrencia!, proxima.Data, proxima.Fatura);
        var pulados = resultado.MesesPulados.Select(m => m.ToString()).ToList();
        var aviso = pulados.Count == 0
            ? null
            : $"Algumas ocorrências não foram geradas porque cairiam numa fatura já paga deste cartão: {string.Join(", ", pulados)}.";
        return new(r.Id, r.Tipo, r.Descricao, r.CategoriaId, r.Valor, r.RegraDoDia, r.DiaDoMes, r.MesDeReferencia,
            r.Inicio, r.Fim, r.CartaoId, r.ProximaOcorrencia, pulados, aviso, r.ProximaFaturaVencimento);
    }
}

/// <summary>
/// Tipo, regra do dia e mês de referência chegam como texto para que um valor inválido gere mensagem em português.
/// Regra do dia nula: dia fixo. Mês de referência nulo: mesmo mês (e só pode vir na receita fixa).
/// </summary>
public record RecorrenciaRequest(string? Tipo, string? Descricao, Guid? CategoriaId, decimal? Valor, int? DiaDoMes,
    DateOnly? Inicio, DateOnly? Fim, Guid? CartaoId, string? RegraDoDia = null, string? MesDeReferencia = null)
{
    public DadosRecorrencia ParaDados() => new(Tipo, Descricao, CategoriaId, Valor, DiaDoMes, Inicio, Fim, CartaoId,
        RegraDoDia, MesDeReferencia);
}

public static class RecorrenciaEndpoints
{
    public static void MapRecorrencias(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup("/recorrencias").RequireAuthorization();

        grupo.MapGet("/", async (HttpContext http, ClaimsPrincipal user, RelogioDoUsuario relogio,
            RecorrenciaService servico, CancellationToken ct) =>
        {
            if (relogio.HojeDe(http) is not { } hoje) return FusoInvalido();
            var usuarioId = UsuarioId(user);
            await servico.GarantirOcorrenciasAsync(usuarioId, hoje, ct);
            var recorrencias = await servico.ListarAsync(usuarioId, ct);
            var proximas = await servico.ProximasOcorrenciasAsync(usuarioId, recorrencias, hoje, ct: ct);
            var faturas = await servico.ProximasFaturasAsync(usuarioId, recorrencias, proximas, hoje, ct: ct);
            return Results.Ok(recorrencias.Select(r =>
                RecorrenciaDto.De(r, proximas[r.Id], faturas.GetValueOrDefault(r.Id))));
        });

        grupo.MapGet("/{id:guid}", async (Guid id, HttpContext http, ClaimsPrincipal user, RelogioDoUsuario relogio,
            RecorrenciaService servico, CancellationToken ct) =>
        {
            if (relogio.HojeDe(http) is not { } hoje) return FusoInvalido();
            if (await servico.ObterAsync(id, UsuarioId(user), ct) is not { } r) return Erro(ErroRecorrencia.NaoEncontrada);
            var (proxima, fatura) = await ProximaAsync(servico, user, r, hoje, ct);
            return Results.Ok(RecorrenciaDto.De(r, proxima, fatura));
        });

        grupo.MapPost("/", async (RecorrenciaRequest req, HttpContext http, ClaimsPrincipal user,
            RelogioDoUsuario relogio, RecorrenciaService servico, CancellationToken ct) =>
        {
            if (relogio.HojeDe(http) is not { } hoje) return FusoInvalido();
            var r = await servico.CriarAsync(UsuarioId(user), req.ParaDados(), hoje, ct);
            return r.Sucesso
                ? Results.Created($"/recorrencias/{r.Recorrencia!.Id}",
                    RecorrenciaSalvaDto.De(r, await ProximaAsync(servico, user, r.Recorrencia, hoje, ct)))
                : Erro(r.Erro!.Value);
        });

        grupo.MapPut("/{id:guid}", async (Guid id, RecorrenciaRequest req, HttpContext http, ClaimsPrincipal user,
            RelogioDoUsuario relogio, RecorrenciaService servico, CancellationToken ct) =>
        {
            if (relogio.HojeDe(http) is not { } hoje) return FusoInvalido();
            var r = await servico.EditarAsync(id, UsuarioId(user), req.ParaDados(), hoje, ct);
            return r.Sucesso
                ? Results.Ok(RecorrenciaSalvaDto.De(r, await ProximaAsync(servico, user, r.Recorrencia!, hoje, ct)))
                : Erro(r.Erro!.Value);
        });

        grupo.MapDelete("/{id:guid}", async (Guid id, HttpContext http, ClaimsPrincipal user, RelogioDoUsuario relogio,
            RecorrenciaService servico, CancellationToken ct) =>
        {
            if (relogio.HojeDe(http) is not { } hoje) return FusoInvalido();
            var r = await servico.ExcluirAsync(id, UsuarioId(user), hoje, ct);
            return r.Sucesso ? Results.NoContent() : Erro(r.Erro!.Value);
        });
    }

    /// <summary>
    /// Garante as ocorrências das recorrências do usuário antes de uma consulta (listas, saldo, faturas).
    /// Sem fuso válido não garante nada: a própria consulta decide como responder.
    /// </summary>
    public static async Task GarantirOcorrenciasAsync(HttpContext http, ClaimsPrincipal user, RelogioDoUsuario relogio,
        CancellationToken ct)
    {
        if (relogio.HojeDe(http) is not { } hoje) return;
        var servico = http.RequestServices.GetRequiredService<RecorrenciaService>();
        await servico.GarantirOcorrenciasAsync(UsuarioId(user), hoje, ct);
    }

    /// <summary>
    /// Próxima ocorrência de uma recorrência (a gravada de hoje em diante ou, sem ela, pela regra) e, na compra
    /// recorrente, o vencimento da fatura dela.
    /// </summary>
    private static async Task<(DateOnly? Data, DateOnly? Fatura)> ProximaAsync(RecorrenciaService servico,
        ClaimsPrincipal user, Recorrencia recorrencia, DateOnly hoje, CancellationToken ct)
    {
        var usuarioId = UsuarioId(user);
        var proximas = await servico.ProximasOcorrenciasAsync(usuarioId, [recorrencia], hoje, recorrencia.Id, ct);
        var faturas = await servico.ProximasFaturasAsync(usuarioId, [recorrencia], proximas, hoje, recorrencia.Id, ct);
        return (proximas[recorrencia.Id], faturas.GetValueOrDefault(recorrencia.Id));
    }

    private static string UsuarioId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;

    private static IResult FusoInvalido() =>
        Results.Problem($"Fuso horário inválido no cabeçalho {RelogioDoUsuario.Cabecalho}.", statusCode: 400);

    private static IResult Erro(ErroRecorrencia erro) => erro switch
    {
        ErroRecorrencia.NaoEncontrada => Results.Problem("Recorrência não encontrada.", statusCode: 404),
        ErroRecorrencia.Conflito => Results.Problem(
            "As ocorrências desta recorrência foram alteradas ao mesmo tempo por outra operação. Tente de novo.",
            statusCode: 409),
        _ => Results.Problem(Mensagem(erro), statusCode: 400),
    };

    private static string Mensagem(ErroRecorrencia erro) => erro switch
    {
        ErroRecorrencia.TipoObrigatorio => "Informe o tipo da recorrência: Despesa, CompraCartao ou Receita.",
        ErroRecorrencia.TipoInvalido => "Tipo inválido. Use Despesa, CompraCartao ou Receita.",
        ErroRecorrencia.TipoNaoPodeMudar => "O tipo da recorrência não pode ser alterado.",
        ErroRecorrencia.DescricaoVazia => "Informe a descrição da recorrência.",
        ErroRecorrencia.DescricaoLonga =>
            $"A descrição deve ter no máximo {Recorrencia.TamanhoMaximoDescricao} caracteres.",
        ErroRecorrencia.CategoriaObrigatoria => "Informe a categoria da recorrência.",
        ErroRecorrencia.CategoriaInvalida => "Categoria inválida: escolha uma categoria de despesa.",
        ErroRecorrencia.CategoriaDeReceitaInvalida => "Categoria inválida: escolha uma categoria de receita.",
        ErroRecorrencia.RegraDoDiaInvalida => "Regra do dia inválida. Use DiaFixo ou UltimoDiaUtil.",
        ErroRecorrencia.DiaNaoSeAplica => "Com \"Último dia útil\", não informe o dia do mês.",
        ErroRecorrencia.MesDeReferenciaInvalido => "Mês de referência inválido. Use MesmoMes ou MesSeguinte.",
        ErroRecorrencia.MesDeReferenciaSoParaReceita => "O mês de referência só vale para receita fixa.",
        ErroRecorrencia.ValorObrigatorio => "Informe o valor da recorrência.",
        ErroRecorrencia.ValorNaoPositivo => "O valor deve ser maior que zero.",
        ErroRecorrencia.ValorComMaisDeDuasCasas => "O valor deve ter no máximo 2 casas decimais.",
        ErroRecorrencia.ValorAcimaDoMaximo => "O valor está acima do máximo permitido (R$ 999.999.999.999,99).",
        ErroRecorrencia.DiaObrigatorio => "Informe o dia do mês.",
        ErroRecorrencia.DiaInvalido => "O dia do mês vai de 1 a 31.",
        ErroRecorrencia.InicioObrigatorio => "Informe a data de início.",
        ErroRecorrencia.InicioAnteriorAoMesAtual => "A data de início não pode ser anterior ao mês atual.",
        ErroRecorrencia.InicioNaoPodeMudar => "A data de início da recorrência não pode ser alterada.",
        ErroRecorrencia.FimAntesDoInicio => "A data de fim não pode ser anterior à data de início.",
        ErroRecorrencia.CartaoObrigatorio => "Informe o cartão da compra recorrente.",
        ErroRecorrencia.CartaoInvalido => "Cartão inválido: escolha um dos seus cartões.",
        ErroRecorrencia.CartaoInativo => "Este cartão está inativo e não aceita novas compras.",
        _ => "Não foi possível salvar a recorrência.",
    };
}
