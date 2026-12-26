using System.Security.Claims;
using FinancialControl.Application.Saldos;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Web;

/// <summary>Saldo do mês com os totais que o compõem, para a tela mostrar de onde o número vem.</summary>
public record SaldoDto(
    string Mes,
    decimal ReceitasPrevistas,
    decimal ReceitasRecebidas,
    decimal TotalReceitas,
    decimal DespesasPendentes,
    decimal DespesasAtrasadas,
    decimal DespesasPagas,
    decimal TotalDespesas,
    decimal FaturasCartao,
    decimal FaturasPagas,
    decimal SaldoProjetado,
    decimal SaldoRealizado)
{
    public static SaldoDto De(SaldoDoMes s) => new(s.Mes.ToString(), s.ReceitasPrevistas, s.ReceitasRecebidas,
        s.TotalReceitas, s.DespesasPendentes, s.DespesasAtrasadas, s.DespesasPagas, s.TotalDespesas, s.FaturasCartao,
        s.FaturasPagas,
        s.SaldoProjetado, s.SaldoRealizado);
}

public static class SaldoEndpoints
{
    public static void MapSaldo(this IEndpointRouteBuilder app)
    {
        // ?mes=AAAA-MM; sem o parâmetro (ou vazio), usa o mês atual no fuso do usuário.
        app.MapGet("/saldo", async (string? mes, HttpContext http, ClaimsPrincipal user, RelogioDoUsuario relogio,
            SaldoService servico, CancellationToken ct) =>
        {
            if (relogio.HojeDe(http) is not { } hoje)
                return Results.Problem($"Fuso horário inválido no cabeçalho {RelogioDoUsuario.Cabecalho}.",
                    statusCode: 400);

            MesDeReferencia referencia;
            if (string.IsNullOrWhiteSpace(mes)) referencia = MesDeReferencia.De(hoje);
            else if (!MesDeReferencia.TentarLer(mes, out referencia))
                return Results.Problem("Mês inválido. Use o formato AAAA-MM.", statusCode: 400);

            await RecorrenciaEndpoints.GarantirOcorrenciasAsync(http, user, relogio, ct);
            var usuarioId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            return Results.Ok(SaldoDto.De(await servico.CalcularAsync(usuarioId, referencia, hoje, ct)));
        }).RequireAuthorization();
    }
}
