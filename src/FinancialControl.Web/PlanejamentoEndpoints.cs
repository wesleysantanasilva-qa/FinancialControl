using System.Security.Claims;
using FinancialControl.Application.Planejamento;
using FinancialControl.Domain.Planejamento;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Web;

public record ConsumoDto(decimal Despesas, decimal Faturas, decimal Total);

/// <param name="Percentual">Aportes ÷ total de receitas × 100; nulo sem receita.</param>
public record InvestimentosDto(decimal Aportes, decimal? Percentual);

/// <param name="CartaoId">Só na fatura.</param>
/// <param name="CartaoNome">Só na fatura.</param>
public record VencimentoDto(TipoVencimento Tipo, string Descricao, DateOnly Vencimento, decimal Valor,
    StatusVencimento Status, Guid? CartaoId, string? CartaoNome);

public record VencimentosDto(decimal TotalAPagar, IReadOnlyList<VencimentoDto> Itens);

/// <param name="VariacaoPercentual">Diferença ÷ |anterior| × 100; nulo com anterior zero (sem base de comparação).</param>
public record VariacaoDto(decimal Atual, decimal Anterior, decimal Diferenca, decimal? VariacaoPercentual)
{
    public static VariacaoDto De(Variacao v) => new(v.Atual, v.Anterior, v.Diferenca, v.VariacaoPercentual);
}

public record ComparacaoDto(string MesAnterior, VariacaoDto Receitas, VariacaoDto Consumo, VariacaoDto SaldoProjetado);

/// <param name="CategoriaId">Nulo em "Outras categorias".</param>
public record CategoriaDoMesDto(Guid? CategoriaId, string Nome, decimal Valor, decimal Percentual);

/// <param name="Itens">Sobre o consumo BRUTO (antes dos estornos): somam <paramref name="TotalBruto"/>.</param>
/// <param name="TotalBruto">Consumo antes dos estornos. TotalBruto − Estornos = consumo.total.</param>
/// <param name="Estornos">Créditos de estorno abatidos das faturas que vencem no mês.</param>
public record CategoriasDoMesDto(IReadOnlyList<CategoriaDoMesDto> Itens, decimal TotalBruto, decimal Estornos);

/// <param name="Percentual">Sobre o consumo bruto (antes dos estornos); nulo com consumo zero.</param>
public record ParteDoConsumoDto(decimal Valor, decimal? Percentual);

public record FixoVariavelDto(ParteDoConsumoDto Fixo, ParteDoConsumoDto Variavel);

/// <summary>Painel do mês (US12). Percentuais em decimal com 2 casas.</summary>
/// <param name="PercentualConsumo">Consumo ÷ total de receitas × 100; nulo sem receita.</param>
/// <param name="Nivel">"Normal", "Atencao" ou "Acima"; nulo sem receita.</param>
public record PlanejamentoDto(
    string Mes,
    decimal TotalReceitas,
    ConsumoDto Consumo,
    decimal? PercentualConsumo,
    NivelComprometimento? Nivel,
    bool SemReceita,
    InvestimentosDto Investimentos,
    decimal SaldoProjetado,
    VencimentosDto Vencimentos,
    ComparacaoDto Comparacao,
    CategoriasDoMesDto Categorias,
    FixoVariavelDto FixoVariavel)
{
    public static PlanejamentoDto De(PlanejamentoDoMes p)
    {
        var r = p.Resumo;
        var c = p.Comprometimento;
        return new PlanejamentoDto(
            r.Mes.ToString(),
            r.TotalReceitas,
            new ConsumoDto(r.ConsumoDespesas, r.ConsumoFaturas, r.Consumo),
            c.PercentualConsumo,
            c.Nivel,
            c.SemReceita,
            new InvestimentosDto(c.Aportes, c.PercentualInvestimentos),
            r.SaldoProjetado,
            new VencimentosDto(p.Vencimentos.TotalAPagar, p.Vencimentos.Itens
                .Select(i => new VencimentoDto(i.Tipo, i.Descricao, i.Vencimento, i.Valor, i.Status, i.CartaoId,
                    i.CartaoNome))
                .ToList()),
            new ComparacaoDto(p.Comparacao.MesAnterior.ToString(), VariacaoDto.De(p.Comparacao.Receitas),
                VariacaoDto.De(p.Comparacao.Consumo), VariacaoDto.De(p.Comparacao.SaldoProjetado)),
            new CategoriasDoMesDto(p.Categorias
                .Select(g => new CategoriaDoMesDto(g.CategoriaId, g.Nome, g.Valor, g.Percentual)).ToList(),
                p.TotalBruto, p.Estornos),
            new FixoVariavelDto(new ParteDoConsumoDto(p.FixoVariavel.Fixo, p.FixoVariavel.PercentualFixo),
                new ParteDoConsumoDto(p.FixoVariavel.Variavel, p.FixoVariavel.PercentualVariavel)));
    }
}

public static class PlanejamentoEndpoints
{
    public static void MapPlanejamento(this IEndpointRouteBuilder app)
    {
        // ?mes=AAAA-MM; sem o parâmetro (ou vazio), usa o mês atual no fuso do usuário.
        app.MapGet("/planejamento", async (string? mes, HttpContext http, ClaimsPrincipal user,
            RelogioDoUsuario relogio, PlanejamentoService servico, CancellationToken ct) =>
        {
            if (relogio.HojeDe(http) is not { } hoje)
                return Results.Problem($"Fuso horário inválido no cabeçalho {RelogioDoUsuario.Cabecalho}.",
                    statusCode: 400);

            MesDeReferencia referencia;
            if (string.IsNullOrWhiteSpace(mes)) referencia = MesDeReferencia.De(hoje);
            // 0001-01 não tem mês anterior para comparar.
            else if (!MesDeReferencia.TentarLer(mes, out referencia) || referencia == new MesDeReferencia(1, 1))
                return Results.Problem("Mês inválido. Use o formato AAAA-MM.", statusCode: 400);

            // Gera (de forma idempotente) as ocorrências que faltam até a janela das recorrências: cobre o mês
            // consultado e o anterior.
            await RecorrenciaEndpoints.GarantirOcorrenciasAsync(http, user, relogio, ct);
            var usuarioId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            return Results.Ok(PlanejamentoDto.De(await servico.CalcularAsync(usuarioId, referencia, hoje, ct)));
        }).RequireAuthorization();
    }
}
