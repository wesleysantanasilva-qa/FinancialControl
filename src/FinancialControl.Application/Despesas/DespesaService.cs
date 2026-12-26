using FinancialControl.Application.Categorias;
using FinancialControl.Application.Recorrencias;
using FinancialControl.Domain.Categorias;
using FinancialControl.Domain.Despesas;
using FinancialControl.Domain.Receitas;
using FinancialControl.Domain.Recorrencias;

namespace FinancialControl.Application.Despesas;

public interface IDespesaRepositorio
{
    /// <summary>Despesas do usuário, opcionalmente só as que vencem no mês informado.</summary>
    Task<List<Despesa>> ListarAsync(string usuarioId, int? ano, int? mes, CancellationToken ct = default);

    /// <summary>Uma despesa do usuário; nulo se não existir ou for de outro usuário.</summary>
    Task<Despesa?> ObterAsync(Guid id, string usuarioId, CancellationToken ct = default);

    void Adicionar(Despesa despesa);
    void Remover(Despesa despesa);
    Task SalvarAsync(CancellationToken ct = default);
}

public enum ErroDespesa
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
    VencimentoObrigatorio,
    DataPagamentoFutura,

    /// <summary>"Repetir todo mês" recusado: o motivo está em <see cref="ResultadoDespesa.Repeticao"/>.</summary>
    Repeticao,

    /// <summary>Ocorrência de recorrência não é excluída sozinha: exclua ou edite a recorrência.</summary>
    OcorrenciaDeRecorrencia,
}

/// <summary>Dados enviados ao criar ou editar uma despesa.</summary>
public sealed record DadosDespesa(string? Descricao, Guid? CategoriaId, decimal? Valor, DateOnly? Vencimento);

/// <param name="Repeticao">Motivo da recusa de "Repetir todo mês" (com <see cref="ErroDespesa.Repeticao"/>).</param>
public sealed record ResultadoDespesa(Despesa? Despesa, ErroDespesa? Erro, FalhaRepeticao? Repeticao = null)
{
    public bool Sucesso => Erro is null;
    public static ResultadoDespesa Ok(Despesa? despesa = null) => new(despesa, null);
    public static ResultadoDespesa Falha(ErroDespesa erro) => new(null, erro);
    public static ResultadoDespesa Falha(FalhaRepeticao falha) => new(null, ErroDespesa.Repeticao, falha);
}

