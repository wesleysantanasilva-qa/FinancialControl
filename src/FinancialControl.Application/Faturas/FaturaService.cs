using FinancialControl.Application.Cartoes;
using FinancialControl.Application.Compras;
using FinancialControl.Domain.Faturas;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Application.Faturas;

public interface IPagamentoFaturaRepositorio
{
    /// <summary>Pagamentos de fatura do usuário cujo mês da fatura é <paramref name="mes"/>.</summary>
    Task<List<PagamentoFatura>> ListarDoMesAsync(string usuarioId, MesDeReferencia mes, CancellationToken ct = default);

    /// <summary>Pagamento da fatura do cartão no mês, se houver. O cartão já deve ter sido conferido como do usuário.</summary>
    Task<PagamentoFatura?> ObterAsync(Guid cartaoId, MesDeReferencia mes, CancellationToken ct = default);

    /// <summary>Algum mês de <paramref name="meses"/> tem a fatura do cartão paga?</summary>
    Task<bool> AlgumPagoAsync(Guid cartaoId, IReadOnlyCollection<MesDeReferencia> meses, CancellationToken ct = default);

    /// <summary>Meses das faturas já pagas do cartão.</summary>
    Task<List<MesDeReferencia>> MesesPagosAsync(Guid cartaoId, CancellationToken ct = default);

    /// <summary>Todos os pagamentos de fatura do usuário nos cartões informados.</summary>
    Task<List<PagamentoFatura>> ListarDosCartoesAsync(string usuarioId, IReadOnlyCollection<Guid> cartaoIds,
        CancellationToken ct = default);

    void Adicionar(PagamentoFatura pagamento);
    void Remover(PagamentoFatura pagamento);

    /// <summary>Salva. Falso se outro pagamento da mesma fatura foi gravado ao mesmo tempo (índice único).</summary>
    Task<bool> SalvarAsync(CancellationToken ct = default);
}

public enum ErroFatura
{
    CartaoNaoEncontrado,

    /// <summary>O cartão não tem parcelas vencendo no mês: a fatura não existe.</summary>
    NaoEncontrada,
    FaturaAberta,
    JaPaga,
    DataFutura,
    NaoPaga,

    /// <summary>Fatura quitada por crédito de estorno: valor líquido 0,00, nada a pagar.</summary>
    SemValorAPagar,
}

public sealed record ResultadoFatura(Fatura? Fatura, ErroFatura? Erro)
{
    public bool Sucesso => Erro is null;
    public static ResultadoFatura Ok(Fatura fatura) => new(fatura, null);
    public static ResultadoFatura Falha(ErroFatura erro) => new(null, erro);
}

/// <summary>Crédito de estorno que sobrou num cartão, a ser abatido das próximas faturas.</summary>
public sealed record CreditoAUtilizar(Domain.Cartoes.Cartao Cartao, decimal Valor);

