using FinancialControl.Application.Cartoes;
using FinancialControl.Application.Categorias;
using FinancialControl.Application.Faturas;
using FinancialControl.Application.Recorrencias;
using FinancialControl.Domain.Categorias;
using FinancialControl.Domain.Compras;
using FinancialControl.Domain.Faturas;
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

    /// <summary>
    /// Compras do usuário nos cartões informados, com as parcelas, que têm alguma parcela vencendo em
    /// <paramref name="vencimentoMinimo"/> ou depois (para montar as faturas de cartões com crédito de estorno).
    /// </summary>
    Task<List<Compra>> ListarDosCartoesAsync(string usuarioId, IReadOnlyCollection<Guid> cartaoIds,
        DateOnly vencimentoMinimo, CancellationToken ct = default);

    void Adicionar(Compra compra);
    void Remover(Compra compra);
    Task SalvarAsync(CancellationToken ct = default);

    /// <summary>
    /// Grava o estorno já feito em memória (<see cref="Compra.Estornar"/>): a compra marcada, as parcelas removidas
    /// apagadas e o crédito (se houver), numa transação. Falso, sem gravar nada, se a compra já tinha sido estornada
    /// por outra requisição (dois pedidos ao mesmo tempo: só um grava).
    /// </summary>
    Task<bool> EstornarAsync(Compra compra, CreditoEstorno? credito, CancellationToken ct = default);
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

    /// <summary>Compra estornada não pode ser alterada, ter parcela ajustada nem ser excluída.</summary>
    Estornada,

    /// <summary>Estorno de uma compra que já foi estornada.</summary>
    JaEstornada,

    /// <summary>Estorno de uma compra com data depois de hoje (ocorrência futura de recorrência).</summary>
    EstornoDeCompraFutura,
}

/// <summary>
/// O que um estorno faz (prévia) ou fez: as parcelas removidas de faturas abertas, o crédito das já cobradas e a
/// fatura onde o crédito começa a valer (nula quando o crédito é zero).
/// </summary>
public sealed record ResultadoEstorno(ClassificacaoDoEstorno? Classificacao, Guid CartaoId, DateOnly? FaturaDestino,
    DateOnly? EstornadaEm, ErroCompra? Erro)
{
    public bool Sucesso => Erro is null;
    public static ResultadoEstorno Falha(ErroCompra erro) => new(null, Guid.Empty, null, null, erro);
}

/// <summary>
/// Dados enviados ao criar ou editar uma compra. <see cref="MesFatura"/> é o ajuste manual opcional
/// (AAAA-MM do vencimento da 1ª parcela); nulo ou vazio deixa o cálculo automático.
/// <see cref="QuantidadeParcelas"/> nulo vale 1 (à vista).
/// </summary>
public sealed record DadosCompra(string? Descricao, Guid? CategoriaId, decimal? Valor, DateOnly? DataCompra,
    Guid? CartaoId, string? MesFatura, int? QuantidadeParcelas = null);

/// <param name="Repeticao">Motivo da recusa de "Repetir todo mês" (com <see cref="ErroCompra.Repeticao"/>).</param>
/// <param name="ProximaFaturaEmAberto">
/// Com <see cref="ErroCompra.ParcelaEmFaturaPaga"/>: vencimento da próxima fatura em aberto do cartão.
/// </param>
public sealed record ResultadoCompra(Compra? Compra, ErroCompra? Erro, FalhaRepeticao? Repeticao = null,
    DateOnly? ProximaFaturaEmAberto = null)
{
    public bool Sucesso => Erro is null;
    public static ResultadoCompra Ok(Compra? compra = null) => new(compra, null);
    public static ResultadoCompra Falha(ErroCompra erro) => new(null, erro);
    public static ResultadoCompra Falha(FalhaRepeticao falha) => new(null, ErroCompra.Repeticao, falha);
    public static ResultadoCompra FaturaPaga(DateOnly proximaFaturaEmAberto) =>
        new(null, ErroCompra.ParcelaEmFaturaPaga, ProximaFaturaEmAberto: proximaFaturaEmAberto);
}

