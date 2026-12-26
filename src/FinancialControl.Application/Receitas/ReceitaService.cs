using FinancialControl.Application.Categorias;
using FinancialControl.Application.Recorrencias;
using FinancialControl.Domain.Categorias;
using FinancialControl.Domain.Receitas;
using FinancialControl.Domain.Recorrencias;
using FinancialControl.Domain.Saldos;

namespace FinancialControl.Application.Receitas;

public interface IReceitaRepositorio
{
    /// <summary>
    /// Receitas do usuário, opcionalmente só as do mês informado. O mês é o de referência da receita
    /// ou, sem ele, o mês da data.
    /// </summary>
    Task<List<Receita>> ListarAsync(string usuarioId, int? ano, int? mes, CancellationToken ct = default);

    /// <summary>Uma receita do usuário; nulo se não existir ou for de outro usuário.</summary>
    Task<Receita?> ObterAsync(Guid id, string usuarioId, CancellationToken ct = default);

    void Adicionar(Receita receita);
    void Remover(Receita receita);
    Task SalvarAsync(CancellationToken ct = default);
}

public enum ErroReceita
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
    StatusInvalido,
    MesReferenciaInvalido,

    /// <summary>"Repetir todo mês" recusado: o motivo está em <see cref="ResultadoReceita.Repeticao"/>.</summary>
    Repeticao,

    /// <summary>Ocorrência de receita fixa não é excluída sozinha: exclua ou edite a recorrência.</summary>
    OcorrenciaDeRecorrencia,
}

/// <summary>
/// Dados enviados ao criar ou editar uma receita. Status nulo: prevista ao criar, mantido ao editar.
/// Mês de referência (AAAA-MM) nulo ou vazio: sem referência, vale o mês da data (ao editar, remove a referência).
/// </summary>
public sealed record DadosReceita(string? Descricao, Guid? CategoriaId, decimal? Valor, DateOnly? Data, string? Status,
    string? MesReferencia = null);

/// <param name="Repeticao">Motivo da recusa de "Repetir todo mês" (com <see cref="ErroReceita.Repeticao"/>).</param>
public sealed record ResultadoReceita(Receita? Receita, ErroReceita? Erro, FalhaRepeticao? Repeticao = null)
{
    public bool Sucesso => Erro is null;
    public static ResultadoReceita Ok(Receita? receita = null) => new(receita, null);
    public static ResultadoReceita Falha(ErroReceita erro) => new(null, erro);
    public static ResultadoReceita Falha(FalhaRepeticao falha) => new(null, ErroReceita.Repeticao, falha);
}

