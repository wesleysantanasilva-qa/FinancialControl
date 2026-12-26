using FinancialControl.Domain.Cartoes;
using FinancialControl.Domain.Compras;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Domain.Faturas;

/// <summary>Situação de uma fatura vista num dia ("hoje", na data local do usuário).</summary>
public enum SituacaoFatura
{
    /// <summary>Antes do dia do fechamento: ainda recebe compras.</summary>
    Aberta,

    /// <summary>Do dia do fechamento até o vencimento (inclusive), sem pagamento.</summary>
    Fechada,

    /// <summary>Depois do vencimento, sem pagamento.</summary>
    Atrasada,

    /// <summary>Tem pagamento registrado.</summary>
    Paga,
}

/// <summary>Por que pagar ou desfazer o pagamento de uma fatura foi recusado.</summary>
public enum ErroPagamentoFatura
{
    /// <summary>Fatura aberta ainda recebe compras: travá-la impediria novas compras nela.</summary>
    FaturaAberta,
    JaPaga,
    DataFutura,
    NaoPaga,
}

/// <summary>Uma parcela dentro de uma fatura, com a compra a que pertence.</summary>
public sealed record ParcelaDaFatura(Compra Compra, Parcela Parcela);

/// <summary>
/// Fatura de um cartão num mês: o conjunto das parcelas do cartão que vencem nesse mês (mês da fatura = mês do
/// vencimento). Não é gravada: é calculada a partir das parcelas. Só o pagamento é gravado
/// (<see cref="PagamentoFatura"/>). Fatura sem parcelas não existe.
/// </summary>
/// <remarks>
/// O fechamento é calculado com os dias ATUAIS do cartão (<see cref="DatasDe"/>). Mudar o dia de fechamento
/// não move compras já lançadas, mas muda a data de fechamento (e, portanto, a situação Aberta/Fechada) das
/// faturas já existentes. É uma limitação conhecida e aceita (ver CLAUDE.md).
/// </remarks>
public sealed class Fatura
{
    private Fatura(Cartao cartao, MesDeReferencia mes, IReadOnlyList<ParcelaDaFatura> parcelas,
        PagamentoFatura? pagamento)
    {
        Cartao = cartao;
        Mes = mes;
        Parcelas = parcelas;
        Pagamento = pagamento;
        Fechamento = DatasDe(cartao, mes).Fechamento;
        // O vencimento é o gravado nas parcelas. Normalmente todas vencem no mesmo dia; se o dia de vencimento
        // do cartão mudou entre uma compra e outra, vale o vencimento mais tarde do mês.
        Vencimento = parcelas.Max(p => p.Parcela.Vencimento);
        Valor = decimal.Round(parcelas.Sum(p => p.Parcela.Valor), 2, MidpointRounding.AwayFromZero);
    }

    public Cartao Cartao { get; }

    /// <summary>Mês da fatura: o do vencimento.</summary>
    public MesDeReferencia Mes { get; }

    public DateOnly Fechamento { get; }

    public DateOnly Vencimento { get; }

    /// <summary>Soma das parcelas da fatura.</summary>
    public decimal Valor { get; }

    /// <summary>Parcelas da fatura, em ordem de data da compra, descrição e número.</summary>
    public IReadOnlyList<ParcelaDaFatura> Parcelas { get; }

    /// <summary>Pagamento registrado; nulo se a fatura não foi paga.</summary>
    public PagamentoFatura? Pagamento { get; }

    public bool Paga => Pagamento is not null;

    /// <summary>
    /// Monta a fatura do <paramref name="cartao"/> no <paramref name="mes"/> com as parcelas das
    /// <paramref name="compras"/> que vencem nesse mês. Nulo se nenhuma parcela vence no mês.
    /// Compras de outro cartão ou de outro usuário são ignoradas.
    /// </summary>
    public static Fatura? Montar(Cartao cartao, MesDeReferencia mes, IEnumerable<Compra> compras,
        PagamentoFatura? pagamento)
    {
        var parcelas = compras
            .Where(c => c.CartaoId == cartao.Id && c.PertenceA(cartao.UsuarioId))
            .SelectMany(c => c.Parcelas.Where(p => p.MesFatura == mes).Select(p => new ParcelaDaFatura(c, p)))
            .OrderBy(p => p.Compra.DataCompra).ThenBy(p => p.Compra.Descricao).ThenBy(p => p.Compra.Id)
            .ThenBy(p => p.Parcela.Numero)
            .ToList();
        if (parcelas.Count == 0) return null;
        if (pagamento is not null && (pagamento.CartaoId != cartao.Id || pagamento.Mes != mes))
            throw new ArgumentException("O pagamento é de outra fatura.", nameof(pagamento));
        return new Fatura(cartao, mes, parcelas, pagamento);
    }