public class CompraService(ICompraRepositorio repositorio, ICategoriaRepositorio categorias, ICartaoRepositorio cartoes,
    IPagamentoFaturaRepositorio pagamentosDeFatura, RecorrenciaService recorrencias, CalculoDeFaturas calculo)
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
        // Com ou sem "Repetir todo mês", nada é gravado: a 1ª ocorrência também é recusada (o pulo em silêncio só
        // vale para as ocorrências geradas depois).
        if (await FaturaPagaAsync(compra, v.Cartao!, usuarioId, hoje, ct) is { } faturaPaga) return faturaPaga;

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
    /// ajuste manual gera as parcelas de novo, o que é recusado se alguma estiver travada (fatura paga ou quitada por
    /// crédito de estorno). Compra estornada não pode ser editada.
    /// </summary>
    public async Task<ResultadoCompra> EditarAsync(Guid id, string usuarioId, DadosCompra dados, DateOnly hoje,
        CancellationToken ct = default)
    {
        var compra = await repositorio.ObterAsync(id, usuarioId, ct);
        if (compra is null) return ResultadoCompra.Falha(ErroCompra.NaoEncontrada);
        if (compra.Estornada) return ResultadoCompra.Falha(ErroCompra.Estornada);

        var v = await ValidarAsync(usuarioId, dados, hoje, atual: compra, ct);
        if (v.Erro is { } erro) return ResultadoCompra.Falha(erro);

        var regenera = compra.RegeneraParcelas(dados.Valor!.Value, dados.DataCompra!.Value, v.Cartao!.Id, v.MesFatura,
            v.QuantidadeParcelas);
        if (regenera && await TemParcelaBloqueadaAsync(compra, usuarioId, hoje, ct))
            return ResultadoCompra.Falha(ErroCompra.ParcelaTravada);

        compra.Alterar(dados.Descricao!, dados.CategoriaId!.Value, dados.Valor!.Value, dados.DataCompra!.Value,
            v.Cartao!, hoje, v.MesFatura, v.QuantidadeParcelas);
        // As parcelas novas não podem cair numa fatura já paga. Sem salvar, a alteração em memória é descartada.
        if (regenera && await FaturaPagaAsync(compra, v.Cartao!, usuarioId, hoje, ct) is { } faturaPaga)
            return faturaPaga;
        await repositorio.SalvarAsync(ct);
        return ResultadoCompra.Ok(compra);
    }

    /// <summary>
    /// Exclui a compra e todas as parcelas. Compra com parcela travada (fatura paga ou quitada por crédito) e compra
    /// estornada não podem ser excluídas.
    /// </summary>
    public async Task<ResultadoCompra> ExcluirAsync(Guid id, string usuarioId, DateOnly hoje,
        CancellationToken ct = default)
    {
        var compra = await repositorio.ObterAsync(id, usuarioId, ct);
        if (compra is null) return ResultadoCompra.Falha(ErroCompra.NaoEncontrada);
        if (compra.Estornada) return ResultadoCompra.Falha(ErroCompra.Estornada);
        if (compra.EhOcorrencia) return ResultadoCompra.Falha(ErroCompra.OcorrenciaDeRecorrencia);
        if (await TemParcelaBloqueadaAsync(compra, usuarioId, hoje, ct))
            return ResultadoCompra.Falha(ErroCompra.ParcelaTravada);

        repositorio.Remover(compra);
        await repositorio.SalvarAsync(ct);
        return ResultadoCompra.Ok();
    }

    /// <summary>
    /// Ajuste manual do valor da parcela <paramref name="numero"/>: a diferença vai para as parcelas posteriores
    /// em aberto (ver <see cref="Compra.AjustarParcela"/>). Recusado em compra estornada e quando a parcela, ou uma
    /// posterior, está numa fatura quitada por crédito de estorno.
    /// </summary>
    public async Task<ResultadoCompra> AjustarParcelaAsync(Guid id, string usuarioId, int numero, decimal? valor,
        DateOnly hoje, CancellationToken ct = default)
    {
        var compra = await repositorio.ObterAsync(id, usuarioId, ct);
        if (compra is null) return ResultadoCompra.Falha(ErroCompra.NaoEncontrada);
        if (compra.Estornada) return ResultadoCompra.Falha(ErroCompra.Estornada);
        var parcela = compra.ObterParcela(numero);
        if (parcela is null) return ResultadoCompra.Falha(ErroCompra.ParcelaNaoEncontrada);
        if (parcela.Travada) return ResultadoCompra.Falha(ErroCompra.ParcelaTravada);
        var quitados = await MesesQuitadosAsync(usuarioId, compra.CartaoId, hoje, ct);
        if (compra.Parcelas.Any(p => p.Numero >= numero && !p.Travada && quitados.Contains(p.MesFatura)))
            return ResultadoCompra.Falha(ErroCompra.ParcelaTravada);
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

    /// <summary>
    /// Meses das faturas quitadas por crédito de estorno em <paramref name="hoje"/>, por cartão do usuário (só os
    /// cartões com crédito aparecem). As parcelas desses meses ficam bloqueadas como as de fatura paga.
    /// </summary>
    public async Task<Dictionary<Guid, IReadOnlySet<MesDeReferencia>>> MesesBloqueadosAsync(string usuarioId,
        DateOnly hoje, CancellationToken ct = default) =>
        await calculo.MesesQuitadosAsync(usuarioId, await cartoes.ListarAsync(usuarioId, somenteAtivos: false, ct),
            hoje, ct);

    /// <summary>Prévia do estorno: o que <see cref="EstornarAsync"/> faria agora, sem gravar nada.</summary>
    public Task<ResultadoEstorno> PreviaDoEstornoAsync(Guid id, string usuarioId, DateOnly hoje,
        CancellationToken ct = default) =>
        EstornarOuPreverAsync(id, usuarioId, hoje, gravar: false, ct);

    /// <summary>
    /// Estorno TOTAL da compra em <paramref name="hoje"/>: as parcelas de faturas Abertas são apagadas; as já
    /// cobradas (Fechada, Atrasada ou Paga) ficam e viram crédito na fatura do cartão em que uma compra feita hoje
    /// cairia. Só compra já realizada e ainda não estornada; dois pedidos ao mesmo tempo gravam um só estorno.
    /// </summary>
    public Task<ResultadoEstorno> EstornarAsync(Guid id, string usuarioId, DateOnly hoje,
        CancellationToken ct = default) =>
        EstornarOuPreverAsync(id, usuarioId, hoje, gravar: true, ct);

    /// <summary>A prévia e o estorno passam pelo mesmo cálculo, para darem sempre o mesmo resultado.</summary>
    private async Task<ResultadoEstorno> EstornarOuPreverAsync(Guid id, string usuarioId, DateOnly hoje, bool gravar,
        CancellationToken ct)
    {
        var compra = await repositorio.ObterAsync(id, usuarioId, ct);
        if (compra is null) return ResultadoEstorno.Falha(ErroCompra.NaoEncontrada);
        switch (compra.ValidarEstorno(hoje))
        {
            case ErroEstorno.JaEstornada: return ResultadoEstorno.Falha(ErroCompra.JaEstornada);
            case ErroEstorno.CompraFutura: return ResultadoEstorno.Falha(ErroCompra.EstornoDeCompraFutura);
        }

        var cartao = await cartoes.ObterAsync(compra.CartaoId, usuarioId, ct)
            ?? throw new InvalidOperationException("A compra aponta para um cartão que não é do usuário.");
        var pagos = await pagamentosDeFatura.ListarDosCartoesAsync(usuarioId, [cartao.Id], ct);
        // A situação de cada fatura pela regra da fatura (US09): Aberta antes do fechamento; Paga com pagamento.
        // Fatura quitada por crédito já está fechada, então também conta como cobrada.
        SituacaoFatura Situacao(MesDeReferencia mes) =>
            Fatura.Montar(cartao, mes, [compra], pagos.FirstOrDefault(p => p.Mes == mes))!.SituacaoEm(hoje);
        var destino = cartao.VencimentoDaFatura(hoje);

        if (!gravar)
        {
            var previa = compra.ClassificarEstorno(Situacao);
            return new ResultadoEstorno(previa, cartao.Id, previa.Credito > 0m ? destino : null, null, null);
        }

        var (classificacao, credito) = compra.Estornar(hoje, Situacao, destino);
        if (!await repositorio.EstornarAsync(compra, credito, ct)) return ResultadoEstorno.Falha(ErroCompra.JaEstornada);
        return new ResultadoEstorno(classificacao, cartao.Id, credito is null ? null : destino, compra.EstornadaEm, null);
    }

    private async Task<IReadOnlySet<MesDeReferencia>> MesesQuitadosAsync(string usuarioId, Guid cartaoId,
        DateOnly hoje, CancellationToken ct)
    {
        var cartao = await cartoes.ObterAsync(cartaoId, usuarioId, ct);
        if (cartao is null) return new HashSet<MesDeReferencia>();
        return (await calculo.MesesQuitadosAsync(usuarioId, [cartao], hoje, ct)).GetValueOrDefault(cartaoId)
            ?? new HashSet<MesDeReferencia>();
    }

    /// <summary>Alguma parcela está numa fatura paga (travada) ou quitada por crédito de estorno?</summary>
    private async Task<bool> TemParcelaBloqueadaAsync(Compra compra, string usuarioId, DateOnly hoje,
        CancellationToken ct)
    {
        if (compra.TemParcelaTravada) return true;
        var quitados = await MesesQuitadosAsync(usuarioId, compra.CartaoId, hoje, ct);
        return compra.Parcelas.Any(p => quitados.Contains(p.MesFatura));
    }

    /// <summary>
    /// Nulo se nenhuma parcela cai numa fatura paga (ou quitada por crédito de estorno). Senão, a falha com o
    /// vencimento da próxima fatura em aberto: a primeira não paga depois da última fatura paga em que a compra cairia.
    /// </summary>
    private async Task<ResultadoCompra?> FaturaPagaAsync(Compra compra, Domain.Cartoes.Cartao cartao,
        string usuarioId, DateOnly hoje, CancellationToken ct)
    {
        var meses = compra.Parcelas.Select(p => p.MesFatura).ToList();
        var quitados = await MesesQuitadosAsync(usuarioId, cartao.Id, hoje, ct);
        async Task<bool> Paga(MesDeReferencia mes) =>
            quitados.Contains(mes) || await pagamentosDeFatura.AlgumPagoAsync(cartao.Id, [mes], ct);

        if (!meses.Any(quitados.Contains) && !await pagamentosDeFatura.AlgumPagoAsync(cartao.Id, meses, ct)) return null;

        MesDeReferencia? ultimaPaga = null;
        foreach (var mes in meses)
            if (await Paga(mes)) ultimaPaga = mes;
        var proxima = ultimaPaga!.Value.SomarMeses(1);
        while (await Paga(proxima)) proxima = proxima.SomarMeses(1);
        return ResultadoCompra.FaturaPaga(cartao.VencimentoNoMes(proxima));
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
