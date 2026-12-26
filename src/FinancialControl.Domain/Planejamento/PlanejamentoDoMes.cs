using FinancialControl.Domain.Cartoes;
using FinancialControl.Domain.Compras;
using FinancialControl.Domain.Despesas;
using FinancialControl.Domain.Faturas;
using FinancialControl.Domain.Receitas;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Domain.Planejamento;

/// <summary>
/// Lançamentos de um usuário num mês, já lidos do banco. Lançamentos de outro usuário ou de fora do mês são
/// ignorados. É a fonte única do resumo (pelo <see cref="SaldoDoMes"/>, o mesmo do /saldo) e dos detalhes do
/// planejamento (vencimentos, categorias, fixo × variável).
/// </summary>
public sealed class LancamentosDoMes
{
    public LancamentosDoMes(string usuarioId, MesDeReferencia mes, DateOnly hoje, IEnumerable<Receita> receitas,
        IEnumerable<Despesa> despesas, IEnumerable<Compra> compras, IEnumerable<PagamentoFatura> pagamentosDeFatura)
    {
        UsuarioId = usuarioId;
        Mes = mes;
        Hoje = hoje;
        Receitas = receitas.Where(r => r.PertenceA(usuarioId)).ToList();
        Despesas = despesas.Where(d => d.PertenceA(usuarioId) && mes.Contem(d.Vencimento)).ToList();
        Compras = compras.Where(c => c.PertenceA(usuarioId) && c.Parcelas.Any(p => mes.Contem(p.Vencimento))).ToList();
        PagamentosDeFatura = pagamentosDeFatura.Where(p => p.PertenceA(usuarioId) && p.Mes == mes).ToList();
        Saldo = SaldoDoMes.Calcular(usuarioId, mes, Receitas, Despesas, Compras, hoje, PagamentosDeFatura);
    }

    public string UsuarioId { get; }
    public MesDeReferencia Mes { get; }
    public DateOnly Hoje { get; }
    public IReadOnlyList<Receita> Receitas { get; }

    /// <summary>Despesas com vencimento no mês.</summary>
    public IReadOnlyList<Despesa> Despesas { get; }

    /// <summary>Compras com alguma parcela vencendo no mês (só essas parcelas entram).</summary>
    public IReadOnlyList<Compra> Compras { get; }

    public IReadOnlyList<PagamentoFatura> PagamentosDeFatura { get; }

    /// <summary>O mesmo saldo que o /saldo devolve para o mês.</summary>
    public SaldoDoMes Saldo { get; }

    /// <summary>Cada parcela que vence no mês, com a compra a que pertence.</summary>
    private IEnumerable<(Compra Compra, Parcela Parcela)> ParcelasDoMes =>
        Compras.SelectMany(c => c.Parcelas.Where(p => Mes.Contem(p.Vencimento)).Select(p => (c, p)));

    /// <summary>Consumo do mês item a item, com a categoria: despesas e parcelas das faturas.</summary>
    public IEnumerable<GastoLancado> Gastos =>
        Despesas.Select(d => new GastoLancado(d.CategoriaId, d.Valor))
            .Concat(ParcelasDoMes.Select(x => new GastoLancado(x.Compra.CategoriaId, x.Parcela.Valor)));

    /// <summary>
    /// Parte fixa do consumo: despesas que vieram de recorrência e parcelas de compras recorrentes nas faturas do
    /// mês (inclusive as desvinculadas porque a recorrência foi excluída).
    /// </summary>
    public decimal Fixo => Percentual.Arredondar(
        Despesas.Where(d => d.VeioDeRecorrencia).Sum(d => d.Valor)
        + ParcelasDoMes.Where(x => x.Compra.VeioDeRecorrencia).Sum(x => x.Parcela.Valor));

    /// <summary>Faturas do mês, uma por cartão com parcelas no mês, com o pagamento quando houver.</summary>
    public IReadOnlyList<Fatura> Faturas(IEnumerable<Cartao> cartoes) =>
        cartoes.Where(c => c.PertenceA(UsuarioId))
            .Select(c => Fatura.Montar(c, Mes, Compras, PagamentosDeFatura.FirstOrDefault(p => p.CartaoId == c.Id)))
            .OfType<Fatura>()
            .ToList();
}

/// <summary>O painel do mês: comprometimento da renda, vencimentos, comparação, categorias e fixo × variável.</summary>
public sealed record PlanejamentoDoMes(
    ResumoDoMes Resumo,
    ComprometimentoDaRenda Comprometimento,
    VencimentosDoMes Vencimentos,
    ComparacaoMensal Comparacao,
    IReadOnlyList<GastoPorCategoria> Categorias,
    FixoVariavel FixoVariavel)
{
    /// <param name="atual">Lançamentos do mês consultado.</param>
    /// <param name="resumo">Resumo do mês consultado (dos mesmos lançamentos).</param>
    /// <param name="resumoAnterior">Resumo do mês imediatamente anterior.</param>
    /// <param name="cartoes">Cartões do usuário (inclusive inativos), para montar as faturas.</param>
    /// <param name="nomesDasCategorias">Nome de cada categoria visível para o usuário.</param>
    public static PlanejamentoDoMes Montar(LancamentosDoMes atual, ResumoDoMes resumo, ResumoDoMes resumoAnterior,
        IEnumerable<Cartao> cartoes, IReadOnlyDictionary<Guid, string> nomesDasCategorias)
    {
        if (resumo.Mes != atual.Mes) throw new ArgumentException("O resumo é de outro mês.", nameof(resumo));
        return new PlanejamentoDoMes(
            resumo,
            ComprometimentoDaRenda.De(resumo),
            VencimentosDoMes.Montar(atual.Mes, atual.Despesas, atual.Faturas(cartoes), atual.Hoje),
            ComparacaoMensal.Comparar(resumo, resumoAnterior),
            GastosPorCategoria.Calcular(atual.Gastos, nomesDasCategorias),
            FixoVariavel.Calcular(atual.Fixo, resumo.Consumo));
    }
}