public class DespesaService(IDespesaRepositorio repositorio, ICategoriaRepositorio categorias,
    RecorrenciaService recorrencias)
{
    public Task<List<Despesa>> ListarAsync(string usuarioId, int? ano = null, int? mes = null,
        CancellationToken ct = default) =>
        repositorio.ListarAsync(usuarioId, ano, mes, ct);

    public Task<Despesa?> ObterAsync(Guid id, string usuarioId, CancellationToken ct = default) =>
        repositorio.ObterAsync(id, usuarioId, ct);

    public Task<ResultadoDespesa> CriarAsync(string usuarioId, DadosDespesa dados, CancellationToken ct = default) =>
        CriarAsync(usuarioId, dados, DadosRepeticao.Nenhuma, hoje: null, ct);

    /// <summary>
    /// Cria a despesa (pendente). Com "Repetir todo mês" (<paramref name="repeticao"/>), ela é a primeira ocorrência
    /// de uma despesa fixa criada na mesma operação (ver <see cref="RegrasDeRepeticao.Validar"/>).
    /// <paramref name="hoje"/> (data local do usuário) é obrigatório quando algum campo de repetição vem preenchido.
    /// </summary>
    public async Task<ResultadoDespesa> CriarAsync(string usuarioId, DadosDespesa dados, DadosRepeticao repeticao,
        DateOnly? hoje, CancellationToken ct = default)
    {
        if (await ValidarAsync(usuarioId, dados, ct) is { } erro)
            return ResultadoDespesa.Falha(erro);

        var despesa = Despesa.Criar(usuarioId, dados.Descricao!, dados.CategoriaId!.Value, dados.Valor!.Value,
            dados.Vencimento!.Value);

        if (repeticao.TemAlgumCampo)
        {
            var dia = hoje ?? throw new ArgumentNullException(nameof(hoje), "Hoje é obrigatório para repetir.");
            var (regras, falha) = RegrasDeRepeticao.Validar(TipoRecorrencia.Despesa, repeticao, despesa.Vencimento, dia);
            if (falha is not null) return ResultadoDespesa.Falha(falha);
            if (await recorrencias.CriarComPrimeiraOcorrenciaAsync(despesa, regras!, repeticao.RepetirAte, dia, ct)
                is { } conflito)
                return ResultadoDespesa.Falha(conflito);
            return ResultadoDespesa.Ok(despesa);
        }

        repositorio.Adicionar(despesa);
        await repositorio.SalvarAsync(ct);
        return ResultadoDespesa.Ok(despesa);
    }

    public async Task<ResultadoDespesa> EditarAsync(Guid id, string usuarioId, DadosDespesa dados,
        CancellationToken ct = default)
    {
        var despesa = await repositorio.ObterAsync(id, usuarioId, ct);
        if (despesa is null) return ResultadoDespesa.Falha(ErroDespesa.NaoEncontrada);
        if (await ValidarAsync(usuarioId, dados, ct) is { } erro)
            return ResultadoDespesa.Falha(erro);

        despesa.Alterar(dados.Descricao!, dados.CategoriaId!.Value, dados.Valor!.Value, dados.Vencimento!.Value);
        await repositorio.SalvarAsync(ct);
        return ResultadoDespesa.Ok(despesa);
    }

    public async Task<ResultadoDespesa> ExcluirAsync(Guid id, string usuarioId, CancellationToken ct = default)
    {
        var despesa = await repositorio.ObterAsync(id, usuarioId, ct);
        if (despesa is null) return ResultadoDespesa.Falha(ErroDespesa.NaoEncontrada);
        if (despesa.EhOcorrencia) return ResultadoDespesa.Falha(ErroDespesa.OcorrenciaDeRecorrencia);

        repositorio.Remover(despesa);
        await repositorio.SalvarAsync(ct);
        return ResultadoDespesa.Ok();
    }

    /// <summary>
    /// Marca a despesa como paga. Sem data informada, usa <paramref name="hoje"/> (data local do usuário).
    /// </summary>
    public async Task<ResultadoDespesa> MarcarComoPagaAsync(Guid id, string usuarioId, DateOnly? dataPagamento,
        DateOnly hoje, CancellationToken ct = default)
    {
        var despesa = await repositorio.ObterAsync(id, usuarioId, ct);
        if (despesa is null) return ResultadoDespesa.Falha(ErroDespesa.NaoEncontrada);

        var data = dataPagamento ?? hoje;
        if (!Despesa.DataPagamentoValida(data, hoje)) return ResultadoDespesa.Falha(ErroDespesa.DataPagamentoFutura);

        despesa.MarcarComoPaga(data, hoje);
        await repositorio.SalvarAsync(ct);
        return ResultadoDespesa.Ok(despesa);
    }

    public async Task<ResultadoDespesa> DesfazerPagamentoAsync(Guid id, string usuarioId, CancellationToken ct = default)
    {
        var despesa = await repositorio.ObterAsync(id, usuarioId, ct);
        if (despesa is null) return ResultadoDespesa.Falha(ErroDespesa.NaoEncontrada);

        despesa.DesfazerPagamento();
        await repositorio.SalvarAsync(ct);
        return ResultadoDespesa.Ok(despesa);
    }

    private async Task<ErroDespesa?> ValidarAsync(string usuarioId, DadosDespesa dados, CancellationToken ct)
    {
        if (!Despesa.DescricaoValida(dados.Descricao)) return ErroDespesa.DescricaoVazia;
        if (dados.Descricao!.Trim().Length > Despesa.TamanhoMaximoDescricao) return ErroDespesa.DescricaoLonga;
        if (dados.CategoriaId is not { } categoriaId || categoriaId == Guid.Empty)
            return ErroDespesa.CategoriaObrigatoria;
        if (dados.Valor is not { } valor) return ErroDespesa.ValorObrigatorio;
        switch (Despesa.ValidarValor(valor))
        {
            case ErroValor.NaoPositivo: return ErroDespesa.ValorNaoPositivo;
            case ErroValor.MaisDeDuasCasas: return ErroDespesa.ValorComMaisDeDuasCasas;
            case ErroValor.AcimaDoMaximo: return ErroDespesa.ValorAcimaDoMaximo;
        }
        if (dados.Vencimento is null) return ErroDespesa.VencimentoObrigatorio;

        // Só vale categoria de despesa visível ao usuário (padrão ou dele).
        var categoria = await categorias.ObterVisivelAsync(categoriaId, usuarioId, ct);
        if (categoria is null || categoria.Tipo != TipoCategoria.Despesa) return ErroDespesa.CategoriaInvalida;

        return null;
    }
}
