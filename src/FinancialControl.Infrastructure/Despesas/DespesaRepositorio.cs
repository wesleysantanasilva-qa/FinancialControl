using FinancialControl.Application.Despesas;
using FinancialControl.Domain.Despesas;
using Microsoft.EntityFrameworkCore;

namespace FinancialControl.Infrastructure.Despesas;

public class DespesaRepositorio(AppDbContext db) : IDespesaRepositorio
{
    public Task<List<Despesa>> ListarAsync(string usuarioId, int? ano, int? mes, CancellationToken ct = default)
    {
        var consulta = db.Despesas.Where(d => d.UsuarioId == usuarioId);
        if (ano is { } a && mes is { } m)
        {
            var inicio = new DateOnly(a, m, 1);
            var fim = inicio.AddMonths(1);
            consulta = consulta.Where(d => d.Vencimento >= inicio && d.Vencimento < fim);
        }
        return consulta.OrderBy(d => d.Vencimento).ThenBy(d => d.Descricao).ToListAsync(ct);
    }

    public Task<Despesa?> ObterAsync(Guid id, string usuarioId, CancellationToken ct = default) =>
        db.Despesas.FirstOrDefaultAsync(d => d.Id == id && d.UsuarioId == usuarioId, ct);

    public void Adicionar(Despesa despesa) => db.Despesas.Add(despesa);

    public void Remover(Despesa despesa) => db.Despesas.Remove(despesa);

    public Task SalvarAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}
