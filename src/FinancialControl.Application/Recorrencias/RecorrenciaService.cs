using FinancialControl.Application.Cartoes;
using FinancialControl.Application.Categorias;
using FinancialControl.Application.Faturas;
using FinancialControl.Domain.Cartoes;
using FinancialControl.Domain.Categorias;
using FinancialControl.Domain.Compras;
using FinancialControl.Domain.Despesas;
using FinancialControl.Domain.Receitas;
using FinancialControl.Domain.Recorrencias;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Application.Recorrencias;

public interface IRecorrenciaRepositorio
{
    /// <summary>Recorrências do usuário, em ordem de descrição.</summary>
    Task<List<Recorrencia>> ListarAsync(string usuarioId, CancellationToken ct = default);

    /// <summary>Uma recorrência do usuário; nulo se não existir ou for de outro usuário.</summary>
    Task<Recorrencia?> ObterAsync(Guid id, string usuarioId, CancellationToken ct = default);

    /// <summary>Despesas geradas pela recorrência (ocorrências ainda vinculadas).</summary>
    Task<List<Despesa>> DespesasDaAsync(Guid recorrenciaId, CancellationToken ct = default);

    /// <summary>Compras geradas pela recorrência (ocorrências ainda vinculadas), com as parcelas.</summary>
    Task<List<Compra>> ComprasDaAsync(Guid recorrenciaId, CancellationToken ct = default);

    /// <summary>Receitas geradas pela recorrência (ocorrências ainda vinculadas).</summary>
    Task<List<Receita>> ReceitasDaAsync(Guid recorrenciaId, CancellationToken ct = default);

    /// <summary>Meses que já têm ocorrência, por recorrência do usuário (despesas, compras e receitas).</summary>
    Task<Dictionary<Guid, HashSet<MesDeReferencia>>> MesesGeradosAsync(string usuarioId, CancellationToken ct = default);

    /// <summary>
    /// Data da ocorrência gravada mais próxima, de <paramref name="hoje"/> em diante, por recorrência do usuário
    /// (despesas, compras e receitas ainda vinculadas). Com <paramref name="recorrenciaId"/>, só dessa recorrência.
    /// Recorrência sem ocorrência gravada de hoje em diante não aparece.
    /// </summary>
    Task<Dictionary<Guid, DateOnly>> ProximasGravadasAsync(string usuarioId, DateOnly hoje, Guid? recorrenciaId = null,
        CancellationToken ct = default);

    /// <summary>
    /// Vencimento da fatura (1ª parcela) da compra gravada de menor data de <paramref name="hoje"/> em diante, por
    /// compra recorrente do usuário (ainda vinculada). Com <paramref name="recorrenciaId"/>, só dessa recorrência.
    /// </summary>
    Task<Dictionary<Guid, DateOnly>> ProximasFaturasGravadasAsync(string usuarioId, DateOnly hoje,
        Guid? recorrenciaId = null, CancellationToken ct = default);

    void Adicionar(Recorrencia recorrencia);
    void Remover(Recorrencia recorrencia);
    void AdicionarOcorrencia(Despesa despesa);
    void AdicionarOcorrencia(Compra compra);
    void AdicionarOcorrencia(Receita receita);
    void RemoverOcorrencia(Despesa despesa);
    void RemoverOcorrencia(Compra compra);
    void RemoverOcorrencia(Receita receita);

    /// <summary>
    /// Salva. Falso se outra requisição gravou ao mesmo tempo a ocorrência de um mesmo mês (índice único
    /// recorrência + mês); nesse caso as inclusões pendentes são descartadas e nada é gravado.
    /// </summary>
    Task<bool> SalvarAsync(CancellationToken ct = default);
}

public enum ErroRecorrencia
{
    NaoEncontrada,
    TipoObrigatorio,
    TipoInvalido,
    TipoNaoPodeMudar,
    DescricaoVazia,
    DescricaoLonga,
    CategoriaObrigatoria,
    CategoriaInvalida,

    /// <summary>Receita fixa com categoria que não é de receita (ou não é visível ao usuário).</summary>
    CategoriaDeReceitaInvalida,
    RegraDoDiaInvalida,

    /// <summary>"Último dia útil" com o dia do mês informado: o dia não se aplica e é recusado.</summary>
    DiaNaoSeAplica,
    MesDeReferenciaInvalido,

