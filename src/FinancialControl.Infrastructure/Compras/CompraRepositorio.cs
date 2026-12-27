using FinancialControl.Application.Compras;
using FinancialControl.Domain.Compras;
using FinancialControl.Domain.Faturas;
using FinancialControl.Domain.Saldos;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FinancialControl.Infrastructure.Compras;

public class CompraRepositorio(AppDbContext db) : ICompraRepositorio
{
    public Task<List<Compra>> ListarAsync(string usuarioId, MesDeReferencia? mesFatura, Guid? cartaoId,
        CancellationToken ct = default)
    {
        var consulta = db.Compras.Where(c => c.UsuarioId == usuarioId);
        if (mesFatura is { } mes)
        {
            var inicio = mes.PrimeiroDia;
            var fim = inicio.AddMonths(1);
            // Compra estornada sem parcelas (todas removidas) não tem mês de fatura: vale o mês da data da compra.
            consulta = consulta.Where(c => c.Parcelas.Any(p => p.Vencimento >= inicio && p.Vencimento < fim)
                || (!c.Parcelas.Any() && c.DataCompra >= inicio && c.DataCompra < fim));
        }
        if (cartaoId is { } id) consulta = consulta.Where(c => c.CartaoId == id);

        // Ordena pelo vencimento da 1ª parcela, como era o da fatura única antes do parcelamento. A compra estornada
        // sem parcelas (todas removidas) vai para o fim, pela data.
        return consulta
            .Include(c => c.Parcelas)
            .OrderBy(c => c.Parcelas.Where(p => p.Numero == 1).Select(p => (DateOnly?)p.Vencimento).FirstOrDefault()
                ?? DateOnly.MaxValue)
            .ThenBy(c => c.DataCompra).ThenBy(c => c.Descricao).ThenBy(c => c.Id)
            .AsSplitQuery()
            .ToListAsync(ct);
    }

    public Task<Compra?> ObterAsync(Guid id, string usuarioId, CancellationToken ct = default) =>
        db.Compras.Include(c => c.Parcelas).FirstOrDefaultAsync(c => c.Id == id && c.UsuarioId == usuarioId, ct);

    public Task<List<Compra>> ListarDosCartoesAsync(string usuarioId, IReadOnlyCollection<Guid> cartaoIds,
        DateOnly vencimentoMinimo, CancellationToken ct = default)
    {
        var ids = cartaoIds.ToList();
        return db.Compras
            .Where(c => c.UsuarioId == usuarioId && ids.Contains(c.CartaoId)
                && c.Parcelas.Any(p => p.Vencimento >= vencimentoMinimo))
            .Include(c => c.Parcelas)
            .AsSplitQuery()
            .ToListAsync(ct);
    }

    public void Adicionar(Compra compra) => db.Compras.Add(compra);

    public void Remover(Compra compra) => db.Compras.Remove(compra);

    public Task SalvarAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);

    public async Task<bool> EstornarAsync(Compra compra, CreditoEstorno? credito, CancellationToken ct = default)
    {
        await using var transacao = await db.Database.BeginTransactionAsync(ct);
        // Marca a compra só se ainda não estiver estornada. Um segundo pedido ao mesmo tempo espera a trava da linha
        // e, depois do commit do primeiro, não acha mais a compra sem estorno: 0 linhas, nada é gravado.
        var estornadaEm = compra.EstornadaEm;
        var marcadas = await db.Compras
            .Where(c => c.Id == compra.Id && c.EstornadaEm == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.EstornadaEm, estornadaEm), ct);
        if (marcadas == 0)
        {
            await transacao.RollbackAsync(ct);
            Descartar();
            return false;
        }

        if (credito is not null) db.CreditosEstorno.Add(credito);
        try
        {
            // A compra (campos do estorno), as parcelas removidas (apagadas) e o crédito.
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            await transacao.RollbackAsync(ct);
            Descartar();
            return false;
        }
        await transacao.CommitAsync(ct);
        return true;
    }

    /// <summary>Esquece as mudanças em memória que não foram gravadas.</summary>
    private void Descartar()
    {
        foreach (var entrada in db.ChangeTracker.Entries().ToList()) entrada.State = EntityState.Detached;
    }
}
