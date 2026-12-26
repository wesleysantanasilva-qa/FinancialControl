using FinancialControl.Application.Cartoes;
using FinancialControl.Application.Categorias;
using FinancialControl.Application.Faturas;
using FinancialControl.Application.Recorrencias;
using FinancialControl.Domain.Categorias;
using FinancialControl.Domain.Compras;
using FinancialControl.Domain.Receitas;
using FinancialControl.Domain.Recorrencias;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Application.Compras;

public interface ICompraRepositorio
{
    /// <summary>
    /// Compras do usuário, com as parcelas. Opcionalmente só as que têm ao menos uma parcela vencendo no mês
    /// informado e só as do cartão informado.
    /// </summary>
    Task<List<Compra>> ListarAsync(string usuarioId, MesDeReferencia? mesFatura, Guid? cartaoId,
        CancellationToken ct = default);

    /// <summary>Uma compra do usuário, com as parcelas; nulo se não existir ou for de outro usuário.</summary>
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
    QuantidadeParcelasInvalida,
    ValorInsuficienteParaParcelas,

    /// <summary>A operação mexeria numa parcela de fatura paga.</summary>
    ParcelaTravada,

    /// <summary>Alguma parcela cairia num mês cuja fatura do cartão já está paga.</summary>
    ParcelaEmFaturaPaga,
    ParcelaNaoEncontrada,
    SemParcelasPosteriores,
    RedistribuicaoInvalida,

    /// <summary>Ocorrência de recorrência não é excluída sozinha: exclua ou edite a recorrência.</summary>
    OcorrenciaDeRecorrencia,

    /// <summary>"Repetir todo mês" recusado: o motivo está em <see cref="ResultadoCompra.Repeticao"/>.</summary>
    Repeticao,
}

/// <summary>
/// Dados enviados ao criar ou editar uma compra. <see cref="MesFatura"/> é o ajuste manual opcional
/// (AAAA-MM do vencimento da 1ª parcela); nulo ou vazio deixa o cálculo automático.
/// <see cref="QuantidadeParcelas"/> nulo vale 1 (à vista).
/// </summary>
public sealed record DadosCompra(string? Descricao, Guid? CategoriaId, decimal? Valor, DateOnly? DataCompra,
    Guid? CartaoId, string? MesFatura, int? QuantidadeParcelas = null);

/// <param name="Repeticao">Motivo da recusa de "Repetir todo mês" (com <see cref="ErroCompra.Repeticao"/>).</param>
public sealed record ResultadoCompra(Compra? Compra, ErroCompra? Erro, FalhaRepeticao? Repeticao = null)
{
    public bool Sucesso => Erro is null;
    public static ResultadoCompra Ok(Compra? compra = null) => new(compra, null);
    public static ResultadoCompra Falha(ErroCompra erro) => new(null, erro);
    public static ResultadoCompra Falha(FalhaRepeticao falha) => new(null, ErroCompra.Repeticao, falha);
}

