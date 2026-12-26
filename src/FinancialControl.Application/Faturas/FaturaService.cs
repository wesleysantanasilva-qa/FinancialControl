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
}

public sealed record ResultadoFatura(Fatura? Fatura, ErroFatura? Erro)
{
    public bool Sucesso => Erro is null;
    public static ResultadoFatura Ok(Fatura fatura) => new(fatura, null);
    public static ResultadoFatura Falha(ErroFatura erro) => new(null, erro);
}

/// <summary>
/// Faturas de cartão: calculadas a partir das parcelas (ver <see cref="Fatura"/>); só o pagamento é gravado.
/// </summary>
public class FaturaService(ICartaoRepositorio cartoes, ICompraRepositorio compras, IPagamentoFaturaRepositorio pagamentos)
{
    /// <summary>
    /// Faturas do usuário no mês, uma por cartão com parcelas no mês (cartões inativos inclusive), em ordem de
    /// nome do cartão. Com <paramref name="cartaoId"/>, só a desse cartão; cartão inexistente ou de outro
    /// usuário dá <see cref="ErroFatura.CartaoNaoEncontrado"/>.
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

        var comprasDoMes = await compras.ListarAsync(usuarioId, mes, cartaoId, ct);
        var pagas = await pagamentos.ListarDoMesAsync(usuarioId, mes, ct);

        var faturas = doUsuario
            .OrderBy(c => c.Nome, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.Id)
            .Select(c => Fatura.Montar(c, mes, comprasDoMes, pagas.FirstOrDefault(p => p.CartaoId == c.Id)))
            .OfType<Fatura>()
            .ToList();
        return (faturas, null);
    }

    /// <summary>
    /// Paga a fatura pelo valor total em <paramref name="dataPagamento"/> (padrão: hoje) e trava as parcelas.
    /// Só faturas Fechadas ou Atrasadas podem ser pagas.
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
            case ErroPagamentoFatura.JaPaga: return ResultadoFatura.Falha(ErroFatura.JaPaga);
            case ErroPagamentoFatura.FaturaAberta: return ResultadoFatura.Falha(ErroFatura.FaturaAberta);
        }

        var pagamento = fatura.Pagar(data, hoje);
        pagamentos.Adicionar(pagamento);
        if (!await pagamentos.SalvarAsync(ct)) return ResultadoFatura.Falha(ErroFatura.JaPaga);
        return ResultadoFatura.Ok(Fatura.Montar(fatura.Cartao, mes, fatura.Parcelas.Select(p => p.Compra).Distinct(), pagamento)!);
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
        return ResultadoFatura.Ok(Fatura.Montar(fatura.Cartao, mes, fatura.Parcelas.Select(p => p.Compra).Distinct(), null)!);
    }

    private async Task<(Fatura? Fatura, ErroFatura? Erro)> ObterAsync(string usuarioId, Guid cartaoId,
        MesDeReferencia mes, CancellationToken ct)
    {
        // Cartão de outro usuário é tratado como inexistente (404).
        var cartao = await cartoes.ObterAsync(cartaoId, usuarioId, ct);
        if (cartao is null) return (null, ErroFatura.CartaoNaoEncontrado);

        var comprasDoMes = await compras.ListarAsync(usuarioId, mes, cartaoId, ct);
        var pagamento = await pagamentos.ObterAsync(cartaoId, mes, ct);
        var fatura = Fatura.Montar(cartao, mes, comprasDoMes, pagamento);
        return fatura is null ? (null, ErroFatura.NaoEncontrada) : (fatura, null);
    }
}
