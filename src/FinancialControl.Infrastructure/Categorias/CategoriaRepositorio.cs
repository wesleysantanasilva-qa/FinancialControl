using FinancialControl.Application.Categorias;
using FinancialControl.Domain.Categorias;
using Microsoft.EntityFrameworkCore;

namespace FinancialControl.Infrastructure.Categorias;

public class CategoriaRepositorio(AppDbContext db) : ICategoriaRepositorio
{
    private IQueryable<Categoria> Visiveis(string usuarioId) =>
        db.Categorias.Where(c => c.Padrao || c.UsuarioId == usuarioId);

    public Task<List<Categoria>> ListarVisiveisAsync(string usuarioId, CancellationToken ct = default) =>
        Visiveis(usuarioId).OrderBy(c => c.Tipo).ThenByDescending(c => c.Padrao).ThenBy(c => c.Nome).ToListAsync(ct);

    public Task<Categoria?> ObterVisivelAsync(Guid id, string usuarioId, CancellationToken ct = default) =>
        Visiveis(usuarioId).FirstOrDefaultAsync(c => c.Id == id, ct);

    public Task<bool> NomeEmUsoAsync(string usuarioId, TipoCategoria tipo, string nomeNormalizado, Guid? ignorarId,
        CancellationToken ct = default) =>
        Visiveis(usuarioId).AnyAsync(c =>
            c.Tipo == tipo && c.NomeNormalizado == nomeNormalizado && (ignorarId == null || c.Id != ignorarId), ct);

    public void Adicionar(Categoria categoria) => db.Categorias.Add(categoria);

    public void Remover(Categoria categoria) => db.Categorias.Remove(categoria);

    public Task SalvarAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

/// <summary>
/// Uma categoria está em uso quando há lançamentos ligados a ela (por enquanto, só receitas).
/// Quando as despesas chegarem, esta consulta passa a verificá-las também.
/// </summary>
public class UsoDeCategoria(AppDbContext db) : IUsoDeCategoria
{
    public Task<bool> EmUsoAsync(Guid categoriaId, CancellationToken ct = default) =>
        db.Receitas.AnyAsync(r => r.CategoriaId == categoriaId, ct);
}
