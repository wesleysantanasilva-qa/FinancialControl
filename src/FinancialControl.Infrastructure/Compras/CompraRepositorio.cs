using FinancialControl.Application.Compras;
using FinancialControl.Domain.Compras;
using FinancialControl.Domain.Saldos;
using Microsoft.EntityFrameworkCore;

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
            consulta = consulta.Where(c => c.Parcelas.Any(p => p.Vencimento >= inicio && p.Vencimento < fim));
        }
        if (cartaoId is { } id) consulta = consulta.Where(c => c.CartaoId == id);

        // Ordena pelo vencimento da 1ª parcela, como era o da fatura única antes do parcelamento.
        return consulta
            .Include(c => c.Parcelas)
            .OrderBy(c => c.Parcelas.Where(p => p.Numero == 1).Select(p => p.Vencimento).First())
            .ThenBy(c => c.DataCompra).ThenBy(c => c.Descricao).ThenBy(c => c.Id)
            .AsSplitQuery()
            .ToListAsync(ct);
    }

    public Task<Compra?> ObterAsync(Guid id, string usuarioId, CancellationToken ct = default) =>
        db.Compras.Include(c => c.Parcelas).FirstOrDefaultAsync(c => c.Id == id && c.UsuarioId == usuarioId, ct);

    public void Adicionar(Compra compra) => db.Compras.Add(compra);

    public void Remover(Compra compra) => db.Compras.Remove(compra);

    public Task SalvarAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}
