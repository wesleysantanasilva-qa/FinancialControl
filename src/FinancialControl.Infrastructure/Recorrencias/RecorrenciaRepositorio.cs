using FinancialControl.Application.Recorrencias;
using FinancialControl.Domain.Compras;
using FinancialControl.Domain.Despesas;
using FinancialControl.Domain.Receitas;
using FinancialControl.Domain.Recorrencias;
using FinancialControl.Domain.Saldos;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FinancialControl.Infrastructure.Recorrencias;

public class RecorrenciaRepositorio(AppDbContext db) : IRecorrenciaRepositorio
{
    public Task<List<Recorrencia>> ListarAsync(string usuarioId, CancellationToken ct = default) =>
        db.Recorrencias.Where(r => r.UsuarioId == usuarioId)
            .OrderBy(r => r.Descricao).ThenBy(r => r.Inicio).ThenBy(r => r.Id)
            .ToListAsync(ct);

    public Task<Recorrencia?> ObterAsync(Guid id, string usuarioId, CancellationToken ct = default) =>
        db.Recorrencias.FirstOrDefaultAsync(r => r.Id == id && r.UsuarioId == usuarioId, ct);

    public Task<List<Despesa>> DespesasDaAsync(Guid recorrenciaId, CancellationToken ct = default) =>
        db.Despesas.Where(d => d.RecorrenciaId == recorrenciaId).ToListAsync(ct);

    public Task<List<Compra>> ComprasDaAsync(Guid recorrenciaId, CancellationToken ct = default) =>
        db.Compras.Where(c => c.RecorrenciaId == recorrenciaId).Include(c => c.Parcelas).AsSplitQuery().ToListAsync(ct);

    public Task<List<Receita>> ReceitasDaAsync(Guid recorrenciaId, CancellationToken ct = default) =>
        db.Receitas.Where(r => r.RecorrenciaId == recorrenciaId).ToListAsync(ct);

    public async Task<Dictionary<Guid, HashSet<MesDeReferencia>>> MesesGeradosAsync(string usuarioId,
        CancellationToken ct = default)
    {
        var despesas = await db.Despesas
            .Where(d => d.UsuarioId == usuarioId && d.RecorrenciaId != null)
            .Select(d => new { d.RecorrenciaId, d.MesOcorrencia })
            .ToListAsync(ct);
        var compras = await db.Compras
            .Where(c => c.UsuarioId == usuarioId && c.RecorrenciaId != null)
            .Select(c => new { c.RecorrenciaId, c.MesOcorrencia })
            .ToListAsync(ct);
        var receitas = await db.Receitas
            .Where(r => r.UsuarioId == usuarioId && r.RecorrenciaId != null)
            .Select(r => new { r.RecorrenciaId, r.MesOcorrencia })
            .ToListAsync(ct);
        return despesas.Concat(compras).Concat(receitas)
            .Where(o => o.RecorrenciaId is not null && o.MesOcorrencia is not null)
            .GroupBy(o => o.RecorrenciaId!.Value)
            .ToDictionary(g => g.Key, g => g.Select(o => o.MesOcorrencia!.Value).ToHashSet());
    }

    public async Task<Dictionary<Guid, DateOnly>> ProximasGravadasAsync(string usuarioId, DateOnly hoje,
        Guid? recorrenciaId = null, CancellationToken ct = default)
    {
        var despesas = await db.Despesas
            .Where(d => d.UsuarioId == usuarioId && d.RecorrenciaId != null && d.Vencimento >= hoje
                && (recorrenciaId == null || d.RecorrenciaId == recorrenciaId))
            .GroupBy(d => d.RecorrenciaId!.Value)
            .Select(g => new { Id = g.Key, Data = g.Min(d => d.Vencimento) })
            .ToListAsync(ct);
        var compras = await db.Compras
            .Where(c => c.UsuarioId == usuarioId && c.RecorrenciaId != null && c.DataCompra >= hoje && c.EstornadaEm == null
                && (recorrenciaId == null || c.RecorrenciaId == recorrenciaId))
            .GroupBy(c => c.RecorrenciaId!.Value)
            .Select(g => new { Id = g.Key, Data = g.Min(c => c.DataCompra) })
            .ToListAsync(ct);
        var receitas = await db.Receitas
            .Where(r => r.UsuarioId == usuarioId && r.RecorrenciaId != null && r.Data >= hoje
                && (recorrenciaId == null || r.RecorrenciaId == recorrenciaId))
            .GroupBy(r => r.RecorrenciaId!.Value)
            .Select(g => new { Id = g.Key, Data = g.Min(r => r.Data) })
            .ToListAsync(ct);
        return despesas.Concat(compras).Concat(receitas)
            .GroupBy(o => o.Id)
            .ToDictionary(g => g.Key, g => g.Min(o => o.Data));
    }

    public async Task<Dictionary<Guid, DateOnly>> ProximasFaturasGravadasAsync(string usuarioId, DateOnly hoje,
        Guid? recorrenciaId = null, CancellationToken ct = default)
    {
        var compras = await db.Compras
            .Where(c => c.UsuarioId == usuarioId && c.RecorrenciaId != null && c.DataCompra >= hoje && c.EstornadaEm == null
                && (recorrenciaId == null || c.RecorrenciaId == recorrenciaId))
            .Include(c => c.Parcelas)
            .AsSplitQuery()
            .AsNoTracking()
            .ToListAsync(ct);
        return compras
            .GroupBy(c => c.RecorrenciaId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderBy(c => c.DataCompra).ThenBy(c => c.Id).First().VencimentoFatura!.Value);
    }

    public void Adicionar(Recorrencia recorrencia) => db.Recorrencias.Add(recorrencia);

    public void Remover(Recorrencia recorrencia) => db.Recorrencias.Remove(recorrencia);

    public void AdicionarOcorrencia(Despesa despesa) => db.Despesas.Add(despesa);

    public void AdicionarOcorrencia(Compra compra) => db.Compras.Add(compra);

    public void RemoverOcorrencia(Despesa despesa) => db.Despesas.Remove(despesa);

    public void RemoverOcorrencia(Compra compra) => db.Compras.Remove(compra);

    public void AdicionarOcorrencia(Receita receita) => db.Receitas.Add(receita);

    public void RemoverOcorrencia(Receita receita) => db.Receitas.Remove(receita);

    public async Task<bool> SalvarAsync(CancellationToken ct = default)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Outra requisição gravou a mesma ocorrência (recorrência + mês). Descarta o que estava pendente para
            // que o resto da requisição (as listas) siga com o que está no banco.
            foreach (var entrada in db.ChangeTracker.Entries().ToList())
                entrada.State = EntityState.Detached;
            return false;
        }
    }
}
