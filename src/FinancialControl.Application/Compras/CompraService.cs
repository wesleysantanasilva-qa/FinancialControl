using FinancialControl.Application.Cartoes;
using FinancialControl.Application.Categorias;
using FinancialControl.Domain.Categorias;
using FinancialControl.Domain.Compras;
using FinancialControl.Domain.Receitas;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Application.Compras;

public interface ICompraRepositorio
{
    /// <summary>
    /// Compras do usuário, opcionalmente só as da fatura que vence no mês informado e só as do cartão informado.
    /// </summary>
    Task<List<Compra>> ListarAsync(string usuarioId, MesDeReferencia? mesFatura, Guid? cartaoId,
        CancellationToken ct = default);

    /// <summary>Uma compra do usuário; nulo se não existir ou for de outro usuário.</summary>
    Task<Compra?> ObterAsync(Guid id, string usuarioId, CancellationToken ct = default);

    void Adicionar(Compra compra);
    void Remover(Compra compra);
    Task SalvarAsync(CancellationToken ct = default);
}

public enum ErroCompra
{
    NaoEncontrada,
    DescricaoVazia,
    DescricaoLonga,
    CategoriaObrigatoria,
    CategoriaInvalida,
    ValorObrigatorio,
    ValorNaoPositivo,
    ValorComMaisDeDuasCasas,
    ValorAcimaDoMaximo,
    DataObrigatoria,
    DataFutura,
    CartaoObrigatorio,
    CartaoInvalido,
    CartaoInativo,
    MesFaturaInvalido,
}

/// <summary>
/// Dados enviados ao criar ou editar uma compra. <see cref="MesFatura"/> é o ajuste manual opcional
/// (AAAA-MM do vencimento); nulo ou vazio deixa o cálculo automático.
/// </summary>
public sealed record DadosCompra(string? Descricao, Guid? CategoriaId, decimal? Valor, DateOnly? DataCompra,
    Guid? CartaoId, string? MesFatura);

public sealed record ResultadoCompra(Compra? Compra, ErroCompra? Erro)
{
    public bool Sucesso => Erro is null;
    public static ResultadoCompra Ok(Compra? compra = null) => new(compra, null);
    public static ResultadoCompra Falha(ErroCompra erro) => new(null, erro);
}

public class CompraService(ICompraRepositorio repositorio, ICategoriaRepositorio categorias, ICartaoRepositorio cartoes)
{
    public Task<List<Compra>> ListarAsync(string usuarioId, MesDeReferencia? mesFatura = null, Guid? cartaoId = null,
        CancellationToken ct = default) =>
        repositorio.ListarAsync(usuarioId, mesFatura, cartaoId, ct);

    public Task<Compra?> ObterAsync(Guid id, string usuarioId, CancellationToken ct = default) =>
        repositorio.ObterAsync(id, usuarioId, ct);

    /// <summary>Lança a compra. <paramref name="hoje"/> é a data local do usuário.</summary>
    public async Task<ResultadoCompra> CriarAsync(string usuarioId, DadosCompra dados, DateOnly hoje,
        CancellationToken ct = default)
    {
        var v = await ValidarAsync(usuarioId, dados, hoje, cartaoAtual: null, ct);
        if (v.Erro is { } erro) return ResultadoCompra.Falha(erro);

        var compra = Compra.Criar(usuarioId, dados.Descricao!, dados.CategoriaId!.Value, dados.Valor!.Value,
            dados.DataCompra!.Value, v.Cartao!, hoje, v.MesFatura);
        repositorio.Adicionar(compra);
        await repositorio.SalvarAsync(ct);
        return ResultadoCompra.Ok(compra);
    }

