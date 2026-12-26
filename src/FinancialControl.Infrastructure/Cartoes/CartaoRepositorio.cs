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

/// <summary>
/// Ainda não há compras no sistema, então nenhum cartão tem compras.
/// Quando as compras entrarem, esta consulta passa a olhar a tabela delas.
/// </summary>
public class UsoDeCartao : IUsoDeCartao
{
    public Task<bool> TemComprasAsync(Guid cartaoId, CancellationToken ct = default) => Task.FromResult(false);
}