    /// <summary>Mês de referência enviado numa despesa fixa ou compra recorrente.</summary>
    MesDeReferenciaSoParaReceita,
    ValorObrigatorio,
    ValorNaoPositivo,
    ValorComMaisDeDuasCasas,
    ValorAcimaDoMaximo,
    DiaObrigatorio,
    DiaInvalido,
    InicioObrigatorio,
    InicioAnteriorAoMesAtual,
    InicioNaoPodeMudar,
    FimAntesDoInicio,
    CartaoObrigatorio,
    CartaoInvalido,
    CartaoInativo,

    /// <summary>Outra requisição gerou ocorrências da mesma recorrência ao mesmo tempo.</summary>
    Conflito,
}

/// <summary>
/// Dados enviados ao criar ou editar uma recorrência. <see cref="Tipo"/> é "Despesa", "CompraCartao" ou "Receita".
/// <see cref="CartaoId"/> só vale para compra no cartão (é ignorado nos outros tipos).
/// <see cref="RegraDoDia"/>: "DiaFixo" (padrão, quando nulo) ou "UltimoDiaUtil"; no último dia útil,
/// <see cref="DiaDoMes"/> deve ficar nulo. <see cref="MesDeReferencia"/>: "MesmoMes" (padrão, quando nulo) ou
/// "MesSeguinte", só na receita fixa (nos outros tipos, qualquer valor é recusado).
/// </summary>
public sealed record DadosRecorrencia(string? Tipo, string? Descricao, Guid? CategoriaId, decimal? Valor, int? DiaDoMes,
    DateOnly? Inicio, DateOnly? Fim, Guid? CartaoId, string? RegraDoDia = null, string? MesDeReferencia = null);

/// <param name="MesesPulados">
/// Meses (AAAA-MM da ocorrência) de compras recorrentes que não foram geradas porque cairiam numa fatura já paga.
/// </param>
public sealed record ResultadoRecorrencia(Recorrencia? Recorrencia, ErroRecorrencia? Erro,
    IReadOnlyList<MesDeReferencia> MesesPulados)
{
    public bool Sucesso => Erro is null;
    public static ResultadoRecorrencia Ok(Recorrencia? r = null, IReadOnlyList<MesDeReferencia>? pulados = null) =>
        new(r, null, pulados ?? []);
    public static ResultadoRecorrencia Falha(ErroRecorrencia erro) => new(null, erro, []);
}

