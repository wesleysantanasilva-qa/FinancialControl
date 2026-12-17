using FinancialControl.Application.Receitas;
using FinancialControl.Domain.Receitas;
using Microsoft.EntityFrameworkCore;

namespace FinancialControl.Infrastructure.Receitas;

public class ReceitaRepositorio(AppDbContext db) : IReceitaRepositorio
{
    public Task<List<Receita>> ListarAsync(string usuarioId, int? ano, int? mes, CancellationToken ct = default)
    {
        var consulta = db.Receitas.Where(r => r.UsuarioId == usuarioId);
        if (ano is { } a && mes is { } m)
        {
            var inicio = new DateOnly(a, m, 1);
            var fim = inicio.AddMonths(1);
            consulta = consulta.Where(r => r.Data >= inicio && r.Data < fim);
        }
        return consulta.OrderBy(r => r.Data).ThenBy(r => r.Descricao).ToListAsync(ct);
    }

    public Task<Receita?> ObterAsync(Guid id, string usuarioId, CancellationToken ct = default) =>
        db.Receitas.FirstOrDefaultAsync(r => r.Id == id && r.UsuarioId == usuarioId, ct);

    public void Adicionar(Receita receita) => db.Receitas.Add(receita);

    public void Remover(Receita receita) => db.Receitas.Remove(receita);

    public Task SalvarAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}