public class CompraService(ICompraRepositorio repositorio, ICategoriaRepositorio categorias, ICartaoRepositorio cartoes,
    IPagamentoFaturaRepositorio pagamentosDeFatura, RecorrenciaService recorrencias)
{
    public Task<List<Compra>> ListarAsync(string usuarioId, MesDeReferencia? mesFatura = null, Guid? cartaoId = null,
        CancellationToken ct = default) =>
        repositorio.ListarAsync(usuarioId, mesFatura, cartaoId, ct);

    public Task<Compra?> ObterAsync(Guid id, string usuarioId, CancellationToken ct = default) =>
        repositorio.ObterAsync(id, usuarioId, ct);

    /// <summary>Lança a compra e gera as parcelas. <paramref name="hoje"/> é a data local do usuário.</summary>
    public Task<ResultadoCompra> CriarAsync(string usuarioId, DadosCompra dados, DateOnly hoje,
        CancellationToken ct = default) =>
        CriarAsync(usuarioId, dados, DadosRepeticao.Nenhuma, hoje, ct);

    /// <summary>
    /// Lança a compra. Com "Repetir todo mês" (<paramref name="repeticao"/>), a compra (só à vista, com data no mês
    /// atual, dia fixo) é a primeira ocorrência de uma compra recorrente criada na mesma operação (ver
    /// <see cref="RegrasDeRepeticao.Validar"/>).
    /// </summary>
    public async Task<ResultadoCompra> CriarAsync(string usuarioId, DadosCompra dados, DadosRepeticao repeticao,
        DateOnly hoje, CancellationToken ct = default)
    {
        var v = await ValidarAsync(usuarioId, dados, hoje, atual: null, ct);
        if (v.Erro is { } erro) return ResultadoCompra.Falha(erro);

        RegrasDeRepeticao.Regras? regras = null;
        if (repeticao.TemAlgumCampo)
        {
            var (validas, falha) = RegrasDeRepeticao.Validar(TipoRecorrencia.CompraCartao, repeticao,
                dados.DataCompra!.Value, hoje, quantidadeParcelas: v.QuantidadeParcelas);
            if (falha is not null) return ResultadoCompra.Falha(falha);
            regras = validas;
        }

        var compra = Compra.Criar(usuarioId, dados.Descricao!, dados.CategoriaId!.Value, dados.Valor!.Value,
            dados.DataCompra!.Value, v.Cartao!, hoje, v.MesFatura, v.QuantidadeParcelas);
        if (await CaiEmFaturaPagaAsync(compra, ct))
            return regras is null
                ? ResultadoCompra.Falha(ErroCompra.ParcelaEmFaturaPaga)
                // Com "Repetir todo mês", a 1ª ocorrência numa fatura paga é recusada (nada é gravado) com a data
                // da próxima fatura em aberto; o pulo em silêncio só vale para as ocorrências geradas depois.
                : ResultadoCompra.Falha(new FalhaRepeticao(ErroRepeticao.FaturaPaga,
                    await ProximaFaturaEmAbertoAsync(v.Cartao!, compra.Parcelas.Single().MesFatura, ct)));

        if (regras is not null)
        {
            if (await recorrencias.CriarComPrimeiraOcorrenciaAsync(compra, v.Cartao!, regras, repeticao.RepetirAte,
                    hoje, ct) is { } conflito)
                return ResultadoCompra.Falha(conflito);
            return ResultadoCompra.Ok(compra);
        }

        repositorio.Adicionar(compra);
        await repositorio.SalvarAsync(ct);
        return ResultadoCompra.Ok(compra);
    }

    /// <summary>
    /// Edita a compra (substitui todos os campos). Mudar a data, o cartão, o valor, o número de parcelas ou o
    /// ajuste manual gera as parcelas de novo, o que é recusado se alguma estiver travada (fatura paga).
    /// </summary>
    public async Task<ResultadoCompra> EditarAsync(Guid id, string usuarioId, DadosCompra dados, DateOnly hoje,
        CancellationToken ct = default)
    {
        var compra = await repositorio.ObterAsync(id, usuarioId, ct);
        if (compra is null) return ResultadoCompra.Falha(ErroCompra.NaoEncontrada);

        var v = await ValidarAsync(usuarioId, dados, hoje, atual: compra, ct);
        if (v.Erro is { } erro) return ResultadoCompra.Falha(erro);

        if (compra.TemParcelaTravada && compra.RegeneraParcelas(dados.Valor!.Value, dados.DataCompra!.Value,
                v.Cartao!.Id, v.MesFatura, v.QuantidadeParcelas))
            return ResultadoCompra.Falha(ErroCompra.ParcelaTravada);

        var regenera = compra.RegeneraParcelas(dados.Valor!.Value, dados.DataCompra!.Value, v.Cartao!.Id, v.MesFatura,
            v.QuantidadeParcelas);
        compra.Alterar(dados.Descricao!, dados.CategoriaId!.Value, dados.Valor!.Value, dados.DataCompra!.Value,
            v.Cartao!, hoje, v.MesFatura, v.QuantidadeParcelas);
        // As parcelas novas não podem cair numa fatura já paga. Sem salvar, a alteração em memória é descartada.
        if (regenera && await CaiEmFaturaPagaAsync(compra, ct))
            return ResultadoCompra.Falha(ErroCompra.ParcelaEmFaturaPaga);
        await repositorio.SalvarAsync(ct);
        return ResultadoCompra.Ok(compra);
    }

    /// <summary>Exclui a compra e todas as parcelas. Compra com parcela travada (fatura paga) não pode ser excluída.</summary>
    public async Task<ResultadoCompra> ExcluirAsync(Guid id, string usuarioId, CancellationToken ct = default)
    {
        var compra = await repositorio.ObterAsync(id, usuarioId, ct);
        if (compra is null) return ResultadoCompra.Falha(ErroCompra.NaoEncontrada);
        if (compra.EhOcorrencia) return ResultadoCompra.Falha(ErroCompra.OcorrenciaDeRecorrencia);
        if (compra.TemParcelaTravada) return ResultadoCompra.Falha(ErroCompra.ParcelaTravada);

        repositorio.Remover(compra);
        await repositorio.SalvarAsync(ct);
        return ResultadoCompra.Ok();
    }

    /// <summary>
    /// Ajuste manual do valor da parcela <paramref name="numero"/>: a diferença vai para as parcelas posteriores
    /// em aberto (ver <see cref="Compra.AjustarParcela"/>).
    /// </summary>
    public async Task<ResultadoCompra> AjustarParcelaAsync(Guid id, string usuarioId, int numero, decimal? valor,
        CancellationToken ct = default)
    {
        var compra = await repositorio.ObterAsync(id, usuarioId, ct);
        if (compra is null) return ResultadoCompra.Falha(ErroCompra.NaoEncontrada);
        var parcela = compra.ObterParcela(numero);
        if (parcela is null) return ResultadoCompra.Falha(ErroCompra.ParcelaNaoEncontrada);
        if (parcela.Travada) return ResultadoCompra.Falha(ErroCompra.ParcelaTravada);
        if (ErroDoValor(valor) is { } erroValor) return ResultadoCompra.Falha(erroValor);

        ErroCompra? erro = compra.AjustarParcela(numero, valor!.Value) switch
        {
            null => null,
            ErroAjusteParcela.ParcelaNaoEncontrada => ErroCompra.ParcelaNaoEncontrada,
            ErroAjusteParcela.ParcelaTravada => ErroCompra.ParcelaTravada,
            ErroAjusteParcela.SemParcelasPosteriores => ErroCompra.SemParcelasPosteriores,
            _ => ErroCompra.RedistribuicaoInvalida,
        };
        if (erro is { } e) return ResultadoCompra.Falha(e);

        await repositorio.SalvarAsync(ct);
        return ResultadoCompra.Ok(compra);
    }

    private Task<bool> CaiEmFaturaPagaAsync(Compra compra, CancellationToken ct) =>
        pagamentosDeFatura.AlgumPagoAsync(compra.CartaoId, compra.Parcelas.Select(p => p.MesFatura).ToList(), ct);

    /// <summary>Vencimento da primeira fatura não paga do cartão depois de <paramref name="mesPago"/>.</summary>
    private async Task<DateOnly> ProximaFaturaEmAbertoAsync(Domain.Cartoes.Cartao cartao, MesDeReferencia mesPago,
        CancellationToken ct)
    {
        var mes = mesPago.SomarMeses(1);
        while (await pagamentosDeFatura.AlgumPagoAsync(cartao.Id, [mes], ct)) mes = mes.SomarMeses(1);
        return cartao.VencimentoNoMes(mes);
    }

    private static ErroCompra? ErroDoValor(decimal? valor) => valor is not { } v
        ? ErroCompra.ValorObrigatorio
        : Compra.ValidarValor(v) switch
        {
            ErroValor.NaoPositivo => ErroCompra.ValorNaoPositivo,
            ErroValor.MaisDeDuasCasas => ErroCompra.ValorComMaisDeDuasCasas,
            ErroValor.AcimaDoMaximo => ErroCompra.ValorAcimaDoMaximo,
            _ => null,
        };

    private sealed record Validacao(ErroCompra? Erro, Domain.Cartoes.Cartao? Cartao = null,
        MesDeReferencia? MesFatura = null, int QuantidadeParcelas = 1);

    /// <param name="atual">
    /// A compra sendo editada (nulo na criação). O cartão que ela já tem continua aceito mesmo inativo; outro
    /// cartão inativo, não. Uma ocorrência de recorrência pode manter a data futura com que foi gerada.
    /// </param>
    private async Task<Validacao> ValidarAsync(string usuarioId, DadosCompra dados, DateOnly hoje, Compra? atual,
        CancellationToken ct)
    {
        var cartaoAtual = atual?.CartaoId;
        if (!Compra.DescricaoValida(dados.Descricao)) return new(ErroCompra.DescricaoVazia);
        if (!Compra.DescricaoCabe(dados.Descricao!)) return new(ErroCompra.DescricaoLonga);
        if (dados.CategoriaId is not { } categoriaId || categoriaId == Guid.Empty)
            return new(ErroCompra.CategoriaObrigatoria);
        if (ErroDoValor(dados.Valor) is { } erroValor) return new(erroValor);

        var quantidade = dados.QuantidadeParcelas ?? 1;
        switch (Parcelamento.Validar(dados.Valor!.Value, quantidade))
        {
            case ErroParcelamento.QuantidadeInvalida: return new(ErroCompra.QuantidadeParcelasInvalida);
            case ErroParcelamento.ValorInsuficiente: return new(ErroCompra.ValorInsuficienteParaParcelas);
        }

        if (dados.DataCompra is not { } data) return new(ErroCompra.DataObrigatoria);
        if (!(atual?.AceitaDataNaEdicao(data, hoje) ?? Compra.DataCompraValida(data, hoje)))
            return new(ErroCompra.DataFutura);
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

        return new(null, cartao, mesFatura, quantidade);
    }
}
