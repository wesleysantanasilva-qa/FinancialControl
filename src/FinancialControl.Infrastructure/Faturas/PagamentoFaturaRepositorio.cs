using FinancialControl.Application.Faturas;
using FinancialControl.Domain.Faturas;
using FinancialControl.Domain.Saldos;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FinancialControl.Infrastructure.Faturas;

public class PagamentoFaturaRepositorio(AppDbContext db) : IPagamentoFaturaRepositorio
{
    public Task<List<PagamentoFatura>> ListarDoMesAsync(string usuarioId, MesDeReferencia mes,
        CancellationToken ct = default)
    {
        var primeiroDia = mes.PrimeiroDia;
        return db.PagamentosFatura.Where(p => p.UsuarioId == usuarioId && p.MesFatura == primeiroDia).ToListAsync(ct);
    }

    public Task<PagamentoFatura?> ObterAsync(Guid cartaoId, MesDeReferencia mes, CancellationToken ct = default)
    {
        var primeiroDia = mes.PrimeiroDia;
        return db.PagamentosFatura.FirstOrDefaultAsync(p => p.CartaoId == cartaoId && p.MesFatura == primeiroDia, ct);
    }

    public Task<bool> AlgumPagoAsync(Guid cartaoId, IReadOnlyCollection<MesDeReferencia> meses,
        CancellationToken ct = default)
    {
        var dias = meses.Select(m => m.PrimeiroDia).Distinct().ToList();
        return db.PagamentosFatura.AnyAsync(p => p.CartaoId == cartaoId && dias.Contains(p.MesFatura), ct);
    }

    public async Task<List<MesDeReferencia>> MesesPagosAsync(Guid cartaoId, CancellationToken ct = default)
    {
        var dias = await db.PagamentosFatura.Where(p => p.CartaoId == cartaoId).Select(p => p.MesFatura).ToListAsync(ct);
        return dias.Select(MesDeReferencia.De).ToList();
    }

    public Task<List<PagamentoFatura>> ListarDosCartoesAsync(string usuarioId, IReadOnlyCollection<Guid> cartaoIds,
        CancellationToken ct = default)
    {
        var ids = cartaoIds.ToList();
        return db.PagamentosFatura.Where(p => p.UsuarioId == usuarioId && ids.Contains(p.CartaoId)).ToListAsync(ct);
    }

    public void Adicionar(PagamentoFatura pagamento) => db.PagamentosFatura.Add(pagamento);

    public void Remover(PagamentoFatura pagamento) => db.PagamentosFatura.Remove(pagamento);

    public async Task<bool> SalvarAsync(CancellationToken ct = default)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return false;
        }
    }
}
