using FinancialControl.Application.Categorias;
using FinancialControl.Domain.Categorias;
using FinancialControl.Domain.Receitas;

namespace FinancialControl.Application.Receitas;

public interface IReceitaRepositorio
{
    /// <summary>Receitas do usuário, opcionalmente só as do mês informado.</summary>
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
}

/// <summary>Dados enviados ao criar ou editar uma receita. Status nulo: prevista ao criar, mantido ao editar.</summary>
public sealed record DadosReceita(string? Descricao, Guid? CategoriaId, decimal? Valor, DateOnly? Data, string? Status);

public sealed record ResultadoReceita(Receita? Receita, ErroReceita? Erro)
{
    public bool Sucesso => Erro is null;
    public static ResultadoReceita Ok(Receita? receita = null) => new(receita, null);
    public static ResultadoReceita Falha(ErroReceita erro) => new(null, erro);
}

public class ReceitaService(IReceitaRepositorio repositorio, ICategoriaRepositorio categorias)
{
    public Task<List<Receita>> ListarAsync(string usuarioId, int? ano = null, int? mes = null,
        CancellationToken ct = default) =>
        repositorio.ListarAsync(usuarioId, ano, mes, ct);

    public Task<Receita?> ObterAsync(Guid id, string usuarioId, CancellationToken ct = default) =>
        repositorio.ObterAsync(id, usuarioId, ct);

    public async Task<ResultadoReceita> CriarAsync(string usuarioId, DadosReceita dados, CancellationToken ct = default)
    {
        if (await ValidarAsync(usuarioId, dados, ct) is { } erro)
            return ResultadoReceita.Falha(erro);

        var receita = Receita.Criar(usuarioId, dados.Descricao!, dados.CategoriaId!.Value, dados.Valor!.Value,
            dados.Data!.Value, LerStatus(dados.Status, StatusReceita.Prevista));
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
            LerStatus(dados.Status, receita.Status));
        await repositorio.SalvarAsync(ct);
        return ResultadoReceita.Ok(receita);
    }

    public async Task<ResultadoReceita> ExcluirAsync(Guid id, string usuarioId, CancellationToken ct = default)
    {
        var receita = await repositorio.ObterAsync(id, usuarioId, ct);
        if (receita is null) return ResultadoReceita.Falha(ErroReceita.NaoEncontrada);

        repositorio.Remover(receita);
        await repositorio.SalvarAsync(ct);
        return ResultadoReceita.Ok();
    }

    private static StatusReceita LerStatus(string? texto, StatusReceita padrao) =>
        texto is null ? padrao : Receita.TentarLerStatus(texto, out var status) ? status : padrao;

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

        // Só vale categoria de receita visível ao usuário (padrão ou dele).
        var categoria = await categorias.ObterVisivelAsync(categoriaId, usuarioId, ct);
        if (categoria is null || categoria.Tipo != TipoCategoria.Receita) return ErroReceita.CategoriaInvalida;

        return null;
    }
}
