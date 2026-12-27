namespace FinancialControl.Domain.Planejamento;

/// <summary>Um valor do consumo do mês com a categoria (de despesa) a que pertence.</summary>
public sealed record GastoLancado(Guid CategoriaId, decimal Valor);

/// <param name="CategoriaId">Nulo em "Outras categorias".</param>
public sealed record GastoPorCategoria(Guid? CategoriaId, string Nome, decimal Valor, decimal Percentual);

/// <summary>
/// Consumo do mês somado por categoria. Despesas entram pela própria categoria; faturas, pela categoria de cada
/// compra/parcela (nunca como uma categoria "Fatura"). A soma dos valores é sempre o consumo BRUTO (antes dos estornos, que o painel mostra à parte).
/// </summary>
public static class GastosPorCategoria
{
    /// <summary>Com até este número de categorias, todas aparecem.</summary>
    public const int MaximoSemAgrupar = 7;

    /// <summary>Com mais de <see cref="MaximoSemAgrupar"/>, aparecem as maiores e o resto vai para "Outras categorias".</summary>
    public const int MaioresAoAgrupar = 6;

    public const string NomeOutras = "Outras categorias";

    /// <summary>Nome de uma categoria que não está entre as visíveis do usuário (não deveria acontecer).</summary>
    public const string NomeDesconhecida = "Sem categoria";

    /// <summary>
    /// Ordem: valor decrescente; empate por nome crescente. Categoria sem valor não aparece. Percentual = valor ÷
    /// consumo bruto × 100 (em "Outras categorias", sobre a soma dos valores agrupados). Consumo zero: lista vazia.
    /// </summary>
    public static IReadOnlyList<GastoPorCategoria> Calcular(IEnumerable<GastoLancado> gastos,
        IReadOnlyDictionary<Guid, string> nomes)
    {
        var porCategoria = gastos
            .GroupBy(g => g.CategoriaId)
            .Select(g => (Id: g.Key, Nome: nomes.GetValueOrDefault(g.Key) ?? NomeDesconhecida,
                Valor: Percentual.Arredondar(g.Sum(x => x.Valor))))
            .Where(c => c.Valor != 0m)
            .OrderByDescending(c => c.Valor).ThenBy(c => c.Nome, VencimentosDoMes.Nomes).ThenBy(c => c.Id)
            .ToList();
        var total = porCategoria.Sum(c => c.Valor);
        if (total == 0m) return [];

        GastoPorCategoria Item(Guid? id, string nome, decimal valor) =>
            new(id, nome, valor, Percentual.De(valor, total)!.Value);

        if (porCategoria.Count <= MaximoSemAgrupar)
            return porCategoria.Select(c => Item(c.Id, c.Nome, c.Valor)).ToList();

        var lista = porCategoria.Take(MaioresAoAgrupar).Select(c => Item(c.Id, c.Nome, c.Valor)).ToList();
        lista.Add(Item(null, NomeOutras, porCategoria.Skip(MaioresAoAgrupar).Sum(c => c.Valor)));
        return lista;
    }
}