    /// <summary>
    /// Fechamento e vencimento da fatura do <paramref name="cartao"/> no <paramref name="mes"/>, pelos dias atuais
    /// do cartão. O vencimento é o dia de vencimento no mês. Se o dia de vencimento for maior que o de fechamento,
    /// o fechamento cai no mesmo mês; se for menor ou igual, no mês anterior. Dia que não existe no mês vira o
    /// último dia do mês (<see cref="Cartao.DiaNoMes"/>).
    /// </summary>
    public static DatasDoCartao DatasDe(Cartao cartao, MesDeReferencia mes)
    {
        var mesDoFechamento = cartao.DiaVencimento > cartao.DiaFechamento ? mes : mes.SomarMeses(-1);
        return new DatasDoCartao(Cartao.DiaNoMes(cartao.DiaFechamento, mesDoFechamento),
            Cartao.DiaNoMes(cartao.DiaVencimento, mes));
    }

    /// <summary>
    /// Situação em <paramref name="hoje"/>: Paga se tem pagamento; senão Aberta antes do dia do fechamento,
    /// Fechada do dia do fechamento até o vencimento e Atrasada depois do vencimento. A compra feita no dia do
    /// fechamento já vai para a fatura seguinte, por isso a fatura fica Fechada no próprio dia do fechamento.
    /// </summary>
    public SituacaoFatura SituacaoEm(DateOnly hoje)
    {
        if (Paga) return SituacaoFatura.Paga;
        if (hoje < Fechamento) return SituacaoFatura.Aberta;
        return hoje <= Vencimento ? SituacaoFatura.Fechada : SituacaoFatura.Atrasada;
    }

    /// <summary>Só faturas Fechadas ou Atrasadas podem ser pagas.</summary>
    public bool PodePagar(DateOnly hoje) => SituacaoEm(hoje) is SituacaoFatura.Fechada or SituacaoFatura.Atrasada;

    /// <summary>
    /// Verifica se a fatura pode ser paga em <paramref name="dataPagamento"/>. Nulo se pode.
    /// A data não pode ser futura; a fatura precisa estar Fechada ou Atrasada.
    /// </summary>
    public ErroPagamentoFatura? ValidarPagamento(DateOnly dataPagamento, DateOnly hoje)
    {
        if (dataPagamento > hoje) return ErroPagamentoFatura.DataFutura;
        return SituacaoEm(hoje) switch
        {
            SituacaoFatura.Paga => ErroPagamentoFatura.JaPaga,
            SituacaoFatura.Aberta => ErroPagamentoFatura.FaturaAberta,
            _ => null,
        };
    }

    /// <summary>
    /// Paga a fatura pelo valor total (não há pagamento parcial nesta fase): trava todas as parcelas e devolve
    /// o pagamento a gravar.
    /// </summary>
    /// <exception cref="InvalidOperationException">Se <see cref="ValidarPagamento"/> recusaria.</exception>
    public PagamentoFatura Pagar(DateOnly dataPagamento, DateOnly hoje)
    {
        if (ValidarPagamento(dataPagamento, hoje) is { } erro)
            throw new InvalidOperationException($"A fatura não pode ser paga: {erro}.");
        foreach (var p in Parcelas) p.Parcela.Travar();
        return PagamentoFatura.Criar(Cartao, Mes, dataPagamento, Valor);
    }

    /// <summary>Desfaz o pagamento: destrava as parcelas. O pagamento devolvido deve ser apagado.</summary>
    /// <exception cref="InvalidOperationException">Se a fatura não está paga.</exception>
    public PagamentoFatura DesfazerPagamento()
    {
        if (Pagamento is not { } pagamento) throw new InvalidOperationException("A fatura não está paga.");
        foreach (var p in Parcelas) p.Parcela.Destravar();
        return pagamento;
    }
}
