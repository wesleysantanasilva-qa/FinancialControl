using FinancialControl.Application.Faturas;
using FinancialControl.Domain.Faturas;
using Microsoft.EntityFrameworkCore;

namespace FinancialControl.Infrastructure.Faturas;

public class CreditoEstornoRepositorio(AppDbContext db) : ICreditoEstornoRepositorio
{
    public Task<List<CreditoEstorno>> ListarAsync(string usuarioId, IReadOnlyCollection<Guid> cartaoIds,
        CancellationToken ct = default)
    {
        var ids = cartaoIds.ToList();
        return db.CreditosEstorno.Where(c => c.UsuarioId == usuarioId && ids.Contains(c.CartaoId)).ToListAsync(ct);
    }
}