/// <summary>
/// Recorrências: o modelo e a geração das ocorrências (despesas ou compras de 1 parcela reais, ligadas a ela).
/// </summary>
/// <remarks>
/// Geração: as ocorrências existem do mês do início até o mês atual + <see cref="Recorrencia.MesesDaJanela"/>
/// (inclusive). Na criação, a partir do início (que não é anterior ao mês atual). Na edição e na garantia sob
/// demanda, só ocorrências com data DEPOIS de hoje: um mês que ficou sem ocorrência (futura removida pela edição
/// com um dia que já passou, cartão inativo, fatura paga) não é preenchido com data de hoje ou do passado.
/// Compra recorrente com cartão inativo não
/// gera; ocorrência que cairia numa fatura já paga é pulada.
/// </remarks>
public class RecorrenciaService(IRecorrenciaRepositorio repositorio, ICategoriaRepositorio categorias,
    ICartaoRepositorio cartoes, IPagamentoFaturaRepositorio pagamentosDeFatura)
{
    public Task<List<Recorrencia>> ListarAsync(string usuarioId, CancellationToken ct = default) =>
        repositorio.ListarAsync(usuarioId, ct);

    public Task<Recorrencia?> ObterAsync(Guid id, string usuarioId, CancellationToken ct = default) =>
        repositorio.ObterAsync(id, usuarioId, ct);

    /// <summary>
    /// Próxima ocorrência de cada recorrência do usuário (ou só de <paramref name="recorrenciaId"/>): a ocorrência
    /// GRAVADA de menor data de <paramref name="hoje"/> em diante; sem nenhuma gravada, o cálculo pela regra
    /// (<see cref="Recorrencia.ProximaOcorrencia"/>, ex.: início além da janela). Nulo se não houver mais.
    /// </summary>
    public async Task<Dictionary<Guid, DateOnly?>> ProximasOcorrenciasAsync(string usuarioId,
        IEnumerable<Recorrencia> recorrencias, DateOnly hoje, Guid? recorrenciaId = null, CancellationToken ct = default)
    {
        var gravadas = await repositorio.ProximasGravadasAsync(usuarioId, hoje, recorrenciaId, ct);
        return recorrencias.ToDictionary(r => r.Id,
            r => gravadas.TryGetValue(r.Id, out var data) ? data : r.ProximaOcorrencia(hoje));
    }

    /// <summary>
    /// Vencimento da fatura da próxima ocorrência de cada compra recorrente (as de outros tipos não aparecem): o da
    /// compra GRAVADA de menor data de <paramref name="hoje"/> em diante (com um eventual ajuste manual); sem nenhuma
    /// gravada, o calculado pela regra de fatura do cartão a partir de <paramref name="proximas"/>. Nulo se não houver
    /// próxima ocorrência.
    /// </summary>
    public async Task<Dictionary<Guid, DateOnly?>> ProximasFaturasAsync(string usuarioId,
        IEnumerable<Recorrencia> recorrencias, IReadOnlyDictionary<Guid, DateOnly?> proximas, DateOnly hoje,
        Guid? recorrenciaId = null, CancellationToken ct = default)
    {
        var deCompra = recorrencias.Where(r => r.Tipo == TipoRecorrencia.CompraCartao).ToList();
        if (deCompra.Count == 0) return [];

        var gravadas = await repositorio.ProximasFaturasGravadasAsync(usuarioId, hoje, recorrenciaId, ct);
        var doUsuario = await cartoes.ListarAsync(usuarioId, somenteAtivos: false, ct);
        return deCompra.ToDictionary(r => r.Id, r =>
        {
            if (gravadas.TryGetValue(r.Id, out var vencimento)) return vencimento;
            if (proximas.GetValueOrDefault(r.Id) is not { } data) return (DateOnly?)null;
            return doUsuario.FirstOrDefault(c => c.Id == r.CartaoId)?.VencimentoDaFatura(data);
        });
    }

    /// <summary>Cria a recorrência e gera as ocorrências da janela. <paramref name="hoje"/> é a data local do usuário.</summary>
    public async Task<ResultadoRecorrencia> CriarAsync(string usuarioId, DadosRecorrencia dados, DateOnly hoje,
        CancellationToken ct = default)
    {
        var v = await ValidarAsync(usuarioId, dados, hoje, atual: null, ct);
        if (v.Erro is { } erro) return ResultadoRecorrencia.Falha(erro);

        var recorrencia = Recorrencia.Criar(usuarioId, v.Tipo, dados.Descricao!, dados.CategoriaId!.Value,
            dados.Valor!.Value, v.Regra, dados.DiaDoMes, dados.Inicio!.Value, dados.Fim, v.Cartao?.Id, v.Referencia);
        repositorio.Adicionar(recorrencia);
        var geracao = await GerarAsync(recorrencia, new HashSet<MesDeReferencia>(), hoje, v.Cartao, ct);
        if (!await repositorio.SalvarAsync(ct)) return ResultadoRecorrencia.Falha(ErroRecorrencia.Conflito);
        return ResultadoRecorrencia.Ok(recorrencia, geracao.Pulados);
    }

    /// <summary>
    /// "Repetir todo mês" na receita: a <paramref name="receita"/> nova (já validada, ainda não gravada) vira a
    /// PRIMEIRA ocorrência de uma receita fixa criada com os dados dela; as próximas são geradas a partir do mês
    /// seguinte até o fim da janela. Tudo é gravado numa só operação (nada fica gravado se falhar).
    /// </summary>
    public Task<FalhaRepeticao?> CriarComPrimeiraOcorrenciaAsync(Receita receita, RegrasDeRepeticao.Regras regras,
        DateOnly? fim, DateOnly hoje, CancellationToken ct = default)
    {
        var recorrencia = NovaAPartirDe(receita.UsuarioId, TipoRecorrencia.Receita, receita.Descricao,
            receita.CategoriaId, receita.Valor, receita.Data, regras, fim, cartaoId: null);
        var mes = MesDeReferencia.De(receita.Data);
        receita.VincularComoPrimeiraOcorrencia(recorrencia, mes);
        repositorio.AdicionarOcorrencia(receita);
        return GravarComPrimeiraAsync(recorrencia, mes, cartao: null, hoje, ct);
    }

    /// <summary>"Repetir todo mês" na despesa: como na receita; as próximas nascem pendentes.</summary>
    public Task<FalhaRepeticao?> CriarComPrimeiraOcorrenciaAsync(Despesa despesa, RegrasDeRepeticao.Regras regras,
        DateOnly? fim, DateOnly hoje, CancellationToken ct = default)
    {
        var recorrencia = NovaAPartirDe(despesa.UsuarioId, TipoRecorrencia.Despesa, despesa.Descricao,
            despesa.CategoriaId, despesa.Valor, despesa.Vencimento, regras, fim, cartaoId: null);
        var mes = MesDeReferencia.De(despesa.Vencimento);
        despesa.VincularComoPrimeiraOcorrencia(recorrencia, mes);
        repositorio.AdicionarOcorrencia(despesa);
        return GravarComPrimeiraAsync(recorrencia, mes, cartao: null, hoje, ct);
    }

    /// <summary>
    /// "Repetir todo mês" na compra à vista no <paramref name="cartao"/>: como na receita. A fatura da compra é a
    /// dela (inclusive um ajuste manual do mês da fatura); a das próximas segue a regra do cartão.
    /// </summary>
    public Task<FalhaRepeticao?> CriarComPrimeiraOcorrenciaAsync(Compra compra, Cartao cartao,
        RegrasDeRepeticao.Regras regras, DateOnly? fim, DateOnly hoje, CancellationToken ct = default)
    {
        var recorrencia = NovaAPartirDe(compra.UsuarioId, TipoRecorrencia.CompraCartao, compra.Descricao,
            compra.CategoriaId, compra.Valor, compra.DataCompra, regras, fim, cartao.Id);
        var mes = MesDeReferencia.De(compra.DataCompra);
        compra.VincularComoPrimeiraOcorrencia(recorrencia, mes);
        repositorio.AdicionarOcorrencia(compra);
        return GravarComPrimeiraAsync(recorrencia, mes, cartao, hoje, ct);
    }

    /// <summary>
    /// Recorrência nascida de um lançamento: dia = dia da <paramref name="data"/> (no dia fixo), início = 1º dia do
    /// mês da data, fim = "repetir até".
    /// </summary>
    private static Recorrencia NovaAPartirDe(string usuarioId, TipoRecorrencia tipo, string descricao, Guid categoriaId,
        decimal valor, DateOnly data, RegrasDeRepeticao.Regras regras, DateOnly? fim, Guid? cartaoId) =>
        Recorrencia.Criar(usuarioId, tipo, descricao, categoriaId, valor, regras.Regra,
            regras.Regra == RegraDoDia.DiaFixo ? data.Day : null, MesDeReferencia.De(data).PrimeiroDia, fim, cartaoId,
            regras.Referencia);

    private async Task<FalhaRepeticao?> GravarComPrimeiraAsync(Recorrencia recorrencia, MesDeReferencia mesDaPrimeira,
        Cartao? cartao, DateOnly hoje, CancellationToken ct)
    {
        repositorio.Adicionar(recorrencia);
        // O mês da primeira já tem ocorrência (o próprio lançamento): a geração nunca duplica esse mês.
        await GerarAsync(recorrencia, new HashSet<MesDeReferencia> { mesDaPrimeira }, hoje, cartao, ct);
        return await repositorio.SalvarAsync(ct) ? null : new FalhaRepeticao(ErroRepeticao.Conflito);
    }

    /// <summary>
    /// Edita a recorrência. Tipo e início não mudam. As ocorrências FUTURAS (data depois de
    /// <paramref name="hoje"/>) são removidas e geradas de novo com os dados novos, menos as ajustadas à mão,
    /// as de fatura paga (parcela travada), as despesas já pagas e as receitas já recebidas. As de hoje e do passado
    /// não mudam. A regra do dia e o mês de referência novos também só valem para essas futuras regeradas.
    /// </summary>
    public async Task<ResultadoRecorrencia> EditarAsync(Guid id, string usuarioId, DadosRecorrencia dados,
        DateOnly hoje, CancellationToken ct = default)
    {
        var recorrencia = await repositorio.ObterAsync(id, usuarioId, ct);
        if (recorrencia is null) return ResultadoRecorrencia.Falha(ErroRecorrencia.NaoEncontrada);

        var v = await ValidarAsync(usuarioId, dados, hoje, atual: recorrencia, ct);
        if (v.Erro is { } erro) return ResultadoRecorrencia.Falha(erro);

        recorrencia.Alterar(dados.Descricao!, dados.CategoriaId!.Value, dados.Valor!.Value, v.Regra, dados.DiaDoMes,
            dados.Fim, v.Cartao?.Id, v.Referencia);

        var mantidos = new HashSet<MesDeReferencia>();
        foreach (var despesa in await repositorio.DespesasDaAsync(recorrencia.Id, ct))
        {
            if (despesa.Vencimento > hoje && !despesa.AjustadaManualmente && !Preservada(despesa))
                repositorio.RemoverOcorrencia(despesa);
            else if (despesa.MesOcorrencia is { } mes) mantidos.Add(mes);
        }
        foreach (var compra in await repositorio.ComprasDaAsync(recorrencia.Id, ct))
        {
            if (compra.DataCompra > hoje && !compra.AjustadaManualmente && !compra.TemParcelaTravada)
                repositorio.RemoverOcorrencia(compra);
            else if (compra.MesOcorrencia is { } mes) mantidos.Add(mes);
        }
        foreach (var receita in await repositorio.ReceitasDaAsync(recorrencia.Id, ct))
        {
            if (receita.Data > hoje && !receita.AjustadaManualmente && !Preservada(receita))
                repositorio.RemoverOcorrencia(receita);
            else if (receita.MesOcorrencia is { } mes) mantidos.Add(mes);
        }

        // Se o novo dia já passou neste mês, a futura removida não é substituída: a próxima é a do mês seguinte.
        var geracao = await GerarAsync(recorrencia, mantidos, hoje, v.Cartao, ct, somenteDepoisDeHoje: true);
        if (!await repositorio.SalvarAsync(ct)) return ResultadoRecorrencia.Falha(ErroRecorrencia.Conflito);
        return ResultadoRecorrencia.Ok(recorrencia, geracao.Pulados);
    }

    /// <summary>
    /// Exclui a recorrência. Remove as ocorrências FUTURAS (data depois de <paramref name="hoje"/>), inclusive as
    /// ajustadas à mão, menos as de fatura paga e as despesas já pagas; as demais (hoje e passado) ficam como
    /// lançamentos normais, sem vínculo.
    /// </summary>
    public async Task<ResultadoRecorrencia> ExcluirAsync(Guid id, string usuarioId, DateOnly hoje,
        CancellationToken ct = default)
    {
        var recorrencia = await repositorio.ObterAsync(id, usuarioId, ct);
        if (recorrencia is null) return ResultadoRecorrencia.Falha(ErroRecorrencia.NaoEncontrada);

        foreach (var despesa in await repositorio.DespesasDaAsync(recorrencia.Id, ct))
        {
            if (despesa.Vencimento > hoje && !Preservada(despesa)) repositorio.RemoverOcorrencia(despesa);
            else despesa.Desvincular();
        }
        foreach (var compra in await repositorio.ComprasDaAsync(recorrencia.Id, ct))
        {
            if (compra.DataCompra > hoje && !compra.TemParcelaTravada) repositorio.RemoverOcorrencia(compra);
            else compra.Desvincular();
        }
        foreach (var receita in await repositorio.ReceitasDaAsync(recorrencia.Id, ct))
        {
            if (receita.Data > hoje && !Preservada(receita)) repositorio.RemoverOcorrencia(receita);
            else receita.Desvincular();
        }

        repositorio.Remover(recorrencia);
        await repositorio.SalvarAsync(ct);
        return ResultadoRecorrencia.Ok();
    }

    /// <summary>
    /// Garante (de forma idempotente) as ocorrências de todas as recorrências do usuário até o fim da janela
    /// (mês de <paramref name="hoje"/> + 24). Uma colisão com outra requisição concorrente é ignorada: a outra já
    /// gravou as mesmas ocorrências. Devolve quantas ocorrências foram criadas.
    /// </summary>
    public async Task<int> GarantirOcorrenciasAsync(string usuarioId, DateOnly hoje, CancellationToken ct = default)
    {
        var recorrencias = await repositorio.ListarAsync(usuarioId, ct);
        if (recorrencias.Count == 0) return 0;

        var gerados = await repositorio.MesesGeradosAsync(usuarioId, ct);
        var doUsuario = recorrencias.Any(r => r.Tipo == TipoRecorrencia.CompraCartao)
            ? await cartoes.ListarAsync(usuarioId, somenteAtivos: false, ct)
            : [];

        var criadas = 0;
        foreach (var recorrencia in recorrencias)
        {
            var cartao = doUsuario.FirstOrDefault(c => c.Id == recorrencia.CartaoId);
            var existentes = gerados.GetValueOrDefault(recorrencia.Id) ?? [];
            criadas += (await GerarAsync(recorrencia, existentes, hoje, cartao, ct, somenteDepoisDeHoje: true)).Criadas;
        }

        if (criadas == 0) return 0;
        return await repositorio.SalvarAsync(ct) ? criadas : 0;
    }

    /// <summary>Despesa paga não é apagada nem regerada pela recorrência: seria perder o pagamento.</summary>
    private static bool Preservada(Despesa despesa) => despesa.Status == StatusDespesa.Paga;

    /// <summary>Receita recebida não é apagada nem regerada pela recorrência: seria perder o recebimento.</summary>
    private static bool Preservada(Receita receita) => receita.Status == StatusReceita.Recebida;

    private sealed record Geracao(int Criadas, List<MesDeReferencia> Pulados);

    /// <summary>
    /// Gera as ocorrências que faltam do mês atual até o fim da janela, fora dos meses <paramref name="existentes"/>.
    /// </summary>
    /// <param name="somenteDepoisDeHoje">
    /// Edição e garantia sob demanda: não gera ocorrência com data de hoje ou anterior. Na criação (falso), gera
    /// desde o início, inclusive as deste mês que já passaram.
    /// </param>
    private async Task<Geracao> GerarAsync(Recorrencia recorrencia, ISet<MesDeReferencia> existentes, DateOnly hoje,
        Cartao? cartao, CancellationToken ct, bool somenteDepoisDeHoje = false)
    {
        var pulados = new List<MesDeReferencia>();
        var criadas = 0;
        if (recorrencia.Tipo == TipoRecorrencia.CompraCartao && cartao is not { Ativo: true }) return new(0, pulados);

        HashSet<MesDeReferencia>? pagos = null;
        foreach (var (mes, data) in recorrencia.Ocorrencias(MesDeReferencia.De(hoje), Recorrencia.LimiteDaJanela(hoje)))
        {
            if (existentes.Contains(mes)) continue;
            if (somenteDepoisDeHoje && data <= hoje) continue;
            switch (recorrencia.Tipo)
            {
                case TipoRecorrencia.Despesa:
                    repositorio.AdicionarOcorrencia(Despesa.CriarOcorrencia(recorrencia, mes, data));
                    criadas++;
                    break;
                case TipoRecorrencia.CompraCartao:
                    var compra = Compra.CriarOcorrencia(recorrencia, mes, data, cartao!);
                    pagos ??= (await pagamentosDeFatura.MesesPagosAsync(cartao!.Id, ct)).ToHashSet();
                    if (compra.Parcelas.Any(p => pagos.Contains(p.MesFatura)))
                    {
                        pulados.Add(mes);
                        continue;
                    }
                    repositorio.AdicionarOcorrencia(compra);
                    criadas++;
                    break;
                case TipoRecorrencia.Receita:
                    repositorio.AdicionarOcorrencia(Receita.CriarOcorrencia(recorrencia, mes, data));
                    criadas++;
                    break;
            }
        }
        return new(criadas, pulados);
    }

    private sealed record Validacao(ErroRecorrencia? Erro, TipoRecorrencia Tipo = default, Cartao? Cartao = null,
        RegraDoDia Regra = RegraDoDia.DiaFixo, ReferenciaDaReceita Referencia = ReferenciaDaReceita.MesmoMes);

    public static bool TentarLerTipo(string? texto, out TipoRecorrencia tipo)
    {
        tipo = default;
        var t = texto?.Trim();
        if (string.IsNullOrEmpty(t) || int.TryParse(t, out _)) return false;
        return Enum.TryParse(t, ignoreCase: true, out tipo) && Enum.IsDefined(tipo);
    }

    /// <param name="atual">A recorrência sendo editada; nulo na criação.</param>
    private async Task<Validacao> ValidarAsync(string usuarioId, DadosRecorrencia dados, DateOnly hoje,
        Recorrencia? atual, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(dados.Tipo)) return new(ErroRecorrencia.TipoObrigatorio);
        if (!TentarLerTipo(dados.Tipo, out var tipo)) return new(ErroRecorrencia.TipoInvalido);
        if (atual is not null && tipo != atual.Tipo) return new(ErroRecorrencia.TipoNaoPodeMudar);

        if (!Recorrencia.DescricaoValida(dados.Descricao)) return new(ErroRecorrencia.DescricaoVazia);
        if (!Recorrencia.DescricaoCabe(dados.Descricao!)) return new(ErroRecorrencia.DescricaoLonga);
        if (dados.CategoriaId is not { } categoriaId || categoriaId == Guid.Empty)
            return new(ErroRecorrencia.CategoriaObrigatoria);
        if (dados.Valor is not { } valor) return new(ErroRecorrencia.ValorObrigatorio);
        switch (Recorrencia.ValidarValor(valor))
        {
            case ErroValor.NaoPositivo: return new(ErroRecorrencia.ValorNaoPositivo);
            case ErroValor.MaisDeDuasCasas: return new(ErroRecorrencia.ValorComMaisDeDuasCasas);
            case ErroValor.AcimaDoMaximo: return new(ErroRecorrencia.ValorAcimaDoMaximo);
        }

        // Regra do dia: sem o campo, dia fixo. No último dia útil, o dia do mês não se aplica e é recusado.
        var regra = RegraDoDia.DiaFixo;
        if (dados.RegraDoDia is not null && !Recorrencia.TentarLerRegra(dados.RegraDoDia, out regra))
            return new(ErroRecorrencia.RegraDoDiaInvalida);
        if (regra == RegraDoDia.DiaFixo)
        {
            if (dados.DiaDoMes is not { } dia) return new(ErroRecorrencia.DiaObrigatorio);
            if (!Recorrencia.DiaValido(dia)) return new(ErroRecorrencia.DiaInvalido);
        }
        else if (dados.DiaDoMes is not null) return new(ErroRecorrencia.DiaNaoSeAplica);

        // Mês de referência: só na receita fixa; sem o campo, o mesmo mês da data.
        var referencia = ReferenciaDaReceita.MesmoMes;
        if (dados.MesDeReferencia is not null)
        {
            if (tipo != TipoRecorrencia.Receita) return new(ErroRecorrencia.MesDeReferenciaSoParaReceita);
            if (!Recorrencia.TentarLerReferencia(dados.MesDeReferencia, out referencia))
                return new(ErroRecorrencia.MesDeReferenciaInvalido);
        }

        if (dados.Inicio is not { } inicio) return new(ErroRecorrencia.InicioObrigatorio);
        if (atual is not null)
        {
            if (inicio != atual.Inicio) return new(ErroRecorrencia.InicioNaoPodeMudar);
        }
        else if (!Recorrencia.InicioValido(inicio, hoje)) return new(ErroRecorrencia.InicioAnteriorAoMesAtual);
        if (!Recorrencia.FimValido(inicio, dados.Fim)) return new(ErroRecorrencia.FimAntesDoInicio);

        Cartao? cartao = null;
        if (tipo == TipoRecorrencia.CompraCartao)
        {
            if (dados.CartaoId is not { } cartaoId || cartaoId == Guid.Empty)
                return new(ErroRecorrencia.CartaoObrigatorio);
            // Cartão de outro usuário é tratado como inexistente.
            cartao = await cartoes.ObterAsync(cartaoId, usuarioId, ct);
            if (cartao is null) return new(ErroRecorrencia.CartaoInvalido);
            if (!cartao.Ativo) return new(ErroRecorrencia.CartaoInativo);
        }

        // Só vale categoria visível ao usuário (padrão ou dele): de receita na receita fixa, de despesa nos outros.
        var categoria = await categorias.ObterVisivelAsync(categoriaId, usuarioId, ct);
        if (tipo == TipoRecorrencia.Receita)
        {
            if (categoria is null || categoria.Tipo != TipoCategoria.Receita)
                return new(ErroRecorrencia.CategoriaDeReceitaInvalida);
        }
        else if (categoria is null || categoria.Tipo != TipoCategoria.Despesa)
            return new(ErroRecorrencia.CategoriaInvalida);

        return new(null, tipo, cartao, regra, referencia);
    }
}