/// <summary>
/// Faturas de cartão: calculadas a partir das parcelas e dos créditos de estorno (ver <see cref="Fatura"/> e
/// <see cref="CalculoDeFaturas"/>); só o pagamento é gravado.
/// </summary>
public class FaturaService(ICartaoRepositorio cartoes, ICompraRepositorio compras, IPagamentoFaturaRepositorio pagamentos,
    CalculoDeFaturas calculo)
{
    /// <summary>
    /// Faturas do usuário no mês, uma por cartão com parcelas no mês (cartões inativos inclusive), em ordem de
    /// nome do cartão, com os créditos de estorno abatidos. Com <paramref name="cartaoId"/>, só a desse cartão; cartão
    /// inexistente ou de outro usuário dá <see cref="ErroFatura.CartaoNaoEncontrado"/>.
    /// </summary>
    public async Task<(List<Fatura> Faturas, ErroFatura? Erro)> ListarAsync(string usuarioId, MesDeReferencia mes,
        Guid? cartaoId = null, CancellationToken ct = default)
    {
        var doUsuario = await cartoes.ListarAsync(usuarioId, somenteAtivos: false, ct);
        if (cartaoId is { } id)
        {
            doUsuario = doUsuario.Where(c => c.Id == id).ToList();
            if (doUsuario.Count == 0) return ([], ErroFatura.CartaoNaoEncontrado);
        }

        var ordenados = doUsuario
            .OrderBy(c => c.Nome, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.Id).ToList();
        var comprasDoMes = await compras.ListarAsync(usuarioId, mes, cartaoId, ct);
        var pagas = await pagamentos.ListarDoMesAsync(usuarioId, mes, ct);
        return (await calculo.DoMesAsync(usuarioId, mes, ordenados, comprasDoMes, pagas, ct), null);
    }

    /// <summary>
    /// Crédito de estorno a utilizar por cartão (o que sobrou depois de todas as faturas com parcelas), em ordem de
    /// nome do cartão. Só cartões com valor maior que zero.
    /// </summary>
    public async Task<List<CreditoAUtilizar>> CreditosAUtilizarAsync(string usuarioId, CancellationToken ct = default)
    {
        var doUsuario = await cartoes.ListarAsync(usuarioId, somenteAtivos: false, ct);
        var comCredito = await calculo.ComCreditosAsync(usuarioId, doUsuario, ct);
        return comCredito.Values
            .Where(c => c.CreditoAUtilizar > 0m)
            .OrderBy(c => c.Cartao.Nome, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.Cartao.Id)
            .Select(c => new CreditoAUtilizar(c.Cartao, c.CreditoAUtilizar))
            .ToList();
    }

    /// <summary>
    /// Paga a fatura pelo valor LÍQUIDO em <paramref name="dataPagamento"/> (padrão: hoje) e trava as parcelas.
    /// Só faturas Fechadas ou Atrasadas podem ser pagas; a quitada por crédito não tem o que pagar.
    /// </summary>
    public async Task<ResultadoFatura> PagarAsync(string usuarioId, Guid cartaoId, MesDeReferencia mes,
        DateOnly? dataPagamento, DateOnly hoje, CancellationToken ct = default)
    {
        var (fatura, erro) = await ObterAsync(usuarioId, cartaoId, mes, ct);
        if (erro is { } e) return ResultadoFatura.Falha(e);

        var data = dataPagamento ?? hoje;
        switch (fatura!.ValidarPagamento(data, hoje))
        {
            case ErroPagamentoFatura.DataFutura: return ResultadoFatura.Falha(ErroFatura.DataFutura);
            case ErroPagamentoFatura.SemValorAPagar: return ResultadoFatura.Falha(ErroFatura.SemValorAPagar);
            case ErroPagamentoFatura.JaPaga: return ResultadoFatura.Falha(ErroFatura.JaPaga);
            case ErroPagamentoFatura.FaturaAberta: return ResultadoFatura.Falha(ErroFatura.FaturaAberta);
        }

        var pagamento = fatura.Pagar(data, hoje);
        pagamentos.Adicionar(pagamento);
        if (!await pagamentos.SalvarAsync(ct)) return ResultadoFatura.Falha(ErroFatura.JaPaga);
        return ResultadoFatura.Ok(Fatura.Montar(fatura.Cartao, mes, fatura.Parcelas.Select(p => p.Compra).Distinct(),
            pagamento, fatura.CreditosAplicados)!);
    }

    /// <summary>Desfaz o pagamento (para corrigir engano): destrava as parcelas e apaga o pagamento.</summary>
    public async Task<ResultadoFatura> DesfazerPagamentoAsync(string usuarioId, Guid cartaoId, MesDeReferencia mes,
        CancellationToken ct = default)
    {
        var (fatura, erro) = await ObterAsync(usuarioId, cartaoId, mes, ct);
        if (erro is { } e) return ResultadoFatura.Falha(e);
        if (!fatura!.Paga) return ResultadoFatura.Falha(ErroFatura.NaoPaga);

        pagamentos.Remover(fatura.DesfazerPagamento());
        await pagamentos.SalvarAsync(ct);
        // Sem o pagamento, o abatimento é recalculado (a fatura volta a aceitar crédito até o valor bruto).
        var (refeita, _) = await ObterAsync(usuarioId, cartaoId, mes, ct);
        return ResultadoFatura.Ok(refeita!);
    }

    private async Task<(Fatura? Fatura, ErroFatura? Erro)> ObterAsync(string usuarioId, Guid cartaoId,
        MesDeReferencia mes, CancellationToken ct)
    {
        // Cartão de outro usuário é tratado como inexistente (404).
        var cartao = await cartoes.ObterAsync(cartaoId, usuarioId, ct);
        if (cartao is null) return (null, ErroFatura.CartaoNaoEncontrado);

        var comprasDoMes = await compras.ListarAsync(usuarioId, mes, cartaoId, ct);
        var pagamento = await pagamentos.ObterAsync(cartaoId, mes, ct);
        var fatura = (await calculo.DoMesAsync(usuarioId, mes, [cartao], comprasDoMes,
            pagamento is null ? [] : [pagamento], ct)).SingleOrDefault();
        return fatura is null ? (null, ErroFatura.NaoEncontrada) : (fatura, null);
    }
}