public class ReceitaService(IReceitaRepositorio repositorio, ICategoriaRepositorio categorias,
    RecorrenciaService recorrencias)
{
    public Task<List<Receita>> ListarAsync(string usuarioId, int? ano = null, int? mes = null,
        CancellationToken ct = default) =>
        repositorio.ListarAsync(usuarioId, ano, mes, ct);

    public Task<Receita?> ObterAsync(Guid id, string usuarioId, CancellationToken ct = default) =>
        repositorio.ObterAsync(id, usuarioId, ct);

    public Task<ResultadoReceita> CriarAsync(string usuarioId, DadosReceita dados, CancellationToken ct = default) =>
        CriarAsync(usuarioId, dados, DadosRepeticao.Nenhuma, hoje: null, ct);

    /// <summary>
    /// Cria a receita. Com "Repetir todo mês" (<paramref name="repeticao"/>), ela é a primeira ocorrência de uma
    /// receita fixa criada na mesma operação (ver <see cref="RegrasDeRepeticao.Validar"/>); o mês de referência dela
    /// define a regra da recorrência (mesmo mês ou mês seguinte). <paramref name="hoje"/> (data local do usuário) é
    /// obrigatório quando algum campo de repetição vem preenchido.
    /// </summary>
    public async Task<ResultadoReceita> CriarAsync(string usuarioId, DadosReceita dados, DadosRepeticao repeticao,
        DateOnly? hoje, CancellationToken ct = default)
    {
        if (await ValidarAsync(usuarioId, dados, ct) is { } erro)
            return ResultadoReceita.Falha(erro);

        var receita = Receita.Criar(usuarioId, dados.Descricao!, dados.CategoriaId!.Value, dados.Valor!.Value,
            dados.Data!.Value, LerStatus(dados.Status, StatusReceita.Prevista), LerMesReferencia(dados.MesReferencia));

        if (repeticao.TemAlgumCampo)
        {
            var dia = hoje ?? throw new ArgumentNullException(nameof(hoje), "Hoje é obrigatório para repetir.");
            var (regras, falha) = RegrasDeRepeticao.Validar(TipoRecorrencia.Receita, repeticao, receita.Data, dia,
                receita.MesReferencia);
            if (falha is not null) return ResultadoReceita.Falha(falha);
            if (await recorrencias.CriarComPrimeiraOcorrenciaAsync(receita, regras!, repeticao.RepetirAte, dia, ct)
                is { } conflito)
                return ResultadoReceita.Falha(conflito);
            return ResultadoReceita.Ok(receita);
        }

        repositorio.Adicionar(receita);
        await repositorio.SalvarAsync(ct);
        return ResultadoReceita.Ok(receita);
    }

    public async Task<ResultadoReceita> EditarAsync(Guid id, string usuarioId, DadosReceita dados,
        CancellationToken ct = default)
    {
        var receita = await repositorio.ObterAsync(id, usuarioId, ct);
        if (receita is null) return ResultadoReceita.Falha(ErroReceita.NaoEncontrada);
        if (await ValidarAsync(usuarioId, dados, ct) is { } erro)
            return ResultadoReceita.Falha(erro);

        receita.Alterar(dados.Descricao!, dados.CategoriaId!.Value, dados.Valor!.Value, dados.Data!.Value,
            LerStatus(dados.Status, receita.Status), LerMesReferencia(dados.MesReferencia));
        await repositorio.SalvarAsync(ct);
        return ResultadoReceita.Ok(receita);
    }

    public async Task<ResultadoReceita> ExcluirAsync(Guid id, string usuarioId, CancellationToken ct = default)
    {
        var receita = await repositorio.ObterAsync(id, usuarioId, ct);
        if (receita is null) return ResultadoReceita.Falha(ErroReceita.NaoEncontrada);
        if (receita.EhOcorrencia) return ResultadoReceita.Falha(ErroReceita.OcorrenciaDeRecorrencia);

        repositorio.Remover(receita);
        await repositorio.SalvarAsync(ct);
        return ResultadoReceita.Ok();
    }

    private static StatusReceita LerStatus(string? texto, StatusReceita padrao) =>
        texto is null ? padrao : Receita.TentarLerStatus(texto, out var status) ? status : padrao;

    /// <summary>Nulo ou só espaços: sem referência. Só chamado depois de <see cref="ValidarAsync"/>.</summary>
    private static MesDeReferencia? LerMesReferencia(string? texto) =>
        string.IsNullOrWhiteSpace(texto) ? null : MesDeReferencia.Ler(texto);

    private async Task<ErroReceita?> ValidarAsync(string usuarioId, DadosReceita dados,
        CancellationToken ct)
    {
        if (!Receita.DescricaoValida(dados.Descricao)) return ErroReceita.DescricaoVazia;
        if (dados.Descricao!.Trim().Length > Receita.TamanhoMaximoDescricao) return ErroReceita.DescricaoLonga;
        if (dados.CategoriaId is not { } categoriaId || categoriaId == Guid.Empty)
            return ErroReceita.CategoriaObrigatoria;
        if (dados.Valor is not { } valor) return ErroReceita.ValorObrigatorio;
        switch (Receita.ValidarValor(valor))
        {
            case ErroValor.NaoPositivo: return ErroReceita.ValorNaoPositivo;
            case ErroValor.MaisDeDuasCasas: return ErroReceita.ValorComMaisDeDuasCasas;
            case ErroValor.AcimaDoMaximo: return ErroReceita.ValorAcimaDoMaximo;
        }
        if (dados.Data is null) return ErroReceita.DataObrigatoria;
        if (dados.Status is not null && !Receita.TentarLerStatus(dados.Status, out _)) return ErroReceita.StatusInvalido;
        if (!string.IsNullOrWhiteSpace(dados.MesReferencia) && !MesDeReferencia.TentarLer(dados.MesReferencia, out _))
            return ErroReceita.MesReferenciaInvalido;

        // Só vale categoria de receita visível ao usuário (padrão ou dele).
        var categoria = await categorias.ObterVisivelAsync(categoriaId, usuarioId, ct);
        if (categoria is null || categoria.Tipo != TipoCategoria.Receita) return ErroReceita.CategoriaInvalida;

        return null;
    }
}
