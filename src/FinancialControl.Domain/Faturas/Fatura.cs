using FinancialControl.Domain.Cartoes;
using FinancialControl.Domain.Compras;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Domain.Faturas;

/// <summary>Situação de uma fatura vista num dia ("hoje", na data local do usuário).</summary>
public enum SituacaoFatura
{
    /// <summary>Antes do dia do fechamento: ainda recebe compras.</summary>
    Aberta,

    /// <summary>Do dia do fechamento até o vencimento (inclusive), sem pagamento e com valor a pagar.</summary>
    Fechada,

    /// <summary>Depois do vencimento, sem pagamento e com valor a pagar.</summary>
    Atrasada,

    /// <summary>Tem pagamento registrado ou foi quitada por crédito de estorno.</summary>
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

    /// <summary>Fatura quitada por crédito de estorno (valor líquido 0,00): não há o que pagar.</summary>
    SemValorAPagar,
}

/// <summary>Uma parcela dentro de uma fatura, com a compra a que pertence.</summary>
public sealed record ParcelaDaFatura(Compra Compra, Parcela Parcela);

/// <summary>
/// Fatura de um cartão num mês: o conjunto das parcelas do cartão que vencem nesse mês (mês da fatura = mês do
/// vencimento). Não é gravada: é calculada a partir das parcelas. Só o pagamento é gravado
/// (<see cref="PagamentoFatura"/>). Fatura sem parcelas não existe.
/// O valor da fatura é o LÍQUIDO (<see cref="Valor"/>): a soma das parcelas (<see cref="ValorBruto"/>) menos os
/// créditos de estorno abatidos (<see cref="CreditosAplicados"/>, calculados por <see cref="AplicacaoDeCreditos"/>),
/// nunca negativo. É o valor que todo o resto usa (lista, saldo, vencimentos, planejamento) e o gravado ao pagar.
/// </summary>
/// <remarks>
/// O fechamento é calculado com os dias ATUAIS do cartão (<see cref="DatasDe"/>). Mudar o dia de fechamento
/// não move compras já lançadas, mas muda a data de fechamento (e, portanto, a situação Aberta/Fechada) das
/// faturas já existentes. É uma limitação conhecida e aceita (ver CLAUDE.md).
/// </remarks>
public sealed class Fatura
{
    private Fatura(Cartao cartao, MesDeReferencia mes, IReadOnlyList<ParcelaDaFatura> parcelas,
        PagamentoFatura? pagamento, IReadOnlyList<CreditoAplicado> creditos)
    {
        Cartao = cartao;
        Mes = mes;
        Parcelas = parcelas;
        Pagamento = pagamento;
        CreditosAplicados = creditos;
        Fechamento = DatasDe(cartao, mes).Fechamento;
        // O vencimento é o gravado nas parcelas. Normalmente todas vencem no mesmo dia; se o dia de vencimento
        // do cartão mudou entre uma compra e outra, vale o vencimento mais tarde do mês.
        Vencimento = parcelas.Max(p => p.Parcela.Vencimento);
        ValorBruto = Arredondar(parcelas.Sum(p => p.Parcela.Valor));
        CreditoAplicado = Arredondar(creditos.Sum(c => c.Valor));
        if (CreditoAplicado > ValorBruto)
            throw new ArgumentException("O crédito aplicado não pode passar do valor da fatura.", nameof(creditos));
        Valor = ValorBruto - CreditoAplicado;
    }

    public Cartao Cartao { get; }

    /// <summary>Mês da fatura: o do vencimento.</summary>
    public MesDeReferencia Mes { get; }

    public DateOnly Fechamento { get; }

    public DateOnly Vencimento { get; }

    /// <summary>Soma das parcelas da fatura, antes dos créditos de estorno.</summary>
    public decimal ValorBruto { get; }

    /// <summary>Soma dos créditos de estorno abatidos desta fatura.</summary>
    public decimal CreditoAplicado { get; }

    /// <summary>Valor líquido: <see cref="ValorBruto"/> − <see cref="CreditoAplicado"/>, nunca negativo.</summary>
    public decimal Valor { get; }

