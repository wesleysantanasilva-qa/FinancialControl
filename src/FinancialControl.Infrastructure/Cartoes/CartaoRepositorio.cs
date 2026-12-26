using FinancialControl.Application.Cartoes;
using FinancialControl.Domain.Cartoes;
using Microsoft.EntityFrameworkCore;

namespace FinancialControl.Infrastructure.Cartoes;

public class CartaoRepositorio(AppDbContext db) : ICartaoRepositorio
{
    private IQueryable<Cartao> DoUsuario(string usuarioId) => db.Cartoes.Where(c => c.UsuarioId == usuarioId);

    public Task<List<Cartao>> ListarAsync(string usuarioId, bool somenteAtivos, CancellationToken ct = default) =>
        DoUsuario(usuarioId)
            .Where(c => !somenteAtivos || c.Ativo)
            .OrderByDescending(c => c.Ativo).ThenBy(c => c.Nome)
            .ToListAsync(ct);

    public Task<Cartao?> ObterAsync(Guid id, string usuarioId, CancellationToken ct = default) =>
        DoUsuario(usuarioId).FirstOrDefaultAsync(c => c.Id == id, ct);

    public Task<bool> NomeEmUsoAsync(string usuarioId, string nomeNormalizado, Guid? ignorarId,
        CancellationToken ct = default) =>
        DoUsuario(usuarioId).AnyAsync(c =>
            c.NomeNormalizado == nomeNormalizado && (ignorarId == null || c.Id != ignorarId), ct);

    public void Adicionar(Cartao cartao) => db.Cartoes.Add(cartao);

    public void Remover(Cartao cartao) => db.Cartoes.Remove(cartao);

    public Task SalvarAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

/// <summary>Um cartão tem compras quando alguma compra (de qualquer fatura) está ligada a ele.</summary>
public class UsoDeCartao(AppDbContext db) : IUsoDeCartao
{
    public Task<bool> TemComprasAsync(Guid cartaoId, CancellationToken ct = default) =>
        db.Compras.AnyAsync(c => c.CartaoId == cartaoId, ct);

    public Task<bool> TemRecorrenciasAsync(Guid cartaoId, CancellationToken ct = default) =>
        db.Recorrencias.AnyAsync(r => r.CartaoId == cartaoId, ct);
}
