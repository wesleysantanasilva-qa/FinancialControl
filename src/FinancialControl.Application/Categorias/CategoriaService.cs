using FinancialControl.Domain.Categorias;

namespace FinancialControl.Application.Categorias;

public interface ICategoriaRepositorio
{
    /// <summary>Categorias padrão mais as do usuário.</summary>
    Task<List<Categoria>> ListarVisiveisAsync(string usuarioId, CancellationToken ct = default);

    /// <summary>Uma categoria padrão ou do usuário; nulo se não existir ou for de outro usuário.</summary>
    Task<Categoria?> ObterVisivelAsync(Guid id, string usuarioId, CancellationToken ct = default);

    /// <summary>Há outra categoria visível ao usuário, do mesmo tipo, com esse nome normalizado?</summary>
    Task<bool> NomeEmUsoAsync(string usuarioId, TipoCategoria tipo, string nomeNormalizado, Guid? ignorarId,
        CancellationToken ct = default);

    void Adicionar(Categoria categoria);
    void Remover(Categoria categoria);
    Task SalvarAsync(CancellationToken ct = default);
}

/// <summary>Diz se uma categoria já é usada (por exemplo, por lançamentos).</summary>
public interface IUsoDeCategoria
{
    Task<bool> EmUsoAsync(Guid categoriaId, CancellationToken ct = default);
}

public enum ErroCategoria
{
    NaoEncontrada,
    NomeVazio,
    NomeRepetido,
    CategoriaPadrao,
    EmUso,
}

public sealed record ResultadoCategoria(Categoria? Categoria, ErroCategoria? Erro)
{
    public bool Sucesso => Erro is null;
    public static ResultadoCategoria Ok(Categoria? categoria = null) => new(categoria, null);
    public static ResultadoCategoria Falha(ErroCategoria erro, Categoria? categoria = null) => new(categoria, erro);
}

public class CategoriaService(ICategoriaRepositorio repositorio, IUsoDeCategoria uso)
{
    public Task<List<Categoria>> ListarAsync(string usuarioId, CancellationToken ct = default) =>
        repositorio.ListarVisiveisAsync(usuarioId, ct);

    public Task<Categoria?> ObterAsync(Guid id, string usuarioId, CancellationToken ct = default) =>
        repositorio.ObterVisivelAsync(id, usuarioId, ct);

    public async Task<ResultadoCategoria> CriarAsync(string usuarioId, string? nome, TipoCategoria tipo,
        CancellationToken ct = default)
    {
        if (!Categoria.NomeValido(nome)) return ResultadoCategoria.Falha(ErroCategoria.NomeVazio);
        if (await repositorio.NomeEmUsoAsync(usuarioId, tipo, Categoria.NormalizarNome(nome), null, ct))
            return ResultadoCategoria.Falha(ErroCategoria.NomeRepetido);

        var categoria = Categoria.CriarDoUsuario(usuarioId, nome!, tipo);
        repositorio.Adicionar(categoria);
        await repositorio.SalvarAsync(ct);
        return ResultadoCategoria.Ok(categoria);
    }

    public async Task<ResultadoCategoria> RenomearAsync(Guid id, string usuarioId, string? nome,
        CancellationToken ct = default)
    {
        var categoria = await repositorio.ObterVisivelAsync(id, usuarioId, ct);
        if (categoria is null) return ResultadoCategoria.Falha(ErroCategoria.NaoEncontrada);
        if (categoria.Padrao) return ResultadoCategoria.Falha(ErroCategoria.CategoriaPadrao);
        if (!Categoria.NomeValido(nome)) return ResultadoCategoria.Falha(ErroCategoria.NomeVazio, categoria);
        if (await repositorio.NomeEmUsoAsync(usuarioId, categoria.Tipo, Categoria.NormalizarNome(nome), id, ct))
            return ResultadoCategoria.Falha(ErroCategoria.NomeRepetido, categoria);

        categoria.Renomear(nome!);
        await repositorio.SalvarAsync(ct);
        return ResultadoCategoria.Ok(categoria);
    }

    public async Task<ResultadoCategoria> ExcluirAsync(Guid id, string usuarioId, CancellationToken ct = default)
    {
        var categoria = await repositorio.ObterVisivelAsync(id, usuarioId, ct);
        if (categoria is null) return ResultadoCategoria.Falha(ErroCategoria.NaoEncontrada);
        if (categoria.Padrao) return ResultadoCategoria.Falha(ErroCategoria.CategoriaPadrao);
        if (await uso.EmUsoAsync(id, ct)) return ResultadoCategoria.Falha(ErroCategoria.EmUso);

        repositorio.Remover(categoria);
        await repositorio.SalvarAsync(ct);
        return ResultadoCategoria.Ok();
    }
}