    /// <summary>Créditos de estorno abatidos, na ordem em que foram aplicados.</summary>
    public IReadOnlyList<CreditoAplicado> CreditosAplicados { get; }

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
    /// <param name="creditos">Créditos de estorno abatidos desta fatura (ver <see cref="AplicacaoDeCreditos"/>).</param>
    public static Fatura? Montar(Cartao cartao, MesDeReferencia mes, IEnumerable<Compra> compras,
        PagamentoFatura? pagamento, IReadOnlyList<CreditoAplicado>? creditos = null)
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
        return new Fatura(cartao, mes, parcelas, pagamento, creditos ?? []);
    }

    /// <summary>A fatura bruta (sem créditos), para o cálculo dos abatimentos.</summary>
    public FaturaBruta ParaCredito() => new(Mes, Vencimento, ValorBruto,
        Pagamento is { } p ? Math.Max(0m, ValorBruto - p.ValorPago) : null);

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
    /// Fatura já fechada (ou vencida), sem pagamento, com os créditos de estorno cobrindo todo o valor bruto (líquido
    /// 0,00 e bruto maior que zero): é considerada Paga, sem registro de pagamento. Fatura Aberta com líquido 0,00
    /// continua Aberta (ainda recebe compras).
    /// </summary>
    public bool QuitadaPorCreditoEm(DateOnly hoje) => !Paga && hoje >= Fechamento && Valor == 0m && ValorBruto > 0m;

    /// <summary>
    /// Situação em <paramref name="hoje"/>: Paga se tem pagamento ou está quitada por crédito
    /// (<see cref="QuitadaPorCreditoEm"/>); senão Aberta antes do dia do fechamento, Fechada do dia do fechamento até o
    /// vencimento e Atrasada depois do vencimento (Fechada e Atrasada sempre têm valor líquido maior que zero). A
    /// compra feita no dia do fechamento já vai para a fatura seguinte, por isso a fatura fica Fechada no próprio dia
    /// do fechamento.
    /// </summary>
    public SituacaoFatura SituacaoEm(DateOnly hoje)
    {
        if (Paga || QuitadaPorCreditoEm(hoje)) return SituacaoFatura.Paga;
        if (hoje < Fechamento) return SituacaoFatura.Aberta;
        return hoje <= Vencimento ? SituacaoFatura.Fechada : SituacaoFatura.Atrasada;
    }

    /// <summary>
    /// Parcelas bloqueadas como as de fatura paga: a fatura tem pagamento ou está quitada por crédito. Pagar trava as
    /// parcelas gravando <see cref="Parcela.Travada"/>; a quitação por crédito não grava nada e é vista aqui.
    /// </summary>
    public bool BloqueiaParcelasEm(DateOnly hoje) => Paga || QuitadaPorCreditoEm(hoje);

    /// <summary>Só faturas Fechadas ou Atrasadas podem ser pagas.</summary>
    public bool PodePagar(DateOnly hoje) => SituacaoEm(hoje) is SituacaoFatura.Fechada or SituacaoFatura.Atrasada;

    /// <summary>
    /// Verifica se a fatura pode ser paga em <paramref name="dataPagamento"/>. Nulo se pode.
    /// A data não pode ser futura; a fatura precisa estar Fechada ou Atrasada (quitada por crédito não tem o que pagar).
    /// </summary>
    public ErroPagamentoFatura? ValidarPagamento(DateOnly dataPagamento, DateOnly hoje)
    {
        if (dataPagamento > hoje) return ErroPagamentoFatura.DataFutura;
        if (QuitadaPorCreditoEm(hoje)) return ErroPagamentoFatura.SemValorAPagar;
        return SituacaoEm(hoje) switch
        {
            SituacaoFatura.Paga => ErroPagamentoFatura.JaPaga,
            SituacaoFatura.Aberta => ErroPagamentoFatura.FaturaAberta,
            _ => null,
        };
    }

    /// <summary>
    /// Paga a fatura pelo valor LÍQUIDO (não há pagamento parcial nesta fase): trava todas as parcelas e devolve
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

    private static decimal Arredondar(decimal valor) => decimal.Round(valor, 2, MidpointRounding.AwayFromZero);
}