    /// <summary>
    /// Edita a compra. Mudar a data ou o cartão recalcula a fatura, a menos que haja ajuste manual.
    /// </summary>
    public async Task<ResultadoCompra> EditarAsync(Guid id, string usuarioId, DadosCompra dados, DateOnly hoje,
        CancellationToken ct = default)
    {
        var compra = await repositorio.ObterAsync(id, usuarioId, ct);
        if (compra is null) return ResultadoCompra.Falha(ErroCompra.NaoEncontrada);

        var v = await ValidarAsync(usuarioId, dados, hoje, cartaoAtual: compra.CartaoId, ct);
        if (v.Erro is { } erro) return ResultadoCompra.Falha(erro);

        compra.Alterar(dados.Descricao!, dados.CategoriaId!.Value, dados.Valor!.Value, dados.DataCompra!.Value,
            v.Cartao!, hoje, v.MesFatura);
        await repositorio.SalvarAsync(ct);
        return ResultadoCompra.Ok(compra);
    }

    public async Task<ResultadoCompra> ExcluirAsync(Guid id, string usuarioId, CancellationToken ct = default)
    {
        var compra = await repositorio.ObterAsync(id, usuarioId, ct);
        if (compra is null) return ResultadoCompra.Falha(ErroCompra.NaoEncontrada);

        repositorio.Remover(compra);
        await repositorio.SalvarAsync(ct);
        return ResultadoCompra.Ok();
    }

    private sealed record Validacao(ErroCompra? Erro, Domain.Cartoes.Cartao? Cartao = null,
        MesDeReferencia? MesFatura = null);

    /// <param name="cartaoAtual">
    /// Cartão que a compra já tem (na edição). Ele continua aceito mesmo inativo; outro cartão inativo, não.
    /// </param>
    private async Task<Validacao> ValidarAsync(string usuarioId, DadosCompra dados, DateOnly hoje, Guid? cartaoAtual,
        CancellationToken ct)
    {
        if (!Compra.DescricaoValida(dados.Descricao)) return new(ErroCompra.DescricaoVazia);
        if (!Compra.DescricaoCabe(dados.Descricao!)) return new(ErroCompra.DescricaoLonga);
        if (dados.CategoriaId is not { } categoriaId || categoriaId == Guid.Empty)
            return new(ErroCompra.CategoriaObrigatoria);
        if (dados.Valor is not { } valor) return new(ErroCompra.ValorObrigatorio);
        switch (Compra.ValidarValor(valor))
        {
            case ErroValor.NaoPositivo: return new(ErroCompra.ValorNaoPositivo);
            case ErroValor.MaisDeDuasCasas: return new(ErroCompra.ValorComMaisDeDuasCasas);
            case ErroValor.AcimaDoMaximo: return new(ErroCompra.ValorAcimaDoMaximo);
        }
        if (dados.DataCompra is not { } data) return new(ErroCompra.DataObrigatoria);
        if (!Compra.DataCompraValida(data, hoje)) return new(ErroCompra.DataFutura);
        if (dados.CartaoId is not { } cartaoId || cartaoId == Guid.Empty) return new(ErroCompra.CartaoObrigatorio);

        MesDeReferencia? mesFatura = null;
        if (!string.IsNullOrWhiteSpace(dados.MesFatura))
        {
            if (!MesDeReferencia.TentarLer(dados.MesFatura, out var mes)) return new(ErroCompra.MesFaturaInvalido);
            mesFatura = mes;
        }

        // Só vale categoria de despesa visível ao usuário (padrão ou dele).
        var categoria = await categorias.ObterVisivelAsync(categoriaId, usuarioId, ct);
        if (categoria is null || categoria.Tipo != TipoCategoria.Despesa) return new(ErroCompra.CategoriaInvalida);

        // Cartão de outro usuário é tratado como inexistente.
        var cartao = await cartoes.ObterAsync(cartaoId, usuarioId, ct);
        if (cartao is null) return new(ErroCompra.CartaoInvalido);
        if (!cartao.Ativo && cartao.Id != cartaoAtual) return new(ErroCompra.CartaoInativo);

        return new(null, cartao, mesFatura);
    }
}
